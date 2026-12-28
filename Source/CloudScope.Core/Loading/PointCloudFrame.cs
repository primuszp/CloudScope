namespace CloudScope.Loading;

/// <summary>Shared, validated conversion from world doubles to the renderer's local floats.</summary>
internal readonly record struct PointCloudFrame(double X, double Y, double Z, float Radius)
{
    public static PointCloudFrame FromBounds(double minX, double minY, double minZ,
        double maxX, double maxY, double maxZ)
    {
        if (!double.IsFinite(minX) || !double.IsFinite(minY) || !double.IsFinite(minZ) ||
            !double.IsFinite(maxX) || !double.IsFinite(maxY) || !double.IsFinite(maxZ) ||
            minX > maxX || minY > maxY || minZ > maxZ)
            throw new InvalidDataException("Point cloud bounds must be finite and ordered.");
        // Halve first: adding same-sign world coordinates can overflow even when the
        // local cloud fits. Compute the radius in double to avoid float-square overflow.
        double x = minX / 2 + maxX / 2, y = minY / 2 + maxY / 2, z = minZ / 2 + maxZ / 2;
        double dx = maxX / 2 - minX / 2, dy = maxY / 2 - minY / 2, dz = maxZ / 2 - minZ / 2;
        double scale = Math.Max(dx, Math.Max(dy, dz));
        double radius = scale == 0 ? 0 : scale * Math.Sqrt(
            (dx / scale) * (dx / scale) + (dy / scale) * (dy / scale) + (dz / scale) * (dz / scale));
        if (!double.IsFinite(radius) || radius > float.MaxValue)
            throw new InvalidDataException("Point cloud extent exceeds the local rendering coordinate range.");
        return new(x, y, z, (float)radius);
    }

    public void SetPosition(ref PointData point, double x, double y, double z)
    {
        point.X = Local(x, X);
        point.Y = Local(y, Y);
        point.Z = Local(z, Z);
    }

    public static float Local(double world, double origin)
    {
        float local = (float)(world - origin);
        if (!float.IsFinite(local))
            throw new InvalidDataException("Point coordinate exceeds the finite local rendering range.");
        return local;
    }
}

/// <summary>Accumulates world bounds for formats with no usable extent in the header.</summary>
internal sealed class PointCloudBounds
{
    private double _minX = double.PositiveInfinity, _minY = double.PositiveInfinity;
    private double _maxX = double.NegativeInfinity, _maxY = double.NegativeInfinity;
    public double MinZ { get; private set; } = double.PositiveInfinity;
    public double MaxZ { get; private set; } = double.NegativeInfinity;

    public void Include(double x, double y, double z)
    {
        _minX = Math.Min(_minX, x); _maxX = Math.Max(_maxX, x);
        _minY = Math.Min(_minY, y); _maxY = Math.Max(_maxY, y);
        MinZ = Math.Min(MinZ, z); MaxZ = Math.Max(MaxZ, z);
    }

    public PointCloudFrame Frame() => PointCloudFrame.FromBounds(_minX, _minY, MinZ, _maxX, _maxY, MaxZ);
}
