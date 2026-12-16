using System.Globalization;
using System.Text;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

public sealed record StonexColorResult(long Points, long Camera1, long Camera2, long MaskedProjections, long OutsideTrack,
    long OccludedProjections, long MultipleViews, long DistantViews)
{
    public override string ToString() =>
        $"{Points:N0} points, camera 1: {Camera1:N0}, camera 2: {Camera2:N0}, intensity only: {Points - Camera1 - Camera2:N0}. " +
        $"{MaskedProjections:N0} masked, {OccludedProjections:N0} occluded projections, {MultipleViews:N0} multi-view points, " +
        $"{DistantViews:N0} points from extended views. {OutsideTrack:N0} returns outside trajectory skipped.";
}

/// <summary>Reproject timed returns from a measured-mount reconstruction into independently timed cameras.</summary>
public static class StonexVideoColorizer
{
    public static StonexColorResult Run(string survey, string trajectory, string output, double start = 0,
        double duration = 30, IProgress<int>? progress = null, CancellationToken cancellation = default,
        bool baseline = false, bool previousFusion = false) =>
        RunCore(survey, trajectory, output, start, duration, progress, cancellation, baseline, previousFusion, null);

    internal static StonexColorResult Trial(string survey, string trajectory, string output, double start,
        double duration, double[][] lenses)
    {
        if (lenses is not [{ Length: 8 }, { Length: 8 }])
            throw new InvalidDataException("Expected one array of eight parameters per camera.");
        return RunCore(survey, trajectory, output, start, duration, null, default, false, false, lenses);
    }

    private static StonexColorResult RunCore(string survey, string trajectory, string output, double start,
        double duration, IProgress<int>? progress, CancellationToken cancellation, bool baseline, bool previousFusion,
        double[][]? lenses)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!double.IsFinite(start) || start < 0 || !double.IsFinite(duration) || duration < 0)
            throw new ArgumentOutOfRangeException(nameof(start), "Expected non-negative start and duration.");
        if (!Path.GetExtension(output).Equals(".ply", StringComparison.OrdinalIgnoreCase) || File.Exists(output))
            throw new IOException("Choose a new .ply output file.");

        var options = new StonexSlamOptions { UseMountCalibration = true, ReconstructionPacketStride = 1,
            StartSeconds = start, DurationSeconds = duration, FrameSeconds = .1 };
        var source = new StonexScanSource(survey, options);
        StonexFrameInfo.From(source, automatic: false).VerifyForVideo(trajectory);
        var track = new StonexVideoTrack(trajectory);
        using var recording = new StonexLidarRecording(StonexScanSource.FindOne(survey, ".fmlidar"));
        double origin = recording.Read(0).UnixTime;
        var correction = source.Profile?.Video ?? throw new InvalidDataException("A verified camera profile is required for video colorization.");
        var masks = StonexVideoMask.Read(survey, correction.MaskResource);
        bool extended = !baseline && !previousFusion;
        double radius = extended ? StonexFrameFusion.RescueWindow : StonexFrameFusion.Window;
        var calibration = baseline ? default : correction;
        using var left = Camera(1);
        using var right = Camera(2);
        long points = 0, skipped = 0, camera1 = 0, camera2 = 0, multi = 0, distant = 0;
        var batches = new Queue<StonexVideoBatch>();
        string temp = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new BinaryWriter(new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20)))
            {
                WriteHeader(writer, 0);
                // Include occluders at the times of the extra views but export exactly the requested returns.
                double padding = radius + StonexFrameFusion.Window;
                if (extended && start > 0) Context(Math.Max(0, start - padding), Math.Min(start, padding));
                source.Read(options, scan => Accept(scan, false), value => progress?.Report(value), cancellation, readGyro: false);
                if (extended && duration > 0) Context(start + duration, padding);
                if (batches.Count > 0) Advance(batches.Last().End + radius + .001);

                void Context(double from, double length) =>
                    source.Read(options with { StartSeconds = from, DurationSeconds = length },
                        scan => Accept(scan, true), null, cancellation, readGyro: false, allowEmptyWindow: true);

                void Accept(StonexScan scan, bool depthOnly)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Array.Sort(scan.Points, (a, b) => a.Time.CompareTo(b.Time));
                    var batch = new StonexVideoPoint[scan.Points.Length];
                    int count = 0;
                    foreach (var sample in scan.Points)
                    {
                        if (!track.TryAt(sample.Time, out var pose)) { if (!depthOnly) skipped++; continue; }
                        batch[count++] = new(pose.Transform(sample.Position), sample.Time, sample.Reflectivity);
                    }
                    if (count != 0)
                    {
                        if (count < batch.Length) Array.Resize(ref batch, count);
                        batches.Enqueue(new(batch[0].Time, batch[^1].Time, batch, depthOnly));
                    }
                    // Delay frames until all potentially occluding returns are in the window.
                    // Leave 5 ms for firing offsets at the next scan boundary.
                    Advance(scan.End - radius - .005);
                }

                void Advance(double through)
                {
                    left.Process(batches, through, cancellation);
                    right.Process(batches, through, cancellation);
                    while (batches.TryPeek(out var head) && head.End + radius <= through)
                    {
                        batches.Dequeue();
                        if (head.DepthOnly) continue;
                        foreach (ref var point in head.Points.AsSpan())
                        {
                            var color = point.Votes.Choose();
                            byte intensity = point.Intensity;
                            if (color.Camera == 1) camera1++;
                            else if (color.Camera == 2) camera2++;
                            else color = new(intensity, intensity, intensity, 0);
                            if (point.Votes.Count > 1) multi++;
                            if (point.Votes.DistantOnly) distant++;
                            writer.Write(point.World.X);
                            writer.Write(point.World.Y);
                            writer.Write(point.World.Z);
                            writer.Write(color.R);
                            writer.Write(color.G);
                            writer.Write(color.B);
                            writer.Write(intensity);
                            writer.Write((byte)(color.Camera == 0 ? 0 : 1));
                            writer.Write(color.Camera);
                            points++;
                        }
                    }
                }
                if (points == 0) throw new InvalidDataException("No returns overlap this trajectory and time window.");
                if (left.Timed + right.Timed == 0) throw new InvalidDataException("No camera exposures overlap this trajectory and time window.");
                if (points > int.MaxValue) throw new InvalidDataException("Too many vertices for OPENPLY. Export shorter time windows.");
                writer.Seek(0, SeekOrigin.Begin);
                WriteHeader(writer, points);
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temp, output);
        }
        finally { File.Delete(temp); }
        progress?.Report(100);
        return new(points, camera1, camera2, left.Masked + right.Masked, skipped, left.Occluded + right.Occluded, multi, distant);

        StonexFrameFusion Camera(byte number)
        {
            string path = StonexVideo.CameraPath(survey, number, "h265");
            if (!File.Exists(path)) throw new FileNotFoundException($"Missing camera video: {path}.");
            var model = StonexCamera.Read(source.Calibration, number).Refine(number == 1 ? calibration.Left : calibration.Right);
            if (lenses != null) model = model.TrialLens(lenses[number - 1]);
            var timeline = StonexCameraTimeline.Read(StonexVideo.CameraPath(survey, number, "ts"), origin);
            var mask = new StonexVideoMask(masks[$"corcam_{number}"], model.Width, model.Height);
            return new(number, model, timeline, mask, track, new StonexVideoDecoder(path, model.Width, model.Height, cancellation), calibration.Lag, baseline, extended);
        }
    }

    private static void WriteHeader(BinaryWriter writer, long points) =>
        writer.Write(Encoding.ASCII.GetBytes($"ply\nformat binary_little_endian 1.0\nelement vertex {points:D10}\n" +
            "property float x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\n" +
            "property uchar blue\nproperty uchar intensity\nproperty uchar color_valid\nproperty uchar camera\nend_header\n"));
}

