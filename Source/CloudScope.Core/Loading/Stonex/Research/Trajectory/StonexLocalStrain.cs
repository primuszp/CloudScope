using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal static partial class StonexSubmapSolver
{
    // Project the relative displacement of consecutive knots onto the local
    // horizontal tangent. Smooth the signed strain before integrating it along
    // the actual route, so that a bend does not turn scale error into sideslip.
    internal static Vector3d[] IntegratedStrain(Vector3d[] centres, Vector3d[] shifts, Vector3d up,
        double step, double sigma)
    {
        int n = centres.Length;
        var tangent = new Vector3d[n];
        for (int k = 0; k < n; k++)
        {
            int a = Math.Max(0, k - 1), b = Math.Min(n - 1, k + 1);
            tangent[k] = (centres[b] - centres[a]) / (b - a);
        }
        tangent = Smooth(tangent, 20 / step);
        for (int k = 0; k < n; k++)
        {
            var t = tangent[k] - Vector3d.Dot(tangent[k], up) * up;
            tangent[k] = t.LengthSquared > 1e-8 ? t.Normalized() : Vector3d.Zero;
        }
        var rate = new Vector3d[n - 1];
        for (int k = 0; k < rate.Length; k++)
            rate[k].X = Vector3d.Dot(shifts[k + 1] - shifts[k], tangent[k] + tangent[k + 1]) / (2 * step);
        rate = Smooth(rate, sigma / step);
        var integrated = new Vector3d[n];
        for (int k = 1; k < n; k++)
        {
            var delta = centres[k] - centres[k - 1];
            integrated[k] = integrated[k - 1] + rate[k - 1].X * (delta - Vector3d.Dot(delta, up) * up);
        }
        return integrated;
    }

    private enum Support { Inertial, Complement, Local }

    private static bool FitStrain(StonexSubmaps maps, Vector3d up, Vector3d[] original,
        Vector3d[] angular, Vector3d[] coarse, Vector3d[] tangents, Vector3d[]? axes,
        Vector3d[]? response, Vector3d[]? trend, Vector3d[] positions, Vector3d[] rotations,
        Vector2d[] scatter, double[] fades, Support support, CancellationToken token)
    {
        var precision = TransportGains(scatter, maps.Step);
        if (maps.ShortTrack)
        {
            ShortStrain(maps, up, original, angular, coarse, positions, precision, support);
            // Without a validated prior allow a larger position increment. The
            // candidate still has to pass the same held-out loss and RMS tests.
            return FitIncrements(maps, up, positions, rotations, fades, precision, token,
                support == Support.Inertial ? 6 : 3);
        }

        if (axes == null || response == null || trend == null) return false;
        int n = positions.Length;
        LongStrain(maps, up, original, angular, coarse, tangents, axes, positions, precision);
        Detrend(response);
        for (int k = 0; k < n; k++)
            response[k] = Vector3d.Dot(response[k], axes[k]) * axes[k];
        response = Smooth(response, 20 / maps.Step);
        Detrend(response);
        for (int k = 1; k < n - 1; k++)
            positions[k] += LongRangeGain * response[k] + trend[k];

        var anchors = positions.ToArray();
        if (!FitIncrements(maps, up, positions, rotations, fades, precision, token, 2)) return false;
        for (int k = 0; k < n; k++)
            positions[k] += (1 - fades[k]) * Vector3d.Dot(anchors[k] - positions[k], up) * up;
        LimitStrainRate(positions, maps.Step);
        return true;
    }

    // Project local peaks onto the existing one-percent gradient bound, keeping
    // both endpoints fixed. Validate still rejects a non-converged projection.
    internal static void LimitStrainRate(Vector3d[] positions, double step)
    {
        double limit = .01 * step;
        for (int pass = 0; pass < 8; pass++)
        {
            bool adjusted = false;
            for (int k = 1; k < positions.Length; k++)
            {
                var delta = positions[k] - positions[k - 1];
                if (delta.LengthSquared <= limit * limit) continue;
                var excess = (1 - .99 * limit / delta.Length) * delta;
                if (k > 1) positions[k - 1] += k == positions.Length - 1 ? excess : .5 * excess;
                if (k < positions.Length - 1) positions[k] -= k == 1 ? excess : .5 * excess;
                adjusted = true;
            }
            if (!adjusted) break;
        }
    }

    private static void ShortStrain(StonexSubmaps maps, Vector3d up, Vector3d[] original,
        Vector3d[] angular, Vector3d[] coarse, Vector3d[] positions, double[] precision, Support support)
    {
        // With only a complementary solution the axial component has already
        // been suppressed. With no accepted local fit, start from the input.
        bool local = support == Support.Local;
        double scale = local ? 1 : support == Support.Complement ? .25 : .5;
        double height = support == Support.Complement ? .25 : .75;
        var stretch = IntegratedStrain(maps.Centres, original, up, maps.Step, 40);
        var field = LocalRotationField(maps.Centres, coarse, precision, (local ? 40 : 80) / maps.Step);
        Detrend(field);

        var weights = TurnWeights(maps.Centres);
        for (int k = 0; k < weights.Length; k++) weights[k] *= precision[k];
        var trend = Smooth(angular, 80 / maps.Step, weights);
        var transport = Vector3d.Zero;
        for (int k = 1; k < positions.Length; k++)
        {
            if (!local)
            {
                var turn = support == Support.Complement
                    ? angular[k] + angular[k - 1] - trend[k] - trend[k - 1]
                    : -.75 * (trend[k] + trend[k - 1]);
                var motion = Vector3d.Cross(turn, maps.Centres[k] - maps.Centres[k - 1]);
                transport += motion - Vector3d.Dot(motion, up) * up;
            }
            positions[k] += transport - scale * stretch[k] + height * Vector3d.Dot(field[k], up) * up;
        }
    }

    // Retain the component of the local translation across the direction of
    // travel. Along the track use the disagreement of the two rotation grids,
    // resolved in the best supported horizontal direction.
    private static void LongStrain(StonexSubmaps maps, Vector3d up, Vector3d[] raw, Vector3d[] angular,
        Vector3d[] coarse, Vector3d[] tangent, Vector3d[] axes, Vector3d[] positions, double[] precision)
    {
        Detrend(raw);
        var slow = Smooth(raw, 20 / maps.Step);
        Detrend(slow);
        var spin = Smooth(coarse, 30 / maps.Step);
        for (int k = 0; k < spin.Length; k++) spin[k] = angular[k] - spin[k];
        var scale = LocalRotationField(maps.Centres, spin, precision, 80 / maps.Step);
        var drift = LocalRotationField(maps.Centres, angular, Enumerable.Repeat(1d, spin.Length).ToArray(), 20 / maps.Step, false);
        Detrend(scale);
        Detrend(drift);
        for (int k = 1; k < spin.Length - 1; k++)
        {
            var side = Vector3d.Cross(up, tangent[k]);
            if (side.LengthSquared > 1e-8) side.Normalize();
            positions[k] += .6 * Vector3d.Dot(raw[k] - slow[k], side) * side
                - 6 * Vector3d.Dot(scale[k], axes[k]) * axes[k]
                - Vector3d.Dot(drift[k], up) * up;
        }
    }

    // First-order change of the fine-grid solution under a bounded change of
    // the plane weights. Keep the same normal matrix and regularization, and
    // drive the new right-hand side only with residuals of the training planes.
    private static Vector3d[]? ScaleResponse(StonexSubmaps maps, Vector3d up,
        double[] state, CancellationToken token)
    {
        int n = maps.Centres.Length;
        int width = (maps.Horizon + 3) * Dof;
        Span<double> j = stackalloc double[width];
        var normal = new BandedSystem(state.Length, width);
        for (int k = 0; k < n; k++)
            AddPrior(normal, k, up, maps.LongRange, 1);
        foreach (var m in maps.Matches)
        {
            if (m.Holdout || m.SupportWeight <= 0) continue;
            token.ThrowIfCancellationRequested();
            int start = Jacobian(maps.Centres, maps.Step, m, j, out int size);
            double residual = m.Error + Dot(state, start, j[..size]);
            var pivot = .5 * (maps.Centres[m.A] + maps.Centres[m.B]);
            double span = (m.Centre - pivot).Length / Lever;
            double noise = Math.Sqrt(m.Variance) / Noise;
            double relative = Math.Clamp(.3 * (span - noise) + .4 * Math.Log(m.SupportWeight), -.9, .9);
            normal.Observe(start, j[..size], Weight(maps, m, residual), relative * residual);
        }
        var result = new double[state.Length];
        if (!normal.Solve(result, token)) return null;
        return Enumerable.Range(0, n).Select(k => Read(result, k * Dof)).ToArray();
    }

    private static Vector3d[] ScaleTrend(StonexSubmaps maps, Vector3d up, Vector3d[] angular,
        Vector3d[] shifts, double[] fades, Vector2d[] scatter)
    {
        var trend = new Vector3d[shifts.Length];
        Transport(maps, angular, trend, fades, up, scatter);
        for (int k = 0; k < trend.Length; k++)
        {
            var v = shifts[k] + 2 * trend[k];
            trend[k] = v - Vector3d.Dot(v, up) * up;
        }
        var local = Smooth(trend, 40 / maps.Step);
        var regional = Smooth(trend, 240 / maps.Step);
        for (int k = 0; k < trend.Length; k++) trend[k] = .25 * (regional[k] - local[k]);
        Detrend(trend);
        return trend;
    }

    // Separate the fine-grid response at bends from the scale change already
    // represented in the common component of both pose resolutions.
    private static void BalanceDirections(StonexSubmaps maps, Vector3d up, Vector3d[] trend,
        Vector3d[] detail, Vector3d[] tangents, Vector3d[] axes, Vector3d[] angular, Vector2d[] scatter)
    {
        var local = LocalRotationField(maps.Centres, angular, TransportGains(scatter, maps.Step), 10 / maps.Step);
        Detrend(local);
        for (int k = 1; k < trend.Length - 1; k++)
        {
            var side = Vector3d.Cross(up, tangents[k]);
            if (side.LengthSquared > 1e-8) side.Normalize();
            trend[k] += 2 * Vector3d.Dot(local[k], side) * side
                - 1.5 * Vector3d.Dot(detail[k], axes[k]) * axes[k];
        }
    }
}
