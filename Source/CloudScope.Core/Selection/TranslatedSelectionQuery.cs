using OpenTK.Mathematics;

namespace CloudScope.Selection;

/// <summary>Adapts a document-space query to source-local coordinates without copying source points.</summary>
public sealed class TranslatedSelectionQuery(IPointSelectionQuery documentQuery, Vector3 offset) : IPointSelectionQuery
{
    public bool IsEmpty => documentQuery.IsEmpty;
    public bool Contains(float x, float y, float z) => documentQuery.Contains(x + offset.X, y + offset.Y, z + offset.Z);
    public void GetBounds(out Vector3 min, out Vector3 max)
    {
        documentQuery.GetBounds(out min, out max);
        // Adding the layer offset can round a local point onto a document boundary.
        min = new Vector3(MathF.BitDecrement(min.X), MathF.BitDecrement(min.Y), MathF.BitDecrement(min.Z)) - offset;
        max = new Vector3(MathF.BitIncrement(max.X), MathF.BitIncrement(max.Y), MathF.BitIncrement(max.Z)) - offset;
    }
    public IReadOnlyList<int> Resolve(PointData[] points, CancellationToken cancellationToken = default) =>
        PointSelectionQuery.Resolve(this, points, cancellationToken);
}
