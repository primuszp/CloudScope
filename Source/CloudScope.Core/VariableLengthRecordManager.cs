using System;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;
using System.Text;
using CloudScope.Library.Data;

namespace CloudScope.Library
{
    public class VariableLengthRecordManager
    {
        private readonly MemoryMappedViewAccessor _accessor;
        private readonly uint _numberOfVLRs;
        private readonly uint _vlrStartOffset;
        private readonly uint _pointDataOffset;

        public VariableLengthRecordManager(MemoryMappedViewAccessor accessor, uint numberOfVLRs, uint vlrStartOffset, uint pointDataOffset)
        {
            _accessor = accessor;
            _numberOfVLRs = numberOfVLRs;
            _vlrStartOffset = vlrStartOffset;
            _pointDataOffset = pointDataOffset;
        }

        public IEnumerable<(VariableLengthRecordHeader header, byte[] data)> GetVariableLengthRecords()
        {
            long offset = _vlrStartOffset;

            for (uint i = 0; i < _numberOfVLRs; i++)
            {
                if (offset > (long)_pointDataOffset - 54)
                    throw new System.IO.InvalidDataException("Truncated LAS variable-length record header.");
                var header = ReadStruct<VariableLengthRecordHeader>(offset);
                uint headerSize = 54;
                ushort dataSize = header.RecordLengthAfterHeader;

                if (dataSize > (long)_pointDataOffset - offset - headerSize)
                    throw new System.IO.InvalidDataException("LAS variable-length record overlaps point data.");
                byte[] data = new byte[dataSize];
                if (dataSize > 0)
                {
                    _accessor.ReadArray(offset + headerSize, data, 0, dataSize);
                }

                yield return (header, data);

                offset += headerSize + dataSize;
            }
        }

        public IEnumerable<(ExtendedVariableLengthRecordHeader header, byte[] data)> GetExtendedVariableLengthRecords(
            ulong evlrStartOffset, uint numberOfEVLRs, long fileSize)
        {
            ulong offset = evlrStartOffset;

            for (uint i = 0; i < numberOfEVLRs; i++)
            {
                if (fileSize < 60 || offset > (ulong)fileSize - 60)
                    throw new System.IO.InvalidDataException("Truncated LAS extended variable-length record header.");

                var header = ReadStruct<ExtendedVariableLengthRecordHeader>((long)offset);
                ulong headerSize = 60;
                ulong dataSize = header.RecordLengthAfterHeader;

                if (dataSize > (ulong)fileSize - offset - headerSize || dataSize > int.MaxValue)
                    throw new System.IO.InvalidDataException("Invalid LAS extended variable-length record size.");
                byte[] data = new byte[(int)dataSize];
                if (data.Length > 0)
                {
                    _accessor.ReadArray((long)(offset + headerSize), data, 0, data.Length);
                }

                yield return (header, data);

                offset += headerSize + dataSize;
            }
        }

        public unsafe string GetUserIdString(VariableLengthRecordHeader header) =>
            Encoding.ASCII.GetString(header.UserId, 16).TrimEnd('\0');

        public unsafe string GetDescriptionString(VariableLengthRecordHeader header) =>
            Encoding.ASCII.GetString(header.Description, 32).TrimEnd('\0');

        public unsafe string GetUserIdString(ExtendedVariableLengthRecordHeader header) =>
            Encoding.ASCII.GetString(header.UserId, 16).TrimEnd('\0');

        public unsafe string GetDescriptionString(ExtendedVariableLengthRecordHeader header) =>
            Encoding.ASCII.GetString(header.Description, 32).TrimEnd('\0');

        private T ReadStruct<T>(long offset) where T : struct
        {
            _accessor.Read(offset, out T result);
            return result;
        }
    }
}
