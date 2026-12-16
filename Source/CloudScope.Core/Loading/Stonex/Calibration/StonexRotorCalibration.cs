using System.Text.Json;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Observable head-to-encoder geometry only. Static data cannot determine IMU or camera extrinsics.</summary>
public sealed record StonexRotorFit(int Version, string Serial, string CalibrationSha256, string? BeamSha256,
    double StartSeconds, double YawDegrees, double TiltDegrees, double CheckYawDegrees, double CheckTiltDegrees,
    int FitReturns, int CheckReturns, int CheckVoxelsNominal, int CheckVoxelsFitted, double SweepOverlap, bool GyroChecked)
{
    public bool PlaneRefined { get; init; }
    internal StonexRotorGeometry Geometry => new(
        (Quaternion.FromAxisAngle(Vector3.UnitX, (float)(TiltDegrees * Math.PI / 180)) *
         Quaternion.FromAxisAngle(Vector3.UnitZ, (float)(YawDegrees * Math.PI / 180))).Normalized(),
        -Vector3.UnitY, Vector3.Zero);

    public override string ToString() => FormattableString.Invariant(
        $"Auto LiDAR ({Serial}): yaw {YawDegrees:F3}°, tilt {TiltDegrees:F3}°, second sweep {CheckYawDegrees:F3}°/{CheckTiltDegrees:F3}°, overlap {SweepOverlap:P1}, gyro check {GyroChecked}. Local frame only.");

    internal void Write(string file)
    {
        using var stream = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, this, StonexDeviceProfile.Json);
    }
}

public static class StonexRotorCalibration
{
    public const string FileName = "cloudscope-rotor.json";
    private const double SweepSeconds = 1.6;
    private const int MinSamples = 16000;
    private const int MaxSamples = 96000;
    private const double Rad = Math.PI / 180;
    private const double YawLimit = 75;
    private const double TiltLimit = 10;

