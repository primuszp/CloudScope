using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Use the calibrated gyro for twist about a fixed platform's measured travel axis.</summary>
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
            Vector3 step = Vector3.Transform(poses[i].Position - previous.Position, previous.Orientation.Inverted());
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

    public static int Refine(StonexPose[] poses, IReadOnlyList<Quaternion?> gyroSteps, CancellationToken cancellation)
    {
        if (gyroSteps.Count != poses.Length) throw new ArgumentException("Expected one gyro entry per scan.");
        if (!gyroSteps.Any(step => step.HasValue) || TravelAxis(poses, cancellation) is not { } axis) return 0;
        Vector3d direction = (Vector3d)axis;
        StonexPose previous = poses[0];
        Quaterniond q = ToDouble(previous.Orientation);
        Vector3d position = (Vector3d)previous.Position;
        int refined = 0;
        for (int i = 1; i < poses.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            StonexPose current = poses[i];
            Quaterniond inverse = ToDouble(previous.Orientation).Inverted();
            Quaterniond step = inverse * ToDouble(current.Orientation);
            position += Vector3d.Transform((Vector3d)current.Position - (Vector3d)previous.Position, q * inverse);
            if (gyroSteps[i] is { } measured)
            {
                // residual = swing * twist in the scan-end body frame. Keep the LiDAR
                // swing, which determines the travel direction, and the gyro's axial roll.
                Quaterniond gyro = ToDouble(measured);
                Quaterniond residual = (gyro.Inverted() * step).Normalized();
                var twist = new Quaterniond(direction * Vector3d.Dot(residual.Xyz, direction), residual.W);
                if (twist.LengthSquared > 1e-12)
                {
                    step = step * twist.Normalized().Inverted();
                    refined++;
                }
            }
            q = (q * step).Normalized();
            poses[i] = new((Vector3)position, new Quaternion((Vector3)q.Xyz, (float)q.W));
            previous = current;
        }
        return refined;

        static Quaterniond ToDouble(Quaternion value) => new Quaterniond((Vector3d)value.Xyz, value.W).Normalized();
    }
}
