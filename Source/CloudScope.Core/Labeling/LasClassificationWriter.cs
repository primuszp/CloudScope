using System.Collections.Generic;
using System.IO;
using CloudScope.Library;
using CloudScope.Loading;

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
                if (reader.IsCompressed) throw new InvalidOperationException("Classification patch export requires an uncompressed LAS source. LAZ annotations can be saved in the project or as JSON.");
                formatId = reader.Header.PointDataFormatId;
                hasClassFlags = reader.Header.VersionMinor != 0 && formatId <= 5;
                pointDataOffset = reader.Header.OffsetToPointData;
                stride = reader.Header.PointDataRecordLength;
                pointCount = reader.PointCount;
            }

            if (FilePathIdentity.SamePath(sourcePath, destinationPath))
                throw new ArgumentException("Classification output must differ from the source file.", nameof(destinationPath));
            if (hasClassFlags && sourceIndexToCode.Any(pair => pair.Key >= 0 && pair.Key < pointCount && pair.Value > 31))
                throw new InvalidDataException("Legacy LAS formats 0-5 can store only classification codes 0-31.");

            string temporary = Path.GetFullPath(destinationPath) + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(sourcePath, temporary);
                int written = WriteRecords(temporary);
                File.Move(temporary, destinationPath, overwrite: true);
                return written;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }

            int WriteRecords(string output)
            {
                bool extended = formatId >= 6;
                int classOffset = extended ? 16 : 15;

                int written = 0;
                using var fs = new FileStream(output, FileMode.Open, FileAccess.ReadWrite);
                foreach (var (index, code) in sourceIndexToCode)
                {
                    if (index < 0 || index >= pointCount)
                        continue;

                    long offset = pointDataOffset + (long)index * stride + classOffset;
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
}