    internal static string? BeamHash(string directory)
    {
        string file = Path.Combine(directory, "lidar_angles.csv");
        return File.Exists(file) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))) : null;
    }

    internal static StonexRotorFit Resolve(string directory, CancellationToken token)
    {
        string path = Path.Combine(directory, FileName);
        if (!File.Exists(path)) return Estimate(directory, null, token);
        return Read(new StonexDeviceCalibration(directory));
    }

    internal static StonexRotorFit Read(StonexDeviceCalibration device)
    {
        string directory = device.DirectoryPath;
        using var stream = File.OpenRead(Path.Combine(directory, FileName));
        StonexRotorFit fit;
        try
        {
            fit = JsonSerializer.Deserialize<StonexRotorFit>(stream, StonexDeviceProfile.Json)
                ?? throw new InvalidDataException("Empty rotor calibration.");
        }
        catch (JsonException ex) { throw new InvalidDataException($"Malformed rotor calibration: {ex.Message}", ex); }
        StonexDeviceProfile.VerifyIdentity(fit.Version, fit.Serial, fit.CalibrationSha256, device);
        if (fit.BeamSha256 != BeamHash(directory)) throw new InvalidDataException("Rotor calibration uses different beam corrections.");
        Check(fit);
        return fit;
    }

    public static StonexRotorFit Save(string directory, string output, double? start = null, CancellationToken token = default)
    {
        if (!Path.GetExtension(output).Equals(".json", StringComparison.OrdinalIgnoreCase) || File.Exists(output))
            throw new IOException("Choose a new JSON file for the rotor calibration.");
        var fit = Estimate(directory, start, token);
        token.ThrowIfCancellationRequested();
        string temp = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            fit.Write(temp);
            File.Move(temp, output);
        }
        finally { File.Delete(temp); }
        return fit;
    }

    internal static StonexRotorFit Estimate(string directory, double? start, CancellationToken token)
    {
        if (start.HasValue && (!double.IsFinite(start.Value) || start < 0))
            throw new ArgumentOutOfRangeException(nameof(start));
        var device = new StonexDeviceCalibration(directory);
        if (string.IsNullOrWhiteSpace(device.Serial))
            throw new InvalidDataException("A hardware serial is required to bind an automatic rotor calibration.");
        using var file = new StonexLidarRecording(StonexScanSource.FindOne(directory, ".fmlidar"));
        double origin = file.Read(0).UnixTime, duration = file.Read(file.Count - 1).UnixTime - origin;
        bool gyro = Directory.EnumerateFiles(directory, "*.fmimr").Any();
        using var imu = gyro ? StonexGyroRecording.Open(directory, origin) : null;
        string? reason = null;
        // Seek a quiet interval, without using a previously measured mount or a reference trajectory.
        double[] candidates = start.HasValue ? [start.Value] : duration < 4.2 ? [0] : [1, 5, 10, 20, 40, 80];
        foreach (double from in candidates)
        {
            token.ThrowIfCancellationRequested();
            if (from + 2 * SweepSeconds > duration) break;
            if (imu != null && !Quiet(imu, origin + from, token))
            {
                reason = "The IMU indicates movement or incomplete time coverage.";
                continue;
            }
            var a = new Reservoir(41);
            var b = new Reservoir(97);
            var options = new StonexSlamOptions { StartSeconds = from, DurationSeconds = 2 * SweepSeconds,
                ReconstructionPacketStride = 1 };
            var source = new StonexScanSource(directory, options)
            {
                HeadSampleObserver = (time, point, angle) =>
                {
                    if (point.LengthSquared is >= 2.25f and <= 900f)
                        (time < origin + from + SweepSeconds ? a : b).Add(new(point, angle));
                }
            };
            source.Read(options, _ => { }, null, token, readGyro: false);
            if (!a.Complete || !b.Complete)
            {
                reason = "Not enough returns or rotor coverage in both sweeps.";
                continue;
            }
            try { return Fit(device, from, a.Points, b.Points, gyro, token); }
            catch (InvalidDataException ex) { reason = ex.Message; }
        }
        throw new InvalidDataException($"No reliable stationary rotor calibration. {reason} Supply a stationary 3.2 s interval or select Lidar.");
    }

    private static bool Quiet(StonexGyroRecording gyro, double from, CancellationToken token)
    {
        for (int i = 0; i < 16; i++)
        {
            var q = gyro.Integrate(from + i * .2, from + (i + 1) * .2, token);
            if (q == null || q.Value.Xyz.Length > .002) return false;
        }
        return true;
    }

    internal readonly record struct HeadReturn(Vector3 Head, float Cos, float Sin)
    {
        public HeadReturn(Vector3 head, float angle) : this(head, MathF.Cos(angle), MathF.Sin(angle)) { }
    }

    private sealed class Reservoir(int seed)
    {
        internal readonly List<HeadReturn> Points = new(MaxSamples);
        private readonly Random _random = new(seed);
        private readonly HashSet<int> _sectors = [];
        private int _count;
        internal bool Complete => Points.Count >= MinSamples && _sectors.Count >= 14;
        internal void Add(HeadReturn point)
        {
            _sectors.Add((int)Math.Floor(Math.Atan2(point.Sin, point.Cos) * 8 / Math.PI) & 15);
            _count++;
            if (Points.Count < MaxSamples) Points.Add(point);
            else
            {
                int index = _random.Next(_count);
                if (index < MaxSamples) Points[index] = point;
            }
        }
    }

    internal static StonexRotorFit Fit(StonexDeviceCalibration device, double from, List<HeadReturn> a,
        List<HeadReturn> b, bool gyro, CancellationToken token)
    {
        var occupied = new HashSet<long>(MaxSamples);
        (double Yaw, double Tilt) Search(List<HeadReturn> points)
        {
            // Coarse full search followed by progressively finer neighborhoods.
            double yaw = 0, tilt = 0;
            foreach (var level in new[] { (15, 2, 5.0, .30, 24000), (5, 5, 1.0, .18, 48000),
                (5, 5, .2, .12, MaxSamples), (5, 5, .04, .08, MaxSamples) })
            {
                var (nx, ny, step, size, limit) = level;
                double centerX = yaw, centerY = tilt;
                int best = int.MaxValue;
                for (int x = -nx; x <= nx; x++)
                for (int y = -ny; y <= ny; y++)
                {
                    double u = centerX + x * step, v = centerY + y * step;
                    if (Math.Abs(u) > YawLimit || Math.Abs(v) > TiltLimit) continue;
                    token.ThrowIfCancellationRequested();
                    int score = Count(points, u, v, size, limit, occupied);
                    if (score < best) (best, yaw, tilt) = (score, u, v);
                }
            }
            return (yaw, tilt);
        }

        var initial = Search(a);
        var second = Search(b);
        int nominal = Count(b, 0, 0, .12, MaxSamples, occupied);
        StonexRotorFit? coarse = null;
        try { coarse = Evaluate(initial, second); }
        catch (InvalidDataException) { /* A grid boundary may produce conflicting estimates on flat surfaces. */ }

        try
        {
            var refined = Evaluate(StonexRotorPlanes.Refine(a, initial.Yaw, initial.Tilt, token),
                StonexRotorPlanes.Refine(b, second.Yaw, second.Tilt, token)) with { PlaneRefined = true };
            // More consistent angles alone do not justify a less compact or less repeatable scan.
            return coarse == null || refined.SweepOverlap > coarse.SweepOverlap &&
                refined.CheckVoxelsFitted <= coarse.CheckVoxelsFitted ? refined : coarse;
        }
        catch (InvalidDataException) when (coarse != null) { return coarse; }

        StonexRotorFit Evaluate((double Yaw, double Tilt) fit, (double Yaw, double Tilt) validation)
        {
            int aligned = Count(b, fit.Yaw, fit.Tilt, .12, MaxSamples, occupied);
            var check = new HashSet<long>(occupied);
            // A featureless or symmetric scene can give a repeatable, but unobservable, axis.
            foreach (var (dy, dt) in new[] { (-2, 0), (2, 0), (0, -2), (0, 2) })
            {
                token.ThrowIfCancellationRequested();
                if (Count(b, fit.Yaw + dy, fit.Tilt + dt, .12, MaxSamples, occupied) < aligned * 1.01)
                    throw new InvalidDataException("The second sweep does not resolve both rotor angles.");
            }
            int first = Count(a, fit.Yaw, fit.Tilt, .12, MaxSamples, occupied);
            check.IntersectWith(occupied);
            double overlap = 2.0 * check.Count / Math.Max(1, first + aligned);
            var result = new StonexRotorFit(1, device.Serial!, device.Hash, BeamHash(device.DirectoryPath), from,
                fit.Yaw, fit.Tilt, validation.Yaw, validation.Tilt, a.Count, b.Count, nominal, aligned, overlap, gyro);
            Check(result);
            return result;
        }
    }

    // Rx(tilt) Rz(yaw) maps the spinning head axis to -Y. A single global rotation and the
    // lever arm remain unobservable at rest. The calibration never assigns them IMU semantics.
    private static int Count(List<HeadReturn> points, double yaw, double tilt, double voxel, int limit, HashSet<long> bins)
    {
        bins.Clear();
        var (sz, cz) = Math.SinCos(yaw * Rad);
        var (sx, cx) = Math.SinCos(tilt * Rad);
        double scale = 1 / voxel;
        int n = Math.Min(limit, points.Count);
        for (int i = 0; i < n; i++)
        {
            var p = points[i];
            var v = p.Head;
            double x = cz * v.X - sz * v.Y, y = sz * v.X + cz * v.Y;
            double z = sx * y + cx * v.Z;
            int a = (int)Math.Floor((p.Cos * x - p.Sin * z) * scale);
            int b = (int)Math.Floor((cx * y - sx * v.Z) * scale);
            int c = (int)Math.Floor((p.Sin * x + p.Cos * z) * scale);
            bins.Add(((long)(a + 1024) << 22) | ((long)(b + 1024) << 11) | (uint)(c + 1024));
        }
        return bins.Count;
    }

    internal static void Check(StonexRotorFit fit)
    {
        if (fit.FitReturns < MinSamples || fit.CheckReturns < MinSamples || fit.CheckVoxelsFitted <= 0 ||
            fit.CheckVoxelsNominal <= 0 || fit.CheckVoxelsFitted > fit.CheckReturns || fit.CheckVoxelsNominal > fit.CheckReturns ||
            !double.IsFinite(fit.StartSeconds) || fit.StartSeconds < 0 ||
            !double.IsFinite(fit.SweepOverlap) || fit.SweepOverlap is < .2 or > 1 ||
            !(Math.Abs(fit.YawDegrees) < YawLimit && Math.Abs(fit.TiltDegrees) < TiltLimit) ||
            !(Math.Abs(fit.YawDegrees - fit.CheckYawDegrees) <= .25 && Math.Abs(fit.TiltDegrees - fit.CheckTiltDegrees) <= .25) ||
            fit.CheckVoxelsFitted > fit.CheckVoxelsNominal * 1.02)
            throw new InvalidDataException($"Insufficient static geometry or incompatible sweeps. {fit}");
    }
}
