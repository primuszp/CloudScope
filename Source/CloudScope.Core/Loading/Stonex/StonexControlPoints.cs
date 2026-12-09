using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>A surveyed ground target seen from the scanner: plate centre in the body frame at one instant.</summary>
internal readonly record struct StonexControlObservation(string Id, double Time, Vector3d Body, Vector3d Surveyed);

/// <summary>Map-to-survey transform and per-target residuals after a control adjustment.</summary>
internal sealed record StonexControlFit(Matrix3d Rotation, double Scale, Vector3d Translation, Vector3d AccelerometerBias,
    IReadOnlyList<(string Id, Vector3d Residual)> Residuals)
{
    /// <summary>Rotation of the map about survey up, in radians.</summary>
    public double Yaw => Math.Atan2(Rotation.M21, Rotation.M11);

    /// <summary>Maps a map-frame point into the survey frame (e.g. EOV easting, northing, height).</summary>
    public Vector3d ToSurvey(Vector3d map) => StonexControlPoints.Apply(this, map);
}

/// <summary>
/// Bends a trajectory onto surveyed ground targets while keeping verified stops mutually level.
/// </summary>
/// <remarks>
/// The map-frame rotation correction is a slow random walk sampled at knots and linearly
/// interpolated per pose; the first knot is fixed, so the start of the trajectory is unchanged.
/// Positions are rebuilt from the original steps rotated by the correction, so local odometry
/// is preserved. A similarity transform (rotation, scale, translation) relates the map to the
/// survey frame. Its tilt is set by the target heights rather than by the accelerometer, whose
/// bias tilts a stop vertical by tenths of a degree; every stop must instead agree with the first
/// stop's vertical, so drift between stops is still observed. The scale absorbs the projection
/// and height reduction of the survey grid and the odometry length error. The problem is small
/// and dense, solved by Gauss-Newton with Cholesky.
/// </remarks>
internal static class StonexControlPoints
{
    internal const double DefaultWalk = 2e-7;       // rad^2/s on every axis
    internal const double DefaultKnotSeconds = 30;
    internal const double TargetSigma = .03;        // m, plate centre and local projection
    internal const double StopSigma = .003;         // rad, as in StonexStopGravity
    private const double BiasSigma = .2;            // m/s^2, accelerometer bias prior
    private const double BendingMargin = .7;        // a bending walk must cut the rigid held-out RMS by 30 %
    private const double GaugeWeight = 1e6;         // square root weight fixing the first knot
    private const int Iterations = 6;

