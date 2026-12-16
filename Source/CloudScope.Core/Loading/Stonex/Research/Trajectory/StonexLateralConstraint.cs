using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexGyroBiasSmoother;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexLateralFit(string? Rejection, double Gain = 0, double YawArm = 0,
    double RollArm = 0, double PeakShift = 0, double PeakYaw = 0, int Turns = 0,
    double Before = 0, double After = 0, double TurnBefore = 0, double TurnAfter = 0)
{
    public override string ToString() => Rejection != null ? $"Lateral correction skipped ({Rejection})." :
        FormattableString.Invariant($"Lateral gain {Gain:F1}, yaw/roll coefficients {YawArm:F3}/{RollArm:F3} m, peak {PeakShift:F3} m and {PeakYaw * 1000:F2} mrad. Lateral RMS per segment {Before * 1000:F2} -> {After * 1000:F2} mm, {Turns} turning segments {TurnBefore * 1000:F2} -> {TurnAfter * 1000:F2} mm.");
}

/// <summary>Soft vehicle constraint. Separate the motion of the scanner in a bend
/// from the unexplained lateral velocity, then constrain both translation and heading.</summary>
internal static class StonexLateralConstraint
{
    private readonly record struct Motion(double[] Forward, double[] Side, double[] Yaw, double[] Roll,
        double[] Bank, Vector3d[] Normal);

