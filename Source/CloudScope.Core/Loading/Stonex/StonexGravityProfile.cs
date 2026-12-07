using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexInertialScan(double Start, double End, Quaternion? Delta, Vector3? Acceleration, bool Stationary);
internal readonly record struct StonexStationaryBlock(double Start, double End, Vector3 Acceleration, Vector3 GyroRate);

/// <summary>Transports stationary specific-force directions through each continuous IMU segment.</summary>
internal sealed class StonexGravityProfile
{
    private readonly record struct Anchor(int Index, Vector3 Up);
    private readonly record struct Sample(double Time, Vector3 Up, float TransportUncertainty, int Segment);
    private readonly List<Sample> _samples = [];
    public StonexBiasObservations Bias { get; private init; }
    public IReadOnlyList<StonexStationaryBlock> Blocks { get; private init; } = [];

    public static StonexGravityProfile Build(IReadOnlyList<StonexInertialScan> scans, double angularResolution, CancellationToken cancellation)
    {
        var anchors = new List<Anchor>();
        var profile = CollectStationaryBlocks(scans, angularResolution, anchors, cancellation);
        if (anchors.Count == 0) return profile;
        var bias = new StonexGyroBias(angularResolution, profile.Bias);
        // A rate error accumulates while carrying gravity away from an observed stop.
        // Use the typical observed block-to-block deviation in this recording, in rad/s.
        float[] deviations = profile.Blocks.Select(block => (block.GyroRate - bias.Rate).Length).Order().ToArray();
        float rateUncertainty = (deviations[(deviations.Length - 1) / 2] + deviations[deviations.Length / 2]) / 2;
        if (deviations.Length == 1) rateUncertainty = (float)(angularResolution / profile.Bias.Seconds);

        var rotations = new Quaternion[scans.Count];
        int nextAnchor = 0;
        for (int begin = 0; begin < scans.Count;)
        {
            cancellation.ThrowIfCancellationRequested();
            if (scans[begin].Delta == null) { begin++; continue; }
            rotations[begin] = Quaternion.Identity;
            int end = begin + 1;
            while (end < scans.Count && scans[end].Delta is { } delta && Math.Abs(scans[end].Start - scans[end - 1].End) <= .0001)
            {
                var scan = scans[end];
                rotations[end] = scan.Stationary ? rotations[end - 1] :
                    (rotations[end - 1] * delta * bias.Correction(scan.End - scan.Start)).Normalized();
                end++;
            }
            int firstAnchor = nextAnchor;
            while (nextAnchor < anchors.Count && anchors[nextAnchor].Index < end) nextAnchor++;
            if (nextAnchor > firstAnchor)
            {
                // In the gyro frame the observed gravity direction varies slowly with drift.
                // Interpolate there to retain fast body rotations between observations.
                for (int k = firstAnchor; k < nextAnchor; k++)
                {
                    var anchor = anchors[k];
                    anchors[k] = anchor with { Up = Vector3.Transform(anchor.Up, rotations[anchor.Index]) };
                }
                int right = firstAnchor;
                for (int i = begin; i < end; i++)
                {
                    while (right < nextAnchor - 1 && anchors[right].Index < i) right++;
                    var b = anchors[right];
                    var a = anchors[Math.Max(firstAnchor, right - 1)];
                    double time = scans[i].End, ta = scans[a.Index].End, tb = scans[b.Index].End;
                    float fraction = a.Index == b.Index ? 0 : (float)Math.Clamp((time - ta) / (tb - ta), 0, 1);
                    Vector3 interpolated = Vector3.Lerp(a.Up, b.Up, fraction);
                    if (interpolated.LengthSquared < .25f) continue;
                    Vector3 up = Vector3.Transform(interpolated.Normalized(), rotations[i].Inverted());
                    double transportTime = (1 - fraction) * Math.Abs(time - ta) + fraction * Math.Abs(tb - time);
                    profile._samples.Add(new(time, up, (float)transportTime * rateUncertainty, begin));
                }
            }
            begin = end;
        }
        return profile;
    }

