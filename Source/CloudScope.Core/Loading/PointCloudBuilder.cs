namespace CloudScope.Loading;

/// <summary>Collects absolute coordinates before converting them into the GPU's local float frame.</summary>
internal sealed class PointCloudBuilder
{
    private readonly List<(double X, double Y, double Z, float R, float G, float B, ushort I)> _points = [];
    private readonly PointCloudBounds _bounds = new();
    public int Count => _points.Count;
    public bool HasColor { get; set; }
    public void Add(double x, double y, double z, float r, float g, float b, ushort intensity)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
            throw new InvalidDataException("Non-finite point coordinates.");
        _bounds.Include(x, y, z);
        _points.Add((x, y, z, r, g, b, intensity));
    }
    public LoadedPointCloud Build(CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        if (Count == 0) throw new InvalidDataException("File contains no valid points.");
        var frame = _bounds.Frame();
        var points = new PointData[Count];
        var intensity = new ushort[Count];
        var z = new double[Count];
        for (int i = 0; i < Count; i++)
        {
            if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            var p = _points[i];
            frame.SetPosition(ref points[i], p.X, p.Y, p.Z);
            intensity[i] = p.I;
            z[i] = p.Z;
            if (HasColor)
                (points[i].R, points[i].G, points[i].B) = (p.R, p.G, p.B);
            else
                points[i].SetHeightColor(p.Z, _bounds.MinZ, _bounds.MaxZ - _bounds.MinZ);
        }
        return new LoadedPointCloud(points, Count, frame.Radius, HasColor, 1, frame.X, frame.Y, frame.Z,
            new PointCloudAttributes(new byte[Count], intensity, new byte[Count], z, _bounds.MinZ, _bounds.MaxZ));
    }
}
