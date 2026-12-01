using System.Globalization;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexSample(Vector3 Position, byte Reflectivity, double Time);
internal sealed record StonexScan(double Start, double End, StonexSample[] Points, Quaterniond? GyroDelta)
{
    public float? GyroAngle => GyroDelta is { } q ? (float)(2 * Math.Atan2(q.Xyz.Length, Math.Abs(q.W))) : null;
    public StonexScanRotations? Rotations { get; init; }
    public Vector3? BodyAcceleration { get; init; }
    public StonexSample[]? MotionPoints { get; init; }
}

internal sealed class StonexScanSource
{
    internal const float MaximumRange = 60;
    private const float RadiansPerDegree = MathF.PI / 180;
    private readonly string _lidarPath;
    private readonly string _encoderPath;
    private readonly Quaternion _lidarToRotor;
    private readonly Quaternion _rotorToBody;
    private readonly Vector3 _rotorAxis;
    private readonly float _phase;
    internal StonexMountCalibration? Mount { get; }
    private readonly double _clockOffset;
    private readonly (float Sin, float Cos)[] _elevation = new (float, float)[StonexLidarPacket.Channels];
    private readonly float[] _azimuthCorrection = new float[StonexLidarPacket.Channels];
    private readonly float[] _firingDelay = new float[StonexLidarPacket.Channels];

    /// <summary>Diagnostic hook: firing time, unprojected head point and rotor angle of every accepted return.</summary>
    internal Action<double, Vector3, float>? HeadSampleObserver { get; init; }

