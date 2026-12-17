using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexGnssCourse;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexHorizontalFit(int Windows, double DenseShare, double ScaleDelta, string? Reason = null)
{
    public StonexLocalFit? Local { get; init; }
    public override string ToString() =>
        FormattableString.Invariant($"Horizontal fusion: {Windows} RMC windows, global dense share {DenseShare:P0}, horizontal scale change {ScaleDelta * 1e6:F1} ppm.") +
        (Reason == null ? "" : $" {Reason}.") + (Local == null ? "" : $" {Local}");
}

/// <summary>Choose one horizontal mixing weight for the recording. Compare shapes in
/// a rigid receiver frame, then test long distances independently of heading.</summary>
internal static class StonexHorizontalFusion
{
    internal readonly record struct Window(int Bin, Vector2d Primary, Vector2d Difference, Vector2d Receiver, double Distance)
    {
        public int Fold => Bin / 2 % 3;
        public Vector2d Position(double share) => Primary + share * Difference;
    }

    private static List<Window> Collect(StonexPose[] poses, double[] times, Vector3d east, Vector3d north,
        Func<int, Vector3d> halfCorrection, IReadOnlyList<StonexCourseFix> fixes, CancellationToken token,
        StonexLocalGeometry? geometry)
    {
        Vector2d Project(Vector3d p) => new(Vector3d.Dot(p, east), Vector3d.Dot(p, north));
        var rows = new List<Window>();
        var bins = fixes.Where(f => f.Time >= times[0] && f.Time <= times[^1] && f.EastNorth.HasValue)
            .GroupBy(f => (int)((f.Time - times[0]) / 30));
        foreach (var bin in bins)
        {
            token.ThrowIfCancellationRequested();
            if (bin.Count() < 15) continue;
            Vector2d primary = default, difference = default, receiver = default;
            double distance = 0;
            foreach (var fix in bin)
            {
                var (i, f) = Interval(times, fix.Time);
                primary += Project(Vector3d.Lerp((Vector3d)poses[i].Position, (Vector3d)poses[i + 1].Position, f));
                difference += 2 * Project(Vector3d.Lerp(halfCorrection(i), halfCorrection(i + 1), f));
                receiver += fix.EastNorth!.Value;
                if (geometry != null) distance += (1 - f) * geometry.Distance[i] + f * geometry.Distance[i + 1];
            }
            int n = bin.Count();
            rows.Add(new(bin.Key, primary / n, difference / n, receiver / n, distance / n));
        }
        return rows;
    }

    internal static double LateralGain(StonexPose[] poses, double[] times, Vector3d up,
        Vector3d[] correction, IReadOnlyList<StonexCourseFix> fixes, CancellationToken token)
    {
        var east = Vector3d.Cross(Math.Abs(up.Y) < .9 ? Vector3d.UnitY : Vector3d.UnitX, up).Normalized();
        var rows = Collect(poses, times, east, Vector3d.Cross(up, east), i => .5 * correction[i], fixes, token, null);
        // A lateral residual may come from heading or translation. Select a signed
        // response on withheld minutes instead of integrating it as pure translation.
        return SelectWeight(rows, [-1, -.5, 0, .5, 1], token).Weight;
    }

    internal static StonexHorizontalFit Fit(StonexPose[] poses, double[] times, Vector3d up,
        Func<int, Vector3d> halfCorrection, IReadOnlyList<StonexCourseFix> fixes, bool allowScale, CancellationToken token,
        StonexLocalGeometry? geometry = null)
    {
        var east = Vector3d.Cross(Math.Abs(up.Y) < .9 ? Vector3d.UnitY : Vector3d.UnitX, up).Normalized();
        var north = Vector3d.Cross(up, east);
        var rows = Collect(poses, times, east, north, halfCorrection, fixes, token, geometry);

        var (share, reason) = SelectWeight(rows, [0, .1, .2, .3, .4, .5, .6, .7, .8, .9, 1], token);
        if (reason != null) return new(rows.Count, share, 0, reason);
        double scale = allowScale ? Scale(rows, share, token) : 0;
        var fit = new StonexHorizontalFit(rows.Count, share, scale);
        if (geometry == null) return fit;
        // Three complete 180 s cycles are needed to separate local motion from slow drift.
        if (rows.Count < 18 || rows[0].Bin != 0 || rows[^1].Bin != rows.Count - 1 ||
            times[^1] - times[0] - 30 * rows.Count >= 30)
            return fit with { Reason = "Local fusion skipped: insufficient continuous RMC windows" };
        var residuals = new Vector2d[rows.Count];
        if (!double.IsFinite(Align(rows, -1, share, residuals, 1 + scale)))
            return fit with { Reason = "Local fusion skipped: weak geometry" };
        var local = StonexLocalFusion.Estimate(geometry, rows, residuals, east, north, share, scale, token);
        return local == null ? fit with { Reason = "Local fusion skipped: inconsistent local correction" } :
            fit with { Local = local };
    }

