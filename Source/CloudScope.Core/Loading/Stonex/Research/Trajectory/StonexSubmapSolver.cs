using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexSubmaps;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexSubmapFit(int Count, int Training, int Validation, int Weak, double Before, double After,
    double RmsBefore, double RmsAfter, double PeakShift, double PeakAngle, string? Rejection)
{
    internal string? Horizontal { get; init; }
    internal bool Deformed { get; init; }
    internal int LongPairs { get; init; }
    internal StonexHorizontalScale.Fit? ScaleFit { get; init; }
    internal double LongRmsBefore { get; init; }
    internal double LongRmsAfter { get; init; }

    public override string ToString() =>
        FormattableString.Invariant($"Submaps: {Count} bins, {Training} plane pairs, {Validation} held out, {Weak} weak horizontal directions. Held-out loss {Before:F5} -> {After:F5}, plane RMS {RmsBefore * 1000:F2} -> {RmsAfter * 1000:F2} mm.") +
        (LongPairs > 0 ? FormattableString.Invariant($" Long baselines: {LongPairs} held out, RMS {LongRmsBefore * 1000:F2} -> {LongRmsAfter * 1000:F2} mm.") : "") +
        (Rejection == null ? FormattableString.Invariant($" Peak shift {PeakShift:F3} m and rotation {PeakAngle * 1000:F2} mrad.") :
            ScaleFit is { Delta: not 0 } ? $" Kept scale only ({Rejection})." : $" Kept input trajectory ({Rejection}).") +
        (Deformed ? " Joint local deformation accepted." : "") +
        (Horizontal != null ? $" Robust horizontal correction ({Horizontal})." : "") +
        (ScaleFit is { } scale ? " " + scale : "");
}

/// <summary>Joint robust point-to-plane adjustment of consecutive submaps.
/// Each observation touches at most four knots, so the normal matrix stays banded.</summary>
internal static partial class StonexSubmapSolver
{
    private const int Dof = 6;
    private const double LongRangeGain = 1.25; // over-relax the smoothed along-track displacement
    private const double Noise = .025;
    private const double Lever = 10; // represent small rotations as displacements at 10 m

    internal static StonexSubmapFit Refine(StonexSubmaps maps, StonexPose[] poses, double[] times,
        IReadOnlyList<StonexStationaryBlock> blocks, CancellationToken token, bool multiScale = false,
        bool deform = false, bool robust = false, bool strain = false)
    {
        token.ThrowIfCancellationRequested();
        robust |= strain;
        deform |= robust;
        multiScale |= deform;
        int n = maps.Centres.Length;
        // A dense cluster at one stop cannot stand in for observations along the whole route.
        var supported = new bool[n];
        var validated = new bool[n];
        int held = 0;
        foreach (var m in maps.Matches)
        {
            if (m.Holdout) held++;
            var coverage = m.Holdout ? validated : supported;
            coverage[m.A] = coverage[m.B] = true;
        }
        int training = maps.Matches.Count - held;
        StonexSubmapFit Reject(string reason) => new(n, training, held, 0, 0, 0, 0, 0, 0, 0, reason);
        if (maps.Distance[^1] < 100 || training < 10 * n || held < n) return Reject("insufficient plane support");
        if (supported.Count(v => v) < .9 * n || validated.Count(v => v) < .9 * n)
            return Reject("incomplete plane coverage");
        var (up, variance) = StonexJointKeyframes.Gravity(poses, times, blocks);
        if (!(variance > 0)) return Reject("no stationary vertical");

        if (multiScale && maps.ShortTrack)
        {
            var scale = StonexHorizontalScale.Estimate(maps, up, token, out var offsets);
            if (offsets == null)
                return RefineLocal(maps, poses, times, blocks, token, up, training, held, false, deform, robust, strain) with { ScaleFit = scale };
            var scaled = poses.ToArray();
            for (int i = 0; i < poses.Length; i++)
            {
                var shift = StonexHorizontalScale.At(maps, offsets, maps.Distance[i]);
                scaled[i] = poses[i] with { Position = (Vector3)((Vector3d)poses[i].Position + shift) };
            }
            // Remove the coarse contribution before solving local pose increments.
            // Keep the original arc-length grid and the original validation partition.
            var residual = new StonexSubmaps(poses, times, maps.LongRange, maps.PlaneConfidence);
            foreach (var m in maps.Matches)
                residual.Matches.Add(m with { Error = m.Error + StonexHorizontalScale.Project(maps, m, offsets) });
            var fit = RefineLocal(residual, scaled, times, blocks, token, up, training, held, false, deform, robust, strain, scaledTrack: true);
            token.ThrowIfCancellationRequested();
            scaled.CopyTo(poses, 0);
            return fit with { ScaleFit = scale };
        }
        return RefineLocal(maps, poses, times, blocks, token, up, training, held, multiScale, deform, robust, strain);
    }