internal sealed class StonexVideoTrack
{
    private readonly List<double> _times = [];
    private readonly List<double> _breaks = [];
    private readonly List<StonexPose> _poses = [];

    internal StonexVideoTrack(string file)
    {
        using var reader = File.OpenText(file);
        if (reader.ReadLine() != "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw")
            throw new InvalidDataException("Expected a CloudScope trajectory CSV with UTC times and quaternions.");
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split(',');
            var v = new double[8];
            if (fields.Length != 8 || fields.Where((s, i) => !double.TryParse(s, NumberStyles.Float,
                CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i]) || Math.Abs(v[i]) > float.MaxValue).Any()
                || _times.Count > 0 && v[0] <= _times[^1])
                throw new InvalidDataException($"Invalid or unordered trajectory row {_times.Count + 2}.");
            var q = new Quaternion((float)v[4], (float)v[5], (float)v[6], (float)v[7]);
            if (Math.Abs(q.LengthSquared - 1) > .02) throw new InvalidDataException($"Invalid quaternion at {v[0]}.");
            if (_times.Count > 0 && v[0] - _times[^1] > .25) _breaks.Add(v[0]);
            _times.Add(v[0]);
            _poses.Add(new(new((float)v[1], (float)v[2], (float)v[3]), q.Normalized()));
        }
        if (_times.Count < 2) throw new InvalidDataException("At least two trajectory poses are required.");
    }

    internal bool CrossesGap(double a, double b)
    {
        if (_breaks.Count == 0) return false;
        int i = _breaks.BinarySearch(Math.Min(a, b));
        int next = i >= 0 ? i + 1 : ~i;
        return next < _breaks.Count && _breaks[next] <= Math.Max(a, b);
    }

    internal bool TryAt(double time, out StonexPose pose)
    {
        int i = _times.BinarySearch(time);
        if (i >= 0) { pose = _poses[i]; return true; }
        i = ~i;
        pose = default;
        if (i == 0 || i == _times.Count || _times[i] - _times[i - 1] > .25) return false;
        pose = StonexPose.Interpolate(_poses[i - 1], _poses[i],
            (float)((time - _times[i - 1]) / (_times[i] - _times[i - 1])));
        return true;
    }
}
