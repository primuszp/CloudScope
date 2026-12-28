using CloudScope.Selection;
using OpenTK.Mathematics;

namespace CloudScope.Rendering;

internal static class OverlayLayout
{
    public const float ModeIndicatorWidth = 2.5f;

    public static Vector2 CrosshairExtent(int width, int height) =>
        new(15f / width, 15f / height);

    public static (Vector2 Center, Vector2 Extent) ModeIndicator(int width, int height) =>
        (new Vector2(-1f + 30f / width, 1f - 30f / height),
         new Vector2(8f / width, 8f / height));

    public static Vector3 ModeColor(SelectionToolType toolType) => toolType switch
    {
        SelectionToolType.Sphere => new Vector3(1f, 0.6f, 0.15f),
        SelectionToolType.Cylinder => new Vector3(0.60f, 0.25f, 1f),
        _ => new Vector3(0f, 0.8f, 1f)
    };

    public static void FillCrosshair(float[] vertices, Vector2 center, Vector2 extent, Vector3? color = null)
    {
        WriteVertex(vertices, 0, center.X - extent.X, center.Y, color);
        WriteVertex(vertices, 1, center.X + extent.X, center.Y, color);
        WriteVertex(vertices, 2, center.X, center.Y - extent.Y, color);
        WriteVertex(vertices, 3, center.X, center.Y + extent.Y, color);
    }

    public static void FillViewportBorder(float[] vertices, int width, int height, Vector3? color = null)
    {
        float x = 1f - 1f / Math.Max(width, 1);
        float y = 1f - 1f / Math.Max(height, 1);
        WriteVertex(vertices, 0, -x, y, color);
        WriteVertex(vertices, 1, x, y, color);
        WriteVertex(vertices, 2, x, -y, color);
        WriteVertex(vertices, 3, -x, -y, color);
        WriteVertex(vertices, 4, -x, y, color);
    }

    // OpenGL interleaves RGB with each position. Metal passes a single colour per draw.
    private static void WriteVertex(float[] vertices, int vertex, float x, float y, Vector3? color)
    {
        int i = vertex * (color.HasValue ? 6 : 3);
        vertices[i] = x;
        vertices[i + 1] = y;
        vertices[i + 2] = 0f;
        if (color is not { } rgb) return;
        vertices[i + 3] = rgb.X;
        vertices[i + 4] = rgb.Y;
        vertices[i + 5] = rgb.Z;
    }
}
