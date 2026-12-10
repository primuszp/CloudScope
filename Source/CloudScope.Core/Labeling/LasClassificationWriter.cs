using System.Collections.Generic;
using System.IO;
using CloudScope.Library;

namespace CloudScope.Labeling
{
    /// <summary>
    /// Writes label classification codes back into a *copy* of a LAS file. The source is never
    /// modified. Each labeled point's classification byte is overwritten in place at its record
    /// offset. Formats 0–5 in LAS 1.1 or later reserve the high three bits for flags.
    /// LAS 1.0 and extended point formats use the whole classification byte.
    /// </summary>
    public static class LasClassificationWriter
    {
        public static string DefaultDestinationPath(string sourcePath)
        {
            string dir = Path.GetDirectoryName(sourcePath) ?? "";
            string name = Path.GetFileNameWithoutExtension(sourcePath);
            string ext = Path.GetExtension(sourcePath);
            return Path.Combine(dir, $"{name}_labeled{ext}");
        }

        /// <summary>Returns the number of point records updated.</summary>
        public static int Write(string sourcePath, string destinationPath, IReadOnlyDictionary<int, byte> sourceIndexToCode)
            => WriteRecords(sourcePath, destinationPath,
                sourceIndexToCode.Select(pair => KeyValuePair.Create((long)pair.Key, pair.Value)));

        /// <summary>Writes labels from a tile store using 64-bit LAS record numbers.</summary>
        public static int Write(string sourcePath, string destinationPath, IReadOnlyDictionary<long, byte> sourceIndexToCode)
            => WriteRecords(sourcePath, destinationPath, sourceIndexToCode);

        private static int WriteRecords(string sourcePath, string destinationPath, IEnumerable<KeyValuePair<long, byte>> sourceIndexToCode)
        {
            byte formatId;
            bool hasClassFlags;
            long pointDataOffset;
            int stride;
            long pointCount;
            using (var reader = new LasReader(sourcePath))
            {
                formatId = reader.Header.PointDataFormatId;
                hasClassFlags = reader.Header.VersionMinor != 0 && formatId <= 5;
                pointDataOffset = reader.Header.OffsetToPointData;
                stride = reader.Header.PointDataRecordLength;
                pointCount = reader.PointCount;
            }

            if (hasClassFlags)
                foreach (var (index, code) in sourceIndexToCode)
                    if (index >= 0 && index < pointCount && code > 31)
                        throw new InvalidDataException($"Classification {code} cannot be stored in this LAS format (0–31).");

            File.Copy(sourcePath, destinationPath, overwrite: true);
            int classOffset = formatId >= 6 ? 16 : 15;
            int written = 0;
            using var fs = new FileStream(destinationPath, FileMode.Open, FileAccess.ReadWrite);
            foreach (var (index, code) in sourceIndexToCode)
            {
                if (index < 0 || index >= pointCount)
                    continue;

                long offset = pointDataOffset + index * stride + classOffset;
                fs.Seek(offset, SeekOrigin.Begin);

                if (!hasClassFlags)
                {
                    fs.WriteByte(code);
                }
                else
                {
                    int old = fs.ReadByte();
                    if (old < 0) continue;
                    fs.Seek(offset, SeekOrigin.Begin);
                    // Preserve synthetic/keypoint/withheld flags (top 3 bits); class is 5 bits (0-31).
                    byte merged = (byte)((old & 0xE0) | (code & 0x1F));
                    fs.WriteByte(merged);
                }

                written++;
            }

            return written;
        }
    }
}
