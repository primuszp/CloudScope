using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using CloudScope.Library.Data;
using CloudScope.Library.Enums;
using CloudScope.Loading;

namespace CloudScope.Library
{
    /// <summary>
    /// LAS/LAZ record reader with support for all Point Data Record Formats (0-10),
    /// LAS versions 1.0-1.4, Variable Length Records (VLRs), and Extended VLRs.
    ///
    /// Point Data Record Format byte layout (LAS 1.4 spec):
    ///
    /// Legacy formats (0-5) — core 20 bytes:
    ///   [0-3]   X (int32)
    ///   [4-7]   Y (int32)
    ///   [8-11]  Z (int32)
    ///   [12-13] Intensity (uint16)
    ///   [14]    Return# (3b) | #Returns (3b) | ScanDir (1b) | EdgeOfFlight (1b)
    ///   [15]    Classification (5b) | Synthetic (1b) | KeyPoint (1b) | Withheld (1b)
    ///   [16]    Scan Angle Rank (int8, -90..+90)
    ///   [17]    User Data (uint8)
    ///   [18-19] Point Source ID (uint16)
    ///   Format 1, 4, 5: [20-27] GPS Time (double)
    ///   Format 2:       [20-25] RGB
    ///   Format 3, 5:    [28-33] RGB
    ///   Format 4:       [28-56] Waveform
    ///   Format 5:       [34-62] Waveform
    ///
    /// Extended formats (6-10) — core 30 bytes:
    ///   [0-3]   X (int32)
    ///   [4-7]   Y (int32)
    ///   [8-11]  Z (int32)
    ///   [12-13] Intensity (uint16)
    ///   [14]    Return# (4b) | #Returns (4b)
    ///   [15]    ClassFlags (4b) | ScannerChannel (2b) | ScanDir (1b) | EdgeOfFlight (1b)
    ///   [16]    Classification (uint8, 0-255)
    ///   [17]    User Data (uint8)
    ///   [18-19] Scan Angle (int16, 0.006 deg/unit)
    ///   [20-21] Point Source ID (uint16)
    ///   [22-29] GPS Time (double, mandatory)
    ///   Format 7, 8, 10: [30-35] RGB
    ///   Format 8:        [36-37] NIR
    ///   Format 9:        [30-58] Waveform
    ///   Format 10:       [36-37] NIR, [38-66] Waveform
    /// </summary>
    public sealed class LasReader : IDisposable
    {
        private readonly MemoryMappedFile _mmf;
        private readonly MemoryMappedViewAccessor _accessor;
        private readonly LasHeader _header;
        private readonly long _fileSize;
        private readonly long _pointCount;
        private readonly VariableLengthRecordManager _vlrManager;
        private readonly LazPointReader? _laz;
        public bool IsCompressed { get; }
        internal int PreferredBatchPoints(int maximum) => IsCompressed ? maximum : Math.Min(maximum, Math.Max(1, 32 * 1024 * 1024 / _header.PointDataRecordLength));

        public LasHeader Header => _header;
        public long PointCount => _pointCount;
        public VariableLengthRecordManager VlrManager => _vlrManager;

