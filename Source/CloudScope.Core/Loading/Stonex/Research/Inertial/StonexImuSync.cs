using System.Runtime.InteropServices;
using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexSubmaps;

namespace CloudScope.Loading.Stonex;

/// <summary>Estimate the IMU time shift that minimizes scatter within short LiDAR
/// surface patches. Use exactly the same returns for all three candidate shifts.</summary>
internal sealed class StonexImuSync
{
    internal const double Probe = .010;
    private readonly StonexPose[] poses;
    private readonly double[] times;
    private readonly StonexIntraScan early, middle, late;
    private struct Triple { public Samples Early, Centre, Late; }
    private readonly Dictionary<(int, int, int), Triple> cells = [];
    private readonly Vector3d[] scores = new Vector3d[8];
    private readonly int[] counts = new int[8];
    private int group = -1, interval, scanNumber;

    internal StonexImuSync(string survey, StonexPose[] poses, double[] times,
        IReadOnlyList<StonexStationaryBlock> stops, CancellationToken token)
    {
        this.poses = poses;
        this.times = times;
        middle = StonexIntraScan.Read(survey, poses, times, stops, 0, token);
        early = StonexIntraScan.Read(survey, poses, times, stops, -Probe, token);
        late = StonexIntraScan.Read(survey, poses, times, stops, Probe, token);
    }

    internal void Observe(StonexScan scan, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (scan.End < times[0] || scan.Start > times[^1]) return;
        int second = (int)Math.Floor(scan.Start - times[0] + .00001);
        if (second < 0 || second % 4 != 0) return;
        if (second != group)
        {
            Flush();
            group = second;
        }
        scanNumber++;
        while (interval < times.Length - 2 && times[interval + 1] < scan.Start) interval++;
        int n = Math.Min(scan.Points.Length, MaxPoints);
        for (int k = 0; k < n; k += 2)
        {
            var sample = scan.Points[SampleIndex(k, scan.Points.Length)];
            if (!(sample.Time >= times[0] && sample.Time <= times[^1]) ||
                !(sample.Position.LengthSquared is >= 4 and <= 900)) continue;
            int i = interval;
            while (i < times.Length - 2 && times[i + 1] < sample.Time) i++;
            if (poses[i].Position == poses[i + 1].Position) continue;
            double f = Math.Clamp((sample.Time - times[i]) / (times[i + 1] - times[i]), 0, 1);
            // Work in the same relative frame for all probes, avoiding float roundoff
            // when adding millimetre corrections several kilometres from the origin.
            var a = poses[i] with { Position = Vector3.Zero };
            var b = poses[i + 1] with { Position = poses[i + 1].Position - poses[i].Position };
            Vector3d Point(StonexIntraScan motion) => (Vector3d)poses[i].Position +
                (Vector3d)motion.At(a, b, i, f).Transform(sample.Position);
            var p = Point(middle);
            var key = ((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z));
            ref var cell = ref CollectionsMarshal.GetValueRefOrAddDefault(cells, key, out _);
            cell.Centre.Add(p, scanNumber, 0);
            cell.Early.Add(Point(early), scanNumber, 0);
            cell.Late.Add(Point(late), scanNumber, 0);
        }
    }

    private void Flush()
    {
        if (group < 0) return;
        // Alternate sampled seconds between two disjoint folds, retaining the
        // four time quarters for the coverage check.
        int j = Math.Min(3, (int)(4 * group / (times[^1] - times[0]))) + (group / 4 % 2) * 4;
        foreach (var t in cells.Values)
        {
            if (!t.Centre.TryFit(false, out var c) || !t.Early.TryFit(false, out var a) || !t.Late.TryFit(false, out var b))
                continue;
            static double Cost(Plane plane) => Math.Log(1 + plane.Variance / .0001);
            scores[j] += new Vector3d(Cost(a), Cost(c), Cost(b));
            counts[j]++;
        }
        cells.Clear();
    }

    internal static double Estimate(Vector3d total, int count)
    {
        if (count < 100) return double.NaN;
        double curvature = total.X - 2 * total.Y + total.Z;
        if (!(curvature / count > .001)) return double.NaN;
        return (.5 * Probe) * (total.X - total.Z) / curvature;
    }

    internal static double Select(double first, double second, double pooled)
    {
        // Only resolve whole IMU sample periods. Do not extrapolate beyond the probes.
        if (!(first * second > 0 && Math.Abs(first - second) <= .002 &&
            Math.Abs(first) <= Probe && Math.Abs(second) <= Probe && Math.Abs(pooled) <= Probe)) return 0;
        return Math.Round(pooled * 1000) * .001;
    }

    internal StonexIntraScan Finish(string survey, IReadOnlyList<StonexStationaryBlock> stops, CancellationToken token)
    {
        Flush();
        Vector3d a = default, b = default;
        for (int i = 0; i < 4; i++)
        {
            a += scores[i];
            b += scores[i + 4];
        }
        int na = counts.Take(4).Sum(), nb = counts.Skip(4).Sum();
        double first = Estimate(a, na), second = Estimate(b, nb);
        int covered = Enumerable.Range(0, 4).Count(i => counts[i] > 0 && counts[i + 4] > 0);
        double offset = covered >= 3 ? Select(first, second, Estimate(a + b, na + nb)) : 0;
        var result = offset == 0 ? middle : StonexIntraScan.Read(survey, poses, times, stops, offset, token);
        result.ClockReport = FormattableString.Invariant(
            $"IMU delay probes: {na} and {nb} patches, {first * 1000:F2} and {second * 1000:F2} ms. IMU time = LiDAR time + {offset * 1000:F0} ms, {result.Covered} moving intervals integrated.");
        return result;
    }
}
