using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>One snapshot of the observed SLAM200 scalar and inline-array YAML fields.</summary>
internal sealed class StonexDeviceCalibration
{
    private readonly Dictionary<string, string> _fields = new(StringComparer.Ordinal);
    internal string DirectoryPath { get; }
    internal string Hash { get; }
    internal string? Serial => _fields.GetValueOrDefault("sn")?.Trim('"', '\'');
    internal Quaternion LidarToRotor { get; }
    internal Quaternion RotorToBody { get; }
    // Keep the original fields. StonexPclFrame interprets them only for the observed X200GO convention.
    internal Quaternion? PclToImu { get; }
    internal Vector3? PclToImuTranslation { get; }

    internal StonexDeviceCalibration(string directory)
    {
        DirectoryPath = directory;
        byte[] bytes = File.ReadAllBytes(Path.Combine(directory, "slam_calib.yaml"));
        Hash = Convert.ToHexString(SHA256.HashData(bytes));
        using var reader = new StringReader(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        while (reader.ReadLine() is { } line)
        {
            int colon = line.IndexOf(':');
            if (colon < 1) continue;
            string key = line[..colon].Trim();
            if (key is not ("deviceType" or "sn" or "lidar2rasterR" or "raster2bodyR" or "pcl2imuR" or "pcl2imuT") &&
                !key.StartsWith("camera_instrinsic_parameters_", StringComparison.Ordinal) &&
                !key.StartsWith("T_imu2", StringComparison.Ordinal)) continue;
            if (!_fields.TryAdd(key, line[(colon + 1)..].Split('#', 2)[0].Trim()))
                throw new InvalidDataException($"Ambiguous calibration field '{key}'.");
        }
        if (_fields.GetValueOrDefault("deviceType")?.Trim('"', '\'') != "SLAM200")
            throw new InvalidDataException("Expected SLAM200 device calibration in slam_calib.yaml.");
        LidarToRotor = Rotation("lidar2rasterR");
        RotorToBody = Rotation("raster2bodyR");
        if (_fields.ContainsKey("pcl2imuR")) PclToImu = Rotation("pcl2imuR");
        if (_fields.ContainsKey("pcl2imuT")) PclToImuTranslation = Vector(Numbers("pcl2imuT", 3), "pcl2imuT");
    }

    private Quaternion Rotation(string field) => UnitRotation(Numbers(field, 4), field);

    internal double[] Numbers(string field, int count)
    {
        if (!_fields.TryGetValue(field, out string? value) || value is not ['[', .., ']'])
            throw new InvalidDataException($"Missing calibration array '{field}'.");
        string[] fields = value[1..^1].Split(',');
        var result = new double[count];
        if (fields.Length != count || fields.Where((s, i) => !double.TryParse(s, NumberStyles.Float,
            CultureInfo.InvariantCulture, out result[i]) || !double.IsFinite(result[i])).Any())
            throw new InvalidDataException($"Malformed calibration array '{field}'.");
        return result;
    }

    internal static Quaternion UnitRotation(double[]? a, string key)
    {
        if (a is not { Length: 4 } || a.Any(x => !double.IsFinite(x)))
            throw new InvalidDataException($"Expected an XYZW quaternion in '{key}'.");
        var q = new Quaternion((float)a[0], (float)a[1], (float)a[2], (float)a[3]);
        if (MathF.Abs(q.LengthSquared - 1) > .02f)
            throw new InvalidDataException($"Quaternion '{key}' is not a unit rotation.");
        return q.Normalized();
    }

    internal static Vector3 Vector(double[]? a, string key)
    {
        if (a is not { Length: 3 } || a.Any(x => !float.IsFinite((float)x)))
            throw new InvalidDataException($"Expected three finite coordinates in '{key}'.");
        return new((float)a[0], (float)a[1], (float)a[2]);
    }
}
