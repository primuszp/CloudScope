using System;
using CloudScope.Library;

namespace CloudScope.Loading
{
    public static class PointCloudLoader
    {
        internal const float ByteRgb = 1f / byte.MaxValue;
        internal const float WideRgb = 1f / ushort.MaxValue;
        private const int BatchSize = 1 << 17;

        public static LoadedPointCloud Load(LasReader reader, long maxPoints, IProgress<int>? progress = null, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            var hdr = reader.Header;
            bool hasColor = hdr.HasRgb;
            long requested = maxPoints > 0 ? Math.Min(maxPoints, reader.PointCount) : reader.PointCount;
            if (requested > Array.MaxLength)
                throw new InvalidOperationException($"Point limit {requested:N0} exceeds the in-memory viewer limit of {Array.MaxLength:N0} points.");

            int total = (int)requested;
            var points = new PointData[total];
            var classes = new byte[total];
            var intensity = new ushort[total];
            var returnNumber = new byte[total];
            var z = new double[total];

            var frame = PointCloudFrame.FromBounds(hdr.MinX, hdr.MinY, hdr.MinZ, hdr.MaxX, hdr.MaxY, hdr.MaxZ);
            double cx = frame.X, cy = frame.Y, cz = frame.Z;
            double spanZ = hdr.MaxZ - hdr.MinZ;

            float colorScale = hasColor ? ByteRgb : WideRgb;
            var batch = new LasPoint[(int)Math.Min(reader.PreferredBatchPoints(BatchSize), Math.Max(total, 1))];
            var rawBatch = reader.IsCompressed ? Array.Empty<byte>() : new byte[checked(batch.Length * hdr.PointDataRecordLength)];

            int loaded = 0;
            int lastPct = -1;

            while (loaded < total)
            {
                cancellation.ThrowIfCancellationRequested();
                int read = reader.ReadBatch(loaded, batch, Math.Min(batch.Length, total - loaded), rawBatch);
                if (read == 0) break;

                if (colorScale == ByteRgb && HasWideRgb(batch.AsSpan(0, read)))
                {
                    // A later batch can reveal the bit depth. Recover the exact earlier bytes.
                    colorScale = WideRgb;
                    for (int i = 0; i < loaded; i++)
                    {
                        if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                        ref var p = ref points[i];
                        p.R = MathF.Round(p.R * 255) * WideRgb;
                        p.G = MathF.Round(p.G * 255) * WideRgb;
                        p.B = MathF.Round(p.B * 255) * WideRgb;
                    }
                }

                for (int i = 0; i < read; i++)
                {
                    int target = loaded + i;
                    ref readonly LasPoint source = ref batch[i];
                    WritePoint(ref points[target], source, cx, cy, cz, spanZ, hasColor, colorScale, hdr.MinZ);
                    classes[target] = (byte)source.Classification;
                    intensity[target] = source.Intensity;
                    returnNumber[target] = source.ReturnNumber;
                    z[target] = source.Z;
                }

                loaded += read;
                ReportProgress(loaded, total, progress, ref lastPct);
            }

            cancellation.ThrowIfCancellationRequested();
            var attributes = new PointCloudAttributes(classes, intensity, returnNumber, z, hdr.MinZ, hdr.MaxZ);
            return new LoadedPointCloud(points, loaded, frame.Radius, hasColor, colorScale, cx, cy, cz, attributes);
        }

        internal static bool HasWideRgb(ReadOnlySpan<LasPoint> batch)
        {
            foreach (ref readonly var p in batch)
                if (p.R > 255 || p.G > 255 || p.B > 255) return true;
            return false;
        }

        internal static void WritePoint(
            ref PointData point,
            in LasPoint source,
            double centerX,
            double centerY,
            double centerZ,
            double spanZ,
            bool hasColor,
            float colorScale,
            double minZ)
        {
            point.X = PointCloudFrame.Local(source.X, centerX);
            point.Y = PointCloudFrame.Local(source.Y, centerY);
            point.Z = PointCloudFrame.Local(source.Z, centerZ);

            if (hasColor)
            {
                point.R = source.R * colorScale;
                point.G = source.G * colorScale;
                point.B = source.B * colorScale;
                return;
            }

            point.SetHeightColor(source.Z, minZ, spanZ);
        }

        internal static float RgbScale(double maximum) => maximum <= 1 ? 1f : maximum <= 255 ? 1f / 255 : 1f / 65535;

        internal static void ReportProgress(long loaded, long total, IProgress<int>? progress, ref int lastPct)
        {
            if (total <= 0) return;

            int pct = (int)(loaded * 100L / total);
            if (pct / 5 == lastPct / 5) return;

            lastPct = pct;
            progress?.Report(pct);
        }
    }
}
