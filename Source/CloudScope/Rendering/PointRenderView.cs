using OpenTK.Mathematics;
using CloudScope.Sections;

namespace CloudScope.Rendering;

/// <summary>
/// Everything a point cloud renderer needs to know about the frame it is drawing into.
/// </summary>
/// <param name="View">World to view transform.</param>
/// <param name="Projection">View to clip transform.</param>
/// <param name="ViewportWidth">Viewport width in pixels.</param>
/// <param name="ViewportHeight">Viewport height in pixels.</param>
/// <param name="PointSize">Point sprite size in pixels.</param>
public readonly record struct PointRenderView(
    Matrix4 View,
    Matrix4 Projection,
    int ViewportWidth,
    int ViewportHeight,
    float PointSize,
    SectionClip Section = default)
{
    /// <summary>
    /// Projects the cell's bounds and reports the pixel area it covers, plus a depth to sort
    /// by. Returns false when the cell is fully outside the frustum. A cell crossing the eye
    /// plane reports <see cref="float.MaxValue"/>, since its footprint is unbounded there.
    /// </summary>
    internal bool TryProject(
        Vector3 min, Vector3 max,
        in Matrix4 viewProjection,
        out float screenArea,
        out float depth)
    {
        screenArea = 0f;
        depth = 0f;

        bool outsideLeft = true, outsideRight = true;
        bool outsideBottom = true, outsideTop = true;
        bool outsideNear = true, outsideFar = true;
        bool crossesEyePlane = false;

        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
        float minDepth = float.PositiveInfinity;

        for (int corner = 0; corner < 8; corner++)
        {
            var position = new Vector4(
                (corner & 1) == 0 ? min.X : max.X,
                (corner & 2) == 0 ? min.Y : max.Y,
                (corner & 4) == 0 ? min.Z : max.Z,
                1f);
            Vector4 clip = position * viewProjection;

            outsideLeft &= clip.X < -clip.W;
            outsideRight &= clip.X > clip.W;
            outsideBottom &= clip.Y < -clip.W;
            outsideTop &= clip.Y > clip.W;
            outsideNear &= clip.Z < -clip.W;
            outsideFar &= clip.Z > clip.W;

            if (clip.W <= 1e-6f)
            {
                crossesEyePlane = true;
                continue;
            }

            // Clip Z increases with distance for both camera projections. Orthographic W is constant.
            minDepth = MathF.Min(minDepth, clip.Z);
            float ndcX = clip.X / clip.W;
            float ndcY = clip.Y / clip.W;
            minX = MathF.Min(minX, ndcX);
            maxX = MathF.Max(maxX, ndcX);
            minY = MathF.Min(minY, ndcY);
            maxY = MathF.Max(maxY, ndcY);
        }

        if (outsideLeft || outsideRight || outsideBottom || outsideTop || outsideNear || outsideFar)
            return false;

        if (crossesEyePlane)
        {
            screenArea = float.MaxValue;
            depth = float.NegativeInfinity;
            return true;
        }

        // The bounds are clamped to the viewport: a cell hanging off the edge only has to
        // fill the pixels it actually reaches.
        float width = (MathF.Min(maxX, 1f) - MathF.Max(minX, -1f)) * 0.5f * ViewportWidth;
        float height = (MathF.Min(maxY, 1f) - MathF.Max(minY, -1f)) * 0.5f * ViewportHeight;
        screenArea = MathF.Max(width, 0f) * MathF.Max(height, 0f);
        depth = minDepth;
        return true;
    }
}