    private static StonexSubmapFit RefineLocal(StonexSubmaps maps, StonexPose[] poses, double[] times,
        IReadOnlyList<StonexStationaryBlock> blocks, CancellationToken token, Vector3d up,
        int training, int held, bool multiScale, bool deform, bool robust, bool strain, bool scaledTrack = false)
    {
        int n = maps.Centres.Length;
        int weak = 0, longCount = 0;
        double long0 = 0, long1 = 0;
        double before = 0, after = 0, rms0 = 0, rms1 = 0, peak = 0, angle = 0;
        StonexSubmapFit Report(string? why) => new(n, training, held, weak, before, after, rms0, rms1, peak, angle, why)
            { LongPairs = longCount, LongRmsBefore = long0, LongRmsAfter = long1 };
        var east = Vector3d.Cross(Math.Abs(up.Y) < .9 ? Vector3d.UnitY : Vector3d.UnitX, up).Normalized();
        var north = Vector3d.Cross(up, east);

        var state = new double[Dof * n];
        var info = new Vector3d[n]; // horizontal normal tensor (xx, xy, yy)
        var scatter = maps.PlaneConfidence ? new Vector2d[n] : null;
        int width = (maps.Horizon + 3) * Dof;
        Span<double> j = stackalloc double[width];
        if (!Solve(maps, maps.Centres, maps.Step, up, state, scatter, 1, token)) return Report("singular adjustment");

        // Plane normals vote only for displacement along their own direction.
        // Work in the gravity frame, leaving the nearly vertical road normals little horizontal influence.
        foreach (var m in maps.Matches)
        {
            if (m.Holdout) continue;
            int start = Jacobian(maps.Centres, maps.Step, m, j, out int size);
            double w = Weight(maps, m, m.Error + Dot(state, start, j[..size]));
            double x = Vector3d.Dot(m.Normal, east), y = Vector3d.Dot(m.Normal, north);
            var h = w * new Vector3d(x * x, x * y, y * y);
            info[m.A] += h;
            info[m.B] += h;
        }

        var tangents = new Vector3d[n];
        var shifts = new Vector3d[n];
        var spins = new Vector3d[n];
        for (int k = 0; k < n; k++)
        {
            int a = Math.Max(0, k - 1), b = Math.Min(n - 1, k + 1);
            tangents[k] = (maps.Centres[b] - maps.Centres[a]) / (b - a);
            shifts[k] = Read(state, k * Dof);
            spins[k] = Read(state, k * Dof + 3) / Lever;
        }
        var rawShift = strain && maps.Continuous ? shifts.ToArray() : null;
        var axes = strain && maps.Continuous ? new Vector3d[n] : null;
        // Keep both end positions. Retain the previous cross-track constraint.
        Detrend(shifts);
        tangents = Smooth(tangents, maps.Continuous ? 20 / maps.Step : 8);
        info = Smooth(info, (maps.Continuous ? DirectionSigma : 20) / maps.Step);
        for (int k = 0; k < n; k++)
        {
            var t = tangents[k];
            var d = SupportedDirection(info[k], new(Vector3d.Dot(t, east), Vector3d.Dot(t, north)));
            // Two further power iterations favour the best supported horizontal
            // direction in the longer window while preserving an isotropic tangent.
            if (maps.Continuous)
                for (int pass = 1; pass < 3 && d != Vector2d.Zero; pass++)
                    d = SupportedDirection(info[k], d);
            if (d == Vector2d.Zero) weak++;
            var axis = d.X * east + d.Y * north;
            if (axes != null) axes[k] = axis;
            shifts[k] = Vector3d.Dot(shifts[k], axis) * axis;
        }
        if (weak * 2 > n) return Report("weak horizontal geometry");
        shifts = Smooth(shifts, 20 / maps.Step);

        if (maps.LongRange)
            for (int k = 0; k < n; k++) shifts[k] *= LongRangeGain;
        Vector3d[]? complement = null;
        if (robust && scaledTrack)
        {
            complement = new Vector3d[n];
            for (int k = 0; k < n; k++) complement[k] = Read(state, k * Dof);
            Detrend(complement);
            for (int k = 0; k < n; k++)
            {
                var delta = complement[k] - shifts[k];
                complement[k] = delta - Vector3d.Dot(delta, up) * up;
            }
        }
        AddHeight(maps, spins, up, shifts);

        // Preserve the measured tilt around stops. Heading is free about gravity.
        var fades = Enumerable.Repeat(1d, n).ToArray();
        foreach (var block in blocks)
        {
            double mid = .5 * (block.Start + block.End);
            if (mid < times[0] || mid > times[^1]) continue;
            var (i, f) = StonexGnssCourse.Interval(times, mid);
            double s = maps.Distance[i] * (1 - f) + maps.Distance[i + 1] * f;
            int lo = Math.Max(0, (int)Math.Floor((s - 20) / maps.Step) - 1);
            int hi = Math.Min(n - 1, (int)Math.Ceiling((s + 20) / maps.Step) + 1);
            for (int k = lo; k <= hi; k++)
            {
                double fade = Math.Clamp((Math.Abs(k * maps.Step - s) - maps.Step) / 20, 0, 1);
                fades[k] = Math.Min(fades[k], fade);
            }
        }
        if (maps.LongRange) Transport(maps, spins, shifts, fades, up, scatter);
        Vector3d[]? coarse = null;
        Vector3d[]? detail = null;
        if (multiScale && maps.Continuous && scatter != null)
        {
            coarse = CoarseRotations(maps, up, token);
            if (coarse == null) return Report("singular coarse adjustment");
            detail = AddDetail(maps, shifts, spins, fades, up, scatter, coarse);
        }
        var angular = strain ? spins.ToArray() : null;
        for (int k = 0; k < n; k++)
            spins[k] = Vector3d.Lerp(Vector3d.Dot(spins[k], up) * up, spins[k], fades[k]);

        var response = strain && maps.Continuous ? ScaleResponse(maps, up, state, token) : null;
        var trend = response != null && scatter != null && angular != null ?
            ScaleTrend(maps, up, angular, shifts, fades, scatter) : null;
        if (trend != null && detail != null && axes != null && angular != null && scatter != null)
            BalanceDirections(maps, up, trend, detail, tangents, axes, angular, scatter);
        var original = strain ? rawShift ?? shifts.ToArray() : null;
        var fit = Validate(shifts, spins);
        var support = Support.Local;
        if (fit.Rejection != null)
        {
            if (scatter == null) return fit;
            if (complement != null)
            {
                var rotations = spins.ToArray();
                if (!FitIncrements(maps, up, complement, rotations, fades, TransportGains(scatter, maps.Step), token, 2))
                    return fit;
                var lateral = Validate(complement, rotations);
                if (lateral.Rejection != null) return fit;
                shifts = complement;
                spins = rotations;
                fit = lateral with { Deformed = true, Horizontal = "complementary" };
                support = Support.Complement;
            }
            else if (strain && maps.ShortTrack)
            {
                support = Support.Inertial;
                shifts = new Vector3d[n];
            }
            else return fit;
        }
        else if (deform && scatter != null)
        {
            if (maps.ShortTrack) coarse = CoarseRotations(maps, up, token);
            if (coarse != null)
            {
                // Both candidates start at the same accepted pose solution.
                var initial = shifts;
                var attitude = spins;
                TryDeformation(false);
                if (robust) TryDeformation(true);

                void TryDeformation(bool directional)
                {
                    var positions = initial.ToArray();
                    var rotations = attitude.ToArray();
                    if (!Deform(maps, up, coarse, positions, rotations, fades, scatter, token,
                        directional ? tangents : null)) return;
                    if (directional && maps.Continuous)
                    {
                        // Preserve the accepted height and tilt at gravity anchors.
                        // Between stops the full joint solution is observable again.
                        for (int k = 0; k < n; k++)
                        {
                            positions[k] += (1 - fades[k]) * Vector3d.Dot(shifts[k] - positions[k], up) * up;
                            var yawOnly = spins[k] + Vector3d.Dot(rotations[k] - spins[k], up) * up;
                            rotations[k] = Vector3d.Lerp(yawOnly, rotations[k], fades[k]);
                        }
                    }
                    var joint = Validate(positions, rotations);
                    if (joint.Rejection != null || !(joint.After < fit.After && joint.RmsAfter < fit.RmsAfter &&
                        joint.LongRmsAfter < fit.LongRmsAfter)) return;
                    shifts = positions;
                    spins = rotations;
                    fit = joint with { Deformed = true, Horizontal = !directional ? null :
                        maps.ShortTrack ? "heading trend" : "cross-track" };
                }
            }
        }

        if (original != null && angular != null && scatter != null && (maps.ShortTrack || maps.Continuous))
        {
            coarse ??= CoarseRotations(maps, up, token);
            var positions = shifts.ToArray();
            var rotations = spins.ToArray();
            if (coarse != null && FitStrain(maps, up, original, angular, coarse, tangents, axes, response, trend,
                positions, rotations, scatter, fades, support, token))
            {
                var joint = Validate(positions, rotations);
                if (joint.Rejection == null && (fit.Rejection != null ||
                    joint.After < fit.After && joint.RmsAfter < fit.RmsAfter && joint.LongRmsAfter < fit.LongRmsAfter))
                {
                    shifts = positions;
                    spins = rotations;
                    fit = joint with { Deformed = true, Horizontal = maps.ShortTrack ?
                        $"local strain, {support}" : "local strain, multiscale" };
                }
            }
        }
        if (fit.Rejection != null) return fit;

        var candidate = new StonexPose[poses.Length];
        for (int i = 0; i < poses.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            double u = Math.Min(maps.Distance[i] / maps.Step, n - 1);
            int k = Math.Min((int)u, n - 2);
            var shift = Vector3d.Lerp(shifts[k], shifts[k + 1], u - k);
            var turn = StonexGyroBiasSmoother.Exp(Vector3d.Lerp(spins[k], spins[k + 1], u - k));
            var q = poses[i].Orientation;
            var updated = turn * new Quaterniond((Vector3d)q.Xyz, q.W);
            candidate[i] = new((Vector3)((Vector3d)poses[i].Position + shift),
                new Quaternion((Vector3)updated.Xyz, (float)updated.W).Normalized());
        }
        token.ThrowIfCancellationRequested();
        candidate.CopyTo(poses, 0);
        return fit;

        StonexSubmapFit Validate(Vector3d[] positions, Vector3d[] rotations)
        {
            Span<double> row = stackalloc double[width];
            peak = angle = before = after = rms0 = rms1 = long0 = long1 = 0;
            longCount = 0;
            for (int k = 0; k < n; k++)
            {
                peak = Math.Max(peak, positions[k].Length);
                angle = Math.Max(angle, rotations[k].Length);
                if (!(peak < .5 && angle < .02) || k > 0 && (positions[k] - positions[k - 1]).Length > .01 * maps.Step)
                    return Report("excessive correction");
                Write(state, k * Dof, positions[k]);
                Write(state, k * Dof + 3, rotations[k] * Lever);
            }

            foreach (var m in maps.Matches)
            {
                if (!m.Holdout) continue;
                int start = Jacobian(maps.Centres, maps.Step, m, row, out int size);
                double r = m.Error + Dot(state, start, row[..size]);
                double s2 = Noise * Noise + m.Variance;
                before += Math.Log(1 + m.Error * m.Error / s2);
                after += Math.Log(1 + r * r / s2);
                rms0 += m.Error * m.Error;
                rms1 += r * r;
                if (maps.LongRange && m.To - m.From >= LongBaseline)
                {
                    longCount++;
                    long0 += m.Error * m.Error;
                    long1 += r * r;
                }
            }
            before /= held;
            after /= held;
            rms0 = Math.Sqrt(rms0 / held);
            rms1 = Math.Sqrt(rms1 / held);
            if (longCount > 0)
            {
                long0 = Math.Sqrt(long0 / longCount);
                long1 = Math.Sqrt(long1 / longCount);
            }
            if (maps.LongRange && (longCount < n || !(long1 < long0))) return Report("insufficient long-baseline improvement");
            if (!(after < .8 * before && rms1 < rms0)) return Report("insufficient held-out improvement");
            return Report(null);
        }
    }

