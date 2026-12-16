using System.Text.Json;
using System.Text.Json.Serialization;
using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexDeviceCalibration;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexVideoCalibration(Vector3d Left, Vector3d Right, double Lag, string? MaskResource);

/// <summary>Device-specific observations, independent of algorithm selection.</summary>
internal sealed record StonexDeviceProfile(string Serial, StonexMountCalibration Mount, StonexVideoCalibration? Video, bool BuiltIn)
{
    internal const string LocalFile = "cloudscope-calibration.json";
    internal string? AutoAlignment { get; private init; }
    internal bool HasLeverArm { get; private init; }
    internal bool HasClock { get; private init; }
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, WriteIndented = true, RespectRequiredConstructorParameters = true
    };

    private sealed record CameraData(double[] LeftRotationRadians, double[] RightRotationRadians,
        double ExposureLagSeconds, string? MaskResource = null);
    private sealed record Data(int Version, string Serial, string CalibrationSha256, double[] HeadAtZero,
        double[] RotorAxis, double[] OffsetMeters, double[] ImuToBody, CameraData? Video = null,
        string? AutoAlignment = null, string? BeamSha256 = null,
        double? ImuOffsetSeconds = null, bool LeverArmEstimated = false);
    private static readonly Lazy<Data[]> Embedded = new(() =>
    {
        var assembly = typeof(StonexDeviceProfile).Assembly;
        return assembly.GetManifestResourceNames()
            .Where(s => s.StartsWith("Stonex.", StringComparison.Ordinal) && s.EndsWith(".profile.json", StringComparison.Ordinal))
            .Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                return Read(stream);
            }).ToArray();
    });

    internal static StonexDeviceProfile? Find(StonexDeviceCalibration device)
    {
        string file = Path.Combine(device.DirectoryPath, LocalFile);
        if (File.Exists(file))
        {
            using var stream = File.OpenRead(file);
            return Resolve(Read(stream), device, false);
        }
        var preset = Embedded.Value.SingleOrDefault(p => p.CalibrationSha256 == device.Hash && p.Serial == device.Serial);
        return preset == null ? null : Resolve(preset, device, true);
    }

    internal static StonexDeviceProfile Require(StonexDeviceCalibration device) =>
        Find(device) ?? throw new InvalidDataException(
            $"No measured mounting profile matches this slam_calib.yaml. Use Auto, Lidar or Gyro, or supply {LocalFile}.");

    internal static StonexMountCalibration MountFor(string survey) => Require(new(survey)).Mount;

    internal static IEnumerable<StonexDeviceProfile> Registered => Embedded.Value.Select(data => Parse(data, true));

    private static Data Read(Stream stream)
    {
        try
        {
            return JsonSerializer.Deserialize<Data>(stream, Json) ?? throw new InvalidDataException("Empty mounting profile.");
        }
        catch (JsonException ex) { throw new InvalidDataException($"Malformed mounting profile: {ex.Message}", ex); }
    }

    internal static void VerifyIdentity(int version, string? serial, string? hash, StonexDeviceCalibration device)
    {
        if (version != 1 || string.IsNullOrWhiteSpace(serial) || serial != device.Serial ||
            !device.Hash.Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Profile version, serial or SHA-256 does not match slam_calib.yaml.");
    }

    private static StonexDeviceProfile Resolve(Data data, StonexDeviceCalibration device, bool builtIn)
    {
        VerifyIdentity(data.Version, data.Serial, data.CalibrationSha256, device);
        if (data.AutoAlignment != null && (data.Video != null || data.BeamSha256 != StonexRotorCalibration.BeamHash(device.DirectoryPath)))
            throw new InvalidDataException("An automatic IMU profile cannot supply camera calibration or use different beam angles.");
        return Parse(data, builtIn);
    }

    internal static void WriteAlignment(string directory, StonexRotorFit rotor, StonexImuAlignment result)
    {
        if (result.Check != null)
        {
            using var diagnostics = File.Open(Path.Combine(directory, "cloudscope-rig-check.json"), FileMode.CreateNew);
            JsonSerializer.Serialize(diagnostics, result.Check, Json);
        }
        if (result.ImuToLocal is not { } imu) return;
        var q = rotor.Geometry.HeadAtZero;
        var arm = result.Offset ?? Vector3.Zero;
        var data = new Data(1, rotor.Serial, rotor.CalibrationSha256, [q.X, q.Y, q.Z, q.W], [0, -1, 0],
            [arm.X, arm.Y, arm.Z], [imu.X, imu.Y, imu.Z, imu.W], AutoAlignment: result.Report, BeamSha256: rotor.BeamSha256,
            ImuOffsetSeconds: result.Clock, LeverArmEstimated: result.Offset.HasValue);
        using var stream = File.Open(Path.Combine(directory, LocalFile), FileMode.CreateNew);
        JsonSerializer.Serialize(stream, data, Json);
    }

    private static StonexDeviceProfile Parse(Data data, bool builtIn)
    {
        var head = UnitRotation(data.HeadAtZero, "headAtZero");
        var axis = Vector(data.RotorAxis, "rotorAxis");
        var offset = Vector(data.OffsetMeters, "offsetMeters");
        if (Math.Abs(axis.LengthSquared - 1) > .02 || offset.Length > 10)
            throw new InvalidDataException("Expected a unit rotor axis and a sensor offset in metres.");
        double clock = data.ImuOffsetSeconds ?? 0;
        if (!double.IsFinite(clock) || Math.Abs(clock) > StonexRigCalibration.ClockLimit ||
            data.AutoAlignment != null && (!data.LeverArmEstimated && offset != Vector3.Zero ||
                data.LeverArmEstimated && (!data.ImuOffsetSeconds.HasValue || offset.Length >= 1)))
            throw new InvalidDataException("Invalid IMU offset or inconsistent automatic lever arm.");
        var mount = new StonexMountCalibration(new(head, axis.Normalized(), offset), UnitRotation(data.ImuToBody, "imuToBody"), clock);
        StonexVideoCalibration? video = null;
        if (data.Video is { } v)
        {
            if (!builtIn && v.MaskResource != null)
                throw new InvalidDataException("A local calibration must use its own COLOR_CAM/vehicle-mask.json.");
            if (!double.IsFinite(v.ExposureLagSeconds) || Math.Abs(v.ExposureLagSeconds) > 1)
                throw new InvalidDataException("Invalid exposure lag in seconds.");
            video = new(Rotation(v.LeftRotationRadians), Rotation(v.RightRotationRadians), v.ExposureLagSeconds, v.MaskResource);
        }
        return new(data.Serial, mount, video, builtIn)
        {
            AutoAlignment = data.AutoAlignment, HasLeverArm = data.AutoAlignment == null || data.LeverArmEstimated,
            HasClock = data.ImuOffsetSeconds.HasValue
        };

        static Vector3d Rotation(double[]? a)
        {
            if (a is not { Length: 3 } || a.Any(x => !double.IsFinite(x) || Math.Abs(x) > Math.PI))
                throw new InvalidDataException("Expected a camera rotation vector in radians.");
            return new(a[0], a[1], a[2]);
        }
    }
}
