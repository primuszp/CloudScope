using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>One scan of a finished first pass: the raw body gyro rotation and the registered pose at the scan end.</summary>
internal readonly record struct StonexSmootherScan(double Start, double End, Quaterniond? BodyDelta, Quaterniond Orientation, Vector3d Position);

/// <summary>A piecewise-linear body gyro zero-rate offset with the side estimates of the batch solution.</summary>
internal sealed record StonexGyroBiasSchedule(double[] Knots, Vector3d[] Bias, Vector3d AccelerometerBias, double CourseOffset)
{
    public int Iterations { get; init; }
    public int Stops { get; init; }
    public int LidarScans { get; init; }
    public int CourseSamples { get; init; }
    public double GravityMedian { get; init; }
    public double GravityMax { get; init; }
    public double CourseMedianDegrees { get; init; }

    public Vector3d BiasAt(double time)
    {
        var (j, f) = StonexGyroBiasSmoother.Segment(Knots, time);
        return Bias[j] * (1 - f) + Bias[j + 1] * f;
    }

    /// <summary>Integrates the bias-corrected gyro; the first scan's orientation is the identity.</summary>
    public List<(double Time, Quaternion Rotation)> Integrate(IReadOnlyList<StonexSmootherScan> scans)
    {
        var result = new List<(double, Quaternion)>(scans.Count);
        Quaterniond q = Quaterniond.Identity;
        for (int i = 0; i < scans.Count; i++)
        {
            var s = scans[i];
            if (i > 0)
            {
                Quaterniond raw = s.BodyDelta ?? (scans[i - 1].Orientation.Inverted() * s.Orientation);
                q = (q * raw * StonexGyroBiasSmoother.Exp(-BiasAt((s.Start + s.End) / 2) * (s.End - s.Start))).Normalized();
            }
            if (q.W < 0) q = new Quaterniond(-q.Xyz, -q.W);
            result.Add((s.End, new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W).Normalized()));
        }
        return result;
    }
}

/// <summary>
/// Batch gyro zero-rate estimate over a whole recording, the smoothing counterpart of
/// <see cref="StonexGyroBiasFilter"/> in the manner of an ISAM2 bias chain.
/// </summary>
/// <remarks>
/// Unknowns: the body gyro offset at knots every <see cref="KnotSeconds"/> (linear between them), the
/// accelerometer offset and, with GNSS, one constant course offset. Measurements:
/// <list type="bullet">
/// <item>per-scan difference of raw gyro and LiDAR-registered rotation of a first pass, robust and weak;</item>
/// <item>the mean rate of every verified stationary block, strong, with a 3-sigma clamp;</item>
/// <item>gravity: the gyro rotation between consecutive stops must carry one stop's accelerometer vertical
/// onto the next, which fixes the tilt that the LiDAR residuals leave free;</item>
/// <item>optionally the GNSS RMC course in straight travel against the heading of the vehicle travel axis;</item>
/// <item>a random-walk smoothness prior between knots and a weak accelerometer-offset prior.</item>
/// </list>
/// Gauss-Newton with IRLS weights on dense normal equations.
/// </remarks>
internal static class StonexGyroBiasSmoother
{
    internal const double KnotSeconds = 30;
    internal const double RandomWalk = 2e-6;          // rad/s per square-root second
    internal const double GravitySigma = 5e-3;        // m/s^2
    internal const double StopSigma = 1e-4;           // rad/s
    internal const double AccelerometerSigma = .05;   // m/s^2, prior
    internal const double CourseSigma = 2 * Math.PI / 180;
    private const double MinimumCourseSpeed = 1;      // m/s
    private const double MaximumCourseTurn = .05;     // rad/s
    private const int MaximumIterations = 8;

