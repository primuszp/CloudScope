using CloudScope.Loading.Stonex;
using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexRigCalibration;

internal static class StonexRigChecks
{
    internal static void Run(Action<string, bool, string> check)
    {
        var random = new Random(531);
        var q = Quaterniond.FromAxisAngle(new Vector3d(1,-2,3).Normalized(), 2.4);
        var arm = new Vector3d(.047, -.075, .093);
        const double delay = -.007;
        var strips = Enumerable.Range(0, 7).Select(Make).ToArray();
        var result = Solve(strips, Quaterniond.FromAxisAngle(Vector3d.UnitY, .016) * q, default);
        string info = result?.ToString() ?? "singular";
        check("Continuous calibration recovers a known three-axis IMU rotation",
            result != null && (result.Rig.Rotation * q.Inverted()).Xyz.Length < .001, info);
        check("Physical lever arm recovered in laser axes with the correct sign",
            result != null && (result.Rig.Arm - arm).Length < .005, info);
        check("Calibration measures negative IMU clock lag at sub-sample resolution",
            result != null && Math.Abs(result.Rig.Shift - delay) < .0005, info);
        var other = Solve(Enumerable.Range(7,7).Select(Make).ToArray(), q, default);
        if (result == null || other == null) throw new InvalidDataException("Synthetic rig calibration unavailable.");
        var seed = new StonexImuAlignment(null, "No fallback");
        var accepted = Assess(result, other, null, null, seed, null);
        check("Two synthetic motion sets support a complete rig calibration",
            accepted.Offset != null && accepted.Clock != null && accepted.ImuToLocal != null, accepted.Report);
        var shifted = other with { Rig = other.Rig with { Shift = delay + .004 } };
        check("Inconsistent clocks cannot publish a coupled physical translation",
            Assess(result, shifted, null, null, seed, null) is { Clock: null, Offset: null }, info);
        var weak = other with { ArmSigma = .1 };
        check("Weak lever arm information allows a separate rotation and clock estimate",
            Assess(result, weak, result, other, seed, null) is { Clock: not null, Offset: null, ImuToLocal: not null }, info);
        var divergent = result with { Rig = result.Rig with { Rotation = Quaterniond.FromAxisAngle(Vector3d.UnitX, .07) * q } };
        check("Conflicting hand-eye and surface rotations veto the fallback and its clock",
            Assess(result, weak, divergent, other, new StonexImuAlignment(Quaternion.Identity, "fallback"), null)
                is { ImuToLocal: null, Clock: null, Check.FallbackUsed: false }, info);
        var singular = Enumerable.Range(0,7).Select(_ => Make(0)).ToArray();
        check("Single-axis rotation does not resolve a three-dimensional lever arm",
            Solve(singular, q, default) == null, info);

        Strip Make(int index)
        {
            // Fixed walls observed by a rotating and accelerating rig. The signal is generated
            // analytically, without the estimator's point projection or its interpolation.
            var axis = new Vector3d(Math.Cos(index), Math.Sin(index), .35*index-1).Normalized();
            var gravity = new Vector3d(0,0,-9.81);
            var v = new Vector3d(.4,.1,.02);
            var amplitude = new Vector3d(.06,-.035,.04);
            double frequencyMove = 2 * Math.PI / Duration;
            Vector3d Move(double t) => amplitude * Math.Sin(frequencyMove*t);
            double frequency = 3 + .3*index;
            Quaterniond Turn(double s) => Quaterniond.FromAxisAngle(axis, .23*Math.Sin(frequency*s));
            var knots = new Knot[(int)Math.Round((Duration+.1)*1000)+1];
            for (int i = 0; i < knots.Length; i++)
            {
                double s = i*.001-.05;
                knots[i] = new(Turn(s), axis * (.23*frequency*Math.Cos(frequency*s)),
                    Vector3d.Transform(Move(s-delay) - .5*s*s*gravity, q.Inverted()),
                    Vector3d.Transform(amplitude * (frequencyMove * Math.Cos(frequencyMove*(s-delay))) - s*gravity, q.Inverted()));
            }
            var hits = new Hit[16000];
            for (int i = 0; i < hits.Length; i++)
            {
                double t = random.NextDouble()*Duration;
                var point = new Vector3d(random.NextDouble()*5-2.5,random.NextDouble()*5-2.5,random.NextDouble()*5-2.5);
                point[i%3] = 4 + .004*(random.NextDouble()-.5);
                var r = q * Turn(t + delay) * q.Inverted();
                hits[i] = new(t, Vector3d.Transform(point - v*t - Move(t), r.Inverted()) - arm);
            }
            return new(hits, knots, v + new Vector3d(.002,-.001,.003), gravity);
        }
    }
}
