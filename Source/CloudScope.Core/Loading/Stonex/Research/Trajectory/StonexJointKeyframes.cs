using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal enum StonexLocalMode { Off, HorizontalOnly, Full, Pose, PosePositionsOnly, Lateral }

internal readonly record struct StonexKeyframeFit(int Count, double Disagreement, double PeakCorrection,
    string? Rejection = null, double DenseHeightShare = 0, bool MotionHeight = false, StonexHorizontalFit? Horizontal = null)
{
    internal double HeightSigma { get; init; }
    internal StonexPoseRefinementFit? PoseFit { get; init; }
    internal StonexLateralFit? LateralFit { get; init; }
    public override string ToString() => Rejection != null ? $"Joint refinement skipped ({Rejection})." :
        FormattableString.Invariant($"Joint refinement: {Count} keyframes, track disagreement {Disagreement:F3} m RMS, dense height share {DenseHeightShare:P2}, peak correction {PeakCorrection:F3} m.") +
        (MotionHeight ? FormattableString.Invariant($" Height from motion-compensated accelerometry (sigma {HeightSigma:G} s).") : "") +
        (Horizontal is { } fit ? " " + fit : "") + (PoseFit is { } pose ? " " + pose : "") +
        (LateralFit is { } lateral ? " " + lateral : "");
}

/// <summary>Estimate a slowly varying position correction from time-matched primary and dense odometry.
/// Only the optional horizontal GNSS fit can change the scale of the horizontal displacements.</summary>
internal static class StonexJointKeyframes
{
    private const double Spacing = 10; // metres
    private const double Smoothing = 20; // metres

