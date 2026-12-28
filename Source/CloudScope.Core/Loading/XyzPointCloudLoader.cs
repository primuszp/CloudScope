using System.Globalization;

namespace CloudScope.Loading;

/// <summary>Reads simple XYZ text clouds with optional intensity and RGB columns.</summary>
public static class XyzPointCloudLoader
{
    private readonly record struct Row(double X, double Y, double Z, double Intensity, double R, double G, double B);

    public static LoadedPointCloud Load(string path, long maxPoints = 0, IProgress<int>? progress = null, CancellationToken cancellation = default)
        => LoadText(path, maxPoints, progress, pts: false, cancellation);

    internal static LoadedPointCloud LoadText(string path, long maxPoints, IProgress<int>? progress, bool pts, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        string format = pts ? "PTS" : "XYZ";
        long? declaredCount = null;
        bool firstDataLine = true;
        double minIntensity = 0;
        var rows = new List<Row>();
        int columns = 0;
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
        double maxColor = 0, maxIntensity = 0;
        long limit = maxPoints > 0 ? Math.Min(maxPoints, int.MaxValue) : int.MaxValue;
        long fileLength = new FileInfo(path).Length;
        int lastPercent = -1;

        using (var stream = File.OpenRead(path))
        using (var reader = new StreamReader(stream))
        {
            Span<Range> fields = stackalloc Range[8];
            Span<double> values = stackalloc double[7];
            string? line;
            int lineNumber = 0;
            while (rows.Count < limit && (line = reader.ReadLine()) != null)
            {
                cancellation.ThrowIfCancellationRequested();
                lineNumber++;
                line = line.Trim();
                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal))
                    continue;

                ReadOnlySpan<char> row = line;
                int fieldCount = row.SplitAny(fields, ",; \t", StringSplitOptions.RemoveEmptyEntries);
                if (fieldCount == 0) throw new InvalidDataException($"{format} line {lineNumber} contains no values.");
                if (pts && firstDataLine && fieldCount == 1)
                {
                    if (!long.TryParse(row[fields[0]], NumberStyles.None, CultureInfo.InvariantCulture, out long count))
                        throw new InvalidDataException("Invalid PTS point count.");
                    declaredCount = count;
                    firstDataLine = false;
                    continue;
                }
                bool headerAllowed = !pts && firstDataLine;
                firstDataLine = false;
                if (headerAllowed && !double.TryParse(row[fields[0]], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                    continue; // One optional column-name row.
                if (columns == 0)
                {
                    columns = fieldCount;
                    if (columns is not (3 or 4 or 6 or 7))
                        throw new InvalidDataException($"{format} rows must have 3, 4, 6 or 7 columns.");
                }
                if (fieldCount != columns)
                    throw new InvalidDataException($"{format} line {lineNumber} has {fieldCount} columns; expected {columns}.");

                for (int i = 0; i < columns; i++)
                {
                    if (!double.TryParse(row[fields[i]], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) ||
                        !double.IsFinite(values[i]))
                        throw new InvalidDataException($"{format} line {lineNumber} has an invalid number in column {i + 1}.");
                }
                double intensity = columns is 4 or 7 ? values[3] : 0;
                int rgb = columns == 6 ? 3 : 4;
                double r = columns >= 6 ? values[rgb] : 0;
                double g = columns >= 6 ? values[rgb + 1] : 0;
                double b = columns >= 6 ? values[rgb + 2] : 0;
                if ((!pts && intensity < 0) || intensity < -2048 || r < 0 || g < 0 || b < 0)
                    throw new InvalidDataException($"{format} line {lineNumber} has a negative intensity or color.");
                rows.Add(new Row(values[0], values[1], values[2], intensity, r, g, b));
                minX = Math.Min(minX, values[0]); maxX = Math.Max(maxX, values[0]);
                minY = Math.Min(minY, values[1]); maxY = Math.Max(maxY, values[1]);
                minZ = Math.Min(minZ, values[2]); maxZ = Math.Max(maxZ, values[2]);
                maxColor = Math.Max(maxColor, Math.Max(r, Math.Max(g, b)));
                maxIntensity = Math.Max(maxIntensity, intensity);
                minIntensity = Math.Min(minIntensity, intensity);
                int percent = (int)(stream.Position * 100 / Math.Max(fileLength, 1));
                if (percent / 5 != lastPercent / 5) { lastPercent = percent; progress?.Report(percent); }
            }
        }

        cancellation.ThrowIfCancellationRequested();
        if (declaredCount.HasValue && rows.Count != Math.Min(declaredCount.Value, limit))
            throw new InvalidDataException($"PTS declares {declaredCount} points but {rows.Count} were read.");
        if (rows.Count == 0) throw new InvalidDataException($"{format} file contains no points.");
        bool signedIntensity = pts && minIntensity < 0;
        if (signedIntensity && maxIntensity > 2047)
            throw new InvalidDataException("Signed PTS intensity must be in -2048..2047.");
        bool hasColor = columns >= 6;
        float colorScale = maxColor <= 1 ? 1f : maxColor <= 255 ? 1f / 255 : 1f / 65535;
        double intensityScale = maxIntensity <= 1 ? 65535 : maxIntensity <= 255 ? 257 : 1;
        var frame = PointCloudFrame.FromBounds(minX, minY, minZ, maxX, maxY, maxZ);
        double cx = frame.X, cy = frame.Y, cz = frame.Z;
        var points = new PointData[rows.Count];
        var classes = new byte[rows.Count];
        var intensities = new ushort[rows.Count];
        var returns = new byte[rows.Count];
        var heights = new double[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            Row row = rows[i];
            points[i].X = PointCloudFrame.Local(row.X, cx);
            points[i].Y = PointCloudFrame.Local(row.Y, cy);
            points[i].Z = PointCloudFrame.Local(row.Z, cz);
            heights[i] = row.Z;
            intensities[i] = (ushort)Math.Clamp(Math.Round(signedIntensity ? (row.Intensity + 2048) * 65535 / 4095 : row.Intensity * intensityScale), 0, ushort.MaxValue);
            if (hasColor)
            {
                points[i].R = Math.Clamp((float)row.R * colorScale, 0, 1);
                points[i].G = Math.Clamp((float)row.G * colorScale, 0, 1);
                points[i].B = Math.Clamp((float)row.B * colorScale, 0, 1);
            }
            else
            {
                float t = maxZ > minZ ? (float)((row.Z - minZ) / (maxZ - minZ)) : 0.5f;
                points[i].SetHeightColor(t);
            }
        }
        return new LoadedPointCloud(points, rows.Count, frame.Radius, hasColor, colorScale, cx, cy, cz,
            new PointCloudAttributes(classes, intensities, returns, heights, minZ, maxZ));
    }
}
