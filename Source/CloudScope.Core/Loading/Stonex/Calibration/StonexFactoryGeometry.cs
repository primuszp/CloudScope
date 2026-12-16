using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>
/// Experimental X200GO / XT32M2X mounting convention. No measured profile or surveyed
/// control point is read. The effective phase is for the firing-time convention in StonexScanSource.
/// </summary>
internal static class StonexFactoryGeometry
{
    internal const float AzimuthZeroDegrees = 107.55f;
    private static readonly Quaternion HeadZero = Quaternion.FromAxisAngle(Vector3.UnitZ,
        MathHelper.DegreesToRadians(AzimuthZeroDegrees));
    private static readonly Quaternion SpindleBasis = Quaternion.FromAxisAngle(Vector3.UnitX, MathF.PI / 2);
    private static readonly Quaternion BodyPitch = Quaternion.FromAxisAngle(Vector3.UnitY, MathHelper.DegreesToRadians(-15));

    internal static StonexMountCalibration Resolve(StonexDeviceCalibration device)
    {
        if (StonexPclFrame.Inspect(device) is not { } frame)
            throw new InvalidDataException("FactoryYaml requires X200GO SLAM200 calibration with sn, pcl2imuR and pcl2imuT.");
        if (frame.LaserOriginInPose.Length >= 1)
            throw new InvalidDataException("Expected X200GO pcl2imuT in metres (length below 1 m).");

        // B Ry(-15°) Rx(encoder) Rx(90°) A Rz(phase). Move the encoder
        // rotation to the left by expressing its axis in the pose frame.
        var basis = (device.RotorToBody * BodyPitch).Normalized();
        var axis = Vector3.Transform(Vector3.UnitX, basis).Normalized();
        var zero = (basis * SpindleBasis * device.LidarToRotor * HeadZero).Normalized();
        return new(new(zero, axis, frame.LaserOriginInPose), frame.RawToPose);
    }
}