    private static void AddPrior(BandedSystem normal, int k, Vector3d up, bool longRange, double ratio)
    {
        // Preserve the inertial height. Rotation and position have different priors.
        normal.Prior(k * Dof, up, (longRange ? 10 : 3) / ratio, .001 / ratio);
        if (longRange)
            normal.Prior(k * Dof + 3, up, Lever * .004 / ratio, Lever * .004 / ratio);
        else
            normal.Prior(k * Dof + 3, up, Lever * .005, Lever * .003);
        if (k > 0)
            for (int d = 0; d < Dof; d++)
                normal.Smooth(k * Dof + d, ratio * (d < 3 ? .02 : Lever * .001));
    }

    private static double Weight(StonexSubmaps maps, Match m, double e) => m.SupportWeight * ((m.To - m.From) / maps.Step) *
        (Noise * Noise) / (Noise * Noise + (maps.PlaneConfidence ? m.FitVariance : m.Variance) + e * e);

    private static bool Solve(StonexSubmaps maps, Vector3d[] centres, double step, Vector3d up, double[] state,
        Vector2d[]? scatter, int spacingRatio, CancellationToken token, DeformationPrior? prior = null)
    {
        int n = centres.Length;
        double ratio = Math.Sqrt(spacingRatio);
        int width = (maps.Horizon + 3) * Dof;
        Span<double> j = stackalloc double[width];
        for (int pass = 0; pass < 3; pass++)
        {
            var normal = new BandedSystem(state.Length, width);
            for (int k = 0; k < n; k++)
            {
                if (prior != null)
                {
                    // Relative inverse variance of the plane residuals. Use 1 mm and
                    // 1 mrad as nominal standard deviations, then taper tilt near stops.
                    double sigma = .001 / Math.Sqrt(prior.Precision[k]);
                    double position = k == 0 || !maps.ShortTrack && k == n - 1 ? 1e-6 : prior.PositionFactor * sigma;
                    normal.Prior(k * Dof, up, position, position);
                    normal.Prior(k * Dof + 3, up, Lever * Math.Max(1e-6, sigma * prior.Fades[k]), Lever * .001);
                    if (k > 0)
                        for (int d = 0; d < Dof; d++)
                            normal.Smooth(k * Dof + d, d < 3 ? .001 * prior.PositionFactor : Lever * .0005);
                    continue;
                }
                AddPrior(normal, k, up, maps.LongRange, ratio);
            }
            foreach (var m in maps.Matches)
            {
                if (m.Holdout) continue;
                token.ThrowIfCancellationRequested();
                int start = Jacobian(centres, step, m, j, out int size);
                double residual = prior == null ? m.Error : m.Error + Dot(prior.Origin, start, j[..size]);
                double error = residual + Dot(state, start, j[..size]);
                double weight = Weight(maps, m, error);
                normal.Observe(start, j[..size], weight, residual);
                if (pass == 0 && scatter != null)
                {
                    var sums = new Vector2d(weight, weight * error * error);
                    scatter[m.A] += sums;
                    scatter[m.B] += sums;
                }
            }
            if (!normal.Solve(state, token)) return false;
        }
        return true;
    }