        public LasReader(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("LAS file not found.", path);

            _fileSize = new FileInfo(path).Length;

            if (_fileSize < 227)
                throw new InvalidDataException("Truncated LAS public header (at least 227 bytes required).");

            _mmf = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            MemoryMappedViewAccessor? accessor = null;
            try
            {
                _accessor = accessor = _mmf.CreateViewAccessor(0, _fileSize, MemoryMappedFileAccess.Read);
                // Older headers are shorter than HeaderBlock. Never read point bytes as
                // LAS 1.4 extensions, or read beyond a small, valid legacy file.
                var bytes = new byte[Marshal.SizeOf<HeaderBlock>()];
                _accessor.ReadArray(0, bytes, 0, 227);
                int headerSize = BitConverter.ToUInt16(bytes, 94);
                if (headerSize < 227 || headerSize > _fileSize)
                    throw new InvalidDataException("Invalid LAS header size.");
                if (headerSize > 227)
                    _accessor.ReadArray(227, bytes, 227, Math.Min(headerSize, bytes.Length) - 227);
                IsCompressed = (bytes[104] & 128) != 0;
                bytes[104] &= 0x7f;
                _header = new LasHeader(MemoryMarshal.Read<HeaderBlock>(bytes));
                ValidateHeader();

                _pointCount = _header.NumberOfPointRecords;
                if (_header.VersionMinor >= 4)
                {
                    ulong extendedCount = _accessor.ReadUInt64(247);
                    if (extendedCount > long.MaxValue)
                        throw new InvalidDataException("LAS point count exceeds the supported address range.");
                    // In 1.4 the extended count is authoritative, including an empty cloud.
                    _pointCount = (long)extendedCount;
                }
                if (!IsCompressed && _pointCount > (_fileSize - _header.OffsetToPointData) / _header.PointDataRecordLength)
                    throw new InvalidDataException("LAS point records are truncated or the declared count is invalid.");

                _vlrManager = new VariableLengthRecordManager(_accessor,
                    _header.NumberOfVariableLengthRecords, _header.HeaderSize, _header.OffsetToPointData);
                if (IsCompressed) _laz = new LazPointReader(path, _header);
            }
            catch
            {
                accessor?.Dispose();
                _mmf.Dispose();
                throw;
            }
        }

        private void ValidateHeader()
        {
            if (_header.FileSignature != "LASF")
                throw new InvalidDataException("Invalid LAS file signature.");
            if (_header.VersionMajor != 1 || _header.VersionMinor > 4)
                throw new InvalidDataException("Supported LAS versions are 1.0 through 1.4.");
            int minimumHeader = _header.VersionMinor >= 4 ? 375 : _header.VersionMinor == 3 ? 235 : 227;
            if (_header.HeaderSize < minimumHeader || _header.OffsetToPointData < _header.HeaderSize || _header.OffsetToPointData > _fileSize)
                throw new InvalidDataException("Invalid LAS header size or point data offset.");
            byte format = _header.PointDataFormatId;
            if ((format & 0xC0) != 0)
                throw new InvalidDataException("Unsupported LAS point encoding flags.");
            int[] lengths = [20, 28, 26, 34, 57, 63, 30, 36, 38, 59, 67];
            if (format >= lengths.Length || _header.PointDataRecordLength < lengths[format])
                throw new InvalidDataException("Invalid LAS point format or record length.");
            if ((format >= 6 && _header.VersionMinor < 4) || (format >= 4 && _header.VersionMinor < 3))
                throw new InvalidDataException("The point format is incompatible with the LAS version.");
            if (!double.IsFinite(_header.XScaleFactor) || _header.XScaleFactor <= 0 ||
                !double.IsFinite(_header.YScaleFactor) || _header.YScaleFactor <= 0 ||
                !double.IsFinite(_header.ZScaleFactor) || _header.ZScaleFactor <= 0 ||
                !double.IsFinite(_header.XOffset) || !double.IsFinite(_header.YOffset) || !double.IsFinite(_header.ZOffset))
                throw new InvalidDataException("LAS coordinate scales and offsets must be finite, with positive scales.");
            if (!double.IsFinite(_header.MinX) || !double.IsFinite(_header.MaxX) || _header.MinX > _header.MaxX ||
                !double.IsFinite(_header.MinY) || !double.IsFinite(_header.MaxY) || _header.MinY > _header.MaxY ||
                !double.IsFinite(_header.MinZ) || !double.IsFinite(_header.MaxZ) || _header.MinZ > _header.MaxZ)
                throw new InvalidDataException("Invalid LAS coordinate bounds.");
        }