    public static StonexControlFit Adjust(StonexPose[] poses, IReadOnlyList<double> times,
        IReadOnlyList<StonexControlObservation> targets, IReadOnlyList<StonexStationaryBlock> blocks,
        double walk = DefaultWalk, double scaleWalk = 0, double knotSeconds = DefaultKnotSeconds, CancellationToken cancellation = default)
    {
        int n = poses.Length;
        if (times.Count != n || n < 2) throw new ArgumentException("Expected one time per pose and at least two poses.");
        for (int i = 1; i < n; i++)
            if (!(times[i] > times[i - 1])) throw new ArgumentException("Pose times must increase.");
        if (targets.Count < 3) throw new ArgumentException("At least three surveyed targets are required.");
        foreach (var t in targets)
            if (t.Time < times[0] || t.Time > times[^1]) throw new ArgumentException($"Target {t.Id} is outside the trajectory.");

        var original = poses.Select(p => ((Vector3d)p.Position, ToDouble(p.Orientation))).ToArray();
        var steps = new Vector3d[n - 1];
        for (int i = 0; i + 1 < n; i++) steps[i] = original[i + 1].Item1 - original[i].Item1;

        // Stop observations: specific force per pose; the first stop defines map up.
        var stops = new List<(int Pose, Vector3d Force, bool First)>();
        Vector3d firstUp = Vector3d.Zero;
        double firstStopEnd = double.NaN;
        foreach (var block in blocks.OrderBy(b => b.Start))
        {
            if (block.Start < times[0] || block.End > times[^1] || block.Acceleration.LengthSquared == 0) continue;
            bool first = double.IsNaN(firstStopEnd) || block.Start <= firstStopEnd + 1e-4;
            if (first) firstStopEnd = block.End;
            for (int i = LowerBound(times, block.Start); i < n && times[i] <= block.End; i++)
            {
                stops.Add((i, (Vector3d)block.Acceleration, first));
                if (first) firstUp += Vector3d.Transform(((Vector3d)block.Acceleration).Normalized(), original[i].Item2);
            }
        }
        Vector3d up = firstUp.LengthSquared > 0 ? firstUp.Normalized() : Vector3d.UnitZ;

        int knots = (int)Math.Ceiling((times[^1] - times[0]) / knotSeconds) + 1;
        double Knot(double t) => Math.Clamp((t - times[0]) / knotSeconds, 0, knots - 1);
        // Knot rotations, survey rotation, translation, scale, accelerometer bias, then optional knot length scales.
        int lengths = scaleWalk > 0 ? knots : 0;
        int size = 3 * knots + 10 + lengths;
        int g = 3 * knots;
        var theta = new Vector3d[knots];
        var stretch = new double[knots];
        double scale = 1;
        Matrix3d rotation = Align(up, Vector3d.UnitZ);
        Vector3d translation = Vector3d.Zero;
        Vector3d bias = Vector3d.Zero;
        bool initialized = false;
        var positions = new Vector3d[n];
        var rotations = new Quaterniond[n];

        for (int iteration = 0; iteration < Iterations; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            Rebuild(original, steps, times, theta, stretch, Knot, positions, rotations);
            var centres = targets.Select(t => Locate(positions, rotations, times, t)).ToArray();
            if (!initialized)
            {
                var level = rotation;
                var (yaw0, shift) = FitYaw(centres.Select(c => Transform(level, c.Centre)).ToArray(),
                    targets.Select(t => t.Surveyed).ToArray());
                rotation = RotationZ(yaw0) * level;
                translation = shift;
                initialized = true;
            }
            var normal = new double[size, size];
            var rhs = new double[size];

            // Random walk between knots.
            for (int m = 1; m < knots; m++)
                for (int a = 0; a < 3; a++)
                    AddPrior(normal, rhs, 3 * m + a, 3 * m + a - 3, Component(theta[m], a) - Component(theta[m - 1], a),
                        1 / (walk * knotSeconds));
            // Gauge: the survey rotation carries any rotation of the whole map, so the first knot is fixed.
            AddRows(normal, rhs, KnotRows(Scaled(Matrix3d.Identity, GaugeWeight), 0), theta[0] * GaugeWeight, 1);

            // Verified stops agree with the first stop's vertical: (up - u) + [u]x d - du/db db = 0.
            // A body-frame accelerometer bias turns with the vehicle, so it is estimated with the
            // corrections; otherwise stops at different headings would demand false tilt changes.
            Vector3d Up(Vector3d force, Quaterniond attitude) => Vector3d.Transform((force - bias).Normalized(), attitude);
            var firstStop = stops.Where(s => s.First).Aggregate(Vector3d.Zero, (sum, s) => sum + Up(s.Force, rotations[s.Pose]));
            up = firstStop.LengthSquared > 0 ? firstStop.Normalized() : up;
            double stopInformation = 1 / (StopSigma * StopSigma);
            foreach (var (pose, force, first) in stops)
            {
                if (first) continue;
                var u = Up(force, rotations[pose]);
                var corrected = force - bias;
                var n0 = corrected.Normalized();
                var rows = KnotRows(Skew(u), Knot(times[pose])).ToList();
                var biasJacobian = Scaled(ToMatrix(rotations[pose]) * Add(Matrix3d.Identity, Scaled(OuterSelf(n0), -1)),
                    1 / corrected.Length);
                for (int a = 0; a < 3; a++) rows.Add((g + 7 + a, new Vector3d(biasJacobian[0, a], biasJacobian[1, a], biasJacobian[2, a])));
                AddColumns(normal, rhs, rows, up - u, stopInformation);
            }
            for (int a = 0; a < 3; a++) AddPrior(normal, rhs, g + 7 + a, -1, Component(bias, a), 1 / (BiasSigma * BiasSigma));

            // Targets: survey residual of each plate centre.
            double targetInformation = 1 / (TargetSigma * TargetSigma);
            var current = new Vector3d[n - 1];
            for (int i = 0; i + 1 < n; i++) current[i] = positions[i + 1] - positions[i];
            var cumulative = CumulativeJacobians(positions, current, times, Knot, knots, targets.Select(t => t.Time).ToArray(),
                lengths > 0 ? g + 10 : -1);
            // Along-track length error: a slow random walk of the step scale, zero at the start.
            for (int m = 0; m < lengths; m++)
                if (m == 0) AddPrior(normal, rhs, g + 10, -1, stretch[0], GaugeWeight * GaugeWeight);
                else AddPrior(normal, rhs, g + 10 + m, g + 9 + m, stretch[m] - stretch[m - 1], 1 / (scaleWalk * knotSeconds));
            for (int k = 0; k < targets.Count; k++)
            {
                var (centre, arm) = centres[k];
                var rotated = Transform(rotation, centre);
                var r = rotated * scale + translation - targets[k].Surveyed;
                // dc = cumulative position jacobian + d(t) x arm, mapped by the survey similarity.
                var map = Scaled(rotation, scale);
                var rows = new List<(int Column, Vector3d Coefficient)>();
                foreach (var (column, coefficient) in cumulative[k]) rows.Add((column, Transform(map, coefficient)));
                foreach (var (column, coefficient) in KnotRows(Scaled(Skew(arm), -1), Knot(targets[k].Time)))
                    rows.Add((column, Transform(map, coefficient)));
                var spin = Scaled(Skew(rotated), -scale);   // d(exp(w) R c) = -[R c]x w
                for (int a = 0; a < 3; a++) rows.Add((g + a, new Vector3d(spin[0, a], spin[1, a], spin[2, a])));
                rows.Add((g + 3, Vector3d.UnitX));
                rows.Add((g + 4, Vector3d.UnitY));
                rows.Add((g + 5, Vector3d.UnitZ));
                rows.Add((g + 6, rotated));
                AddColumns(normal, rhs, rows, r, targetInformation);
            }

            var delta = SolveCholesky(normal, rhs);
            for (int m = 0; m < knots; m++) theta[m] += new Vector3d(delta[3 * m], delta[3 * m + 1], delta[3 * m + 2]);
            rotation = ToMatrix(Exp(new Vector3d(delta[g], delta[g + 1], delta[g + 2]))) * rotation;
            translation += new Vector3d(delta[g + 3], delta[g + 4], delta[g + 5]);
            scale += delta[g + 6];
            bias += new Vector3d(delta[g + 7], delta[g + 8], delta[g + 9]);
            for (int m = 0; m < lengths; m++) stretch[m] += delta[g + 10 + m];
        }

        Rebuild(original, steps, times, theta, stretch, Knot, positions, rotations);
        for (int i = 0; i < n; i++)
            poses[i] = new((Vector3)positions[i], new Quaternion((float)rotations[i].X, (float)rotations[i].Y,
                (float)rotations[i].Z, (float)rotations[i].W).Normalized());
        var fit = new StonexControlFit(rotation, scale, translation, bias, []);
        var residuals = targets.Select(t => (t.Id, fit.ToSurvey(Locate(positions, rotations, times, t).Centre) - t.Surveyed)).ToList();
        return fit with { Residuals = residuals };
    }