    public static StonexGyroBiasSchedule Solve(IReadOnlyList<StonexSmootherScan> scans,
        IReadOnlyList<StonexStationaryBlock> blocks, IReadOnlyList<StonexCourseFix>? fixes, CancellationToken cancellation = default)
    {
        int n = scans.Count;
        if (n < 3) throw new ArgumentException("The bias smoother needs at least three scans.");
        if (blocks.Count == 0) throw new ArgumentException("The bias smoother needs at least one verified stop.");
        var raw = new Quaterniond[n];
        var dt = new double[n];
        var mid = new double[n];
        var ends = new double[n];
        var residual = new Vector3d[n];
        var use = new bool[n];
        for (int i = 0; i < n; i++)
        {
            var s = scans[i];
            dt[i] = s.End - s.Start;
            mid[i] = (s.Start + s.End) / 2;
            ends[i] = s.End;
            if (i > 0 && !(s.End > ends[i - 1])) throw new ArgumentException("Scan times must increase.");
            Quaterniond registered = i == 0 ? Quaterniond.Identity : (scans[i - 1].Orientation.Inverted() * s.Orientation).Normalized();
            raw[i] = s.BodyDelta?.Normalized() ?? registered;
            if (i == 0 || s.BodyDelta == null) continue;
            residual[i] = Log(registered.Inverted() * raw[i]);
            use[i] = true;
        }
        foreach (var b in blocks)
            for (int i = LowerBound(mid, b.Start); i < n && mid[i] <= b.End; i++) use[i] = false;

        // Contiguous blocks form one stop; its vertical is the duration-weighted specific force.
        var stops = new List<(int Index, Vector3d Force)>();
        for (int k = 0; k < blocks.Count;)
        {
            int last = k;
            while (last + 1 < blocks.Count && Math.Abs(blocks[last + 1].Start - blocks[last].End) < .01) last++;
            Vector3d force = Vector3d.Zero;
            double seconds = 0;
            for (int m = k; m <= last; m++)
            {
                double d = blocks[m].End - blocks[m].Start;
                force += (Vector3d)blocks[m].Acceleration * d;
                seconds += d;
            }
            double centre = (blocks[k].Start + blocks[last].End) / 2;
            stops.Add((Math.Clamp(LowerBound(ends, centre), 0, n - 1), force / seconds));
            k = last + 1;
        }

        double t0 = scans[0].Start, t1 = scans[^1].End;
        int knotCount = Math.Max(2, (int)Math.Ceiling((t1 - t0) / KnotSeconds) + 1);
        var knots = new double[knotCount];
        for (int k = 0; k < knotCount; k++) knots[k] = t0 + (t1 - t0) * k / (knotCount - 1);
        int K = knotCount, ab = 3 * K, ic = 3 * K + 3, unknowns = 3 * K + 4;
        var seg = mid.Select(t => Segment(knots, t)).ToArray();
        var stopSeg = blocks.Select(b => Segment(knots, (b.Start + b.End) / 2)).ToArray();

        // GNSS course in straight travel against the vehicle travel axis in the body.
        var course = new List<(int Index, double Course)>();
        Vector3d travelAxis = Vector3d.UnitX;
        if (fixes is { Count: > 0 })
        {
            travelAxis = TravelAxis(scans);
            foreach (var fix in fixes)
            {
                if (fix.Time <= scans[0].End + 1 || fix.Time >= t1 - 1 || fix.Speed < MinimumCourseSpeed) continue;
                if (Interpolate(mid, i => Log(raw[i]).Length / dt[i], fix.Time) >= MaximumCourseTurn) continue;
                course.Add((Math.Clamp(LowerBound(ends, fix.Time), 1, n - 1), Math.PI / 2 - fix.Bearing));
            }
        }

        var x = new double[unknowns];
        var lidarSigma = new double[3][];
        var stopWeight = new double[blocks.Count, 3];
        for (int k = 0; k < blocks.Count; k++) for (int a = 0; a < 3; a++) stopWeight[k, a] = 1;
        var gravityWeight = Enumerable.Repeat(1d, Math.Max(0, stops.Count - 1)).ToArray();
        var courseWeight = Enumerable.Repeat(1d, course.Count).ToArray();
        int iteration = 0;
        double[] gravityError = [];
        double[] courseError = [];
        for (; iteration < MaximumIterations; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            var Q = Cumulative(x);
            var normal = new double[unknowns, unknowns];
            var rhs = new double[unknowns];

            // LiDAR residual rows, robust scale per axis.
            for (int a = 0; a < 3; a++)
            {
                if (iteration == 0)
                {
                    var values = Enumerable.Range(0, n).Where(i => use[i]).Select(i => residual[i][a]).ToArray();
                    double median = Median(values);
                    double scale = Math.Max(1.4826 * Median(values.Select(v => Math.Abs(v - median)).ToArray()), 1e-9);
                    lidarSigma[a] = Enumerable.Repeat(scale, n).ToArray();
                }
                for (int i = 0; i < n; i++)
                {
                    if (!use[i]) continue;
                    var (j, f) = seg[i];
                    double w = 1 / lidarSigma[a][i];
                    AddSparse(normal, rhs, 3 * j + a, (1 - f) * dt[i] * w, 3 * (j + 1) + a, f * dt[i] * w, residual[i][a] * w);
                }
            }
            // Stop rate rows.
            for (int k = 0; k < blocks.Count; k++)
            {
                var (j, f) = stopSeg[k];
                Vector3d rate = (Vector3d)blocks[k].GyroRate;
                for (int a = 0; a < 3; a++)
                {
                    double w = stopWeight[k, a] / StopSigma;
                    AddSparse(normal, rhs, 3 * j + a, (1 - f) * w, 3 * (j + 1) + a, f * w, rate[a] * w);
                }
            }
            // Random-walk smoothness.
            for (int k = 0; k + 1 < K; k++)
            {
                double w = 1 / (RandomWalk * Math.Sqrt(knots[k + 1] - knots[k]));
                for (int a = 0; a < 3; a++) AddSparse(normal, rhs, 3 * k + a, -w, 3 * (k + 1) + a, w, 0);
            }
            for (int a = 0; a < 3; a++) normal[ab + a, ab + a] += 1 / (AccelerometerSigma * AccelerometerSigma);
            if (course.Count == 0) normal[ic, ic] += 1;

            // Gravity between consecutive stops, linearised at x.
            Vector3d accelBias = new(x[ab], x[ab + 1], x[ab + 2]);
            var row = new double[unknowns];
            for (int p = 0; p + 1 < stops.Count; p++)
            {
                var (ia, ga) = stops[p];
                var (ib, gb) = stops[p + 1];
                if (ib <= ia) continue;
                Quaterniond toB = Q[ib].Inverted();
                Vector3d v = Vector3d.Transform(ga - accelBias, toB * Q[ia]);
                Vector3d r = gb - accelBias - v;
                // J: right perturbation at b from the bias, d(phi)/dx = -sum_i Qb^T Q_i e_a dt_i hat_i.
                var J = new Vector3d[unknowns];
                for (int i = ia + 1; i <= ib; i++)
                {
                    Quaterniond rel = toB * Q[i];
                    var (j, f) = seg[i];
                    for (int a = 0; a < 3; a++)
                    {
                        Vector3d column = Vector3d.Transform(Axis(a), rel) * dt[i];
                        J[3 * j + a] -= column * (1 - f);
                        J[3 * (j + 1) + a] -= column * f;
                    }
                }
                // r = gb - ba - Dt (ga - ba); dr = -[v]x dphi on the bias, (-I + Dt) on the accelerometer offset.
                var G = new Vector3d[unknowns];
                for (int c = 0; c < 3 * K; c++) G[c] = Vector3d.Cross(v, J[c]);   // -Jr = [v]x J
                for (int a = 0; a < 3; a++) G[ab + a] = Axis(a) - Vector3d.Transform(Axis(a), toB * Q[ia]);
                double w = gravityWeight[p] / GravitySigma;
                for (int comp = 0; comp < 3; comp++)
                {
                    double target = r[comp];
                    for (int c = 0; c < unknowns; c++) { row[c] = G[c][comp]; target += row[c] * x[c]; }
                    AddDense(normal, rhs, row, w, target);
                }
            }

            // GNSS course rows.
            if (course.Count > 0)
            {
                var (up, e1, e2) = Frame(Q, stops[0], accelBias);
                if (iteration == 0)
                {
                    double sx = 0, sy = 0;
                    foreach (var (index, value) in course)
                    {
                        double psi = Heading(Q[index], travelAxis, e1, e2);
                        sx += Math.Cos(value - psi); sy += Math.Sin(value - psi);
                    }
                    x[ic] = Math.Atan2(sy, sx);
                }
                var cumulative = new double[unknowns];
                int scan = 1;
                var order = Enumerable.Range(0, course.Count).OrderBy(c => course[c].Index).ToArray();
                foreach (int c in order)
                {
                    var (index, value) = course[c];
                    for (; scan <= index; scan++)
                    {
                        var (j, f) = seg[scan];
                        for (int a = 0; a < 3; a++)
                        {
                            double u = Vector3d.Dot(up, Vector3d.Transform(Axis(a), Q[scan])) * dt[scan];
                            cumulative[3 * j + a] -= u * (1 - f);
                            cumulative[3 * (j + 1) + a] -= u * f;
                        }
                    }
                    double residualCourse = Wrap(value - Heading(Q[index], travelAxis, e1, e2) - x[ic]);
                    double target = residualCourse;
                    for (int k = 0; k < unknowns; k++) { row[k] = k == ic ? 1 : k < 3 * K ? cumulative[k] : 0; target += row[k] * x[k]; }
                    AddDense(normal, rhs, row, courseWeight[c] / CourseSigma, target);
                }
            }

            var solution = StonexControlPoints.SolveCholesky(normal, rhs);
            double step = 0;
            for (int k = 0; k < unknowns; k++) step = Math.Max(step, Math.Abs(solution[k] - x[k]));
            x = solution;

            // IRLS weights.
            for (int a = 0; a < 3; a++)
            {
                var rr = new double[n];
                var abs = new List<double>();
                for (int i = 0; i < n; i++)
                {
                    if (!use[i]) continue;
                    rr[i] = residual[i][a] - BiasAxis(x, seg[i], a) * dt[i];
                    abs.Add(Math.Abs(rr[i]));
                }
                double scale = Math.Max(1.4826 * Median(abs.ToArray()), 1e-9);
                for (int i = 0; i < n; i++)
                {
                    double z = Math.Abs(rr[i]) / scale;
                    lidarSigma[a][i] = scale * (z <= 2 ? 1 : z / 2);
                }
                for (int k = 0; k < blocks.Count; k++)
                {
                    double z = Math.Abs((((Vector3d)blocks[k].GyroRate)[a] - BiasAxis(x, stopSeg[k], a)) / StopSigma);
                    stopWeight[k, a] = z <= 3 ? 1 : 3 / z;
                }
            }
            Q = Cumulative(x);
            accelBias = new(x[ab], x[ab + 1], x[ab + 2]);
            gravityError = new double[gravityWeight.Length];
            for (int p = 0; p + 1 < stops.Count; p++)
            {
                var (ia, ga) = stops[p];
                var (ib, gb) = stops[p + 1];
                gravityError[p] = (gb - accelBias - Vector3d.Transform(ga - accelBias, Q[ib].Inverted() * Q[ia])).Length;
                double z = gravityError[p] / GravitySigma;
                gravityWeight[p] = z <= 3 ? 1 : 3 / z;
            }
            if (course.Count > 0)
            {
                var (_, e1, e2) = Frame(Q, stops[0], accelBias);
                courseError = new double[course.Count];
                for (int c = 0; c < course.Count; c++)
                {
                    courseError[c] = Math.Abs(Wrap(course[c].Course - Heading(Q[course[c].Index], travelAxis, e1, e2) - x[ic]));
                    double z = courseError[c] / CourseSigma;
                    courseWeight[c] = z <= 2 ? 1 : 2 / z;
                }
            }
            if (step < 1e-8) { iteration++; break; }
        }

        var bias = new Vector3d[K];
        for (int k = 0; k < K; k++) bias[k] = new(x[3 * k], x[3 * k + 1], x[3 * k + 2]);
        return new(knots, bias, new(x[ab], x[ab + 1], x[ab + 2]), x[ic])
        {
            Iterations = iteration,
            Stops = stops.Count,
            LidarScans = use.Count(u => u),
            CourseSamples = course.Count,
            GravityMedian = gravityError.Length > 0 ? Median(gravityError) : 0,
            GravityMax = gravityError.Length > 0 ? gravityError.Max() : 0,
            CourseMedianDegrees = courseError.Length > 0 ? Median(courseError) * 180 / Math.PI : 0
        };

        Quaterniond[] Cumulative(double[] state)
        {
            var q = new Quaterniond[n];
            q[0] = Quaterniond.Identity;
            for (int i = 1; i < n; i++)
            {
                var (j, f) = seg[i];
                Vector3d b = new Vector3d(state[3 * j], state[3 * j + 1], state[3 * j + 2]) * (1 - f) +
                    new Vector3d(state[3 * j + 3], state[3 * j + 4], state[3 * j + 5]) * f;
                q[i] = (q[i - 1] * raw[i] * Exp(-b * dt[i])).Normalized();
            }
            return q;
        }
    }

