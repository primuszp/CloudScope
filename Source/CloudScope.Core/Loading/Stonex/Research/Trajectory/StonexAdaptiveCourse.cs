using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexGnssCourse;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexCourseSupport(int Windows, string? Rejection)
{
    public bool Accepted => Rejection == null && Windows > 0;
}

internal readonly record struct StonexAdaptiveFit(StonexCourseSupport Support, int PositionWindows = 0,
    int Votes = 0, double Before = 0, double After = 0, double AppliedDegrees = 0)
{
    public override string ToString()
    {
        if (!Support.Accepted) return $"Gravity only ({Support.Rejection}, {Support.Windows} course windows).";
        string prefix = $"RMC heading ({Support.Windows} course windows), {PositionWindows} position windows";
        if (Before == 0 && After == 0) return prefix + ", no additional yaw correction.";
        return prefix + FormattableString.Invariant($", {Votes}/3 folds, validation {Before:F2} -> {After:F2} m, applied yaw span {AppliedDegrees:F3} deg.");
    }
}

/// <summary>Gate RMC bearing constraints before smoothing, then test slow yaw changes against
/// separate time blocks of receiver positions. No surveyed targets or vendor poses enter either fit.</summary>
internal static class StonexAdaptiveCourse
{
    private const double Window = 30;
    private const double Degree = Math.PI / 180;

    public static StonexCourseSupport Assess(StonexPose[] poses, double[] times,
        IReadOnlyList<StonexStationaryBlock> blocks, IReadOnlyList<StonexCourseFix> fixes, CancellationToken token)
    {
        if (poses.Length != times.Length || times.Length < 2) throw new ArgumentException("Expected a time for every pose.");
        if (fixes.Count == 0) return new(0, "missing GNSS");
        if (FirstStopUp(poses, times, blocks) is not { } up) return new(0, "no vertical");
        var east = Horizontal(up);
        var north = Vector3d.Cross(up, east);
        var samples = new List<(int Bin, double Angle)>();
        foreach (var fix in fixes)
        {
            token.ThrowIfCancellationRequested();
            if (fix.Speed < 1 || fix.Time < times[0] + 1 || fix.Time > times[^1] - 1) continue;
            var a = Position(fix.Time - 1);
            var b = Position(fix.Time);
            var c = Position(fix.Time + 1);
            if ((b - a).Length < 1 || (c - b).Length < 1 ||
                Math.Abs(Wrap(Heading(c - b) - Heading(b - a))) > 3 * Degree) continue;
            samples.Add(((int)((fix.Time - times[0]) / Window), Wrap(Heading(c - a) + fix.Bearing - Math.PI / 2)));
        }

        // Each window contributes one robust offset, irrespective of receiver sampling rate.
        var offsets = new List<(int Bin, double Angle)>();
        foreach (var group in samples.GroupBy(s => s.Bin))
        {
            if (group.Count() < 5) continue;
            double centre = Math.Atan2(group.Sum(s => Math.Sin(s.Angle)), group.Sum(s => Math.Cos(s.Angle)));
            double angle = centre + Median(group.Select(s => Wrap(s.Angle - centre)));
            if (Median(group.Select(s => Math.Abs(Wrap(s.Angle - angle)))) <= 3 * Degree)
                offsets.Add((group.Key, Wrap(angle)));
        }
        double duration = times[^1] - times[0];
        var early = offsets.Where(o => (o.Bin + 1) * Window <= duration / 2).ToArray();
        var late = offsets.Where(o => o.Bin * Window >= duration / 2).ToArray();
        if (early.Length < 3 || late.Length < 3) return new(offsets.Count, "insufficient straight travel");
        double reference = Math.Atan2(early.Sum(o => Math.Sin(o.Angle)), early.Sum(o => Math.Cos(o.Angle)));
        double baseline = Median(early.Select(o => Wrap(o.Angle - reference)));
        if (Median(late.Select(o => Math.Abs(Wrap(o.Angle - reference - baseline)))) > 4 * Degree)
            return new(offsets.Count, "inconsistent later bearings");

        return HasStopCoverage(times, blocks)
            ? new(offsets.Count, null) : new(offsets.Count, "insufficient stop coverage");

        Vector3d Position(double t)
        {
            var (i, f) = Interval(times, t);
            return Vector3d.Lerp((Vector3d)poses[i].Position, (Vector3d)poses[i + 1].Position, f);
        }
        double Heading(Vector3d v) => Math.Atan2(Vector3d.Dot(v, north), Vector3d.Dot(v, east));
    }