    private static StonexGravityProfile CollectStationaryBlocks(IReadOnlyList<StonexInertialScan> scans,
        double angularResolution, List<Anchor> anchors, CancellationToken cancellation)
    {
        var detector = new StonexGyroBias(angularResolution);
        StonexBiasObservations accepted = default;
        var blocks = new List<StonexStationaryBlock>();
        for (int i = 0; i < scans.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var scan = scans[i];
            bool plausible = scan.Stationary && scan.Acceleration is { } a && Math.Abs(a.Length - 9.80665) < .3;
            var before = detector.Observations;
            detector.Observe(scan.Start, scan.End, plausible ? scan.Delta : null);
            double duration = detector.ObservationSeconds - before.Seconds;
            if (duration == 0) continue;
            // The estimator has just accepted a contiguous, gyro-quiet block.
            Vector3d integral = Vector3d.Zero;
            double seconds = 0, squared = 0;
            int first = i + 1;
            while (seconds < duration - .0001)
            {
                var sample = scans[--first];
                Vector3d force = (Vector3d)sample.Acceleration!.Value;
                double dt = sample.End - sample.Start;
                integral += force * dt;
                squared += force.LengthSquared * dt;
                seconds += dt;
            }
            // Even a constant force magnitude can conceal a changing acceleration direction.
            if (squared / seconds - (integral / seconds).LengthSquared > .2 * .2) continue;
            Vector3d angles = detector.Observations.Angles - before.Angles;
            accepted = new(accepted.Angles + angles, accepted.Seconds + duration);
            blocks.Add(new(scans[first].Start, scan.End, (Vector3)(integral / seconds), (Vector3)(angles / duration)));
            anchors.Add(new((first + i) / 2, (Vector3)integral.Normalized()));
        }
        return new StonexGravityProfile { Bias = accepted, Blocks = blocks, StopBias = StopBiasSchedule(blocks) };
    }

    /// <summary>Gyro zero-rate offset at each stop, from its contiguous blocks, by stop midpoint time.</summary>
    public IReadOnlyList<(double Time, Vector3 Rate)> StopBias { get; private init; } = [];

    /// <summary>
    /// Builds the stop schedule from the blocks whose rate agrees with the recording's median block per axis.
    /// A slow turn below the motion threshold leaves a gravity-quiet block whose rate is no zero-rate offset.
    /// </summary>
    internal static IReadOnlyList<(double Time, Vector3 Rate)> StopBiasSchedule(IReadOnlyList<StonexStationaryBlock> blocks)
    {
        const int MinimumBlocksForRejection = 5;
        const double Threshold = 3, ScaleFloor = 2e-5;
        static double Median(IEnumerable<double> values)
        {
            double[] sorted = values.Order().ToArray();
            return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
        }
        var kept = blocks.ToList();
        if (blocks.Count >= MinimumBlocksForRejection)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                double centre = Median(blocks.Select(block => (double)block.GyroRate[axis]));
                double limit = Threshold * Math.Max(ScaleFloor,
                    1.4826 * Median(blocks.Select(block => Math.Abs(block.GyroRate[axis] - centre))));
                kept.RemoveAll(block => Math.Abs(block.GyroRate[axis] - centre) > limit);
            }
        }
        var schedule = new List<(double, Vector3)>();
        for (int first = 0; first < kept.Count;)
        {
            int last = first;
            while (last + 1 < kept.Count && Math.Abs(kept[last + 1].Start - kept[last].End) < .01) last++;
            Vector3d angles = Vector3d.Zero;
            double seconds = 0;
            for (int i = first; i <= last; i++)
            {
                double duration = kept[i].End - kept[i].Start;
                angles += (Vector3d)kept[i].GyroRate * duration;
                seconds += duration;
            }
            schedule.Add(((kept[first].Start + kept[last].End) / 2, (Vector3)(angles / seconds)));
            first = last + 1;
        }
        return schedule;
    }

    /// <summary>Stop-schedule offset at a time, linear between stops and held beyond the first and last stop.</summary>
    public Vector3 BiasAt(double time)
    {
        var stops = StopBias;
        if (stops.Count == 0) return Bias.Rate;
        if (time <= stops[0].Time) return stops[0].Rate;
        if (time >= stops[^1].Time) return stops[^1].Rate;
        int right = 1;
        while (stops[right].Time < time) right++;
        var (t0, r0) = stops[right - 1];
        var (t1, r1) = stops[right];
        return Vector3.Lerp(r0, r1, (float)((time - t0) / (t1 - t0)));
    }

    public bool TryGet(double time, out Vector3 up, out int segment, out float uncertainty)
    {
        up = Vector3.Zero;
        segment = -1;
        uncertainty = 0;
        int lo = 0, hi = _samples.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (_samples[mid].Time < time) lo = mid + 1;
            else hi = mid;
        }
        if (lo == _samples.Count) return false;
        Sample right = _samples[lo];
        if (right.Time == time)
        {
            up = right.Up;
            uncertainty = right.TransportUncertainty;
        }
        else
        {
            if (lo == 0) return false;
            Sample left = _samples[lo - 1];
            if (left.Segment != right.Segment || right.Time - left.Time > .201) return false;
            float fraction = (float)((time - left.Time) / (right.Time - left.Time));
            Vector3 direction = Vector3.Lerp(left.Up, right.Up, fraction);
            if (direction.LengthSquared < .25f) return false;
            up = direction.Normalized();
            uncertainty = left.TransportUncertainty + fraction * (right.TransportUncertainty - left.TransportUncertainty);
        }
        segment = right.Segment;
        return true;
    }
}
