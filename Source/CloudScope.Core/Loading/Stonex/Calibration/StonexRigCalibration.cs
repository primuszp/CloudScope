using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal static partial class StonexRigCalibration
{
    internal sealed record Fit(Rig Rig, int Strips, int Patches, double Rms, double ArmSigma, double ClockSigma, double RotationSigma);
    internal sealed record Measurement(double[] ImuToLocal, double[] ArmMeters, double ImuOffsetSeconds,
        int Strips, int Patches, double PlaneRmsMeters, double ArmSigmaMeters, double ClockSigmaSeconds, double RotationSigmaDegrees);
    internal sealed record Diagnostics(Measurement A, Measurement B, Measurement? FixedA, Measurement? FixedB,
        double RotationSplitDegrees, double ArmSplitMeters, double ClockSplitSeconds, double? YamlLengthMeters,
        bool RotationAccepted, bool ArmAccepted, bool ClockAccepted, double? FallbackDifferenceDegrees, bool FallbackUsed);

    internal static StonexImuAlignment Estimate(string directory, double origin, StonexRotorFit rotor,
        double[] times, StonexPose[] poses, Vector3d bias, Quaterniond initial, StonexImuAlignment seed, CancellationToken token)
    {
        var strips = Read(directory, origin, rotor, times, poses, bias, initial, token);
        var even = strips.Where((_, i) => i % 2 == 0).ToArray();
        var odd = strips.Where((_, i) => i % 2 != 0).ToArray();
        var a = Solve(even, initial, token);
        var b = Solve(odd, initial, token);
        if (a == null || b == null) return seed with { Report = seed.Report + " Insufficient LiDAR planes for extrinsics." };

        // Do not export a spurious lever arm. Re-estimate the other unknowns from scratch
        // without the weak translation columns, and check their sensitivity to this choice.
        Fit? fixedA = null, fixedB = null;
        if (!ReliableArm(a,b))
        {
            fixedA = Solve(even, initial, token, fixArm: true);
            fixedB = Solve(odd, initial, token, fixArm: true);
        }
        var device = new StonexDeviceCalibration(directory);
        return Assess(a,b,fixedA,fixedB,seed,device.PclToImuTranslation?.Length);
    }

    private static double Degrees(Quaterniond a, Quaterniond b) =>
        2 * Math.Asin(Math.Min(1, (a * b.Inverted()).Xyz.Length)) * 180 / Math.PI;

    private static bool ReliableArm(Fit a, Fit b) =>
        a.ArmSigma < .025 && b.ArmSigma < .025 && (a.Rig.Arm-b.Rig.Arm).Length < .04 &&
        a.Rig.Arm.Length < 1 && b.Rig.Arm.Length < 1;

    internal static StonexImuAlignment Assess(Fit a, Fit b, Fit? fixedA, Fit? fixedB,
        StonexImuAlignment seed, double? yamlLength)
    {
        bool arm = ReliableArm(a,b);
        var left = arm ? a : fixedA ?? a;
        var right = arm ? b : fixedB ?? b;
        var x = left.Rig;
        var y = right.Rig;
        double angle = Degrees(x.Rotation,y.Rotation);
        double distance = (a.Rig.Arm-b.Rig.Arm).Length;
        double lag = Math.Abs(x.Shift-y.Shift);
        bool supported = (arm || fixedA != null && fixedB != null) &&
            left.Patches >= 100 && right.Patches >= 100 && left.Rms < .02 && right.Rms < .02;
        bool rotation = supported && angle < 2 && left.RotationSigma < 1 && right.RotationSigma < 1 &&
            Degrees(x.Rotation,a.Rig.Rotation) < 1 && Degrees(y.Rotation,b.Rig.Rotation) < 1;
        var q = Quaterniond.Slerp(x.Rotation,y.Rotation,.5).Normalized();
        double? disagreement = seed.ImuToLocal is { } previous
            ? Degrees(q, new Quaterniond((Vector3d)previous.Xyz, previous.W).Normalized()) : null;
        // A hand-eye solution can agree across turns while being biased about a weak axis.
        // Never publish that fallback if the independent surface estimate contradicts it.
        bool fallback = !rotation && supported && disagreement < 2;
        bool clock = (rotation || fallback) && lag < .001 &&
            Math.Abs(x.Shift) < ClockLimit-.001 && Math.Abs(y.Shift) < ClockLimit-.001 &&
            left.ClockSigma < .001 && right.ClockSigma < .001 &&
            Math.Abs(x.Shift-a.Rig.Shift) < .001 && Math.Abs(y.Shift-b.Rig.Shift) < .001;
        arm &= rotation && clock;
        var report = new Diagnostics(Describe(a), Describe(b), fixedA == null ? null : Describe(fixedA),
            fixedB == null ? null : Describe(fixedB), angle, distance, lag, yamlLength, rotation, arm, clock, disagreement, fallback);
        double shift = clock ? .5 * (x.Shift+y.Shift) : 0;
        var offset = arm ? (Vector3?)(Vector3)(.5 * (x.Arm+y.Arm)) : null;
        string status = rotation ? "IMU rotation accepted" : fallback ? "Hand-eye orientation. " + seed.Report.TrimEnd('.') :
            disagreement is >= 2 ? FormattableString.Invariant($"IMU rotation withheld, estimators disagree by {disagreement:F2}°") :
            "IMU rotation withheld";
        string timing = clock ? FormattableString.Invariant($"{shift*1000:F3} ms") : "withheld";
        string text = FormattableString.Invariant($"{status}. Lever arm {(arm ? "accepted" : "withheld")}, clock {timing}. Split differences: {angle:F2}°, {distance*1000:F1} mm, {lag*1000:F3} ms.");
        return new(rotation ? new Quaternion((Vector3)q.Xyz,(float)q.W).Normalized() : fallback ? seed.ImuToLocal : null, text)
        {
            Offset = offset, Clock = clock ? shift : null, Check = report
        };

        static Measurement Describe(Fit f)
        {
            var (q,t,dt) = f.Rig;
            return new([q.X,q.Y,q.Z,q.W], [t.X,t.Y,t.Z], dt, f.Strips, f.Patches, f.Rms, f.ArmSigma, f.ClockSigma, f.RotationSigma);
        }
    }

    internal static Fit? Solve(Strip[] strips, Quaterniond initial, CancellationToken token, bool fixArm = false)
    {
        if (strips.Length < 6) return null;
        foreach (var strip in strips) strip.Reset();
        Rig rig = new(initial, default, 0);
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 4 };
        var equations = new Equations[strips.Length];
        Fit? fit = null;
        for (int iteration = 0; iteration < 13; iteration++)
        {
            Parallel.For(0, strips.Length, options, i => equations[i] = Accumulate(strips[i], rig, iteration));
            var normal = new Equations();
            int used = 0;
            foreach (var e in equations)
            {
                if (e.Patches < 10) continue;
                for (int i = 0; i < Local; i++) e.H[i,i] += .001;
                if (!e.Reduce(0, Local)) return null;
                used++;
                normal.Weight += e.Weight;
                normal.Error += e.Error;
                normal.Patches += e.Patches;
                for (int j = Local; j < Total; j++)
                for (int k = j; k <= Total; k++) normal.H[j,k] += e.H[j,k];
            }
            if (fixArm)
            {
                for (int j = 9; j < 12; j++)
                {
                    for (int k = Local; k <= Total; k++) normal.H[Math.Min(j,k),Math.Max(j,k)] = 0;
                    normal.H[j,j] = 1;
                }
            }
            if (used < 6 || !normal.Reduce(Local,Total)) return null;
            var step = new double[Total];
            normal.Back(step, Local, Total);
            Vector3d Change(int i, double max)
            {
                var v = new Vector3d(step[i],step[i+1],step[i+2]);
                if (v.Length > max) v *= max/v.Length;
                step[i] = v.X; step[i+1] = v.Y; step[i+2] = v.Z;
                return v;
            }
            if (iteration < 4) Array.Clear(step);
            var turn = Change(6,.045);
            var arm = Change(9,.08);
            step[12] = Math.Clamp(step[12], -.008,.008);
            rig = new((new Quaterniond(.5*turn,1) * rig.Rotation).Normalized(), rig.Arm + arm,
                Math.Clamp(rig.Shift + step[12],-ClockLimit,ClockLimit));
            for (int i = 0; i < strips.Length; i++)
            {
                if (equations[i].Patches < 10) continue;
                equations[i].Back(step, 0, Local);
                strips[i].Velocity += Change(0,.35);
                strips[i].Gravity += Change(3,.8);
            }
            double rms = Math.Sqrt(normal.Error/normal.Weight);
            // Diagonal of inverse LDLᵀ, under an optimistic independent-residual model.
            // A small value alone is insufficient. We also require agreement across strips.
            double Sigma(int j)
            {
                double sum = 0;
                Span<double> v = stackalloc double[Total];
                for (int i = j; i < Total; i++)
                {
                    double value = i == j ? 1 : 0;
                    for (int k = j; k < i; k++) value -= normal.H[k,i] * v[k];
                    v[i] = value;
                    sum += value * value / normal.H[i,i];
                }
                return Math.Max(.001,rms) * Math.Sqrt(sum);
            }
            double Worst(int j) => Math.Max(Sigma(j), Math.Max(Sigma(j+1), Sigma(j+2)));
            fit = new(rig, used, normal.Patches, rms, fixArm ? 0 : Worst(9), Sigma(12), Worst(6) * 180 / Math.PI);
        }
        return fit;
    }
}