    private readonly record struct Observation(int Bin, Vector2d Local, Vector2d Receiver, Vector2d[] Derivatives);

    public static StonexAdaptiveFit Refine(StonexPose[] poses, double[] times, IReadOnlyList<StonexStationaryBlock> blocks,
        IReadOnlyList<StonexCourseFix> fixes, StonexCourseSupport support, CancellationToken token)
    {
        if (!support.Accepted || FirstStopUp(poses, times, blocks) is not { } up) return new(support);
        var east = Horizontal(up);
        var north = Vector3d.Cross(up, east);
        var xy = poses.Select(p => new Vector2d(Vector3d.Dot((Vector3d)p.Position, east),
            Vector3d.Dot((Vector3d)p.Position, north))).ToArray();
        var groups = fixes.Where(f => f.EastNorth.HasValue && f.Time >= times[0] && f.Time <= times[^1])
            .GroupBy(f => (int)((f.Time - times[0]) / Window)).Where(g => g.Count() >= 5).ToArray();
        if (groups.Length < 12) return new(support, groups.Length);

        // A small yaw rotates each horizontal displacement by its perpendicular times
        // the angle. Accumulate that derivative at the RMC epochs, not at every knot/scan pair.
        double duration = times[^1] - times[0];
        int segments = Math.Clamp((int)Math.Ceiling(duration / 300), 1, 128);
        int size = 2 + segments + 1; // translation and linearly interpolated yaw knots
        var accumulated = new Vector2d[size];
        int next = 1;
        var rows = new List<Observation>();
        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            Vector2d local = default, receiver = default;
            var columns = new Vector2d[size];
            foreach (var fix in group)
            {
                var (i, f) = Interval(times, fix.Time);
                for (; next <= i; next++) Accumulate(accumulated, next, 1);
                for (int k = 2; k < size; k++) columns[k] += accumulated[k];
                Accumulate(columns, i + 1, f);
                local += Vector2d.Lerp(xy[i], xy[i + 1], f);
                receiver += fix.EastNorth!.Value;
            }
            int count = group.Count();
            columns[0] = Vector2d.UnitX;
            columns[1] = Vector2d.UnitY;
            for (int k = 2; k < size; k++) columns[k] /= count;
            rows.Add(new(group.Key, local / count, receiver / count, columns));
        }

        // Withhold whole minutes. Estimate the rigid nuisance transform again for every fold.
        int votes = 0;
        var before = new List<double>();
        var after = new List<double>();
        for (int fold = 0; fold < 3; fold++)
        {
            var train = rows.Where(r => r.Bin / 2 % 3 != fold).ToArray();
            var test = rows.Where(r => r.Bin / 2 % 3 == fold).ToArray();
            if (train.Length < 6 || test.Length < 3 || !Fit(train, out var model, out var residual)) return new(support, rows.Count);
            // Both hypotheses need the same outlier resistance. Otherwise one bad minute
            // can bias the rigid comparison enough to make even a spurious bend look useful.
            var rigid = Solve(train, residual, 3);
            double a = Median(test.Select(r => (residual(r) - Predict(r, rigid)).Length));
            double b = Median(test.Select(r => (residual(r) - Predict(r, model)).Length));
            before.Add(a);
            after.Add(b);
            if (b < a) votes++;
        }
        var result = new StonexAdaptiveFit(support, rows.Count, votes, Median(before), Median(after));
        if (votes < 2 || result.Before - result.After < Math.Max(.25, .2 * result.Before) ||
            !Fit(rows.ToArray(), out var solution, out _)) return result;
        double span = solution.Skip(2).Max() - solution.Skip(2).Min();
        if (!double.IsFinite(span) || span > 5 * Degree) return result;
        Reproject(poses, up, i =>
        {
            var (k, f) = Knot(times[i]);
            return solution[k] * (1 - f) + solution[k + 1] * f - solution[2];
        }, token);
        return result with { AppliedDegrees = span / Degree };

