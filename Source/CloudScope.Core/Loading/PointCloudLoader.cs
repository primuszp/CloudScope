using System;
using CloudScope.Library;

namespace CloudScope.Loading
{
    public static class PointCloudLoader
    {
        private const int ColorSampleSize = 1000;
        private const int BatchSize = 1 << 17;

        public static LoadedPointCloud Load(LasReader reader, long maxPoints, IProgress<int>? progress = null, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            var hdr = reader.Header;
            bool hasColor = HasRgb(hdr);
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

            float colorScale = 1.0f / 65535.0f;
            var batch = new LasPoint[(int)Math.Min(reader.PreferredBatchPoints(BatchSize), Math.Max(total, 1))];
            var rawBatch = reader.IsCompressed ? Array.Empty<byte>() : new byte[checked(batch.Length * hdr.PointDataRecordLength)];

            int loaded = 0;
            int lastPct = -1;

            while (loaded < total)
            {
                cancellation.ThrowIfCancellationRequested();
                int read = reader.ReadBatch(loaded, batch, Math.Min(batch.Length, total - loaded), rawBatch);
                if (read == 0) break;

                if (hasColor && loaded == 0)
                    colorScale = DetectColorScale(batch.AsSpan(0, read));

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

        internal static bool HasRgb(LasHeader header) => header.PointDataFormatId is 2 or 3 or 5 or 7 or 8 or 10;

        internal static float DetectColorScale(ReadOnlySpan<LasPoint> sample)
        {
            int count = Math.Min(sample.Length, ColorSampleSize);
            ushort max = 0;
            for (int i = 0; i < count; i++)
            {
                ref readonly var pt = ref sample[i];
                if (pt.R > max) max = pt.R;
                if (pt.G > max) max = pt.G;
                if (pt.B > max) max = pt.B;
            }

            return max > 0 && max <= 255
                ? 1.0f / 255.0f
                : 1.0f / 65535.0f;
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

            float t = spanZ > 0 ? (float)((source.Z - minZ) / spanZ) : 0.5f;
            point.SetHeightColor(Math.Clamp(t, 0f, 1f));
        }

        private static void ReportProgress(long loaded, long total, IProgress<int>? progress, ref int lastPct)
        {
            if (total <= 0) return;

            int pct = (int)(loaded * 100L / total);
            if (pct / 5 == lastPct / 5) return;

            lastPct = pct;
            progress?.Report(pct);
        }
    }
}