    private static void AddHeight(StonexSubmaps maps, Vector3d[] spins, Vector3d up, Vector3d[] shifts)
    {
        int n = spins.Length;
        // Only transfer the short-wavelength part of the tilt-induced height change.
        // The slow vertical profile belongs to the motion and gravity estimator.
        var height = new Vector3d[n];
        for (int k = 1; k < n; k++)
        {
            var step = maps.Centres[k] - maps.Centres[k - 1];
            var change = Vector3d.Cross(.5 * (spins[k - 1] + spins[k]), step);
            height[k] = height[k - 1] + Vector3d.Dot(change, up) * up;
        }
        var slow = Smooth(height, (maps.LongRange ? 10 : 20) / maps.Step);
        for (int k = 0; k < n; k++) shifts[k] += height[k] - slow[k];
        Detrend(shifts);
    }

    // Solve the same observations on a grid with half as many intervals.
    // Priors per knot scale with represented length, differences inversely.
    private static Vector3d[]? CoarseRotations(StonexSubmaps maps, Vector3d up, CancellationToken token)
    {
        int n = maps.Centres.Length;
        int count = (int)Math.Round((n - 1) / 2.0) + 1;
        double step = maps.Distance[^1] / (count - 1);
        var centres = Resample(maps.Centres, count);
        var coarse = new double[count * Dof];
        if (!Solve(maps, centres, step, up, coarse, null, 2, token)) return null;
        var slow = new Vector3d[count];
        for (int k = 0; k < count; k++) slow[k] = Read(coarse, k * Dof + 3) / Lever;
        return Resample(slow, n);
    }

