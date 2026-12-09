using System.Security.Cryptography;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Empirical rigid transforms in the vendor trajectory body frame, fitted to paired X200GO returns.</summary>
internal sealed record StonexMountCalibration(Quaternion HeadAtZero, Vector3 RotorAxis, Vector3 Offset, Quaternion ImuToBody)
{
    // Head, rotor axis and offset refined by point-to-plane fitting of every return at three
    // verified stops (84, 298 and 466 s) to the vendor LAS. A fit on the first stop alone
    // reduced the held-out median residual from 12.4 to 9.4 mm and from 10.0 to 7.3 mm.
    internal static StonexMountCalibration X200Go2601217 { get; } = new(
        new Quaternion(.33210925f, -.63000216f, .61975238f, .32970853f).Normalized(),
        new Vector3(.96527386f, -.00593144f, .26117274f).Normalized(),
        new(.06062923f, -.00118092f, .10515433f),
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

    // The same change of axes in double precision, for batch integration over a whole recording.
    public Quaterniond BodyDeltaPrecise(Quaterniond raw)
    {
        var mount = new Quaterniond(ImuToBody.X, ImuToBody.Y, ImuToBody.Z, ImuToBody.W).Normalized();
        return (mount * raw.Normalized() * mount.Inverted()).Normalized();
    }
}