    // The inertial yaw is an independently usable solution. Mixing LiDAR heading
    // back in requires positive validation evidence against that solution.
    internal static (int Windows, double Share) SmoothedYawShare(StonexPose[] lidar, StonexPose[] smoothed,
        double[] times, Vector3d up, IReadOnlyList<StonexCourseFix> fixes, CancellationToken token)
    {
        var east = Vector3d.Cross(Math.Abs(up.Y) < .9 ? Vector3d.UnitY : Vector3d.UnitX, up).Normalized();
        var rows = Collect(lidar, times, east, Vector3d.Cross(up, east),
            i => .5 * ((Vector3d)smoothed[i].Position - (Vector3d)lidar[i].Position), fixes, token, null);
        double[] grid = [0, .1, .2, .3, .4, .5, .6, .7, .8, .9, 1];
        return (rows.Count, SelectWeight(rows, grid, token, grid.Length - 1).Weight);
    }

    private static (double Weight, string? Reason) SelectWeight(List<Window> rows, double[] grid, CancellationToken token,
        int? baselineIndex = null)
    {
        int baseline = baselineIndex ?? grid.Length / 2;
        if (rows.Count < 9) return (grid[baseline], "Insufficient RMC coverage");
        var best = new int[3];
        var losses = new double[3, grid.Length];
        for (int fold = 0; fold < 3; fold++)
        {
            int held = rows.Count(r => r.Fold == fold);
            if (held < 2 || rows.Count - held < 6) return (grid[baseline], "Uneven RMC coverage");
            for (int j = 0; j < grid.Length; j++)
            {
                token.ThrowIfCancellationRequested();
                double loss = Align(rows, fold, grid[j]);
                if (!double.IsFinite(loss)) return (grid[baseline], "Weak horizontal geometry");
                losses[fold, j] = loss;
                if (loss < losses[fold, best[fold]]) best[fold] = j;
            }
        }
        Array.Sort(best);
        int candidate = best[1];
        double gain = Median(Enumerable.Range(0, 3).Select(f => losses[f, baseline] - losses[f, candidate]));
        return (grid[gain > .005 ? candidate : baseline], null);
    }

    // IRLS alignment uses only training minutes. Neither translation nor heading
    // is carried into the local trajectory. Both losses have a one-metre transition.
    // With no fold omitted, return the residual vectors in the primary horizontal frame.
    private static double Align(List<Window> rows, int fold, double share, Vector2d[]? residuals = null, double scale = 1)
    {
        var w = rows.Select(r => r.Fold == fold ? 0d : 1d).ToArray();
        double error = 0;
        for (int k = 0; k < 5; k++)
        {
            Vector2d a = default, b = default;
            double sum = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                a += w[i] * (scale * rows[i].Position(share));
                b += w[i] * rows[i].Receiver;
                sum += w[i];
            }
            a /= sum;
            b /= sum;
            double dot = 0, cross = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                var x = scale * rows[i].Position(share) - a;
                var y = rows[i].Receiver - b;
                dot += w[i] * Vector2d.Dot(x, y);
                cross += w[i] * (x.X * y.Y - x.Y * y.X);
            }
            if (!(Math.Sqrt(dot * dot + cross * cross) > sum * 25 * 25)) return double.NaN;
            var (sin, cos) = Math.SinCos(Math.Atan2(cross, dot));
            for (int i = 0; i < rows.Count; i++)
            {
                var x = scale * rows[i].Position(share) - a;
                var residual = new Vector2d(cos * x.X - sin * x.Y, sin * x.X + cos * x.Y) - (rows[i].Receiver - b);
                if (residuals != null && k == 4)
                    residuals[i] = new(-cos * residual.X - sin * residual.Y, sin * residual.X - cos * residual.Y);
                if (rows[i].Fold != fold) w[i] = 1 / Math.Max(1, residual.Length);
                else if (k == 4) error += Math.Sqrt(1 + residual.LengthSquared) - 1;
            }
        }
        return residuals != null ? 0 : error / rows.Count(r => r.Fold == fold);
    }

    private static double Scale(List<Window> rows, double share, CancellationToken token)
    {
        // Bound pair count for very long surveys. Each omitted fold must support
        // the sign and magnitude of the correction, independently of the plate checks.
        if (rows.Count < 24 || rows.Count > 1024) return 0;
        double estimate = Estimate(-1);
        if (!double.IsFinite(estimate) || Math.Abs(estimate) > .001 || estimate == 0) return 0;
        for (int fold = 0; fold < 3; fold++)
            if (!(Math.Abs(Estimate(fold) - estimate) < .5 * Math.Abs(estimate))) return 0;
        return estimate;

        double Estimate(int omit)
        {
            var subset = rows.Where(r => r.Fold != omit).ToArray();
            double diameter = 0;
            for (int i = 0; i < subset.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                for (int j = 0; j < i; j++)
                    diameter = Math.Max(diameter, (subset[i].Position(share) - subset[j].Position(share)).Length);
            }
            if (diameter < 2000) return double.NaN;
            var ratios = new List<double>();
            for (int i = 0; i < subset.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                for (int j = 0; j < i; j++)
                {
                    double distance = (subset[i].Position(share) - subset[j].Position(share)).Length;
                    if (distance >= .5 * diameter)
                        ratios.Add((subset[i].Receiver - subset[j].Receiver).Length / distance - 1);
                }
            }
            return ratios.Count >= 12 ? Median(ratios) : double.NaN;
        }
    }
}
