using System.Runtime.CompilerServices;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct VideoColor(byte R, byte G, byte B, byte Camera)
{
    public int Difference(VideoColor other) =>
        Math.Abs(R - other.R) + Math.Abs(G - other.G) + Math.Abs(B - other.B);
}

/// <summary>Keep at most five well-centered, close-in-time observations. Return a real camera sample.</summary>
internal struct StonexColorVotes
{
    private const int Capacity = 5;
    [InlineArray(Capacity)]
    private struct Samples { private (float Cost, VideoColor Value) _first; }
    private Samples _best;
    public int Count { get; private set; }
    public bool DistantOnly { get; private set; }

    internal void Offer(float cost, VideoColor color, bool distant = false)
    {
        // A wider search can recover a masked direction. Never displace a valid local view.
        if (Count > 0 && !DistantOnly && distant) return;
        if (DistantOnly && !distant) Count = 0;
        DistantOnly = distant;
        int i = Count;
        if (i == Capacity && cost >= _best[i - 1].Cost) return;
        while (i > 0 && cost < _best[i - 1].Cost)
        {
            if (i < Capacity) _best[i] = _best[i - 1];
            i--;
        }
        _best[i] = (cost, color);
        Count = Math.Min(Count + 1, Capacity);
    }

    internal VideoColor Choose()
    {
        if (Count == 0) return default;
        // RGB medoid suppresses transient occluders and avoids averaging across a sharp edge.
        int best = 0, least = int.MaxValue;
        for (int i = 0; i < Count; i++)
        {
            int sum = 0;
            for (int j = 0; j < Count; j++) sum += _best[i].Value.Difference(_best[j].Value);
            if (sum < least) (best, least) = (i, sum);
        }
        return _best[best].Value;
    }
}

internal struct StonexVideoPoint(Vector3 world, double time, byte intensity)
{
    internal readonly Vector3 World = world;
    internal readonly double Time = time;
    internal readonly byte Intensity = intensity;
    internal StonexColorVotes Votes;
    // Scratch projection reused after each frame's visibility pass.
    internal int Pixel;
    internal float Depth;
    internal float Angle;
}

internal sealed record StonexVideoBatch(double Start, double End, StonexVideoPoint[] Points, bool DepthOnly = false);

/// <summary>Frame-centric projection with a spherical depth buffer and a bounded window of LiDAR returns.</summary>
internal sealed class StonexFrameFusion(byte number, StonexCamera model, StonexCameraTimeline clock, StonexVideoMask mask,
    StonexVideoTrack track, IStonexVideoFrames decoder, double lag, bool baseline = false, bool extended = false) : IDisposable
{
    internal const double Window = .45;
    internal const double RescueWindow = 3;
    private const int Cell = 6;
    private readonly int _columns = (model.Width + Cell - 1) / Cell;
    private readonly float[] _depth = new float[((model.Width + Cell - 1) / Cell) * ((model.Height + Cell - 1) / Cell)];
    private readonly float[] _local = new float[((model.Width + Cell - 1) / Cell) * ((model.Height + Cell - 1) / Cell)];
    private int _next;
    public long Masked { get; private set; }
    public long Occluded { get; private set; }
    public long Timed { get; private set; }

    internal void Process(Queue<StonexVideoBatch> batches, double through, CancellationToken token)
    {
        if (batches.Count == 0) return;
        while (_next < clock.Times.Length && clock.Times[_next] + lag <= through)
        {
            int frame = _next++;
            double radius = baseline ? .040 : extended && frame % 4 == 0 ? RescueWindow : Window;
            double exposure = clock.Times[frame] + lag;
            if (exposure < batches.Peek().Start - radius || !clock.IsUnique(frame) ||
                !track.TryAt(exposure, out var pose)) continue;
            if (!batches.Any(b => !b.DepthOnly && b.End >= exposure - radius && b.Start <= exposure + radius)) continue;
            token.ThrowIfCancellationRequested();
            var inverse = pose.Orientation.Inverted();
            bool visible = false;
            Array.Fill(_depth, float.PositiveInfinity);
            Array.Fill(_local, float.PositiveInfinity);
            foreach (var batch in batches)
            {
                if (batch.End < exposure - radius || batch.Start > exposure + radius) continue;
                if (batch.DepthOnly && (batch.End < exposure - Window || batch.Start > exposure + Window)) continue;
                token.ThrowIfCancellationRequested();
                foreach (ref var point in batch.Points.AsSpan())
                {
                    point.Pixel = -1;
                    double age = Math.Abs(exposure - point.Time);
                    if (age > (batch.DepthOnly ? Window : radius) || baseline &&
                        (point.Votes.Count != 0 || clock.Nearest(point.Time) != frame)) continue;
                    if (extended && track.CrossesGap(exposure, point.Time)) continue;
                    if (!batch.DepthOnly) Timed++;
                    var body = Vector3.Transform(point.World - pose.Position, inverse);
                    int pixel = model.Pixel(body, out point.Depth, out point.Angle);
                    if (pixel < 0) continue;
                    if (mask.Excludes(pixel)) { if (!batch.DepthOnly) Masked++; continue; }
                    point.Pixel = pixel;
                    int cell = CellIndex(pixel);
                    _depth[cell] = Math.Min(_depth[cell], point.Depth);
                    if (age <= Window) _local[cell] = Math.Min(_local[cell], point.Depth);
                    if (!batch.DepthOnly) visible = true;
                }
            }
            if (!visible) continue;
            var rgb = decoder.Frame(frame);
            foreach (var batch in batches)
            {
                if (batch.DepthOnly || batch.End < exposure - radius || batch.Start > exposure + radius) continue;
                foreach (ref var point in batch.Points.AsSpan())
                {
                    if (point.Pixel < 0) continue;
                    bool distant = Math.Abs(point.Time - exposure) > Window;
                    float front = (distant ? _depth : _local)[CellIndex(point.Pixel)];
                    // Range tolerance allows nearby points on a sloped or noisy foreground surface.
                    if (!baseline && point.Depth > front * 1.025f + .20f) { Occluded++; continue; }
                    int offset = 3 * point.Pixel;
                    float cost = (float)(Math.Abs(point.Time - exposure) / Window) + .25f * point.Angle * point.Angle;
                    point.Votes.Offer(cost, new(rgb[offset], rgb[offset + 1], rgb[offset + 2], number), distant);
                }
            }
        }
    }

    private int CellIndex(int pixel) => pixel / model.Width / Cell * _columns + pixel % model.Width / Cell;
    public void Dispose() => decoder.Dispose();
}
