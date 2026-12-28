using System.Runtime.InteropServices;

namespace CloudScope
{
    // GPU-ready point (6 floats = 24 bytes, matches VAO layout)
    [StructLayout(LayoutKind.Sequential)]
    public struct PointData
    {
        public float X, Y, Z;
        public float R, G, B;

        internal readonly bool HasFinitePosition => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);

        internal void ScaleRgb(float scale)
        {
            R = Math.Clamp(R * scale, 0, 1);
            G = Math.Clamp(G * scale, 0, 1);
            B = Math.Clamp(B * scale, 0, 1);
        }

        internal static float NormalizedHeight(double z, double minZ, double spanZ) =>
            spanZ > 0 ? Math.Clamp((float)((z - minZ) / spanZ), 0f, 1f) : 0.5f;

        internal void SetHeightColor(double z, double minZ, double spanZ)
        {
            float t = NormalizedHeight(z, minZ, spanZ);
            R = t;
            G = 1f - MathF.Abs(2f * t - 1f);
            B = 1f - t;
        }
    }
}
