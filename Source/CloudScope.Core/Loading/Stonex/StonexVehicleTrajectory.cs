using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexVehicleGyroStep(Quaternion Rotation, double Seconds);

/// <summary>Refine roll about the travel axis and optionally weight heading by the measured body rotation rate.</summary>
internal static class StonexVehicleTrajectory
{
    private static Vector3? TravelAxis(IReadOnlyList<StonexPose> poses, CancellationToken cancellation)
    {
        // Unit directions allow reverse driving and give fast straight sections no extra weight.
        Vector3d rowX = default, rowY = default, rowZ = default;
        int votes = 0;
        for (int i = 1; i < poses.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var previous = poses[i - 1];
            var midpoint = Quaternion.Slerp(previous.Orientation, poses[i].Orientation, .5f);
            Vector3 step = Vector3.Transform(poses[i].Position - previous.Position, midpoint.Inverted());
            if (step.LengthSquared < StonexSlam.VoxelSize * StonexSlam.VoxelSize) continue;
            Vector3d d = ((Vector3d)step).Normalized();
            rowX += d * d.X;
            rowY += d * d.Y;
            rowZ += d * d.Z;
            votes++;
        }
        if (votes < 25) return null;
        Vector3d axis = rowX.X >= rowY.Y && rowX.X >= rowZ.Z ? Vector3d.UnitX :
            rowY.Y >= rowZ.Z ? Vector3d.UnitY : Vector3d.UnitZ;
        for (int i = 0; i < 12; i++) axis = Multiply(axis).Normalized();
        // Require at least 95% of squared directional support along one body axis.
        return Vector3d.Dot(axis, Multiply(axis)) >= .95 * votes ? (Vector3)axis : null;

        Vector3d Multiply(Vector3d v) => new(Vector3d.Dot(rowX, v), Vector3d.Dot(rowY, v), Vector3d.Dot(rowZ, v));
    }

    public static int Refine(StonexPose[] poses, IReadOnlyList<StonexVehicleGyroStep?> gyroSteps,
        CancellationToken cancellation, Vector3d? bodyUp = null, bool halveIcpCorrection = false)
    {
        if (gyroSteps.Count != poses.Length) throw new ArgumentException("Expected one gyro entry per scan.");
        if (!gyroSteps.Any(step => step.HasValue) || TravelAxis(poses, cancellation) is not { } axis) return 0;
        Vector3d direction = (Vector3d)axis;
        // Only adjust heading in the plane orthogonal to roll. Keep the projected
        // length so a poorly separated heading axis has correspondingly less effect.
        Vector3d heading = bodyUp is { } up ? up - direction * Vector3d.Dot(up, direction) : Vector3d.Zero;
        StonexPose previous = poses[0];
        Quaterniond q = ToDouble(previous.Orientation);
        Vector3d position = (Vector3d)previous.Position;
        int refined = 0;
        for (int i = 1; i < poses.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            StonexPose current = poses[i];
            Quaterniond inverse = ToDouble(previous.Orientation).Inverted();
            Quaterniond step = (inverse * ToDouble(current.Orientation)).Normalized();
            var originalHalf = HalfStep(step);
            if (gyroSteps[i] is { } measured)
            {
                // Express the innovation at the gyro midpoint. Reversing both measured
                // rotations negates the residual rotation vector in the same body axes.
                Quaterniond rotation = ToDouble(measured.Rotation);
                Quaterniond halfGyro = HalfStep(rotation);
                Quaterniond back = halfGyro.Inverted();
                Quaterniond residual = ShortArc((back * step * back).Normalized());
                Vector3d transverse = residual.Xyz - direction * Vector3d.Dot(residual.Xyz, direction);
                if (bodyUp.HasValue)
                {
                    // At the motion detector's resolved angular rate, gyro and ICP
                    // each contribute half the heading correction for orthogonal axes.
                    double angle = 2 * Math.Atan2(rotation.Xyz.Length, Math.Abs(rotation.W));
                    double reference = StonexSlam.ResolvedAngularRate * measured.Seconds;
                    double weight = angle * angle / (angle * angle + reference * reference);
                    transverse -= heading * (weight * Vector3d.Dot(transverse, heading));
                }
                double sine = residual.Xyz.Length, length = transverse.Length;
                Quaterniond correction = length > 1e-12
                    ? Quaterniond.FromAxisAngle(transverse / length, 2 * Math.Atan2(sine, residual.W) * length / sine)
                    : Quaterniond.Identity;
                if (halveIcpCorrection) correction = HalfStep(correction);
                step = (halfGyro * correction * halfGyro).Normalized();
                refined++;
            }
            Quaterniond transform = q * HalfStep(step) * originalHalf.Inverted() * inverse;
            position += Vector3d.Transform((Vector3d)current.Position - (Vector3d)previous.Position, transform);
            q = (q * step).Normalized();
            poses[i] = new((Vector3)position, new Quaternion((Vector3)q.Xyz, (float)q.W));
            previous = current;
        }
        return refined;

        static Quaterniond ToDouble(Quaternion value) => new Quaterniond((Vector3d)value.Xyz, value.W).Normalized();
    }

    private static Quaterniond ShortArc(Quaterniond q) => q.W < 0 ? new(-q.Xyz, -q.W) : q;

    private static Quaterniond HalfStep(Quaterniond q)
    {
        q = ShortArc(q);
        return new Quaterniond(q.Xyz, 1 + q.W).Normalized();
    }
}
