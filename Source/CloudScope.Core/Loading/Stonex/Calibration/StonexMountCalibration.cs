using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Head to local frame, encoder rotation about a unit axis, then translation in metres.</summary>
internal sealed record StonexRotorGeometry(Quaternion HeadAtZero, Vector3 RotorAxis, Vector3 Offset)
{
    internal Vector3 Project(Vector3 headPoint, float encoderAngle) =>
        Vector3.Transform(Vector3.Transform(headPoint, HeadAtZero), Quaternion.FromAxisAngle(RotorAxis, encoderAngle)) + Offset;
}

internal sealed record StonexMountCalibration(StonexRotorGeometry Geometry, Quaternion ImuToBody, double ImuOffsetSeconds = 0)
{
    public Vector3 Project(Vector3 headPoint, float encoderAngle) => Geometry.Project(headPoint, encoderAngle);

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