    internal static StonexLateralFit Refine(StonexPose[] poses, double[] times, double[] distance,
        Vector3d up, IReadOnlyList<StonexStationaryBlock> blocks, IReadOnlyList<StonexCourseFix> fixes,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int n = poses.Length - 1;
        if (n < 2 || distance[^1] < 100 || fixes.Count == 0) return new("insufficient coverage");
        double dt = times[1] - times[0];
        if (!(dt >= .01 && dt <= .5)) return new("unsupported scan period");
        var forward = Vector3d.Zero;
        var moving = new bool[n];
        for (int i = 0; i < n; i++)
        {
            double period = times[i + 1] - times[i];
            if (!(period > 0 && period <= dt + 1e-5) || i < n - 1 && period < dt - 1e-5)
                return new("irregular scan period");
            var d = (Vector3d)poses[i + 1].Position - (Vector3d)poses[i].Position;
            moving[i] = d.Length > .05 * dt;
            forward += Vector3d.Transform(d, Mid(poses, i).Inverted());
        }
        if (!(forward.Length > .9 * distance[^1])) return new("inconsistent vehicle direction");
        forward.Normalize();
        var side = Vector3d.Cross(blocks.Aggregate(Vector3d.Zero, (s, b) => s + (Vector3d)b.Acceleration), forward);
        if (!(side.LengthSquared > 1e-8)) return new("no body vertical");
        side.Normalize();
        var vertical = Vector3d.Cross(forward, side);
        var original = Measure(poses);
        var design = new[] { original.Forward, original.Yaw, original.Roll, original.Bank };
        var columns = design.Select(x => Smooth(x, 1 / dt)).ToArray();
        var observed = Smooth(original.Side, 1 / dt);
        var fit = Fit(columns, observed, dt, token);
        if (fit == null) return new("weak vehicle geometry");

        // An integrated lateral velocity can drift without bound. Keep only changes
        // relative to the 200 m neighbourhood already used by the pose fit.
        int count = (int)Math.Round(distance[^1] / 10) + 1;
        double step = distance[^1] / (count - 1);
        var offsets = new Vector3d[n + 1];
        for (int i = 0; i < n; i++)
        {
            double residual = observed[i];
            for (int j = 0; j < 4; j++) residual -= columns[j][i] * fit[j];
            offsets[i + 1] = offsets[i] + (moving[i] ? residual * original.Normal[i] : Vector3d.Zero);
        }
        var keys = new Vector3d[count];
        int right = 1;
        for (int k = 0; k < count; k++)
        {
            double f = StonexJointKeyframes.Locate(distance, k == count - 1 ? distance[^1] : k * step, ref right);
            keys[k] = Vector3d.Lerp(offsets[right - 1], offsets[right], f);
        }
        var trend = Filter(keys, 200 / step);
        for (int k = 0; k < count; k++) keys[k] -= trend[k];
        keys = Filter(keys, 10 / step);
        for (int i = 0; i <= n; i++)
        {
            var (k, f) = Interval(i);
            offsets[i] = Vector3d.Lerp(keys[k], keys[k + 1], f) - keys[0];
        }
        double gain = StonexHorizontalFusion.LateralGain(poses, times, up, offsets, fixes, token);
        if (gain == 0) return new("no repeatable GNSS improvement");
        var candidate = poses.ToArray();
        double peak = 0;
        for (int i = 0; i <= n; i++)
        {
            var d = gain * offsets[i];
            peak = Math.Max(peak, d.Length);
            if (!(peak < .5)) return new("excessive lateral shift");
            candidate[i] = poses[i] with { Position = (Vector3)((Vector3d)poses[i].Position + d) };
        }

        // A small yaw changes both the projected forward travel and the rotation
        // of the scanner about the vehicle's effective centre of rotation.
        var before = Residual(original);
        var turns = Segments(original.Yaw);
        var shifted = Measure(candidate);
        var angle = SolveYaw(Segments(shifted.Forward), Residual(shifted), fit[1]);
        double maxYaw = angle.Max(Math.Abs);
        if (!(maxYaw < .02)) return new("excessive heading change");
        for (int i = 0; i <= n; i++)
        {
            var (k, f) = Interval(i);
            var q = Exp(up * ((1 - f) * angle[k] + f * angle[k + 1])) * Attitude(poses[i]);
            candidate[i] = candidate[i] with { Orientation = new Quaternion((Vector3)q.Xyz, (float)q.W).Normalized() };
        }
        var after = Residual(Measure(candidate));
        int bends = turns.Count(v => Math.Abs(v) >= .1);
        if (bends < 3) return new("too few turns");
        double rms = Rms(before, false), corrected = Rms(after, false);
        double bendRms = Rms(before, true), bendCorrected = Rms(after, true);
        if (!(corrected < .95 * rms && bendCorrected < .95 * bendRms)) return new("weak lateral improvement");
        token.ThrowIfCancellationRequested();
        candidate.CopyTo(poses, 0);
        return new(null, gain, fit[1], fit[2], peak, maxYaw, bends, rms, corrected, bendRms, bendCorrected);

        double Rms(double[] errors, bool onlyTurns) =>
            Math.Sqrt(errors.Where((_, i) => !onlyTurns || Math.Abs(turns[i]) >= .1).Average(x => x * x));

        (int, double) Interval(int i)
        {
            double u = Math.Min(distance[i] / step, count - 1);
            int k = Math.Min((int)u, count - 2);
            return (k, u - k);
        }

        Motion Measure(StonexPose[] track)
        {
            var m = new Motion(new double[n], new double[n], new double[n], new double[n], new double[n], new Vector3d[n]);
            for (int i = 0; i < n; i++)
            {
                token.ThrowIfCancellationRequested();
                var mid = Mid(track, i);
                var d = Vector3d.Transform((Vector3d)track[i + 1].Position - (Vector3d)track[i].Position, mid.Inverted());
                var spin = Log(Attitude(track[i]).Inverted() * Attitude(track[i + 1]));
                m.Forward[i] = Vector3d.Dot(d, forward);
                m.Side[i] = Vector3d.Dot(d, side);
                m.Yaw[i] = Vector3d.Dot(spin, vertical);
                m.Roll[i] = Vector3d.Dot(spin, forward);
                var lateral = Vector3d.Transform(side, mid);
                m.Bank[i] = Vector3d.Dot(lateral, up);
                var horizontal = lateral - m.Bank[i] * up;
                m.Normal[i] = horizontal.Length > .5 ? horizontal.Normalized() : Vector3d.Zero;
            }
            var bank = Smooth(m.Bank, 1 / dt);
            for (int i = 0; i < n; i++) m.Bank[i] = bank[i] * m.Forward[i];
            return m;
        }

        double[] Residual(Motion m)
        {
            var values = new double[n];
            for (int i = 0; i < n; i++)
                values[i] = m.Side[i] - fit[0] * m.Forward[i] - fit[1] * m.Yaw[i] - fit[2] * m.Roll[i] - fit[3] * m.Bank[i];
            return Segments(values);
        }

        double[] Segments(double[] values)
        {
            var cumulative = new double[n + 1];
            for (int i = 0; i < n; i++) cumulative[i + 1] = cumulative[i] + (moving[i] ? values[i] : 0);
            var result = new double[count - 1];
            int r = 1;
            double previous = 0;
            for (int k = 1; k < count; k++)
            {
                double f = StonexJointKeyframes.Locate(distance, k == count - 1 ? distance[^1] : k * step, ref r);
                double current = (1 - f) * cumulative[r - 1] + f * cumulative[r];
                result[k - 1] = current - previous;
                previous = current;
            }
            return result;
        }
    }