    private static Vector3d[] AddDetail(StonexSubmaps maps, Vector3d[] shifts, Vector3d[] spins,
        double[] fades, Vector3d up, Vector2d[] scatter, Vector3d[] coarse)
    {
        int n = spins.Length;
        var slow = Smooth(coarse, 30 / maps.Step);

        // Only transport the persistent position component of the rotation
        // disagreement. The scan attitudes themselves retain the fine solution.
        var detail = new Vector3d[n];
        for (int k = 0; k < n; k++) detail[k] = spins[k] - slow[k];
        var correction = new Vector3d[n];
        AddHeight(maps, detail, up, correction);
        Transport(maps, detail, correction, fades, up, scatter);
        correction = Smooth(correction, 60 / maps.Step);
        Detrend(correction);
        for (int k = 1; k < n - 1; k++) shifts[k] += correction[k];
        return correction;
    }

    // A bend constrains both components of tilt. Combine the local plane precision
    // and change of direction when transporting the coarse pose to its neighbours.
    internal static Vector3d[] LocalRotationField(Vector3d[] centres, Vector3d[] coarse,
        double[] precision, double sigma, bool useTurns = true)
    {
        var weights = useTurns ? TurnWeights(centres) : Enumerable.Repeat(1d, centres.Length).ToArray();
        var moment = new Vector3d[centres.Length];
        for (int k = 0; k < weights.Length; k++)
        {
            weights[k] *= precision[k];
            moment[k] = Vector3d.Cross(coarse[k], centres[k]);
        }
        // Weighted mean of w_j x (p_i - p_j), evaluated with two Gaussian filters.
        var mean = Smooth(coarse, sigma, weights);
        var pivot = Smooth(moment, sigma, weights);
        for (int k = 0; k < mean.Length; k++)
            mean[k] = Vector3d.Cross(mean[k], centres[k]) - pivot[k];
        return mean;
    }