    /// <summary>Candidate (rotation walk, length walk) pairs, from a rigid similarity to a freely bending trajectory.</summary>
    internal static readonly (double Rotation, double Length)[] Candidates =
        [(1e-12, 0), (1e-12, 1e-9), (1e-9, 0), (2e-8, 0), (2e-7, 0), (2e-7, 1e-9)];

    /// <summary>
    /// Chooses the walk strengths by leave-one-out prediction of each target. How far a correction
    /// can be interpolated depends on the target spacing: plates 100 m apart support a bending
    /// trajectory, plates a kilometre apart only a similarity. A few sparse plates make the score
    /// noisy, so a bending candidate must beat the rigid similarity by a clear margin. Returns the
    /// chosen pair and its held-out 3D RMS, which slightly flatters the result because it also made
    /// the choice.
    /// </summary>
    public static ((double Rotation, double Length) Walk, double HeldOutRms) CrossValidate(StonexPose[] poses,
        IReadOnlyList<double> times, IReadOnlyList<StonexControlObservation> targets,
        IReadOnlyList<StonexStationaryBlock> blocks, CancellationToken cancellation = default)
    {
        if (targets.Count < 4) throw new ArgumentException("Cross-validation needs at least four surveyed targets.");
        var best = (Walk: Candidates[0], HeldOutRms: double.PositiveInfinity);
        double rigid = double.NaN;
        foreach (var walk in Candidates)
        {
            double sum = 0;
            foreach (var held in targets)
            {
                var copy = poses.ToArray();
                var fit = Adjust(copy, times, targets.Where(t => t != held).ToArray(), blocks, walk.Rotation, walk.Length,
                    cancellation: cancellation);
                sum += (fit.ToSurvey(Locate(copy, times, held.Time, held.Body)) - held.Surveyed).LengthSquared;
            }
            double rms = Math.Sqrt(sum / targets.Count);
            if (double.IsNaN(rigid)) { rigid = rms; best = (walk, rms); }
            else if (rms < best.HeldOutRms && rms < BendingMargin * rigid) best = (walk, rms);
        }
        return best;
    }

