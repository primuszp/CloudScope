using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Hand-eye rotation from independent LiDAR motion and raw I2000 increments, in the local head frame.</summary>
internal sealed record StonexImuAlignment(Quaternion? ImuToLocal, string Report)
{
    internal Vector3? Offset { get; init; }
    internal double? Clock { get; init; }
    internal StonexRigCalibration.Diagnostics? Check { get; init; }
    internal readonly record struct Motion(Vector3d Gyro, Vector3d Lidar);

    internal static StonexImuAlignment Estimate(string directory, StonexRotorFit rotor, double[] times,
        StonexPose[] poses, CancellationToken token)
    {
        if (!rotor.GyroChecked || !Directory.EnumerateFiles(directory, "*.fmimr").Any())
            return new(null, "No checked I2000 measurements for alignment.");
        using var recording = new StonexLidarRecording(StonexScanSource.FindOne(directory, ".fmlidar"));
        double origin = recording.Read(0).UnixTime;
        // The rotor file can come from an earlier survey of this unit. Estimate gyro bias only
        // from stationary registration on THIS track; never assume the original stop repeats.
        using var gyro = StonexGyroRecording.Open(directory, origin);
        var motions = new List<Motion>();
        var rest = new List<Vector3d>();
        // Accumulate one full rotor sweep. Short individual scan rotations are dominated by ICP noise.
        const int stride = 8;
        for (int i = stride; i < times.Length; i += stride)
        {
            token.ThrowIfCancellationRequested();
            double dt = times[i] - times[i-stride];
            if (dt is < 1.5 or > 1.7 || gyro.Integrate(times[i-stride], times[i], token) is not { } delta) continue;
            var step = poses[i].RelativeTo(poses[i-stride]);
            var lidar = new Quaterniond((Vector3d)step.Orientation.Xyz, step.Orientation.W);
            Vector3d u = Log(delta), v = Log(lidar);
            if (step.Position.Length < .001 && v.Length < .0001 && u.Length < .004)
                rest.Add(u / dt);
            else if (u.Length > .012 && v.Length > .012)
                motions.Add(new Motion(u / dt, v / dt));
        }
        Vector3d bias = default;
        if (rest.Count >= 3)
        {
            bias = rest.Aggregate(Vector3d.Zero, (sum, r) => sum + r) / rest.Count;
            for (int i = 0; i < motions.Count; i++) motions[i] = motions[i] with { Gyro = motions[i].Gyro - bias };
        }
        var seed = Align(motions);
        if (motions.Count < 24 || !Excited(motions.ToArray())) return seed;
        return StonexRigCalibration.Estimate(directory, origin, rotor, times, poses, bias,
            Solve(motions.ToArray()), seed, token);

        static Vector3d Log(Quaterniond q)
        {
            double length = q.Xyz.Length;
            return length < 1e-12 ? Vector3d.Zero :
                q.Xyz * (Math.CopySign(2 * Math.Atan2(length, Math.Abs(q.W)), q.W) / length);
        }
    }

    internal static StonexImuAlignment Align(IReadOnlyList<Motion> motions)
    {
        // Keep disjoint motion intervals. A single dominant turn axis leaves one rotation ambiguous.
        if (motions.Count < 24) return new(null, $"IMU alignment withheld: {motions.Count} usable rotations, need at least 24.");
        var train = motions.Where((_, i) => i % 4 != 0).ToArray();
        var validation = motions.Where((_, i) => i % 4 == 0).ToArray();
        if (!Excited(train) || !Excited(validation)) return new(null, "IMU alignment withheld: insufficient independent rotation axes.");
        var q = Solve(train);
        var check = Solve(validation);
        double disagreement = 2 * Math.Acos(Math.Min(1, Math.Abs(Dot(q, check)))) * 180 / Math.PI;
        double relative = Math.Sqrt(validation.Sum(m => (Vector3d.Transform(m.Gyro, q) - m.Lidar).LengthSquared) /
            validation.Sum(m => m.Lidar.LengthSquared));
        bool accepted = relative < .20 && disagreement < 5;
        string status = accepted ? "experimental alignment saved" : "alignment withheld";
        return new(accepted ? new Quaternion((Vector3)q.Xyz, (float)q.W).Normalized() : null,
            FormattableString.Invariant($"IMU {status}: {train.Length} fit, {validation.Length} check rotations, relative RMS {relative:P1}, split difference {disagreement:F2}°."));
    }

    private static double Dot(Quaterniond a, Quaterniond b) => a.W * b.W + Vector3d.Dot(a.Xyz, b.Xyz);

    private static bool Excited(Motion[] motion)
    {
        var axis = motion.MaxBy(m => m.Gyro.LengthSquared).Gyro.Normalized();
        return motion.Count(m => Vector3d.Cross(axis, m.Gyro.Normalized()).LengthSquared > .12) >= 3;
    }

    private static Quaterniond Solve(Motion[] data)
    {
        // For matching unit rotation axes u,v, the wanted unit quaternion obeys v*q*(-u)=q.
        // Shift the symmetric operator by the identity for power iteration. Four basis starts
        // also handle near-180 degree rotations with zero scalar component.
        var basis = new[] { Quaterniond.Identity, new Quaterniond(Vector3d.UnitX, 0),
            new Quaterniond(Vector3d.UnitY, 0), new Quaterniond(Vector3d.UnitZ, 0) };
        var current = Quaterniond.Identity;
        for (int pass = 0; pass < 4; pass++)
        {
            var columns = new Quaterniond[4];
            foreach (var m in data)
            {
                var u = new Quaterniond(-m.Gyro.Normalized(), 0);
                var v = new Quaterniond(m.Lidar.Normalized(), 0);
                double residual = (Vector3d.Transform(u.Xyz, current) + v.Xyz).Length;
                double weight = Math.Min(.09, m.Gyro.Length * m.Lidar.Length) *
                    (pass == 0 ? 1 : .15 / Math.Max(.15, residual));
                for (int j = 0; j < 4; j++) columns[j] += (basis[j] + v * basis[j] * u) * weight;
            }
            Quaterniond Apply(Quaterniond q) =>
                columns[0] * q.W + columns[1] * q.X + columns[2] * q.Y + columns[3] * q.Z;
            double best = double.NegativeInfinity;
            foreach (var seed in basis)
            {
                var q = seed;
                for (int iteration = 0; iteration < 128; iteration++)
                {
                    var next = Apply(q);
                    if (next.LengthSquared < 1e-20) break;
                    q = next.Normalized();
                }
                double score = Dot(q, Apply(q));
                if (score > best) (current, best) = (q, score);
            }
        }
        return current;
    }
}