    // Remove the already estimated along-track component. Saturate smoothly at
    // one percent of a knot interval, including near sharp corners.
    internal static Vector3d CrossTrack(Vector3d delta, Vector3d tangent, Vector3d up, double step)
    {
        tangent -= Vector3d.Dot(tangent, up) * up;
        if (tangent.LengthSquared < 1e-8) return Vector3d.Zero;
        var axis = Vector3d.Cross(up, tangent).Normalized();
        double v = Vector3d.Dot(delta, axis);
        double ratio = v / (.01 * step);
        return (v / Math.Sqrt(1 + ratio * ratio)) * axis;
    }

    private static void AddHeadingTrend(StonexSubmaps maps, Vector3d up, Vector3d[] shifts,
        Vector3d[] spins, Vector3d[] field, bool robust)
    {
        var trend = Smooth(spins, 80 / maps.Step);
        var offsets = new Vector3d[shifts.Length];
        double gain = robust ? 2 * LongRangeGain : 1;
        for (int k = 1; k < shifts.Length; k++)
        {
            double yaw = .5 * Vector3d.Dot(trend[k - 1] + trend[k], up);
            offsets[k] = offsets[k - 1] + yaw * Vector3d.Cross(up, maps.Centres[k] - maps.Centres[k - 1]);
            var baseline = shifts[k] + Vector3d.Dot(field[k] - field[0], up) * up;
            // Keep a single gain for the whole integral. Leave room for the joint solve.
            if (robust && (baseline + gain * offsets[k]).Length > .48)
            {
                double a = offsets[k].LengthSquared, b = Vector3d.Dot(baseline, offsets[k]);
                double c = baseline.LengthSquared - .48 * .48;
                gain = a > 0 && c < 0 ? Math.Min(gain, (Math.Sqrt(b * b - a * c) - b) / a) : Math.Min(gain, 1);
            }
        }
        for (int k = 1; k < shifts.Length; k++)
            shifts[k] += gain * offsets[k] + Vector3d.Dot(field[k] - field[0], up) * up;
    }

    private static bool Deform(StonexSubmaps maps, Vector3d up, Vector3d[] coarse, Vector3d[] shifts,
        Vector3d[] spins, double[] fades, Vector2d[] scatter, CancellationToken token, Vector3d[]? tangents)
    {
        int n = shifts.Length;
        var precision = TransportGains(scatter, maps.Step);
        var field = LocalRotationField(maps.Centres, coarse, precision, (maps.ShortTrack ? 60 : 20) / maps.Step);
        if (maps.ShortTrack)
        {
            // Without a long GNSS chord, integrate the slowly varying heading
            // about gravity, and use the local tilt field for relative height.
            AddHeadingTrend(maps, up, shifts, spins, field, tangents != null);
        }
        else
        {
            // The long-route height and end positions already have inertial and
            // course constraints. Relax the horizontal prior more in noisy cells.
            Detrend(field);
            for (int k = 1; k < n - 1; k++)
            {
                var delta = (tangents == null ? 2 : 6) * field[k] + (.1 / precision[k]) * shifts[k];
                shifts[k] += tangents == null ? delta - Vector3d.Dot(delta, up) * up :
                    CrossTrack(delta, tangents[k], up, maps.Step);
            }
        }

        return FitIncrements(maps, up, shifts, spins, fades, precision, token, tangents != null ? 2 : 1);
    }

    private static bool FitIncrements(StonexSubmaps maps, Vector3d up, Vector3d[] shifts, Vector3d[] spins,
        double[] fades, double[] precision, CancellationToken token, double positionFactor)
    {
        int n = shifts.Length;
        // Shift the residual origin, keeping the same correspondences and Jacobians.
        var origin = new double[n * Dof];
        var increment = new double[origin.Length];
        for (int k = 0; k < n; k++)
        {
            Write(origin, k * Dof, shifts[k]);
            Write(origin, k * Dof + 3, Lever * spins[k]);
        }
        if (!Solve(maps, maps.Centres, maps.Step, up, increment, null, 1, token,
            new DeformationPrior(origin, precision, fades, positionFactor))) return false;
        for (int k = 0; k < n; k++)
        {
            if (k > 0 && (maps.ShortTrack || k < n - 1))
                shifts[k] += Read(increment, k * Dof);
            var dw = Read(increment, k * Dof + 3) / Lever;
            spins[k] += Vector3d.Lerp(Vector3d.Dot(dw, up) * up, dw, fades[k]);
        }
        return true;
    }

