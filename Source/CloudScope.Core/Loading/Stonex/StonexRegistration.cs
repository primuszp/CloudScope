using CloudScope.Spatial;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexPose(Vector3 Position, Quaternion Orientation)
{
    public static StonexPose Identity => new(Vector3.Zero, Quaternion.Identity);
    public Vector3 Transform(Vector3 local) => Position + Vector3.Transform(local, Orientation);
    public StonexPose Then(StonexPose local) => new(Transform(local.Position), (Orientation * local.Orientation).Normalized());
    public StonexPose RelativeTo(StonexPose origin)
    {
        Quaternion inverse = origin.Orientation.Inverted();
        return new(Vector3.Transform(Position - origin.Position, inverse), (inverse * Orientation).Normalized());
    }

    public static StonexPose Interpolate(StonexPose a, StonexPose b, float fraction) =>
        new(Vector3.Lerp(a.Position, b.Position, fraction), Quaternion.Slerp(a.Orientation, b.Orientation, fraction));
}

internal readonly record struct StonexAlignment(StonexPose Pose, float Overlap, float Rms);

internal readonly record struct StonexRotationBound(Quaternion Origin, float Radians)
{
    public Vector3? BodyUp { get; init; }
    public Vector3 LocalUp { get; init; }
    public float TransportUncertainty { get; init; }

    public Quaternion Apply(Quaternion candidate)
    {
        Quaternion estimate = ClampToGyro(candidate);
        if (BodyUp is not { } up) return estimate;
        Vector3 predicted = Vector3.Transform(up, estimate);
        Vector3 axis = Vector3.Cross(predicted, LocalUp);
        float sine = axis.Length;
        float angle = MathF.Atan2(sine, Vector3.Dot(predicted, LocalUp));
        // One stationary-geometry voxel at the motion detector's working range.
        float tiltTolerance = StonexSlam.StationaryAngularResolution + TransportUncertainty;
        if (angle <= tiltTolerance || sine < 1e-6f) return estimate;
        var tilt = Quaternion.FromAxisAngle(axis / sine, angle - tiltTolerance);
        return ClampToGyro((tilt * estimate).Normalized());
    }

    private Quaternion ClampToGyro(Quaternion candidate)
    {
        Quaternion relative = (Origin.Inverted() * candidate).Normalized();
        if (relative.W < 0) relative = new(-relative.Xyz, -relative.W);
        float angle = 2 * MathF.Atan2(relative.Xyz.Length, relative.W);
        if (angle <= Radians) return candidate;
        if (Radians == 0) return Origin;
        return (Origin * Quaternion.FromAxisAngle(relative.Xyz.Normalized(), Radians)).Normalized();
    }
}

internal static class StonexRegistration
{
    public static StonexAlignment Align(Vector3[] scan, PointSpatialIndex map, StonexPose initial, float radius,
        CancellationToken cancellation, StonexRotationBound? bound = null, bool parallelSearch = false)
    {
        StonexPose pose = initial with { Orientation = bound?.Apply(initial.Orientation) ?? initial.Orientation };
        double kernelScaleSquared = .16 * radius * radius;
        double inlierLimit = radius;
        Span<int> histogram = stackalloc int[32];
        // Search the immutable map in parallel, then reduce in original scan order.
        int workers = Math.Min(Environment.ProcessorCount, 8);
        int[]? indices = parallelSearch && workers > 1 && scan.Length >= 1024 ? new int[scan.Length] : null;
        var parallel = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
        const int maxUpdates = 16;
        for (int iteration = 0; ; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            histogram.Clear();
            var matches = new WeightedMatches();
            double squaredError = 0;
            int count = 0, inliers = 0;
            if (indices != null)
            {
                var current = pose;
                Parallel.For(0, workers, parallel, k =>
                {
                    for (int i = k * scan.Length / workers; i < (k + 1) * scan.Length / workers; i++)
                        indices[i] = map.NearestIndex(current.Transform(scan[i]), radius);
                });
            }
            for (int i = 0; i < scan.Length; i++)
            {
                Vector3 rotated = Vector3.Transform(scan[i], pose.Orientation);
                Vector3 world = rotated + pose.Position;
                int index = indices?[i] ?? map.NearestIndex(world, radius);
                if (index < 0) continue;
                Vector3 closest = map[index];
                Vector3 residual = closest - world;
                double distanceSquared = residual.LengthSquared;
                count++;
                squaredError += distanceSquared;
                double distance = Math.Sqrt(distanceSquared);
                int bin = (int)(distance * histogram.Length / radius);
                histogram[Math.Min(bin, histogram.Length - 1)]++;
                if (distance > inlierLimit) continue;
                inliers++;
                matches.Add(rotated, closest - pose.Position, residual, 1 / (1 + distanceSquared / kernelScaleSquared));
            }

            if (inliers < 20) return new(initial, 0, float.PositiveInfinity);
            var score = new StonexAlignment(pose, (float)count / scan.Length, (float)Math.Sqrt(squaredError / count));
            if (!matches.TryUpdate(pose, bound, out var next, out float rotationStep))
                return new(initial, 0, float.PositiveInfinity);
            if (iteration == maxUpdates) return score;
            double nextLimit = ResidualFence(histogram, count, radius);
            if (nextLimit == inlierLimit && (next.Position - pose.Position).LengthSquared < 1e-8f &&
                rotationStep < 1e-4f) return score;
            inlierLimit = nextLimit;
            pose = next;
        }
    }