        (int, double) Knot(double time)
        {
            double u = (time - times[0]) / duration * segments;
            int k = Math.Clamp((int)u, 0, segments - 1);
            return (k + 2, u - k);
        }

        void Accumulate(Vector2d[] columns, int i, double fraction)
        {
            var (k, f) = Knot((times[i - 1] + times[i]) / 2);
            var step = xy[i] - xy[i - 1];
            var perpendicular = new Vector2d(-step.Y, step.X) * fraction;
            columns[k] += perpendicular * (1 - f);
            columns[k + 1] += perpendicular * f;
        }

        bool Fit(Observation[] train, out double[] model, out Func<Observation, Vector2d> residual)
        {
            model = [];
            var x = train.Aggregate(Vector2d.Zero, (v, r) => v + r.Local) / train.Length;
            var y = train.Aggregate(Vector2d.Zero, (v, r) => v + r.Receiver) / train.Length;
            double dot = 0, cross = 0;
            foreach (var row in train)
            {
                var a = row.Local - x;
                var b = row.Receiver - y;
                dot += Vector2d.Dot(a, b);
                cross += a.X * b.Y - a.Y * b.X;
            }
            var (s, c) = Math.SinCos(Math.Atan2(cross, dot));
            residual = row =>
            {
                var b = row.Receiver - y;
                return new Vector2d(c * b.X + s * b.Y, -s * b.X + c * b.Y) - (row.Local - x);
            };
            if (Math.Sqrt(dot * dot + cross * cross) < train.Length * 25 * 25) return false;
            model = Solve(train, residual, size);
            return true;
        }

        double[] Solve(Observation[] train, Func<Observation, Vector2d> residual, int dimension)
        {
            var model = new double[dimension];
            for (int iteration = 0; iteration < 5; iteration++)
            {
                token.ThrowIfCancellationRequested();
                var normal = new double[dimension, dimension];
                var rhs = new double[dimension];
                foreach (var row in train)
                {
                    Vector2d target = residual(row);
                    double w = 2 / Math.Max(2, (target - Predict(row, model)).Length);
                    for (int j = 0; j < dimension; j++)
                    {
                        var a = Column(row, j, dimension);
                        rhs[j] += w * Vector2d.Dot(a, target);
                        for (int k = 0; k <= j; k++) normal[j, k] += w * Vector2d.Dot(a, Column(row, k, dimension));
                    }
                }
                // 1.5 m receiver uncertainty, 0.25 degree random walk per yaw interval.
                const double prior = 1.5 / (.25 * Degree);
                for (int j = 3; j < dimension; j++)
                {
                    normal[j, j] += prior * prior;
                    normal[j - 1, j - 1] += prior * prior;
                    normal[j, j - 1] -= prior * prior;
                }
                model = StonexControlPoints.SolveCholesky(normal, rhs);
            }
            return model;
        }
    }

    // The rigid comparison uses one constant yaw in place of the yaw knots.
    private static Vector2d Column(Observation row, int j, int dimension) =>
        dimension == 3 && j == 2 ? new(-row.Local.Y, row.Local.X) : row.Derivatives[j];

    private static Vector2d Predict(Observation row, double[] model)
    {
        Vector2d value = default;
        for (int j = 0; j < model.Length; j++) value += model[j] * Column(row, j, model.Length);
        return value;
    }

    private static Vector3d Horizontal(Vector3d up) =>
        Vector3d.Cross(Math.Abs(up.Y) < .9 ? Vector3d.UnitY : Vector3d.UnitX, up).Normalized();
    private static double Wrap(double angle) => Math.IEEERemainder(angle, 2 * Math.PI);
}