    public static StonexKeyframeFit Refine(StonexPose[] poses, double[] times,
        StonexPose[] dense, double[] denseTimes, IReadOnlyList<StonexStationaryBlock>? blocks, CancellationToken token,
        string? motionSurvey = null, IReadOnlyList<StonexCourseFix>? fusionFixes = null, bool allowScale = true,
        StonexLocalMode localMode = StonexLocalMode.Off)
    {
        token.ThrowIfCancellationRequested();
        if (fusionFixes != null && motionSurvey == null)
            throw new ArgumentException("Horizontal fusion requires the motion height track.");
        Validate(poses, times);
        Validate(dense, denseTimes);
        if (times[0] < denseTimes[0] - 2e-6 || times[^1] > denseTimes[^1] + 2e-6)
            throw new InvalidDataException("Dense odometry must cover the entire weighted trajectory.");

        var distance = new double[poses.Length];
        for (int i = 1; i < poses.Length; i++)
            distance[i] = distance[i - 1] + ((Vector3d)poses[i].Position - (Vector3d)poses[i - 1].Position).Length;
        double length = distance[^1];
        if (length < 10 * Spacing) return new(0, 0, 0, "short trajectory");
        if (length > poses.Length * Spacing) return new(0, 0, 0, "insufficient scan density");

        // Uniform spacing avoids overweighting stops. Interpolate both estimates at the same epoch.
        int count = (int)Math.Round(length / Spacing) + 1;
        double step = length / (count - 1);
        var a = new Vector3d[count];
        var b = new Vector3d[count];
        Vector3d centreA = default, centreB = default;
        int right = 1;
        for (int k = 0; k < count; k++)
        {
            token.ThrowIfCancellationRequested();
            double s = k == count - 1 ? length : k * step;
            double f = Locate(distance, s, ref right);
            double epoch = times[right - 1] + f * (times[right] - times[right - 1]);
            var (i, fraction) = StonexGnssCourse.Interval(denseTimes, epoch);
            if (denseTimes[i + 1] - denseTimes[i] > .5 || times[right] - times[right - 1] > .5)
                return new(count, 0, 0, "gap in keyframe coverage");
            a[k] = Vector3d.Lerp((Vector3d)poses[right - 1].Position, (Vector3d)poses[right].Position, f);
            b[k] = Vector3d.Lerp((Vector3d)dense[i].Position, (Vector3d)dense[i + 1].Position, fraction);
            centreA += a[k];
            centreB += b[k];
        }
        centreA /= count;
        centreB /= count;
        for (int k = 0; k < count; k++) { a[k] -= centreA; b[k] -= centreB; }
        if (!TryAlign(a, b, token, out var rotation)) return new(count, 0, 0, "ambiguous frame alignment");

        var offsets = new Vector3d[count];
        double sum = 0;
        for (int k = 0; k < count; k++)
        {
            b[k] = Vector3d.Transform(b[k], rotation);
            offsets[k] = b[k] - a[k];
            sum += offsets[k].LengthSquared;
            if (k > 0 && (offsets[k] - offsets[k - 1]).Length > .1 * step)
                return new(count, 0, 0, "inconsistent relative motion");
        }
        double rms = Math.Sqrt(sum / count);
        if (!(rms < .005 * length)) return new(count, rms, 0, "inconsistent trajectories");

        // The dispersion of stationary verticals measures accumulated tilt inconsistency.
        // Use it as a proxy for height drift, independently of horizontal odometry.
        // A null block list is reserved for the explicit equal-weight benchmark.
        Vector3d up = Vector3d.Zero;
        double share = .5;
        if (blocks != null)
        {
            var shared = blocks.Where(b => (b.Start + b.End) / 2 >= times[0] &&
                (b.Start + b.End) / 2 <= times[^1]).ToArray();
            var (vertical, weightedVariance) = Gravity(poses, times, shared);
            var (_, denseVariance) = Gravity(dense, denseTimes, shared);
            if (!(weightedVariance > 0 && denseVariance > 0)) return new(count, rms, 0, "insufficient shared gravity");
            up = vertical;
            share = weightedVariance / (weightedVariance + denseVariance);
        }

        // Motion mode uses the original adaptive track for both acceleration and step length.
        // Only horizontal corrections come from the joint solve in this mode.
        double[]? height = null;
        if (motionSurvey != null)
        {
            if (blocks == null) throw new ArgumentException("Motion height requires stationary observations.");
            share = 0;
        }

        // Equal horizontal contributions, gravity-weighted height and a first-difference
        // penalty on the correction. Solve the three tridiagonal systems together.
        double penalty = Math.Pow(Smoothing / step, 2);
        var diagonal = new double[count];
        for (int k = 0; k < count; k++)
        {
            offsets[k] = .5 * offsets[k] + (share - .5) * Vector3d.Dot(offsets[k], up) * up;
            diagonal[k] = 1 + (k == 0 || k == count - 1 ? 1 : 2) * penalty;
            if (k == 0) continue;
            double m = penalty / diagonal[k - 1];
            diagonal[k] -= m * penalty;
            offsets[k] += m * offsets[k - 1];
        }
        offsets[^1] /= diagonal[^1];
        for (int k = count - 2; k >= 0; k--)
            offsets[k] = (offsets[k] + penalty * offsets[k + 1]) / diagonal[k];

        // The linear solve above gives half the horizontal disagreement. Rescale
        // after smoothing so the candidate tracks share the same spatial filter.
        Vector3d Interpolate(Vector3d[] values, int i)
        {
            double u = Math.Min(distance[i] / step, count - 1);
            int k = Math.Min((int)u, count - 2);
            return Vector3d.Lerp(values[k], values[k + 1], u - k);
        }
        Vector3d Offset(int i) => Interpolate(offsets, i) - offsets[0];
        var geometry = localMode == StonexLocalMode.Off ? null : new StonexLocalGeometry(distance, step, a, offsets);
        StonexHorizontalFit? horizontal = fusionFixes == null ? null :
            StonexHorizontalFusion.Fit(poses, times, up, Offset, fusionFixes, allowScale, token, geometry);
        double sigma = StonexMotionHeight.StandardSigma;
        if (motionSurvey != null)
        {
            if (localMode != StonexLocalMode.HorizontalOnly && horizontal?.Local != null)
                sigma = StonexMotionHeight.LocalSigma;
            height = StonexMotionHeight.Read(motionSurvey, poses, times, up, token, sigma);
            if (height == null && sigma != StonexMotionHeight.StandardSigma)
            {
                sigma = StonexMotionHeight.StandardSigma;
                height = StonexMotionHeight.Read(motionSurvey, poses, times, up, token);
            }
            if (height == null) return new(count, rms, 0, "missing or inconsistent motion observations");
        }

        // Remove the arbitrary translation after the solve. Held scans share one correction.
        double peak = 0;
        var result = new StonexPose[poses.Length];
        for (int i = 0; i < result.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var delta = Offset(i);
            if (horizontal is { } fit)
            {
                delta *= 2 * fit.DenseShare;
                if (fit.Local is { } local) delta += Interpolate(local.Corrections, i);
                var span = (Vector3d)poses[i].Position - (Vector3d)poses[0].Position + delta;
                delta += fit.ScaleDelta * (span - Vector3d.Dot(span, up) * up);
            }
            if (height != null) delta += height[i] * up;
            result[i] = poses[i] with { Position = (Vector3)((Vector3d)poses[i].Position + delta) };
            peak = Math.Max(peak, delta.Length);
        }
        StonexPoseRefinementFit? poseFit = null;
        StonexLateralFit? lateralFit = null;
        if (localMode is StonexLocalMode.Pose or StonexLocalMode.PosePositionsOnly or StonexLocalMode.Lateral)
        {
            poseFit = horizontal?.Local is { } local && blocks != null ?
                StonexPoseRefinement.Refine(result, times, blocks, distance, a, b, local, up,
                    localMode == StonexLocalMode.PosePositionsOnly, token) : new("no local fusion");
            if (localMode == StonexLocalMode.Lateral && blocks != null && fusionFixes != null)
                lateralFit = StonexLateralConstraint.Refine(result, times, distance, up, blocks, fusionFixes, token);
            if (poseFit.Value.Rejection == null || lateralFit is { Rejection: null })
            {
                peak = 0;
                for (int i = 0; i < result.Length; i++)
                    peak = Math.Max(peak, ((Vector3d)result[i].Position - (Vector3d)poses[i].Position).Length);
            }
        }
        result.CopyTo(poses, 0);
        return new(count, rms, peak, DenseHeightShare: share, MotionHeight: height != null, Horizontal: horizontal)
            { HeightSigma = sigma, PoseFit = poseFit, LateralFit = lateralFit };
    }