    private sealed record DeformationPrior(double[] Origin, double[] Precision, double[] Fades, double PositionFactor);

    private static Vector3d[] Resample(Vector3d[] source, int count)
    {
        var result = new Vector3d[count];
        for (int k = 0; k < count; k++)
        {
            double u = (double)k * (source.Length - 1) / (count - 1);
            int i = Math.Min((int)u, source.Length - 2);
            result[k] = Vector3d.Lerp(source[i], source[i + 1], u - i);
        }
        return result;
    }

    // Compensate for local changes of the fitted frame when transporting a step.
    // For small angles the inverse rotation contributes -omega x step. Keep the
    // longer heading trend and the shorter tilt trend in their original frames.
    private static void Transport(StonexSubmaps maps, Vector3d[] spins, Vector3d[] shifts, double[] fades, Vector3d up,
        Vector2d[]? scatter)
    {
        var horizontalTrend = Smooth(spins, 80 / maps.Step);
        var tiltTrend = Smooth(spins, 20 / maps.Step, scatter == null ? null : TurnWeights(maps.Centres));
        var gains = scatter == null ? null : TransportGains(scatter, maps.Step);
        var horizontal = new Vector3d[spins.Length];
        var vertical = new Vector3d[spins.Length];
        for (int k = 1; k < spins.Length; k++)
        {
            var step = maps.Centres[k] - maps.Centres[k - 1];
            var horizontalTurn = (gains?[k - 1] ?? 1) * (spins[k - 1] - horizontalTrend[k - 1]) +
                (gains?[k] ?? 1) * (spins[k] - horizontalTrend[k]);
            var tilt = fades[k - 1] * (spins[k - 1] - tiltTrend[k - 1]) + fades[k] * (spins[k] - tiltTrend[k]);
            var motion = Vector3d.Cross(.5 * horizontalTurn, step);
            horizontal[k] = horizontal[k - 1] + motion - Vector3d.Dot(motion, up) * up;
            vertical[k] = vertical[k - 1] + Vector3d.Dot(Vector3d.Cross(.5 * tilt, step), up) * up;
        }
        Detrend(horizontal);
        horizontal = Smooth(horizontal, 20 / maps.Step);
        for (int k = 0; k < shifts.Length; k++) shifts[k] -= horizontal[k] + vertical[k];
        Detrend(shifts);
        shifts[0] = shifts[^1] = Vector3d.Zero;
    }

    // Scale horizontal transport by local precision relative to a typical submap.
    // The 10 mm floor and bounds limit the influence of nearly perfect plane fits.
    internal static double[] TransportGains(Vector2d[] scatter, double step)
    {
        var precision = scatter.Select(v => v.X > 0 ? 1 / (.01 * .01 + v.Y / v.X) : 0).ToArray();
        double median = precision.Order().ElementAt(precision.Length / 2);
        if (!(median > 0)) return Enumerable.Repeat(1d, precision.Length).ToArray();
        var local = Smooth(precision.Select(p => p * Vector3d.UnitX).ToArray(), 20 / step);
        return local.Select(v => Math.Clamp(v.X / median, .5, 2)).ToArray();
    }

    // A bend provides different observation directions for tilt. Keep a 0.01 rad
    // floor so a straight section still has a well-defined local trend.
    internal static double[] TurnWeights(Vector3d[] centres)
    {
        int n = centres.Length;
        var tangents = new Vector3d[n];
        var weights = new double[n];
        for (int k = 0; k < n; k++)
        {
            var d = centres[Math.Min(n - 1, k + 1)] - centres[Math.Max(0, k - 1)];
            tangents[k] = d.Length > 1e-8 ? d.Normalized() : Vector3d.Zero;
        }
        for (int k = 0; k < n; k++)
        {
            int i = Math.Max(0, k - 1), j = Math.Min(n - 1, k + 1);
            weights[k] = .01 + (tangents[j] - tangents[i]).Length / (j - i);
        }
        return weights;
    }

    internal static Vector2d SupportedDirection(Vector3d h, Vector2d tangent)
    {
        if (tangent.Length < 1e-8 || h.X + h.Z < 1e-6) return Vector2d.Zero;
        var d = new Vector2d(h.X * tangent.X + h.Y * tangent.Y, h.Y * tangent.X + h.Z * tangent.Y);
        return d.Length > .05 * (h.X + h.Z) * tangent.Length ? d.Normalized() : Vector2d.Zero;
    }

    private static void Detrend(Vector3d[] values)
    {
        var a = values[0];
        var b = values[^1];
        for (int i = 0; i < values.Length; i++)
            values[i] -= Vector3d.Lerp(a, b, (double)i / (values.Length - 1));
    }

