using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexGyroBiasSmoother;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexPoseRefinementFit(string? Rejection, double PeakShift = 0,
    double PeakAngle = 0, double Before = 0, double After = 0)
{
    public override string ToString() => Rejection != null ? $"Pose refinement skipped ({Rejection})." :
        FormattableString.Invariant($"Pose refinement: peak shift {PeakShift:F3} m, peak rotation {PeakAngle * 180 / Math.PI:F3} deg, stationary tilt RMS {Before * 1000:F3} -> {After * 1000:F3} mrad.");
}

/// <summary>Fit rigid transforms from both odometry tracks to overlapping neighbourhoods
/// of the fused track. Keep the fused cross-track constraint and the primary sensor frame.</summary>
internal static class StonexPoseRefinement
{
    private const double Sigma = 200; // metres of travel
    private const double Smoothing = 20;

    internal static StonexPoseRefinementFit Refine(StonexPose[] track, double[] times,
        IReadOnlyList<StonexStationaryBlock> blocks, double[] distance, Vector3d[] primary,
        Vector3d[] dense, StonexLocalFit local, Vector3d up, bool positionsOnly, CancellationToken token)
    {
        int n = primary.Length;
        double step = local.Step;
        var target = new Vector3d[n];
        int right = 1;
        for (int k = 0; k < n; k++)
        {
            double s = k == n - 1 ? distance[^1] : k * step;
            double f = StonexJointKeyframes.Locate(distance, s, ref right);
            target[k] = Vector3d.Lerp((Vector3d)track[right - 1].Position, (Vector3d)track[right].Position, f);
        }

        // A common origin must be removed before projecting shifts onto changing tangents.
        var shift = new Vector3d[n];
        var spin = new Vector3d[n];
        int radius = (int)Math.Ceiling(4 * Sigma / step);
        var weights = Enumerable.Range(0, radius + 1).Select(i => Math.Exp(-.5 * Math.Pow(i * step / Sigma, 2))).ToArray();
        var src = new Vector3d[2 * radius + 4];
        var dst = new Vector3d[src.Length];
        Vector3d origin = default;
        for (int k = 0; k < n; k++)
        {
            token.ThrowIfCancellationRequested();
            int left = Math.Max(0, k - radius), end = Math.Min(n, k + radius + 1);
            if (!Fit(primary, k, left, end, out var a, out var rotation) ||
                !Fit(dense, k, left, end, out var b, out _))
                return new("unstable neighbourhood alignment");
            var mean = .5 * (a + b);
            if (k == 0) origin = mean;
            var tangent = local.Tangents[k];
            shift[k] = Vector3d.Dot(mean - origin, tangent) * tangent + Vector3d.Dot(mean - origin, up) * up;
            // The input attitudes are primary attitudes. The dense rotation belongs to another frame.
            spin[k] = Log(rotation);
        }

        Smooth(shift);
        Smooth(spin);
        double peak = 0, angle = 0;
        for (int k = 0; k < n; k++)
        {
            peak = Math.Max(peak, (shift[k] - shift[0]).Length);
            angle = Math.Max(angle, spin[k].Length);
            if (!(angle < .05 && peak < 1) || k > 0 && !((shift[k] - shift[k - 1]).Length < .01 * step))
                return new("excessive pose change");
        }
        var candidate = new StonexPose[track.Length];
        for (int i = 0; i < track.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            double u = Math.Min(distance[i] / step, n - 1);
            int k = Math.Min((int)u, n - 2);
            var delta = Vector3d.Lerp(shift[k], shift[k + 1], u - k) - shift[0];
            var q = track[i].Orientation;
            if (!positionsOnly)
            {
                var turn = Exp(Vector3d.Lerp(spin[k], spin[k + 1], u - k));
                var updated = turn * new Quaterniond((Vector3d)q.Xyz, q.W);
                q = new Quaternion((Vector3)updated.Xyz, (float)updated.W).Normalized();
            }
            candidate[i] = new((Vector3)((Vector3d)track[i].Position + delta), q);
        }
        double before = Tilt(track), after = Tilt(candidate);
        if (!(after <= before + 1e-8)) return new("stationary tilt unavailable or disagreement increased");
        token.ThrowIfCancellationRequested();
        candidate.CopyTo(track, 0);
        return new(null, peak, positionsOnly ? 0 : angle, before, after);

        double Tilt(StonexPose[] poses)
        {
            double variance = StonexJointKeyframes.Gravity(poses, times, blocks).Variance;
            if (!(variance > 0)) return double.NaN;
            return Math.Sqrt(Math.Max(0, variance - StonexStopGravity.StopSigma * StonexStopGravity.StopSigma));
        }

        bool Fit(Vector3d[] source, int k, int left, int end, out Vector3d delta, out Quaterniond rotation)
        {
            double sum = 0;
            Vector3d x = default, y = default;
            for (int i = left; i < end; i++)
            {
                double w = weights[Math.Abs(i - k)];
                sum += w;
                x += w * source[i];
                y += w * target[i];
            }
            x /= sum;
            y /= sum;
            int count = end - left;
            for (int i = left; i < end; i++)
            {
                double w = Math.Sqrt(weights[Math.Abs(i - k)] / sum);
                src[i - left] = w * (source[i] - x);
                dst[i - left] = w * (target[i] - y);
            }
            // One keyframe spacing of rotational regularization limits unobservable roll on straights.
            src[count] = dst[count] = step * Vector3d.UnitX;
            src[count + 1] = dst[count + 1] = step * Vector3d.UnitY;
            src[count + 2] = dst[count + 2] = step * Vector3d.UnitZ;
            delta = default;
            if (!StonexJointKeyframes.TryAlign(dst.AsSpan(0, count + 3), src.AsSpan(0, count + 3), token, out rotation))
                return false;
            delta = Vector3d.Transform(source[k] - x, rotation) - (target[k] - y);
            return true;
        }

        void Smooth(Vector3d[] values)
        {
            var copy = (Vector3d[])values.Clone();
            int half = (int)Math.Round(4 * Smoothing / step);
            for (int i = 0; i < n; i++)
            {
                double sum = 1;
                for (int j = 1; j <= half; j++)
                {
                    double w = Math.Exp(-.5 * Math.Pow(j * step / Smoothing, 2));
                    values[i] += w * (copy[Math.Max(0, i - j)] + copy[Math.Min(n - 1, i + j)]);
                    sum += 2 * w;
                }
                values[i] /= sum;
            }
        }
    }
}
