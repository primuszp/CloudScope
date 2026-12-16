using CloudScope.Spatial;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Refine an ICP match against planar neighbourhoods with a calibrated gyro prior.</summary>
internal static class StonexSurfaceRegistration
{
    private const int MaxProbes = 192;
    private const double VoxelVariance = StonexSlam.VoxelSize * StonexSlam.VoxelSize / 12.0;

    internal static StonexAlignment? Refine(Vector3[] scan, PointSpatialIndex map, StonexAlignment match,
        float radius, StonexRotationBound gyro, CancellationToken cancellation, out int planeCount)
    {
        planeCount = 0;
        if (gyro.Radians <= 0) return null;
        StonexPose pose = match.Pose;
        int probes = Math.Min(scan.Length, MaxProbes);
        Matrix3d rotationBlock = default, crossBlock = default, translationBlock = Matrix3d.Identity;
        Vector3d centroid = default;
        int hits = 0;
        for (int i = 0; i < probes; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            int index = (int)((2L * i + 1) * scan.Length / (2 * probes));
            Vector3 body = scan[index];
            int target = map.NearestIndex(pose.Transform(body), radius);
            if (target < 0) continue;
            centroid += (Vector3d)body;
            hits++;
            if (!TryPlane(map, target, cancellation, out var center, out var normal, out double variance)) continue;
            planeCount++;
            Vector3d arm = (Vector3d)Vector3.Transform(body, gyro.Origin);
            double error = Vector3d.Dot(center - (Vector3d)pose.Position - arm, normal);
            // Cauchy weighting limits isolated bad matches. Noisy planes carry less information.
            double weight = VoxelVariance / (VoxelVariance + variance + error * error);
            Vector3d jacobian = Vector3d.Cross(arm, normal);
            Accumulate(ref rotationBlock, Outer(jacobian, jacobian), weight);
            Accumulate(ref crossBlock, Outer(jacobian, normal), weight);
            Accumulate(ref translationBlock, Outer(normal, normal), weight);
        }
        if (hits == 0) return null;

        // Eliminate translation from the plane equations. The identity prior makes the
        // translation block invertible on a wall or floor with unconstrained tangent directions.
        Vector3 centerBody = (Vector3)(centroid / hits);
        Matrix3d invTranslation = translationBlock.Inverted();
        Matrix3d coupling = crossBlock * invTranslation;
        Matrix3d information = rotationBlock;
        Accumulate(ref information, coupling * Matrix3d.Transpose(crossBlock), -1);
        // In a principal direction with information h, the scan-matching correction
        // receives weight h / (h + gyroWeight) relative to the gyro prediction.
        double gyroWeight = VoxelVariance / (gyro.Radians * gyro.Radians);
        Quaternion observed = (pose.Orientation * gyro.Origin.Inverted()).Normalized();
        if (observed.W < 0) observed = new(-observed.Xyz, -observed.W);
        Vector3d lidarTorque = Multiply(information, 2 * (Vector3d)observed.Xyz);
        Accumulate(ref information, Matrix3d.Identity, gyroWeight);
        Vector3d spin = Multiply(information.Inverted(), lidarTorque);
        double angle = spin.Length;
        Quaternion delta = angle > 0 ? Quaternion.FromAxisAngle((Vector3)(spin / angle), (float)angle) : Quaternion.Identity;
        Quaternion orientation = gyro.Apply((delta * gyro.Origin).Normalized());
        Vector3d shift = (Vector3d)(Vector3.Transform(centerBody, pose.Orientation) - Vector3.Transform(centerBody, orientation));
        if (shift.LengthSquared > radius * radius) return null;
        StonexPose updated = new(pose.Position + (Vector3)shift, orientation);

        double squaredError = 0;
        int count = 0;
        foreach (Vector3 body in scan)
        {
            Vector3 world = updated.Transform(body);
            if (!map.TryNearest(world, radius, out var closest)) continue;
            squaredError += (world - closest).LengthSquared;
            count++;
        }
        return count == 0 ? null : new(updated, (float)count / scan.Length, (float)Math.Sqrt(squaredError / count));
    }

    internal static bool TryPlane(PointSpatialIndex map, int target, CancellationToken cancellation,
        out Vector3d center, out Vector3d normal, out double variance)
    {
        int[] neighbours = map.Nearest(target, 8, cancellation);
        Vector3d origin = (Vector3d)map[target];
        center = origin;
        normal = default;
        variance = 0;
        // Restrict support to nearby surfaces. Eight widely separated returns can span unrelated objects.
        if (neighbours.Length < 8 || ((Vector3d)map[neighbours[^1]] - origin).LengthSquared > 1) return false;
        Vector3d sum = default;
        Matrix3d scatter = default;
        foreach (int i in neighbours)
        {
            Vector3d d = (Vector3d)map[i] - origin;
            sum += d;
            Accumulate(ref scatter, Outer(d, d), 1);
        }
        const int count = 9; // Include the target at the local origin.
        Vector3d mean = sum / count;
        center += mean;
        Matrix3d covariance = default;
        Accumulate(ref covariance, scatter, 1.0 / count);
        Accumulate(ref covariance, Outer(mean, mean), -1);
        normal = SurfaceReconstruction.SmallestEigenvector(covariance.M11, covariance.M12, covariance.M13,
            covariance.M22, covariance.M23, covariance.M33);
        variance = Math.Max(0, Vector3d.Dot(normal, Multiply(covariance, normal)));
        // Resolve two independent tangents. A thin line has no unique surface normal.
        double sumTangent = covariance.Trace - variance;
        double squaredTrace = (covariance * covariance).Trace;
        double difference = Math.Sqrt(Math.Max(0, 2 * (squaredTrace - variance * variance) - sumTangent * sumTangent));
        double minorTangent = .5 * (sumTangent - difference);
        return minorTangent > Math.Max(VoxelVariance, 4 * variance) && variance <= VoxelVariance;
    }

    private static void Accumulate(ref Matrix3d matrix, Matrix3d term, double scale)
    {
        matrix.Row0 += term.Row0 * scale;
        matrix.Row1 += term.Row1 * scale;
        matrix.Row2 += term.Row2 * scale;
    }

    private static Matrix3d Outer(Vector3d a, Vector3d b) => new(a.X * b, a.Y * b, a.Z * b);
    private static Vector3d Multiply(Matrix3d a, Vector3d v) => Vector3d.TransformColumn(a, v);
}