    // Called in ascending distance order on both tracks. Avoid zero-length intervals at stops.
    internal static double Locate(double[] distance, double s, ref int right)
    {
        while (right < distance.Length - 1 && (distance[right] < s || distance[right] == distance[right - 1])) right++;
        return (s - distance[right - 1]) / (distance[right] - distance[right - 1]);
    }

    internal static (Vector3d Up, double Variance) Gravity(StonexPose[] poses, double[] times,
        IReadOnlyList<StonexStationaryBlock> blocks)
    {
        var directions = new List<Vector3d>();
        Vector3d sum = default;
        foreach (var block in blocks)
        {
            double mid = (block.Start + block.End) / 2;
            if (mid < times[0] || mid > times[^1] || block.Acceleration.LengthSquared == 0) continue;
            var (i, f) = StonexGnssCourse.Interval(times, mid);
            var rotation = Quaterniond.Slerp(ToDouble(poses[i].Orientation), ToDouble(poses[i + 1].Orientation), f);
            var vertical = Vector3d.Transform(((Vector3d)block.Acceleration).Normalized(), rotation);
            directions.Add(vertical);
            sum += vertical;
        }
        if (directions.Count < 3 || sum.Length < 1e-8) return default;
        var up = sum.Normalized();
        double variance = directions.Average(v => (v - up).LengthSquared);
        return (up, variance + StonexStopGravity.StopSigma * StonexStopGravity.StopSigma);

        static Quaterniond ToDouble(Quaternion q) => new Quaterniond((Vector3d)q.Xyz, q.W).Normalized();
    }

    private static void Validate(StonexPose[] poses, double[] times)
    {
        if (poses.Length != times.Length || poses.Length < 2) throw new InvalidDataException("Expected timestamped poses.");
        for (int i = 0; i < times.Length; i++)
            if (!double.IsFinite(times[i]) || i > 0 && times[i] <= times[i - 1] || !float.IsFinite(poses[i].Position.LengthSquared))
                throw new InvalidDataException("Expected finite positions and increasing times.");
    }

    // Small-angle Gauss-Newton on SO(3). Nearly collinear geometry leaves one rotation unconstrained.
    internal static bool TryAlign(ReadOnlySpan<Vector3d> a, ReadOnlySpan<Vector3d> b, CancellationToken token, out Quaterniond rotation)
    {
        rotation = Quaterniond.Identity;
        for (int iteration = 0; iteration < 10; iteration++)
        {
            token.ThrowIfCancellationRequested();
            Matrix3d normal = default;
            Vector3d rhs = default;
            for (int i = 0; i < a.Length; i++)
            {
                var p = Vector3d.Transform(b[i], rotation);
                normal.Row0 += p.LengthSquared * Vector3d.UnitX - p.X * p;
                normal.Row1 += p.LengthSquared * Vector3d.UnitY - p.Y * p;
                normal.Row2 += p.LengthSquared * Vector3d.UnitZ - p.Z * p;
                rhs += Vector3d.Cross(p, a[i]);
            }
            if (!(normal.Determinant > 1e-6 * Math.Pow(normal.Trace, 3))) return false;
            var spin = Vector3d.TransformColumn(normal.Inverted(), rhs);
            if (spin.Length > .25) return false;
            if (spin.Length < 1e-10) return true;
            rotation = (StonexGyroBiasSmoother.Exp(spin) * rotation).Normalized();
        }
        return false;
    }
}
