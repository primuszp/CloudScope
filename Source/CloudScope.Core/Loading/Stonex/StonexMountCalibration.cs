using System.Security.Cryptography;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Empirical rigid transforms in the vendor trajectory body frame, fitted to paired X200GO returns.</summary>
internal sealed record StonexMountCalibration(Quaternion HeadAtZero, Vector3 RotorAxis, Vector3 Offset, Quaternion ImuToBody)
{
    internal static StonexMountCalibration X200Go2601217 { get; } = new(
        new Quaternion(.33390723f, -.62858212f, .62062056f, .32896899f).Normalized(),
        new Vector3(.96554003f, -.00345341f, .26023167f).Normalized(),
        new(.05630823f, -.01010981f, .10252504f),
        new Quaternion(.98918350f, -.00419304f, -.14599624f, -.01354720f).Normalized());

    public static StonexMountCalibration ForCalibrationFile(string path)
    {
        // The calibration includes the hardware serial and secondary factory parameters.
        using var stream = File.OpenRead(path);
        if (Convert.ToHexString(SHA256.HashData(stream)) != "764A22E3D883F3BB2A71C2D62D1225E7E307B45E8DD73F6F9618820CC4BA347D")
            throw new InvalidDataException("No measured mounting profile matches this slam_calib.yaml. Use Lidar or Gyro mode.");
        return X200Go2601217;
    }

    public Vector3 Project(Vector3 headPoint, float encoderAngle) =>
        Vector3.Transform(Vector3.Transform(headPoint, HeadAtZero), Quaternion.FromAxisAngle(RotorAxis, encoderAngle)) + Offset;

    public Quaternion BodyDelta(Quaterniond raw)
    {
        var delta = new Quaternion((float)raw.X, (float)raw.Y, (float)raw.Z, (float)raw.W);
        return (ImuToBody * delta * ImuToBody.Inverted()).Normalized();
    }
}
