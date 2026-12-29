using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace CloudScope.Selection
{
    /// <summary>
    /// Fits a tight primitive (OBB box, bounding sphere, upright cylinder) to a set of
    /// world-space points. The box follows the principal direction in XY.
    /// The cylinder stays upright along world Z to match the selection tool.
    /// </summary>
    public static class ShapeFitter
    {
        public static void FitBox(IReadOnlyList<Vector3> points, out Vector3 center, out Vector3 halfExtents, out Quaternion rotation)
        {
            Vector3 origin = Centroid(points);
            rotation = Quaternion.FromAxisAngle(Vector3.UnitZ, PrincipalYaw(points, origin));
            Matrix3 local = Matrix3.CreateFromQuaternion(rotation);
            Vector3 min = new(float.MaxValue), max = new(float.MinValue);
            foreach (Vector3 p in points)
            {
                Vector3 v = local * (p - origin);
                min = Vector3.ComponentMin(min, v);
                max = Vector3.ComponentMax(max, v);
            }

            center = origin + Matrix3.Transpose(local) * ((min + max) * 0.5f);
            // Bound against the rounded center and rotation used by the selection query.
            halfExtents = new Vector3(0.01f);
            foreach (Vector3 p in points)
            {
                Vector3 v = local * (p - center);
                halfExtents = Vector3.ComponentMax(halfExtents, Vector3.ComponentMax(v, -v));
            }
        }

        public static void FitSphere(IReadOnlyList<Vector3> points, out Vector3 center, out float radius)
        {
            center = Centroid(points);
            double maxSq = 0;
            foreach (Vector3 p in points)
            {
                double x = (double)p.X - center.X, y = (double)p.Y - center.Y, z = (double)p.Z - center.Z;
                maxSq = Math.Max(maxSq, x * x + y * y + z * z);
            }
            radius = EnclosingExtent(Math.Sqrt(maxSq));
        }

        public static void FitCylinder(IReadOnlyList<Vector3> points, out Vector3 center, out float radius, out float halfHeight)
        {
            Vector3 centroid = Centroid(points);
            float minZ = float.MaxValue, maxZ = float.MinValue;
            double maxRsq = 0;
            foreach (Vector3 p in points)
            {
                if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
                double dx = (double)p.X - centroid.X, dy = (double)p.Y - centroid.Y;
                maxRsq = Math.Max(maxRsq, dx * dx + dy * dy);
            }

            center = new Vector3(centroid.X, centroid.Y, (minZ + maxZ) * 0.5f);
            radius = EnclosingExtent(Math.Sqrt(maxRsq));
            halfHeight = EnclosingExtent(Math.Max((double)maxZ - center.Z, (double)center.Z - minZ));
        }

        private static float EnclosingExtent(double length)
        {
            float extent = MathF.Max((float)length, 0.01f);
            return extent < length ? MathF.BitIncrement(extent) : extent;
        }

        private static Vector3 Centroid(IReadOnlyList<Vector3> points)
        {
            Vector3d sum = Vector3d.Zero;
            foreach (Vector3 p in points) sum += (Vector3d)p;
            return points.Count > 0 ? (Vector3)(sum / points.Count) : Vector3.Zero;
        }

        // Yaw of the dominant XY direction via the 2×2 covariance eigenvector.
        private static float PrincipalYaw(IReadOnlyList<Vector3> points, Vector3 c)
        {
            if (points.Count < 3) return 0f;

            double cxx = 0, cxy = 0, cyy = 0;
            foreach (Vector3 p in points)
            {
                double dx = p.X - c.X, dy = p.Y - c.Y;
                cxx += dx * dx; cxy += dx * dy; cyy += dy * dy;
            }

            if (Math.Abs(cxy) < 1e-9 && Math.Abs(cxx - cyy) < 1e-9)
                return 0f;

            return (float)(0.5 * Math.Atan2(2 * cxy, cxx - cyy));
        }
    }
}