    private static Vector3d[] Smooth(Vector3d[] data, double sigma, double[]? support = null)
    {
        int radius = (int)Math.Round(4 * sigma);
        var weights = Enumerable.Range(0, radius + 1).Select(k => Math.Exp(-.5 * k * k / (sigma * sigma))).ToArray();
        double total = 2 * weights.Sum() - 1;
        var values = new Vector3d[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            double mass = support?[i] ?? 1;
            Vector3d sum = mass * data[i];
            for (int j = 1; j <= radius; j++)
            {
                int left = Math.Max(0, i - j), right = Math.Min(data.Length - 1, i + j);
                double a = support?[left] ?? 1, b = support?[right] ?? 1;
                sum += weights[j] * (a * data[left] + b * data[right]);
                if (support != null) mass += weights[j] * (a + b);
            }
            values[i] = sum / (support == null ? total : mass);
        }
        return values;
    }

    private static Vector3d Read(double[] x, int i) => new(x[i], x[i + 1], x[i + 2]);
    private static void Write(double[] x, int i, Vector3d v) => (x[i], x[i + 1], x[i + 2]) = (v.X, v.Y, v.Z);

    private static double Dot(double[] x, int start, ReadOnlySpan<double> j)
    {
        double sum = 0;
        for (int i = 0; i < j.Length; i++) sum += x[start + i] * j[i];
        return sum;
    }

    // Linearize each pair at its mean observation distances, not at the nominal
    // submap centres. Accumulate shared knots before forming the normal equations.
    private static int Jacobian(Vector3d[] centres, double step, Match m, Span<double> j, out int size)
    {
        double a = m.From / step, b = m.To / step;
        int i = Math.Clamp((int)a, 0, centres.Length - 2);
        int k = Math.Clamp((int)b, 0, centres.Length - 2);
        size = Dof * (k - i + 2);
        j[..size].Clear();
        Add(j, i, a - i - 1);
        Add(j, i + 1, i - a);
        Add(j, k, 1 + k - b);
        Add(j, k + 1, b - k);
        return i * Dof;

        void Add(Span<double> row, int knot, double fraction)
        {
            int p = (knot - i) * Dof;
            var t = fraction * m.Normal;
            var r = Vector3d.Cross(m.Centre - centres[knot], t) / Lever;
            row[p] += t.X; row[p + 1] += t.Y; row[p + 2] += t.Z;
            row[p + 3] += r.X; row[p + 4] += r.Y; row[p + 5] += r.Z;
        }
    }

    private sealed class BandedSystem(int n, int width)
    {
        // Lower Cholesky band. Entry (i, j) is stored at [i, i-j].
        private readonly double[,] matrix = new double[n, width];
        private readonly double[] rhs = new double[n];

        public void Observe(int start, ReadOnlySpan<double> row, double weight, double error)
        {
            for (int i = 0; i < row.Length; i++)
            {
                double d = weight * row[i];
                if (d == 0) continue;
                rhs[start + i] -= d * error;
                for (int j = 0; j <= i; j++) matrix[start + i, i - j] += d * row[j];
            }
        }

        public void Prior(int start, Vector3d up, double horizontal, double vertical)
        {
            double h = Math.Pow(Noise / horizontal, 2), v = Math.Pow(Noise / vertical, 2);
            for (int i = 0; i < 3; i++)
            {
                matrix[start + i, 0] += h;
                for (int j = 0; j <= i; j++) matrix[start + i, i - j] += (v - h) * up[i] * up[j];
            }
        }

        public void Smooth(int i, double sigma)
        {
            double w = Math.Pow(Noise / sigma, 2);
            matrix[i, 0] += w;
            matrix[i - Dof, 0] += w;
            matrix[i, Dof] -= w;
        }

        public bool Solve(double[] result, CancellationToken token)
        {
            for (int i = 0; i < n; i++)
            {
                token.ThrowIfCancellationRequested();
                int first = Math.Max(0, i - width + 1);
                for (int j = first; j <= i; j++)
                {
                    double d = matrix[i, i - j];
                    for (int k = first; k < j; k++) d -= matrix[i, i - k] * matrix[j, j - k];
                    if (i == j)
                    {
                        if (!(d > 0)) return false;
                        matrix[i, 0] = Math.Sqrt(d);
                    }
                    else
                    {
                        matrix[i, i - j] = d / matrix[j, 0];
                        rhs[i] -= matrix[i, i - j] * rhs[j];
                    }
                }
                rhs[i] /= matrix[i, 0];
            }
            for (int i = n - 1; i >= 0; i--)
            {
                double d = rhs[i];
                for (int j = i + 1; j < Math.Min(n, i + width); j++) d -= matrix[j, j - i] * result[j];
                result[i] = d / matrix[i, 0];
                if (!double.IsFinite(result[i])) return false;
            }
            return true;
        }
    }
}
