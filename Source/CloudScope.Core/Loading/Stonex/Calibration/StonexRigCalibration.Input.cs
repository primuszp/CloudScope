using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Short strips of timestamped raw returns with independently preintegrated IMU motion.</summary>
internal static partial class StonexRigCalibration
{
    internal const double ClockLimit = .04;
    private const int Padding = 50;
    private const int SamplesPerScan = 200;
    private const double Margin = Padding * Step;
    internal const int Scans = 16;
    internal const double Duration = .2 * Scans;
    private const double Step = .001;
    internal readonly record struct Knot(Quaterniond Rotation, Vector3d Rate, Vector3d Position, Vector3d Velocity);
    internal readonly record struct Hit(double Time, Vector3d Point);

    internal sealed class Strip(Hit[] hits, Knot[] knots, Vector3d velocity, Vector3d gravity)
    {
        internal readonly Hit[] Hits = hits;
        internal Vector3d Velocity, Gravity;

        internal void Reset()
        {
            Velocity = velocity;
            Gravity = gravity;
        }

        internal Knot At(double t)
        {
            double index = (t + Margin) / Step;
            int k = (int)index;
            double f = index - k;
            var a = knots[k];
            var b = knots[k + 1];
            return new(Quaterniond.Slerp(a.Rotation, b.Rotation, f), Vector3d.Lerp(a.Rate, b.Rate, f),
                Vector3d.Lerp(a.Position, b.Position, f), Vector3d.Lerp(a.Velocity, b.Velocity, f));
        }
    }

    private static List<Strip> Read(string directory, double origin, StonexRotorFit rotor,
        double[] times, StonexPose[] poses, Vector3d bias, Quaterniond initial, CancellationToken token)
    {
        // Keep disjoint intervals, including padding for both signs of the clock correction.
        var candidates = new List<(int Start, StonexPose Relative, double Score)>();
        for (int i = 0; i + Scans < times.Length; i += Scans + 1)
        {
            if (Math.Abs(times[i+Scans] - times[i] - Duration) > .0001) continue;
            var rel = poses[i+Scans].RelativeTo(poses[i]);
            double variation = 0;
            for (int j = i + 1; j <= i + Scans; j++)
                variation += poses[j].RelativeTo(poses[j-1]).Orientation.Xyz.Length;
            if (variation > .005) candidates.Add((i, rel, variation));
        }

        using var imu = StonexGyroRecording.Open(directory, origin, readAcceleration: true);
        var strips = new List<Strip>();
        var options = new StonexSlamOptions { AutomaticFit = rotor, DurationSeconds = Duration, ReconstructionPacketStride = 11 };
        var source = new StonexScanSource(directory, options);
        foreach (var c in candidates.OrderByDescending(c => c.Score).Take(36).OrderBy(c => c.Start))
        {
            token.ThrowIfCancellationRequested();
            double start = times[c.Start];
            var knots = new Knot[Scans * SamplesPerScan + 2 * Padding + 1];
            Quaterniond q = Quaterniond.Identity;
            Vector3d p = default, v = default;
            bool valid = true;
            for (int j = 1; j < knots.Length; j++)
            {
                double from = start - Margin + Step * (j-1), to = start - Margin + Step * j;
                if (imu.Integrate(from, to, token, out var a) is not { } rotation || a == null)
                {
                    valid = false;
                    break;
                }
                var delta = (rotation * new Quaterniond(-bias * (.5 * Step), 1)).Normalized();
                var next = (q * delta).Normalized();
                var force = Vector3d.Transform((Vector3d)a.Value, Quaterniond.Slerp(q, next, .5));
                p += (v + .5 * Step * force) * Step;
                v += force * Step;
                q = next;
                knots[j] = new(q, delta.Xyz * (2 / Step), p, v);
            }
            if (!valid) continue;
            knots[0] = new(Quaterniond.Identity, knots[1].Rate, default, default);
            var hits = new List<Hit>();
            source.Read(options with { StartSeconds = start - origin }, scan =>
            {
                foreach (var point in scan.Points)
                {
                    double t = point.Time - start;
                    if (t >= 0 && t <= Duration && point.Position.LengthSquared is >= 2.25f and <= 900)
                        hits.Add(new(t, point.Position));
                }
            }, null, token, readGyro: false);
            if (hits.Count < 4000) continue;
            // The mean specific force includes real braking and centripetal acceleration.
            // Estimate the gravity term from the bow of the LiDAR path relative to its chord.
            // Pose errors only affect initialization. The subsequent surface fit frees both terms.
            var align = initial * knots[Padding].Rotation * initial.Inverted();
            var velocity = Vector3d.Transform((Vector3d)c.Relative.Position, align) / Duration;
            var rawStart = knots[Padding].Position;
            var rawChord = (knots[Padding + Scans * SamplesPerScan].Position - rawStart) / Duration;
            Vector3d gravity = default;
            double weight = 0;
            for (int j = 1; j < Scans; j++)
            {
                double t = .2 * j;
                var rel = poses[c.Start+j].RelativeTo(poses[c.Start]);
                var displacement = Vector3d.Transform((Vector3d)rel.Position, align) - t * velocity;
                var integrated = knots[Padding + j * SamplesPerScan].Position - rawStart - t * rawChord;
                double k = .5 * t * (t - Duration);
                gravity += k * (displacement - Vector3d.Transform(integrated, initial));
                weight += k*k;
            }
            gravity /= weight;
            if (gravity.Length is < 8 or > 12) continue;
            strips.Add(new(hits.ToArray(), knots, velocity, gravity));
        }
        return strips;
    }
}
