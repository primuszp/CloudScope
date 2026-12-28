using OpenTK.Mathematics;

namespace CloudScope.Rendering;

public enum LinePattern { Solid, Dashed, Dotted, DashDot, DashDotDot }

/// <summary>
/// Compact analytic equivalent of Rougier's gl-agg dash_atlas.py for the built-in patterns.
/// One float4 per segment start holds phase (px), period (px), units per period
/// and remaining path length (px). Zero units selects the flat-capped rubber band.
/// A join reads the same record as its outgoing segment. Solid lines need no extra stream.
/// See ThirdParty/gl-agg-LICENSE.txt.
/// </summary>
internal static class LinePatternGeometry
{
    public const int Stride = 4;
    public static float[] Build(IReadOnlyList<Vector3> points, bool closed, Matrix4 mvp,
        int width, int height, LinePattern pattern, float stroke, float dashPixels = 0)
    {
        int count = PolylineRenderGeometry.SegmentCount(points.Count, closed);
        if (count == 0 || (pattern == LinePattern.Solid && dashPixels <= 0)) return [];

        // Patterns are measured in stroke widths. Keep subpixel dashes resolvable.
        int units = pattern switch
        {
            LinePattern.Dotted => 2,
            LinePattern.DashDot => 5,
            LinePattern.DashDotDot => 7,
            _ => 3
        };
        float period = dashPixels > 0 ? dashPixels : units * MathF.Max(1.5f, stroke);
        var data = new float[count * Stride];
        bool loop = count > 1 && (closed || points[0] == points[^1]);
        var halfViewport = new Vector2(width * 0.5f, height * 0.5f);
        Vector4 previous = new Vector4(points[0], 1f) * mvp;
        double length = 0;
        for (int i = 0; i < count; i++)
        {
            Vector4 next = new Vector4(points[(i + 1) % points.Count], 1f) * mvp;
            // The GPU skips segments crossing the eye plane.
            if (previous.W > 0 && next.W > 0)
            {
                float distance = ((next.Xy / next.W - previous.Xy / previous.W) * halfViewport).Length;
                if (float.IsFinite(distance))
                {
                    data[i * Stride + 3] = distance;
                    length += distance;
                }
            }
            previous = next;
        }
        // Fit a whole number of periods around a ring so the seam has the same phase.
        if (loop && length >= period)
            period = (float)(length / Math.Round(length / period));

        // Centre the first dot half a stroke inside the path (gl-agg line_start).
        double phase = pattern == LinePattern.Dotted ? -0.5 * Math.Min(Math.Max(1f, stroke), length) : 0;
        for (int i = 0; i < data.Length; i += Stride)
        {
            float distance = data[i + 3];
            data[i] = (float)phase;
            data[i + 1] = period;
            data[i + 2] = pattern == LinePattern.Solid ? 0 : units;
            data[i + 3] = loop ? float.MaxValue : (float)length;
            phase = (phase + distance) % period;
            length -= distance;
        }
        return data;
    }
}