    /// <summary>Survey-frame position of a body-frame point at a time on an unadjusted trajectory.</summary>
    public static Vector3d Locate(StonexPose[] poses, IReadOnlyList<double> times, double time, Vector3d body)
    {
        var positions = poses.Select(p => (Vector3d)p.Position).ToArray();
        var rotations = poses.Select(p => ToDouble(p.Orientation)).ToArray();
        return Locate(positions, rotations, times, new StonexControlObservation("", time, body, default)).Centre;
    }

    internal static Vector3d Apply(StonexControlFit fit, Vector3d map) =>
        Transform(fit.Rotation, map) * fit.Scale + fit.Translation;

    private static void Rebuild((Vector3d, Quaterniond)[] original, Vector3d[] steps, IReadOnlyList<double> times,
        Vector3d[] theta, double[] stretch, Func<double, double> knot, Vector3d[] positions, Quaterniond[] rotations)
    {
        (int, double) Weight(double t)
        {
            double k = knot(t);
            int m = Math.Max(0, Math.Min((int)k, theta.Length - 2));
            return (m, theta.Length == 1 ? 0 : k - m);
        }
        Vector3d Correction(double t)
        {
            var (m, f) = Weight(t);
            return theta.Length == 1 ? theta[0] : theta[m] * (1 - f) + theta[m + 1] * f;
        }
        double Length(double t)
        {
            var (m, f) = Weight(t);
            return 1 + (stretch.Length == 1 ? stretch[0] : stretch[m] * (1 - f) + stretch[m + 1] * f);
        }
        positions[0] = original[0].Item1;
        for (int i = 0; i < original.Length; i++)
        {
            rotations[i] = (Exp(Correction(times[i])) * original[i].Item2).Normalized();
            if (i > 0)
            {
                double middle = .5 * (times[i - 1] + times[i]);
                positions[i] = positions[i - 1] + Vector3d.Transform(steps[i - 1] * Length(middle), Exp(Correction(middle)));
            }
        }
    }

    private static (Vector3d Centre, Vector3d Arm) Locate(Vector3d[] positions, Quaterniond[] rotations,
        IReadOnlyList<double> times, StonexControlObservation target)
    {
        int i = Math.Clamp(LowerBound(times, target.Time) - 1, 0, positions.Length - 2);
        double f = Math.Clamp((target.Time - times[i]) / (times[i + 1] - times[i]), 0, 1);
        var position = positions[i] * (1 - f) + positions[i + 1] * f;
        var rotation = Quaterniond.Slerp(rotations[i], rotations[i + 1], f);
        var arm = Vector3d.Transform(target.Body, rotation);
        return (position + arm, arm);
    }