        /// <summary>
        /// Streams all point records using a single reused buffer (zero GC allocation per point).
        /// Supports all Point Data Record Formats 0-10.
        /// For maximum throughput on large files use FillBuffer() instead.
        /// </summary>
        public IEnumerable<LasPoint> GetPoints()
        {
            if (_laz != null)
            {
                var decoded = new LasPoint[(int)Math.Min(PointCount, 65536)];
                for (long start = 0; start < PointCount;)
                {
                    int count = ReadBatch(start, decoded, decoded.Length);
                    for (int i = 0; i < count; i++) yield return decoded[i];
                    start += count;
                }
                yield break;
            }
            int stride = _header.PointDataRecordLength;
            int chunkPoints = (int)Math.Min(PointCount, PreferredBatchPoints(65536));
            byte[] raw = new byte[chunkPoints * stride];
            for (long start = 0; start < PointCount;)
            {
                int count = (int)Math.Min(chunkPoints, PointCount - start);
                _accessor.ReadArray(_header.OffsetToPointData + start * stride, raw, 0, count * stride);
                for (int i = 0; i < count; i++)
                    yield return ParsePoint(raw.AsSpan(i * stride, stride));
                start += count;
            }
        }

        /// <summary>
        /// Fills a pre-allocated array with parsed points. Uses sequential I/O (one chunk at
        /// a time) so the OS read-ahead prefetcher stays effective, then parses each chunk in
        /// parallel across all CPU cores.  Prefer GetPoints() for streaming use-cases to avoid
        /// allocating a large intermediate LasPoint[].
        /// Returns the number of points written.
        /// </summary>
        public long FillBuffer(LasPoint[] buffer, long maxPoints = 0)
        {
            int count = (int)Math.Min(PointCount, buffer.Length);
            if (maxPoints > 0) count = (int)Math.Min(count, maxPoints);
            if (_laz != null) return _laz.Read(0, buffer.AsSpan(0, count));

            int chunkPoints = PreferredBatchPoints(1 << 17);
            byte[] raw = new byte[Math.Min(chunkPoints, count) * _header.PointDataRecordLength];
            for (int start = 0; start < count;)
            {
                int batch = Math.Min(chunkPoints, count - start);
                ReadLasBatch(start, buffer, start, batch, raw);
                start += batch;
            }
            return count;
        }

        /// <summary>
        /// Reads a contiguous point range into a caller-owned buffer.
        /// This avoids iterator overhead while keeping peak memory bounded by the batch size.
        /// </summary>
        public int ReadBatch(long startIndex, LasPoint[] buffer, int count)
            => ReadBatch(startIndex, buffer, count, null);

        /// <summary>
        /// Reads a contiguous point range using caller-owned point and raw byte buffers.
        /// </summary>
        public int ReadBatch(long startIndex, LasPoint[] buffer, int count, byte[]? rawBuffer)
        {
            if (startIndex < 0 || startIndex >= PointCount || count <= 0 || buffer.Length == 0)
                return 0;

            int actual = (int)Math.Min(Math.Min(PreferredBatchPoints(count), buffer.Length), PointCount - startIndex);
            if (_laz != null) return _laz.Read(startIndex, buffer.AsSpan(0, actual));

            int byteCount = actual * _header.PointDataRecordLength;
            if (rawBuffer == null || rawBuffer.Length < byteCount) rawBuffer = new byte[byteCount];
            ReadLasBatch(startIndex, buffer, 0, actual, rawBuffer);
            return actual;
        }

        private void ReadLasBatch(long startIndex, LasPoint[] buffer, int destinationIndex, int count, byte[] raw)
        {
            int stride = _header.PointDataRecordLength;
            _accessor.ReadArray(_header.OffsetToPointData + startIndex * stride, raw, 0, count * stride);
            Parallel.For(0, count, i =>
                buffer[destinationIndex + i] = ParsePoint(raw.AsSpan(i * stride, stride)));
        }

        private LasPoint ParsePoint(ReadOnlySpan<byte> data)
        {
            byte formatId = _header.PointDataFormatId;
            var p = new LasPoint
            {
                X = MemoryMarshal.Read<int>(data) * _header.XScaleFactor + _header.XOffset,
                Y = MemoryMarshal.Read<int>(data[4..]) * _header.YScaleFactor + _header.YOffset,
                Z = MemoryMarshal.Read<int>(data[8..]) * _header.ZScaleFactor + _header.ZOffset,
                Intensity = MemoryMarshal.Read<ushort>(data[12..])
            };

            if (formatId <= 5)
                ParseLegacy(data, formatId, _header.VersionMinor != 0, ref p);
            else
                ParseExtended(data, formatId, ref p);

            return p;
        }