    internal static (int Index, double Fraction) Segment(double[] knots, double time)
    {
        int j = Math.Clamp(LowerBound(knots, time) - 1, 0, knots.Length - 2);
        double f = Math.Clamp((time - knots[j]) / (knots[j + 1] - knots[j]), 0, 1);
        return (j, f);
    }

    internal static Quaterniond Exp(Vector3d v)
    {
        double angle = v.Length;
        return angle < 1e-15 ? Quaterniond.Identity : Quaterniond.FromAxisAngle(v / angle, angle);
    }

    internal static Vector3d Log(Quaterniond q)
    {
        q = q.Normalized();
        if (q.W < 0) q = new Quaterniond(-q.Xyz, -q.W);
        double s = q.Xyz.Length;
        if (s < 1e-15) return 2 * q.Xyz;
        return q.Xyz * (2 * Math.Atan2(s, q.W) / s);
    }

    private static Vector3d Axis(int a) => a == 0 ? Vector3d.UnitX : a == 1 ? Vector3d.UnitY : Vector3d.UnitZ;

    private static double BiasAxis(double[] x, (int Index, double Fraction) s, int a) =>
        x[3 * s.Index + a] * (1 - s.Fraction) + x[3 * (s.Index + 1) + a] * s.Fraction;

    private static (Vector3d Up, Vector3d E1, Vector3d E2) Frame(Quaterniond[] q, (int Index, Vector3d Force) first, Vector3d accelBias)
    {
        Vector3d up = Vector3d.Transform(first.Force - accelBias, q[first.Index]).Normalized();
        Vector3d e1 = Vector3d.Cross(up, Math.Abs(up.X) > .9 ? Vector3d.UnitY : Vector3d.UnitX).Normalized();
        return (up, e1, Vector3d.Cross(up, e1));
    }