    private static Quaterniond Attitude(StonexPose p) => new Quaterniond((Vector3d)p.Orientation.Xyz, p.Orientation.W).Normalized();
    private static Quaterniond Mid(StonexPose[] track, int i) =>
        Quaterniond.Slerp(Attitude(track[i]), Attitude(track[i + 1]), .5);

    // Robust regression of lateral travel against forward travel, yaw, roll and bank.
    private static double[]? Fit(double[][] x, double[] y, double dt, CancellationToken token)
    {
        if (x[0].Count(v => v > dt) < 100) return null;
        var model = new double[4];
        for (int iter = 0; iter < 8; iter++)
        {
            token.ThrowIfCancellationRequested();
            var normal = new double[4, 4];
            var rhs = new double[4];
            for (int i = 0; i < y.Length; i++)
            {
                if (x[0][i] <= dt) continue; // at least 1 m/s
                double error = y[i];
                for (int j = 0; j < 4; j++) error -= x[j][i] * model[j];
                double w = iter == 0 ? 1 : .01 * dt / Math.Max(.01 * dt, Math.Abs(error));
                for (int j = 0; j < 4; j++)
                {
                    rhs[j] += w * x[j][i] * y[i];
                    for (int k = 0; k <= j; k++) normal[j, k] += w * x[j][i] * x[k][i];
                }
            }
            try { model = StonexControlPoints.SolveCholesky(normal, rhs); }
            catch (InvalidOperationException) { return null; }
        }
        return Math.Abs(model[0]) < .1 && Math.Abs(model[1]) < 10 &&
            Math.Abs(model[2]) < 5 && Math.Abs(model[3]) < .5 ? model : null;
    }

    internal static double[] SolveYaw(double[] forward, double[] residual, double arm)
    {
        // 2 cm lateral uncertainty per segment, 3 mrad yaw prior, 1 mrad change per 10 m.
        const double prior = .02 / .003, walk = .02 / .001;
        int n = forward.Length;
        var diagonal = Enumerable.Repeat(prior * prior, n + 1).ToArray();
        var upper = new double[n];
        var rhs = new double[n + 1];
        for (int i = 0; i < n; i++)
        {
            double a = .5 * forward[i] - arm, b = .5 * forward[i] + arm;
            diagonal[i] += a * a + walk * walk;
            diagonal[i + 1] += b * b + walk * walk;
            upper[i] = a * b - walk * walk;
            rhs[i] += a * residual[i];
            rhs[i + 1] += b * residual[i];
            double multiplier = upper[i] / diagonal[i];
            diagonal[i + 1] -= multiplier * upper[i];
            rhs[i + 1] -= multiplier * rhs[i];
        }
        rhs[n] /= diagonal[n];
        for (int i = n - 1; i >= 0; i--) rhs[i] = (rhs[i] - upper[i] * rhs[i + 1]) / diagonal[i];
        return rhs;
    }

    private static Vector3d[] Filter(Vector3d[] data, double sigma)
    {
        var x = Smooth(data.Select(v => v.X).ToArray(), sigma);
        var y = Smooth(data.Select(v => v.Y).ToArray(), sigma);
        var z = Smooth(data.Select(v => v.Z).ToArray(), sigma);
        return Enumerable.Range(0, data.Length).Select(i => new Vector3d(x[i], y[i], z[i])).ToArray();
    }

    private static double[] Smooth(double[] data, double sigma)
    {
        int radius = (int)Math.Round(4 * sigma);
        var weights = Enumerable.Range(0, radius + 1).Select(k => Math.Exp(-.5 * k * k / (sigma * sigma))).ToArray();
        double total = 2 * weights.Sum() - 1;
        var values = new double[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            double sum = data[i];
            for (int j = 1; j <= radius; j++)
                sum += weights[j] * (data[Math.Max(0, i - j)] + data[Math.Min(data.Length - 1, i + j)]);
            values[i] = sum / total;
        }
        return values;
    }
}
