using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>
/// Removes accumulated tilt with the measured vertical at every verified stop.
/// </summary>
/// <remarks>
/// The scan orientations form a chain whose world-frame corrections follow a slow
/// random walk between consecutive poses. Each pose inside a stationary IMU block
/// observes the accelerometer up vector, which must map to the world up of the
/// first stop. Heading about world up is held at the first pose, because gravity
/// does not observe it. The linearized chain is a block-tridiagonal least-squares
/// problem, solved exactly and relinearized a few times. Positions are then
/// rebuilt from the original body-frame steps, so local odometry is unchanged and
/// the correction spreads smoothly instead of jumping at a stop.
/// </remarks>
internal static class StonexStopGravity
{
    // Tilt random walk between stops (rad^2/s): about one degree over 150 s.
    internal const double TiltWalk = 2e-6;
    // Up-vector noise of one pose inside a stationary block (rad).
    internal const double StopSigma = .003;
    private const int Iterations = 4;

    /// <summary>Returns the number of pose observations used, or zero when the survey has no stop to level against.</summary>
    public static int Level(StonexPose[] poses, IReadOnlyList<double> times, IReadOnlyList<StonexStationaryBlock> blocks,
        CancellationToken cancellation)
    {
        int n = poses.Length;
        if (times.Count != n) throw new ArgumentException("Expected one time per pose.");
        if (n < 2) return 0;
        for (int i = 1; i < n; i++)
            if (!(times[i] > times[i - 1])) throw new ArgumentException("Pose times must increase.");

        var rotations = poses.Select(p => ToDouble(p.Orientation)).ToArray();
        var observations = new List<(int Pose, Vector3d BodyUp)>();
        Vector3d firstUp = Vector3d.Zero;
        int firstStop = -1;
        double previousEnd = double.NaN;
        int stop = -1;
        foreach (var block in blocks.OrderBy(b => b.Start))
        {
            cancellation.ThrowIfCancellationRequested();
            if (block.Start < times[0] || block.End > times[^1] || block.Acceleration.LengthSquared == 0) continue;
            if (double.IsNaN(previousEnd) || block.Start - previousEnd > 1e-4) stop++;
            previousEnd = block.End;
            Vector3d bodyUp = ((Vector3d)block.Acceleration).Normalized();
            int first = LowerBound(times, block.Start);
            for (int i = first; i < n && times[i] <= block.End; i++)
            {
                observations.Add((i, bodyUp));
                if (firstStop < 0 || stop == firstStop)
                {
                    firstStop = stop;
                    firstUp += Rotate(rotations[i], bodyUp);
                }
            }
        }
        if (observations.Count == 0 || firstUp.LengthSquared == 0) return 0;
        Vector3d up = firstUp.Normalized();

        var diagonal = new Matrix3d[n];
        var upper = new Matrix3d[n - 1];
        var rhs = new Vector3d[n];
        for (int iteration = 0; iteration < Iterations; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            Array.Clear(diagonal);
            Array.Clear(upper);
            Array.Clear(rhs);
            for (int i = 0; i + 1 < n; i++)
            {
                double weight = 1 / (TiltWalk * Math.Max(times[i + 1] - times[i], 1e-3));
                diagonal[i] = Add(diagonal[i], Scaled(Matrix3d.Identity, weight));
                diagonal[i + 1] = Add(diagonal[i + 1], Scaled(Matrix3d.Identity, weight));
                upper[i] = Add(upper[i], Scaled(Matrix3d.Identity, -weight));
            }
            // Gauge: no rotation about world up at the first pose, and a negligible tilt prior.
            diagonal[0] = Add(diagonal[0], Add(Scaled(Outer(up, up), 1e12), Scaled(Matrix3d.Identity, 1e-6)));
            double information = 1 / (StopSigma * StopSigma);
            foreach (var (index, bodyUp) in observations)
            {
                // Residual up - (u + d x u) = (up - u) + [u]x d for a world-frame correction d.
                Vector3d u = Rotate(rotations[index], bodyUp);
                Matrix3d j = Skew(u);
                Matrix3d jt = Matrix3d.Transpose(j);
                diagonal[index] = Add(diagonal[index], Scaled(jt * j, information));
                rhs[index] -= Transform(jt, up - u) * information;
            }
            Vector3d[] delta = SolveBlockTridiagonal(diagonal, upper, rhs);
            for (int i = 0; i < n; i++)
            {
                double angle = delta[i].Length;
                if (angle > 1e-15)
                    rotations[i] = (Quaterniond.FromAxisAngle(delta[i] / angle, angle) * rotations[i]).Normalized();
            }
        }

        // Rebuild positions from the unchanged body-frame steps.
        Vector3d position = (Vector3d)poses[0].Position;
        var original = poses.ToArray();
        for (int i = 0; i < n; i++)
        {
            if (i > 0)
            {
                Vector3d step = (Vector3d)(original[i].Position - original[i - 1].Position);
                Vector3d body = Rotate(ToDouble(original[i - 1].Orientation).Inverted(), step);
                position += Rotate(rotations[i - 1], body);
            }
            var q = rotations[i];
            poses[i] = new((Vector3)position, new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W).Normalized());
        }
        return observations.Count;
    }

    /// <summary>
    /// Levels the finished trajectory as one rigid body, the way the vendor engine does: the mean
    /// accelerometer vertical of every pose inside a verified stop becomes world up. Each pose counts once,
    /// so the stops are weighted by duration. The smallest rotation is used, which leaves the heading
    /// about world up unchanged, and positions turn about the first pose so local odometry is untouched.
    /// </summary>
    /// <returns>The number of pose observations used, or zero when no stop lies inside the trajectory.</returns>
    public static int LevelGlobally(StonexPose[] poses, IReadOnlyList<double> times, IReadOnlyList<StonexStationaryBlock> blocks,
        CancellationToken cancellation, out double tiltRadians)
    {
        tiltRadians = 0;
        int n = poses.Length;
        if (times.Count != n) throw new ArgumentException("Expected one time per pose.");
        if (n == 0) return 0;
        for (int i = 1; i < n; i++)
            if (!(times[i] > times[i - 1])) throw new ArgumentException("Pose times must increase.");
        Vector3d sum = Vector3d.Zero;
        int used = 0;
        foreach (var block in blocks)
        {
            cancellation.ThrowIfCancellationRequested();
            if (block.Acceleration.LengthSquared == 0) continue;
            Vector3d bodyUp = ((Vector3d)block.Acceleration).Normalized();
            for (int i = LowerBound(times, block.Start); i < n && times[i] <= block.End; i++)
            {
                sum += Rotate(ToDouble(poses[i].Orientation), bodyUp);
                used++;
            }
        }
        if (used == 0 || sum.LengthSquared == 0) return 0;
        Vector3d up = sum.Normalized();
        Vector3d axis = Vector3d.Cross(up, Vector3d.UnitZ);
        tiltRadians = Math.Atan2(axis.Length, Vector3d.Dot(up, Vector3d.UnitZ));
        if (axis.Length < 1e-15) return used;
        Quaterniond level = Quaterniond.FromAxisAngle(axis.Normalized(), tiltRadians);
        Vector3d origin = (Vector3d)poses[0].Position;
        for (int i = 0; i < n; i++)
        {
            Vector3d position = origin + Rotate(level, (Vector3d)poses[i].Position - origin);
            Quaterniond q = (level * ToDouble(poses[i].Orientation)).Normalized();
            poses[i] = new((Vector3)position, new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W).Normalized());
        }
        return used;
    }

    private static Vector3d[] SolveBlockTridiagonal(Matrix3d[] diagonal, Matrix3d[] upper, Vector3d[] rhs)
    {
        // Block Thomas algorithm for a symmetric positive-definite chain.
        int n = diagonal.Length;
        var c = new Matrix3d[n];
        var d = new Vector3d[n];
        for (int i = 0; i < n; i++)
        {
            Matrix3d m = diagonal[i];
            Vector3d r = rhs[i];
            if (i > 0)
            {
                Matrix3d lower = Matrix3d.Transpose(upper[i - 1]);
                m = Add(m, Scaled(lower * c[i - 1], -1));
                r -= Transform(lower, d[i - 1]);
            }
            Matrix3d inverse = m.Inverted();
            if (i + 1 < n) c[i] = inverse * upper[i];
            d[i] = Transform(inverse, r);
        }
        var x = new Vector3d[n];
        x[n - 1] = d[n - 1];
        for (int i = n - 2; i >= 0; i--) x[i] = d[i] - Transform(c[i], x[i + 1]);
        return x;
    }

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

    // OpenTK matrices multiply row vectors; use explicit column-vector products.
    private static Vector3d Transform(Matrix3d m, Vector3d v) => new(
        m.M11 * v.X + m.M12 * v.Y + m.M13 * v.Z,
        m.M21 * v.X + m.M22 * v.Y + m.M23 * v.Z,
        m.M31 * v.X + m.M32 * v.Y + m.M33 * v.Z);

    private static Matrix3d Skew(Vector3d v) => new(0, -v.Z, v.Y, v.Z, 0, -v.X, -v.Y, v.X, 0);

    private static Matrix3d Outer(Vector3d a, Vector3d b) => new(
        a.X * b.X, a.X * b.Y, a.X * b.Z, a.Y * b.X, a.Y * b.Y, a.Y * b.Z, a.Z * b.X, a.Z * b.Y, a.Z * b.Z);

    private static Matrix3d Add(Matrix3d a, Matrix3d b) => new(
        a.M11 + b.M11, a.M12 + b.M12, a.M13 + b.M13, a.M21 + b.M21, a.M22 + b.M22, a.M23 + b.M23,
        a.M31 + b.M31, a.M32 + b.M32, a.M33 + b.M33);

    private static Matrix3d Scaled(Matrix3d m, double s) => new(
        m.M11 * s, m.M12 * s, m.M13 * s, m.M21 * s, m.M22 * s, m.M23 * s, m.M31 * s, m.M32 * s, m.M33 * s);

    private static Vector3d Rotate(Quaterniond q, Vector3d v) => Vector3d.Transform(v, q);

    private static Quaterniond ToDouble(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
}