    private static double Heading(Quaterniond q, Vector3d axis, Vector3d e1, Vector3d e2)
    {
        Vector3d forward = Vector3d.Transform(axis, q);
        return Math.Atan2(Vector3d.Dot(forward, e2), Vector3d.Dot(forward, e1));
    }

    private static double Wrap(double angle) => Math.Atan2(Math.Sin(angle), Math.Cos(angle));

    /// <summary>Principal body direction of travel from the first-pass velocities faster than 1 m/s.</summary>
    private static Vector3d TravelAxis(IReadOnlyList<StonexSmootherScan> scans)
    {
        int n = scans.Count;
        var directions = new List<Vector3d>();
        Vector3d row0 = Vector3d.Zero, row1 = Vector3d.Zero, row2 = Vector3d.Zero;
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - 1), b = Math.Min(n - 1, i + 1);
            Vector3d velocity = (scans[b].Position - scans[a].Position) / (scans[b].End - scans[a].End);
            Vector3d body = Vector3d.Transform(velocity, scans[i].Orientation.Inverted());
            double speed = body.Length;
            if (speed <= MinimumCourseSpeed) continue;
            Vector3d u = body / speed;
            directions.Add(u);
            row0 += u * u.X;
            row1 += u * u.Y;
            row2 += u * u.Z;
        }
        if (directions.Count == 0) return Vector3d.UnitX;
        // Power iteration on the positive semidefinite scatter matrix.
        Vector3d axis = directions.Aggregate(Vector3d.Zero, (s, u) => s + u);
        if (axis.Length < 1e-9) axis = Vector3d.UnitX;
        axis.Normalize();
        for (int k = 0; k < 100; k++)
        {
            Vector3d next = new(Vector3d.Dot(row0, axis), Vector3d.Dot(row1, axis), Vector3d.Dot(row2, axis));
            if (next.Length < 1e-12) break;
            axis = next.Normalized();
        }
        if (Median(directions.Select(u => Vector3d.Dot(u, axis)).ToArray()) < 0) axis = -axis;
        return axis;
    }

    private static double Interpolate(double[] times, Func<int, double> value, double t)
    {
        int i = LowerBound(times, t);
        if (i <= 0) return value(0);
        if (i >= times.Length) return value(times.Length - 1);
        double f = (t - times[i - 1]) / (times[i] - times[i - 1]);
        return value(i - 1) * (1 - f) + value(i) * f;
    }

    private static int LowerBound(double[] sorted, double value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int m = (lo + hi) >>> 1;
            if (sorted[m] < value) lo = m + 1; else hi = m;
        }
        return lo;
    }

    private static double Median(double[] values)
    {
        if (values.Length == 0) return 0;
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        int m = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[m] : (sorted[m - 1] + sorted[m]) / 2;
    }

    private static void AddSparse(double[,] normal, double[] rhs, int c0, double v0, int c1, double v1, double target)
    {
        normal[c0, c0] += v0 * v0;
        normal[c1, c1] += v1 * v1;
        normal[c0, c1] += v0 * v1;
        normal[c1, c0] += v0 * v1;
        rhs[c0] += v0 * target;
        rhs[c1] += v1 * target;
    }

    private static void AddDense(double[,] normal, double[] rhs, double[] row, double weight, double target)
    {
        int n = row.Length;
        double w2 = weight * weight;
        for (int a = 0; a < n; a++)
        {
            double ra = row[a];
            if (ra == 0) continue;
            rhs[a] += ra * target * w2;
            for (int b = 0; b < n; b++)
                if (row[b] != 0) normal[a, b] += ra * row[b] * w2;
        }
    }
}
