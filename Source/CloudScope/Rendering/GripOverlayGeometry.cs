using CloudScope.Selection;
using OpenTK.Mathematics;

namespace CloudScope.Rendering;

/// <summary>One backend-neutral, screen-constant visual language for object grips.</summary>
public static class GripOverlayGeometry
{
    /// <summary>Half-size of a standard CAD grip in logical pixels.</summary>
    public const float RadiusPixels = 7f;
    public const int VerticesPerGrip = 16;
    public const int FloatsPerGrip = VerticesPerGrip * 3;

    public static int Fill(
        IReadOnlyList<GripDescriptor> grips,
        OrbitCamera camera,
        Span<float> vertices,
        float displayScale = 1f)
    {
        int count = Math.Min(grips.Count, vertices.Length / FloatsPerGrip);
        for (int i = 0; i < count; i++)
        {
            GripDescriptor grip = grips[i];
            FillMarker(grip.Position, grip.Kind, camera, vertices.Slice(i * FloatsPerGrip, FloatsPerGrip), displayScale);
        }
        return count;
    }

    internal static void FillSnapMarker(ObjectSnapResult snap, OrbitCamera camera, float[] vertices, float displayScale = 1f)
    {
        GripKind kind = snap.Kind switch
        {
            ObjectSnapKind.Midpoint => GripKind.Midpoint,
            ObjectSnapKind.Quadrant => GripKind.Quadrant,
            ObjectSnapKind.Center => GripKind.Center,
            _ => GripKind.Endpoint
        };
        FillMarker(snap.Position, kind, camera, vertices, displayScale);
    }

    private static void FillMarker(Vector3 position, GripKind kind, OrbitCamera camera, Span<float> vertices, float displayScale)
    {
        Span<Vector3> shape = stackalloc Vector3[VerticesPerGrip];
        float logicalToPhysical = float.IsFinite(displayScale) && displayScale > 0f
            ? displayScale : 1f;
        float radius = MathF.Max(
            camera.WorldUnitsPerPixel(position) * RadiusPixels * logicalToPhysical,
            0.00001f);
        (Vector3 right, Vector3 up) = GripAxes(camera, radius);

        if (kind == GripKind.Center)
        {
            for (int segment = 0; segment < 8; segment++)
            {
                float a0 = segment * MathF.PI / 4f;
                float a1 = (segment + 1) * MathF.PI / 4f;
                shape[segment * 2] = position
                    + right * MathF.Cos(a0) + up * MathF.Sin(a0);
                shape[segment * 2 + 1] = position
                    + right * MathF.Cos(a1) + up * MathF.Sin(a1);
            }
        }
        else if (kind is GripKind.Endpoint or GripKind.Midpoint or GripKind.CornerResize
            or GripKind.WidthResize or GripKind.Direction or GripKind.Quadrant)
        {
            Vector3 top = position + up;
            Vector3 rightPoint = position + right;
            Vector3 bottom = position - up;
            Vector3 leftPoint = position - right;
            WriteEdge(shape, 0, top, rightPoint);
            WriteEdge(shape, 1, rightPoint, bottom);
            WriteEdge(shape, 2, bottom, leftPoint);
            WriteEdge(shape, 3, leftPoint, top);
            shape[8..].Fill(position);
        }
        else
        {
            // Fallback handles retain a square marker; point and resize grips above
            // share the same diamond geometry across polylines and selection tools.
            Vector3 a = position - right + up;
            Vector3 b = position + right + up;
            Vector3 c = position + right - up;
            Vector3 d = position - right - up;
            WriteEdge(shape, 0, a, b);
            WriteEdge(shape, 1, b, c);
            WriteEdge(shape, 2, c, d);
            WriteEdge(shape, 3, d, a);
            shape[8..].Fill(position);
        }

        for (int i = 0; i < shape.Length; i++)
            Write(vertices, i, shape[i]);
    }

    /// <summary>
    /// The plane a grip marker lives in: the world XY plane, so a marker is a flat quad that
    /// skews with the view exactly like the CAD grips it imitates, instead of a sticker that
    /// always faces the camera. Seen edge-on that quad would collapse to a line and become
    /// unclickable, so a view within a few degrees of the plane falls back to the camera axes.
    /// </summary>
    public static (Vector3 Right, Vector3 Up) GripAxes(OrbitCamera camera, float radius)
    {
        Vector3 forward = camera.CameraForward;
        if (MathF.Abs(forward.Z) < EdgeOnCosine)
            return (camera.CameraRight * radius, camera.CameraUp * radius);
        return (Vector3.UnitX * radius, Vector3.UnitY * radius);
    }

    /// <summary>Roughly 6 degrees: below this the UCS plane is too edge-on to draw a marker in.</summary>
    private const float EdgeOnCosine = 0.1f;

    /// <summary>Uses the same normal, hot and active colours as the Box gizmo's point grips.</summary>
    public static Vector4 Color(GripDescriptor grip, int hovered, int active) =>
        GripVisualStyleResolver.ResolvePointGrip(grip, grip.Index == hovered, grip.Index == active).Color;

    public static Vector4 SnapColor(ObjectSnapKind kind, float alpha = 1f) => kind switch
    {
        ObjectSnapKind.AxisX => AxisPalette.Of(0, alpha),
        ObjectSnapKind.AxisY => AxisPalette.Of(1, alpha),
        ObjectSnapKind.AxisZ => AxisPalette.Of(2, alpha),
        _ => new Vector4(0.20f, 1f, 0.42f, alpha)
    };

    private static void Write(Span<float> vertices, int vertex, Vector3 point)
    {
        int offset = vertex * 3;
        vertices[offset] = point.X;
        vertices[offset + 1] = point.Y;
        vertices[offset + 2] = point.Z;
    }

    private static void WriteEdge(Span<Vector3> shape, int edge, Vector3 start, Vector3 end)
    {
        shape[edge * 2] = start;
        shape[edge * 2 + 1] = end;
    }
}