        // ── Legacy formats (0-5) ────────────────────────────────────────────────
        private static void ParseLegacy(ReadOnlySpan<byte> data, byte fmt, bool hasClassFlags, ref LasPoint p)
        {
            // Byte 14: return info (3+3+1+1 bits)
            byte retByte = data[14];
            p.ReturnNumber = (byte)(retByte & 0x07);
            p.NumberOfReturns = (byte)((retByte >> 3) & 0x07);
            p.ScanDirectionFlag = (sbyte)((retByte >> 6) & 0x01);
            p.EdgeOfFlightLine = (retByte & 0x80) != 0;

            // LAS 1.0 uses all eight bits for the class. LAS 1.1 introduced the three flags.
            byte cls = data[15];
            p.Classification = (ClassificationType)(hasClassFlags ? cls & 0x1F : cls);
            p.ClassificationSynthetic = hasClassFlags && (cls & 0x20) != 0;
            p.ClassificationKeyPoint = hasClassFlags && (cls & 0x40) != 0;
            p.ClassificationWithheld = hasClassFlags && (cls & 0x80) != 0;

            p.ScanAngleRank = (sbyte)data[16];
            p.UserData = data[17];
            p.PointSourceId = MemoryMarshal.Read<ushort>(data.Slice(18));

            if (fmt is 1 or 3 or 4 or 5)
                p.GpsTime = MemoryMarshal.Read<double>(data[20..]);
            if (fmt is 2 or 3 or 5)
                ParseRgb(data[(fmt == 2 ? 20 : 28)..], ref p);
            if (fmt is 4 or 5)
                p.ReadWaveform(data[(fmt == 4 ? 28 : 34)..]);
        }

        // ── Extended formats (6-10) ─────────────────────────────────────────────
        private static void ParseExtended(ReadOnlySpan<byte> data, byte fmt, ref LasPoint p)
        {
            // Byte 14: return number (4b) + number of returns (4b)
            byte retByte = data[14];
            p.ReturnNumber = (byte)(retByte & 0x0F);
            p.NumberOfReturns = (byte)((retByte >> 4) & 0x0F);

            // Byte 15: classification flags (4b) + scanner channel (2b) + scan dir (1b) + edge (1b)
            byte flags = data[15];
            p.ClassificationSynthetic = (flags & 0x01) != 0;
            p.ClassificationKeyPoint = (flags & 0x02) != 0;
            p.ClassificationWithheld = (flags & 0x04) != 0;
            p.ClassificationOverlap = (flags & 0x08) != 0;
            p.ScannerChannel = (byte)((flags >> 4) & 0x03);
            p.ScanDirectionFlag = (sbyte)((flags >> 6) & 0x01);
            p.EdgeOfFlightLine = (flags & 0x80) != 0;

            // Byte 16: classification (full byte = 0-255)
            p.Classification = (ClassificationType)data[16];
            p.UserData = data[17];

            // Byte 18-19: scan angle (int16, 0.006 deg/unit, -30000..+30000)
            p.ScanAngle = MemoryMarshal.Read<short>(data.Slice(18));
            p.PointSourceId = MemoryMarshal.Read<ushort>(data.Slice(20));

            // Byte 22-29: GPS Time (mandatory for all extended formats)
            p.GpsTime = MemoryMarshal.Read<double>(data.Slice(22));

            if (fmt is 7 or 8 or 10)
                ParseRgb(data[30..], ref p);
            if (fmt is 8 or 10)
                p.NIR = MemoryMarshal.Read<ushort>(data[36..]);
            if (fmt is 9 or 10)
                p.ReadWaveform(data[(fmt == 9 ? 30 : 38)..]);
        }

        private static void ParseRgb(ReadOnlySpan<byte> rgb, ref LasPoint p)
        {
            p.R = MemoryMarshal.Read<ushort>(rgb);
            p.G = MemoryMarshal.Read<ushort>(rgb[2..]);
            p.B = MemoryMarshal.Read<ushort>(rgb[4..]);
        }

        public void Dispose()
        {
            _laz?.Dispose();
            _accessor?.Dispose();
            _mmf?.Dispose();
        }
    }
}
