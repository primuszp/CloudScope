using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>
/// Experimental X200GO/I2000 convention measured with SlamCoreV1. The pose frame has
/// point-cloud axes and the IMU origin. This does not resolve encoder zero or head geometry.
/// </summary>
internal readonly record struct StonexPclFrame(Quaternion PclToImu, Vector3 LaserOriginInPose)
{
    // Active rotations of column vectors. The rightmost rotation acts first.
    private static readonly Quaternion RawToImu = (Quaternion.FromAxisAngle(Vector3.UnitY,
        MathHelper.DegreesToRadians(16.5f)) * new Quaternion(Vector3.UnitX, 0)).Normalized();

    internal Quaternion RawToPose => (PclToImu.Inverted() * RawToImu).Normalized();
    internal Vector3 LaserOriginInRaw => Vector3.Transform(LaserOriginInPose, RawToPose.Inverted());
    internal Vector3 PointInImu(Vector3 pcl) => Vector3.Transform(pcl + LaserOriginInPose, PclToImu);
    internal Vector3 PointInPcl(Vector3 imu) => Vector3.Transform(imu, PclToImu.Inverted()) - LaserOriginInPose;

    internal static StonexPclFrame? Inspect(StonexDeviceCalibration device) =>
        device.Serial?.StartsWith("X200GO", StringComparison.Ordinal) == true &&
        device.PclToImu is { } q && device.PclToImuTranslation is { } t
            ? new(q, t) : null;

    internal string Describe()
    {
        var p = LaserOriginInPose * 1000;
        var r = LaserOriginInRaw * 1000;
        return FormattableString.Invariant(
            $"Experimental X200GO/I2000 YAML convention, IMU to laser (mm): pose axes [{p.X:F2}, {p.Y:F2}, {p.Z:F2}], raw IMU axes [{r.X:F2}, {r.Y:F2}, {r.Z:F2}], length {p.Length:F2}.");
    }
}