    // d position(t_k) / d knot = -sum over earlier steps of [s_j]x times the knot weight of the step midpoint.
    private static List<(int Column, Vector3d Coefficient)>[] CumulativeJacobians(Vector3d[] positions, Vector3d[] steps,
        IReadOnlyList<double> times, Func<double, double> knot, int knots, double[] targetTimes, int stretchColumn)
    {
        // Length-scale columns: d position / d stretch_m = sum of the knot-weighted earlier steps.
        var along = new Vector3d[knots];
        var order = Enumerable.Range(0, targetTimes.Length).OrderBy(k => targetTimes[k]).ToArray();
        var result = new List<(int, Vector3d)>[targetTimes.Length];
        var sum = new Matrix3d[knots];
        int next = 0;
        for (int j = 0; j <= steps.Length && next < order.Length; j++)
        {
            while (next < order.Length && (j == steps.Length || targetTimes[order[next]] <= times[j + 1]))
            {
                int k = order[next++];
                var rows = new List<(int, Vector3d)>();
                // Include the partial step up to the target time.
                var partial = sum.ToArray();
                var partialAlong = along.ToArray();
                if (j < steps.Length)
                {
                    double f = Math.Clamp((targetTimes[k] - times[j]) / (times[j + 1] - times[j]), 0, 1);
                    AddStep(partial, partialAlong, steps[j] * f, knot(.5 * (times[j] + times[j + 1])));
                }
                if (stretchColumn >= 0)
                    for (int m = 0; m < knots; m++)
                        if (partialAlong[m].LengthSquared > 0) rows.Add((stretchColumn + m, partialAlong[m]));
                for (int m = 0; m < knots; m++)
                    for (int a = 0; a < 3; a++)
                    {
                        var column = new Vector3d(partial[m][0, a], partial[m][1, a], partial[m][2, a]);
                        if (column.LengthSquared > 0) rows.Add((3 * m + a, column));
                    }
                result[k] = rows;
            }
            if (j < steps.Length) AddStep(sum, along, steps[j], knot(.5 * (times[j] + times[j + 1])));
        }
        return result;

        static void AddStep(Matrix3d[] sum, Vector3d[] along, Vector3d step, double k)
        {
            int m = Math.Min((int)k, sum.Length - 1);
            double f = k - m;
            var j = Scaled(Skew(step), -1);
            sum[m] = Add(sum[m], Scaled(j, 1 - f));
            along[m] += step * (1 - f);
            if (f > 0 && m + 1 < sum.Length)
            {
                sum[m + 1] = Add(sum[m + 1], Scaled(j, f));
                along[m + 1] += step * f;
            }
        }
    }

    private static IEnumerable<(int Column, Vector3d Coefficient)> KnotRows(Matrix3d jacobian, double k)
    {
        int m = (int)k;
        double f = k - m;
        for (int a = 0; a < 3; a++)
        {
            var column = new Vector3d(jacobian[0, a], jacobian[1, a], jacobian[2, a]);
            yield return (3 * m + a, column * (1 - f));
            if (f > 0) yield return (3 * (m + 1) + a, column * f);
        }
    }

    private static void AddRows(double[,] normal, double[] rhs, IEnumerable<(int Column, Vector3d Coefficient)> rows,
        Vector3d residual, double information) => AddColumns(normal, rhs, rows.ToList(), residual, information);

    // Accumulates J^T W J and -J^T W r for a 3-row residual with sparse columns.
    private static void AddColumns(double[,] normal, double[] rhs, List<(int Column, Vector3d Coefficient)> rows,
        Vector3d residual, double information)
    {
        foreach (var (a, ca) in rows)
        {
            rhs[a] -= Vector3d.Dot(ca, residual) * information;
            foreach (var (b, cb) in rows) normal[a, b] += Vector3d.Dot(ca, cb) * information;
        }
    }

    private static void AddPrior(double[,] normal, double[] rhs, int i, int previous, double value, double information)
    {
        normal[i, i] += information;
        rhs[i] -= value * information;
        if (previous < 0) return;
        normal[previous, previous] += information;
        normal[i, previous] -= information;
        normal[previous, i] -= information;
        rhs[previous] += value * information;
    }

    internal static double[] SolveCholesky(double[,] a, double[] b)
    {
        int n = b.Length;
        var l = new double[n, n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j <= i; j++)
            {
                double s = a[i, j];
                for (int k = 0; k < j; k++) s -= l[i, k] * l[j, k];
                if (i == j)
                {
                    if (s <= 0) throw new InvalidOperationException("Control adjustment is not positive definite.");
                    l[i, i] = Math.Sqrt(s);
                }
                else l[i, j] = s / l[j, j];
            }
        var y = new double[n];
        for (int i = 0; i < n; i++)
        {
            double s = b[i];
            for (int k = 0; k < i; k++) s -= l[i, k] * y[k];
            y[i] = s / l[i, i];
        }
        var x = new double[n];
        for (int i = n - 1; i >= 0; i--)
        {
            double s = y[i];
            for (int k = i + 1; k < n; k++) s -= l[k, i] * x[k];
            x[i] = s / l[i, i];
        }
        return x;
    }