    public StonexScanSource(string directory, StonexSlamOptions options)
    {
        _lidarPath = FindOne(directory, ".fmlidar");
        _encoderPath = FindOne(directory, ".fmraster");
        var calibration = File.ReadLines(Path.Combine(directory, "slam_calib.yaml"))
            .Select(line => line.Trim().Split(':', 2)).Where(fields => fields.Length == 2).ToLookup(fields => fields[0]);
        if (calibration["deviceType"].SingleOrDefault()?[1].Trim() != "SLAM200")
            throw new InvalidDataException("Expected SLAM200 device calibration in slam_calib.yaml.");
        _lidarToRotor = QuaternionFrom("lidar2rasterR");
        _rotorToBody = QuaternionFrom("raster2bodyR");
        _rotorAxis = options.Axis switch
        {
            StonexRotorAxis.X => Vector3.UnitX,
            StonexRotorAxis.Y => Vector3.UnitY,
            StonexRotorAxis.Z => Vector3.UnitZ,
            _ => throw new ArgumentOutOfRangeException(nameof(options))
        } * (options.ReverseRotor ? -1 : 1);
        _phase = options.PhaseDegrees * RadiansPerDegree;
        if (options.UseMountCalibration || options.UseTimedDeskew || options.UsesSurveyCalibration)
            Mount = StonexMountCalibration.ForCalibrationFile(Path.Combine(directory, "slam_calib.yaml"));
        _clockOffset = options.EncoderOffsetSeconds;

        for (int i = 0; i < _elevation.Length; i++)
        {
            _elevation[i] = MathF.SinCos((19.5f - 1.3f * i) * RadiansPerDegree);
            _firingDelay[i] = (6 + 2.888f * (i % 16)) * 1e-6f;
        }
        string angleFile = Path.Combine(directory, "lidar_angles.csv");
        if (File.Exists(angleFile)) LoadBeamAngles(angleFile);

        Quaternion QuaternionFrom(string field)
        {
            string? value = calibration[field].SingleOrDefault()?[1].Trim();
            if (value is not ['[', .., ']'])
                throw new InvalidDataException($"Missing quaternion '{field}' in Stonex calibration.");
            string[] parts = value[1..^1].Split(',');
            var numbers = new float[4];
            if (parts.Length != numbers.Length || parts.Where((part, i) =>
                !float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) ||
                !float.IsFinite(numbers[i])).Any())
                throw new InvalidDataException($"Malformed quaternion '{field}' in Stonex calibration.");
            var result = new Quaternion(numbers[0], numbers[1], numbers[2], numbers[3]);
            if (MathF.Abs(result.LengthSquared - 1) > 0.02f)
                throw new InvalidDataException($"Quaternion '{field}' in Stonex calibration is not a unit rotation.");
            return result.Normalized();
        }
    }

    public void Read(StonexSlamOptions options, Action<StonexScan> accept, Action<int>? progress, CancellationToken cancellation,
        bool readAcceleration = false, bool readGyro = true)
    {
        using var lidar = new StonexLidarRecording(_lidarPath);
        double scanSeconds = readAcceleration ? .2 : options.FrameSeconds;
        if (!double.IsFinite(scanSeconds) || scanSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(options.FrameSeconds));
        double origin = lidar.Read(0).UnixTime;
        using var gyro = readGyro && options.ReadGyro ? StonexGyroRecording.Open(Path.GetDirectoryName(_lidarPath)!, origin, readAcceleration) : null;
        using var encoder = new StonexEncoderRecording(_encoderPath, origin);
        double from = Math.Max(origin + options.StartSeconds, encoder.Read(0).Time - _clockOffset + 0.001);
        double until = Math.Min(lidar.Read(lidar.Count - 1).UnixTime, encoder.Read(encoder.Count - 1).Time - _clockOffset - 0.001);
        if (options.DurationSeconds > 0) until = Math.Min(until, origin + options.StartSeconds + options.DurationSeconds);
        if (until - from < scanSeconds)
            throw new InvalidDataException("The requested interval does not contain overlapping LiDAR and rotor data.");

        var timeline = ReadEncoderWindow(encoder, from + _clockOffset - 0.001, until + _clockOffset + 0.001, cancellation);
        int segment = 0;
        long first = lidar.FindAtOrAfter(from), last = lidar.FindAtOrAfter(until);
        // Keep the whole-survey IMU calibration independent of replay sampling.
        int packetSpacing = options.UseTimedDeskew ? 5 : 10;
        if (!readAcceleration && options.ReconstructionPacketStride is int stride) packetSpacing = stride;
        ArgumentOutOfRangeException.ThrowIfLessThan(packetSpacing, 1);
        var points = new List<StonexSample>();
        // All motion checks use the same packet lattice, even when the map is denser.
        List<StonexSample>? motionPoints = packetSpacing < 10 && 10 % packetSpacing == 0 ? [] : null;
        double frameStart = from;
        long frameIndex = 0;
        double previousTime = from - 0.001;
        uint previousSequence = 0;
        for (long i = first; i < last; i++)
        {
            if ((i & 4095) == 0)
            {
                cancellation.ThrowIfCancellationRequested();
                progress?.Invoke((int)(80.0 * (i - first) / (last - first)));
            }
            StonexLidarPacket packet = lidar.Read(i);
            double time = packet.UnixTime;
            if (time < previousTime || time - previousTime > 0.25 ||
                i != first && time == previousTime && packet.Sequence == previousSequence)
                throw new InvalidDataException($"Missing or disordered LiDAR packets at {time - origin:0.000} seconds.");
            previousTime = time;
            previousSequence = packet.Sequence;
            if (time >= frameStart + scanSeconds)
            {
                Publish(frameStart + scanSeconds);
                frameIndex = Math.Max(frameIndex + 1, (long)Math.Floor((time - from) / scanSeconds));
                frameStart = from + frameIndex * scanSeconds;
            }
            if ((i - first) % packetSpacing == 0)
                AddPacket(packet, time, (i - first) % 10 == 0 ? motionPoints : null);
        }
        Publish(until);
        progress?.Invoke(80);

        void Publish(double frameEnd)
        {
            if (points.Count >= 100)
            {
                Quaterniond? rotation;
                StonexScanRotations? rotations = null;
                Vector3? acceleration = null;
                if ((options.UseTimedDeskew || options.UseSurfaceFusion && !readAcceleration) && Mount != null && gyro != null)
                    rotations = StonexScanRotations.Read(gyro, Mount, frameStart, frameEnd, cancellation, out rotation);
                else
                    rotation = gyro?.Integrate(frameStart, frameEnd, cancellation, out acceleration);
                accept(new StonexScan(frameStart, frameEnd, points.ToArray(), rotation)
                {
                    Rotations = rotations,
                    MotionPoints = motionPoints?.ToArray(),
                    BodyAcceleration = acceleration is { } a ? Vector3.Transform(a, Mount!.ImuToBody) : null
                });
            }
            points.Clear();
            motionPoints?.Clear();
        }

        void AddPacket(StonexLidarPacket packet, double time, List<StonexSample>? detectorSamples)
        {
            int echoes = packet.Echoes;
            for (int block = 0; block < StonexLidarPacket.Blocks; block += echoes)
            {
                float azimuth = packet.AzimuthHundredths(block) * (RadiansPerDegree / 100);
                for (int channel = 0; channel < StonexLidarPacket.Channels; channel++)
                {
                    int strongest = block;
                    for (int echo = block + 1; echo < block + echoes; echo++)
                        if (packet.DistanceMillimetres(echo, channel) != 0 &&
                            (packet.DistanceMillimetres(strongest, channel) == 0 ||
                             packet.Reflectivity(echo, channel) > packet.Reflectivity(strongest, channel)))
                            strongest = echo;
                    float distance = packet.DistanceMillimetres(strongest, channel) * 0.001f;
                    if (distance is < 0.5f or > MaximumRange) continue;
                    double firingOffset = packet.FiringOffsetSeconds(block, channel);
                    float azimuthAtFiring = azimuth + _azimuthCorrection[channel] +
                        packet.MotorRpm * (2 * MathF.PI / 60) * _firingDelay[channel];
                    var (sin, cos) = MathF.SinCos(azimuthAtFiring);
                    var local = new Vector3(sin * _elevation[channel].Cos, cos * _elevation[channel].Cos, _elevation[channel].Sin) * distance;
                    double encoderTime = time + firingOffset + _clockOffset;
                    while (segment + 2 < timeline.Count && timeline[segment + 1].Time < encoderTime) segment++;
                    while (segment > 0 && timeline[segment].Time > encoderTime) segment--;
                    float angle = (float)timeline[segment].AngleAt(timeline[segment + 1], encoderTime, encoder.TicksPerTurn);
                    HeadSampleObserver?.Invoke(time + firingOffset, local, angle);
                    var sample = new StonexSample(Project(local, angle), packet.Reflectivity(strongest, channel), time + firingOffset);
                    points.Add(sample);
                    detectorSamples?.Add(sample);
                }
            }
        }
    }

    private Vector3 Project(Vector3 headPoint, float encoderAngle)
    {
        if (Mount != null) return Mount.Project(headPoint, encoderAngle);
        Vector3 rotorPoint = Vector3.Transform(headPoint, _lidarToRotor);
        var rotation = Quaternion.FromAxisAngle(_rotorAxis, encoderAngle + _phase);
        return Vector3.Transform(Vector3.Transform(rotorPoint, rotation), _rotorToBody);
    }

    private void LoadBeamAngles(string path)
    {
        var seen = new HashSet<int>();
        foreach (string line in File.ReadLines(path).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] parts = line.Split(',');
            if (parts.Length < 3 ||
                !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int channel) ||
                channel < 1 || channel > _elevation.Length || !seen.Add(channel) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float elevation) ||
                !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float azimuth) ||
                !float.IsFinite(elevation) || MathF.Abs(elevation) > 90 || !float.IsFinite(azimuth) || MathF.Abs(azimuth) > 180)
                throw new InvalidDataException("Invalid Hesai beam-angle row in lidar_angles.csv.");
            _elevation[channel - 1] = MathF.SinCos(elevation * RadiansPerDegree);
            _azimuthCorrection[channel - 1] = azimuth * RadiansPerDegree;
        }
        if (seen.Count != _elevation.Length)
            throw new InvalidDataException("lidar_angles.csv must specify an elevation and azimuth offset for all 32 channels.");
    }

    private static List<EncoderSample> ReadEncoderWindow(StonexEncoderRecording encoder, double start, double end,
        CancellationToken cancellation)
    {
        long first = Math.Max(0, encoder.FindAtOrAfter(start) - 1);
        long last = Math.Min(encoder.Count - 1, encoder.FindAtOrAfter(end));
        var result = new List<EncoderSample>();
        for (long i = first; i <= last; i++)
        {
            if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            EncoderSample value = encoder.Read(i);
            if (result.Count > 0 && value.Time <= result[^1].Time)
                throw new InvalidDataException("The rotor encoder timestamps are not strictly increasing.");
            result.Add(value);
        }
        return result;
    }

    private static string FindOne(string directory, string extension)
    {
        string[] files = Directory.EnumerateFiles(directory)
            .Where(path => Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase)).ToArray();
        return files.Length == 1 ? files[0] : throw new InvalidDataException(
            $"The raw project must contain exactly one {extension} file. Found {files.Length}.");
    }
}
