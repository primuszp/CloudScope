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

    /// <summary>Point-to-plane Gauss–Newton registration against local map surfaces.</summary>
    /// <remarks>
    /// Each scan point is matched to the nearest map point and to the plane through its eight
    /// neighbours. Unlike point-to-point matching, sliding along a sampled surface costs nothing,
    /// so voxel quantization of the map does not pull the rotation.
    /// </remarks>
    public static StonexAlignment AlignPlanes(Vector3[] scan, PointSpatialIndex map, StonexPose initial, float radius,
        CancellationToken cancellation, StonexRotationBound? bound = null)
    {
        StonexPose pose = initial with { Orientation = bound?.Apply(initial.Orientation) ?? initial.Orientation };
        var planes = new Dictionary<int, (Vector3d Center, Vector3d Normal)?>();
        const double planeScaleSquared = .05 * .05;
        Span<int> histogram = stackalloc int[32];
        double inlierLimit = radius;
        const int maxUpdates = 16;
        for (int iteration = 0; ; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            histogram.Clear();
            Matrix3d rr = default, rt = default, tt = default;
            Vector3d gr = default, gt = default;
            double squaredError = 0;
            int count = 0, used = 0;
            for (int i = 0; i < scan.Length; i++)
            {
                Vector3 rotated = Vector3.Transform(scan[i], pose.Orientation);
                Vector3 world = rotated + pose.Position;
                int index = map.NearestIndex(world, radius);
                if (index < 0) continue;
                double distanceSquared = (map[index] - world).LengthSquared;
                count++;
                squaredError += distanceSquared;
                double distance = Math.Sqrt(distanceSquared);
                histogram[Math.Min((int)(distance * histogram.Length / radius), histogram.Length - 1)]++;
                if (distance > inlierLimit) continue;
                if (!planes.TryGetValue(index, out var plane))
                    planes[index] = plane = StonexSurfaceRegistration.TryPlane(map, index, cancellation, out var c, out var n, out _) ? (c, n) : null;
                if (plane is not { } surface) continue;
                double error = Vector3d.Dot((Vector3d)world - surface.Center, surface.Normal);
                double weight = 1 / (1 + error * error / planeScaleSquared);
                Vector3d jr = Vector3d.Cross((Vector3d)rotated, surface.Normal);
                AddOuter(ref rr, jr, jr, weight);
                AddOuter(ref rt, jr, surface.Normal, weight);
                AddOuter(ref tt, surface.Normal, surface.Normal, weight);
                gr += weight * error * jr;
                gt += weight * error * surface.Normal;
                used++;
            }
            if (used < 20) return new(initial, 0, float.PositiveInfinity);
            var score = new StonexAlignment(pose, (float)count / scan.Length, (float)Math.Sqrt(squaredError / count));
            // Small damping keeps a corridor or a single floor solvable along its free directions.
            double damping = 1e-6 * (rr.Trace + tt.Trace);
            Matrix3d ttInverse = Damped(tt, damping).Inverted();
            Matrix3d coupling = rt * ttInverse;
            Matrix3d schur = coupling * Matrix3d.Transpose(rt);
            Matrix3d reduced = Damped(new(rr.Row0 - schur.Row0, rr.Row1 - schur.Row1, rr.Row2 - schur.Row2), damping);
            Vector3d omega = -Vector3d.TransformColumn(reduced.Inverted(), gr - Vector3d.TransformColumn(coupling, gt));
            double proposed = omega.Length;
            Quaternion delta = proposed > 0 ? Quaternion.FromAxisAngle((Vector3)(omega / proposed), (float)proposed) : Quaternion.Identity;
            Quaternion rotation = (delta * pose.Orientation).Normalized();
            rotation = bound?.Apply(rotation) ?? rotation;
            Quaternion applied = (rotation * pose.Orientation.Inverted()).Normalized();
            if (applied.W < 0) applied = new(-applied.Xyz, -applied.W);
            float rotationStep = 2 * MathF.Atan2(applied.Xyz.Length, applied.W);
            Vector3d appliedSpin = rotationStep > 0 ? (Vector3d)(applied.Xyz.Normalized() * rotationStep) : Vector3d.Zero;
            // Translation that is optimal for the rotation actually permitted by the IMU.
            Vector3d shift = -Vector3d.TransformColumn(ttInverse, gt + Vector3d.TransformRow(appliedSpin, rt));
            if (shift.LengthSquared > radius * radius) return new(initial, 0, float.PositiveInfinity);
            var next = new StonexPose(pose.Position + (Vector3)shift, rotation);
            if (iteration == maxUpdates) return score;
            double nextLimit = ResidualFence(histogram, count, radius);
            if (nextLimit == inlierLimit && shift.LengthSquared < 1e-8 && rotationStep < 1e-4f) return score;
            inlierLimit = nextLimit;
            pose = next;
        }
    }

    private static Matrix3d Damped(Matrix3d m, double damping) =>
        new(m.Row0 + new Vector3d(damping, 0, 0), m.Row1 + new Vector3d(0, damping, 0), m.Row2 + new Vector3d(0, 0, damping));

    private static void AddOuter(ref Matrix3d matrix, Vector3d a, Vector3d b, double weight)
    {
        matrix.Row0 += weight * a.X * b;
        matrix.Row1 += weight * a.Y * b;
        matrix.Row2 += weight * a.Z * b;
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