    private static (double Yaw, Vector3d Translation) FitYaw(Vector3d[] map, Vector3d[] survey)
    {
        var a = map.Aggregate(Vector3d.Zero, (s, v) => s + v) / map.Length;
        var b = survey.Aggregate(Vector3d.Zero, (s, v) => s + v) / survey.Length;
        double sin = 0, cos = 0;
        for (int i = 0; i < map.Length; i++)
        {
            var p = map[i] - a;
            var q = survey[i] - b;
            sin += p.X * q.Y - p.Y * q.X;
            cos += p.X * q.X + p.Y * q.Y;
        }
        double yaw = Math.Atan2(sin, cos);
        return (yaw, b - Transform(RotationZ(yaw), a));
    }

    // Rotation taking unit vector from onto unit vector to.
    private static Matrix3d Align(Vector3d from, Vector3d to)
    {
        var axis = Vector3d.Cross(from, to);
        double s = axis.Length, c = Vector3d.Dot(from, to);
        if (s < 1e-12) return c > 0 ? Matrix3d.Identity : throw new ArgumentException("Map up points down.");
        return ToMatrix(Quaterniond.FromAxisAngle(axis / s, Math.Atan2(s, c)));
    }

    private static Matrix3d ToMatrix(Quaterniond q) => new(
        Vector3d.Transform(Vector3d.UnitX, q).X, Vector3d.Transform(Vector3d.UnitY, q).X, Vector3d.Transform(Vector3d.UnitZ, q).X,
        Vector3d.Transform(Vector3d.UnitX, q).Y, Vector3d.Transform(Vector3d.UnitY, q).Y, Vector3d.Transform(Vector3d.UnitZ, q).Y,
        Vector3d.Transform(Vector3d.UnitX, q).Z, Vector3d.Transform(Vector3d.UnitY, q).Z, Vector3d.Transform(Vector3d.UnitZ, q).Z);

    private static Matrix3d RotationZ(double a) => new(Math.Cos(a), -Math.Sin(a), 0, Math.Sin(a), Math.Cos(a), 0, 0, 0, 1);

    private static Quaterniond Exp(Vector3d v)
    {
        double angle = v.Length;
        return angle < 1e-15 ? Quaterniond.Identity : Quaterniond.FromAxisAngle(v / angle, angle);
    }

    private static double Component(Vector3d v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    // OpenTK matrices multiply row vectors; use explicit column-vector products.
    private static Vector3d Transform(Matrix3d m, Vector3d v) => new(
        m.M11 * v.X + m.M12 * v.Y + m.M13 * v.Z,
        m.M21 * v.X + m.M22 * v.Y + m.M23 * v.Z,
        m.M31 * v.X + m.M32 * v.Y + m.M33 * v.Z);

    private static Matrix3d Add(Matrix3d a, Matrix3d b) => new(
        a.M11 + b.M11, a.M12 + b.M12, a.M13 + b.M13, a.M21 + b.M21, a.M22 + b.M22, a.M23 + b.M23,
        a.M31 + b.M31, a.M32 + b.M32, a.M33 + b.M33);

    private static Matrix3d Scaled(Matrix3d m, double s) => new(
        m.M11 * s, m.M12 * s, m.M13 * s, m.M21 * s, m.M22 * s, m.M23 * s, m.M31 * s, m.M32 * s, m.M33 * s);

    private static Matrix3d OuterSelf(Vector3d a) => new(
        a.X * a.X, a.X * a.Y, a.X * a.Z, a.Y * a.X, a.Y * a.Y, a.Y * a.Z, a.Z * a.X, a.Z * a.Y, a.Z * a.Z);

    private static Matrix3d Skew(Vector3d v) => new(0, -v.Z, v.Y, v.Z, 0, -v.X, -v.Y, v.X, 0);

    private static int LowerBound(IReadOnlyList<double> times, double value)
    {
        int low = 0, high = times.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (times[middle] < value) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private static Quaterniond ToDouble(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
}
