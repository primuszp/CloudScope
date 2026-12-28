using OpenTK.Mathematics;

namespace CloudScope.Drawing;

internal static class PlanarPolylineOperations
{
    internal static bool TryJoin(
            PlanarPolyline selected,
            PlanarPolyline other,
            float tolerance,
            out PlanarPolyline? joined)
    {
        joined = null;
        float toleranceSquared = tolerance * tolerance;
        PlanarPolyline first = selected;
        PlanarPolyline second = other;
        bool reverseFirst = false;
        bool reverseSecond = false;

        Vector3 aStart = selected.ToWorld(selected.Vertices[0].Position);
        Vector3 aEnd = selected.Endpoint;
        Vector3 bStart = other.ToWorld(other.Vertices[0].Position);
        Vector3 bEnd = other.Endpoint;
        if (Vector3.DistanceSquared(aEnd, bStart) <= toleranceSquared) { }
        else if (Vector3.DistanceSquared(aEnd, bEnd) <= toleranceSquared) reverseSecond = true;
        else if (Vector3.DistanceSquared(aStart, bEnd) <= toleranceSquared)
        {
            first = other; second = selected;
        }
        else if (Vector3.DistanceSquared(aStart, bStart) <= toleranceSquared)
        {
            first = other; second = selected; reverseFirst = true;
        }
        else return false;

        if (reverseFirst) first = ReversedCopy(first);
        if (reverseSecond) second = ReversedCopy(second);

        var vertices = new PlanarPolylineVertex[first.Vertices.Length + second.Vertices.Length - 1];
        int count = 0;
        foreach (var vertex in first.Vertices)
            vertices[count++] = vertex with { Position = selected.ToPlane(first.ToWorld(vertex.Position)) };
        PlanarPolylineVertex secondStart = second.Vertices[0];
        vertices[count - 1] = vertices[count - 1] with
        {
            Bulge = secondStart.Bulge,
            StartWidth = secondStart.StartWidth,
            EndWidth = secondStart.EndWidth
        };
        for (int i = 1; i < second.Vertices.Length; i++)
        {
            PlanarPolylineVertex vertex = second.Vertices[i];
            vertices[count++] = vertex with { Position = selected.ToPlane(second.ToWorld(vertex.Position)) };
        }
        joined = selected with { Vertices = vertices, Closed = false };
        return true;
    }

    internal static PlanarPolyline ReversedCopy(PlanarPolyline polyline)
    {
        PlanarPolylineVertex[] old = polyline.Vertices;
        var reversed = new PlanarPolylineVertex[old.Length];
        for (int i = 0; i < old.Length; i++)
        {
            int sourceVertex = old.Length - 1 - i;
            int incoming = (sourceVertex - 1 + old.Length) % old.Length;
            PlanarPolylineVertex source = old[sourceVertex];
            PlanarPolylineVertex sourceSegment = old[incoming];
            reversed[i] = source with
            {
                Bulge = -sourceSegment.Bulge,
                StartWidth = sourceSegment.EndWidth,
                EndWidth = sourceSegment.StartWidth
            };
        }
        if (!polyline.Closed && reversed.Length > 0)
            reversed[^1] = reversed[^1] with { Bulge = 0f, StartWidth = 0f, EndWidth = 0f };
        return polyline with { Vertices = reversed };
    }
}