    private static double ResidualFence(ReadOnlySpan<int> histogram, int count, float radius)
    {
        int lower = 0, cumulative = histogram[0];
        while (4L * cumulative < count) cumulative += histogram[++lower];
        int upper = lower;
        while (4L * cumulative < 3L * count) cumulative += histogram[++upper];
        // Use the upper quartile plus 1.5 interquartile ranges. Keep the top
        // edge of the bin and some capture range for changing correspondences.
        return radius * Math.Clamp((upper + 1 + 1.5 * (upper - lower)) / histogram.Length, .25, 1);
    }

    // Eliminate translation from the weighted normal equations. The remaining
    // 3-by-3 system solves for rotation about the matched points' centroid.
    private struct WeightedMatches
    {
        private double _weight;
        private Scatter _source, _target;
        private Vector3d _residualSum, _crossSum;

        public void Add(Vector3 point, Vector3 target, Vector3 residual, double weight)
        {
            var p = (Vector3d)point;
            var r = (Vector3d)residual;
            _weight += weight;
            _source.Add(p, weight);
            _target.Add((Vector3d)target, weight);
            _residualSum += weight * r;
            _crossSum += Vector3d.Cross(weight * p, r);
        }

        public readonly bool TryUpdate(StonexPose pose, StonexRotationBound? bound, out StonexPose next, out float angle)
        {
            next = pose;
            angle = 0;
            if (!_source.TryInertia(_weight, out Vector3d center, out Matrix3d inertia) ||
                !_target.TryInertia(_weight, out _, out _)) return false;
            Vector3d torque = _crossSum - Vector3d.Cross(center, _residualSum);
            Vector3 spin = (Vector3)Vector3d.TransformRow(torque, inertia.Inverted());
            float proposedAngle = spin.Length;
            Quaternion delta = proposedAngle > 0 ? Quaternion.FromAxisAngle(spin / proposedAngle, proposedAngle) : Quaternion.Identity;
            Quaternion rotation = (delta * pose.Orientation).Normalized();
            rotation = bound?.Apply(rotation) ?? rotation;
            Quaternion applied = (rotation * pose.Orientation.Inverted()).Normalized();
            angle = 2 * MathF.Atan2(applied.Xyz.Length, MathF.Abs(applied.W));
            // Recompute the translation for the rotation actually permitted by the IMU.
            Vector3 centroid = (Vector3)center;
            Vector3 shift = (Vector3)(_residualSum / _weight) + (centroid - Vector3.Transform(centroid, applied));
            next = new(pose.Position + shift, rotation);
            return true;
        }
    }

    private struct Scatter
    {
        private Vector3d _sum;
        private double _xx, _yy, _zz, _xy, _xz, _yz;

        public void Add(Vector3d point, double weight)
        {
            Vector3d weighted = weight * point;
            _sum += weighted;
            _xx += weighted.X * point.X;
            _yy += weighted.Y * point.Y;
            _zz += weighted.Z * point.Z;
            _xy += weighted.X * point.Y;
            _xz += weighted.X * point.Z;
            _yz += weighted.Y * point.Z;
        }

        public readonly bool TryInertia(double weight, out Vector3d center, out Matrix3d inertia)
        {
            center = _sum / weight;
            double xx = _xx - center.X * _sum.X, yy = _yy - center.Y * _sum.Y, zz = _zz - center.Z * _sum.Z;
            double xy = center.X * _sum.Y - _xy, xz = center.X * _sum.Z - _xz, yz = center.Y * _sum.Z - _yz;
            inertia = new(yy + zz, xy, xz, xy, xx + zz, yz, xz, yz, xx + yy);
            double trace = xx + yy + zz;
            // A line has a free rotation about its axis. A plane with two
            // resolved directions is sufficient for point-to-point matches.
            return trace > 1e-12 * Math.Max(weight, _xx + _yy + _zz) &&
                inertia.Determinant > 1e-10 * trace * trace * trace;
        }
    }
}
