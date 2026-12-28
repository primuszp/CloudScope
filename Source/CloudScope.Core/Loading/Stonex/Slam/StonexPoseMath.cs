using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Shared time lookup and column-vector operations for pose adjustment.</summary>
internal static class StonexPoseMath
{
    internal static int LowerBound(IReadOnlyList<double> times, double value)
    {
        int low = 0, high = times.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (times[middle] < value) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    // OpenTK matrices multiply row vectors; use explicit column-vector products.
    internal static Vector3d Transform(Matrix3d m, Vector3d v) => new(
        m.M11 * v.X + m.M12 * v.Y + m.M13 * v.Z,
        m.M21 * v.X + m.M22 * v.Y + m.M23 * v.Z,
        m.M31 * v.X + m.M32 * v.Y + m.M33 * v.Z);

    internal static Matrix3d Skew(Vector3d v) => new(0, -v.Z, v.Y, v.Z, 0, -v.X, -v.Y, v.X, 0);

    internal static Matrix3d Outer(Vector3d a, Vector3d b) => new(
        a.X * b.X, a.X * b.Y, a.X * b.Z, a.Y * b.X, a.Y * b.Y, a.Y * b.Z, a.Z * b.X, a.Z * b.Y, a.Z * b.Z);

    internal static Matrix3d Add(Matrix3d a, Matrix3d b) => new(
        a.M11 + b.M11, a.M12 + b.M12, a.M13 + b.M13, a.M21 + b.M21, a.M22 + b.M22, a.M23 + b.M23,
        a.M31 + b.M31, a.M32 + b.M32, a.M33 + b.M33);

    internal static Matrix3d Scaled(Matrix3d m, double s) => new(
        m.M11 * s, m.M12 * s, m.M13 * s, m.M21 * s, m.M22 * s, m.M23 * s, m.M31 * s, m.M32 * s, m.M33 * s);

    internal static Quaterniond ToDouble(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
}
