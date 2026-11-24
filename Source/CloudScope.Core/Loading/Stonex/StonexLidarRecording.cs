using System.Buffers.Binary;

namespace CloudScope.Loading.Stonex;

/// <summary>Sequential and indexed access to the Feima container of Hesai XT v6.1 packets.</summary>
internal sealed class StonexLidarRecording : IDisposable
{
    private const int HeaderLength = 1024;
    internal const int PacketLength = 820;
    private readonly FileStream _stream;
    private readonly byte[] _packet = new byte[PacketLength];
    private long _nextPacket;

    public StonexLidarRecording(string path)
    {
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        try
        {
            ReadOnlySpan<byte> signature = "feimarobotics-slam-lidar"u8;
            Span<byte> header = stackalloc byte[signature.Length];
            _stream.ReadExactly(header);
            long payload = _stream.Length - HeaderLength;
            if (!header.SequenceEqual(signature) || payload < PacketLength || payload % PacketLength != 0)
                throw new InvalidDataException("Expected an X200GO Feima LiDAR header followed by complete 820-byte packets.");
            Count = payload / PacketLength;
            _stream.Position = HeaderLength;
        }
        catch
        {
            _stream.Dispose();
            throw;
        }
    }

    public long Count { get; }

    public StonexLidarPacket Read(long index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        if (index != _nextPacket) _stream.Position = HeaderLength + index * PacketLength;
        _stream.ReadExactly(_packet);
        _nextPacket = index + 1;
        if (!_packet.AsSpan(0, 4).SequenceEqual((ReadOnlySpan<byte>)[0xee, 0xff, 6, 1]) ||
            _packet[6] != StonexLidarPacket.Channels || _packet[7] != StonexLidarPacket.Blocks || _packet[9] == 0)
            throw new InvalidDataException($"Unsupported Hesai XT packet at index {index:N0}.");
        return new StonexLidarPacket(_packet);
    }

    public long FindAtOrAfter(double time)
    {
        long first = 0, end = Count;
        while (first < end)
        {
            long middle = first + (end - first) / 2;
            if (Read(middle).UnixTime < time) first = middle + 1;
            else end = middle;
        }
        return first;
    }

    public void Dispose() => _stream.Dispose();
}

/// <summary>A borrowed view of a packet, valid until the next read from the recording.</summary>
internal readonly ref struct StonexLidarPacket(ReadOnlySpan<byte> bytes)
{
    internal const int Channels = 32;
    internal const int Blocks = 6;
    private const int BodyOffset = 12;
    private const int BlockLength = 2 + Channels * 4;
    private readonly ReadOnlySpan<byte> _bytes = bytes;

    public uint Sequence => BinaryPrimitives.ReadUInt32LittleEndian(_bytes[816..]);
    public int MotorRpm => BinaryPrimitives.ReadUInt16LittleEndian(_bytes[803..]);
    public int Echoes => _bytes[10] switch { 1 or 2 or 3 => _bytes[10], _ => 1 };
    public double UnixTime
    {
        get
        {
            uint microseconds = BinaryPrimitives.ReadUInt32LittleEndian(_bytes[811..]);
            if (microseconds >= 1_000_000 || _bytes[805] < 70)
                throw new InvalidDataException("Hesai XT packet lacks a supported UTC date and time.");
            try
            {
                var utc = new DateTimeOffset(1900 + _bytes[805], _bytes[806], _bytes[807],
                    _bytes[808], _bytes[809], _bytes[810], TimeSpan.Zero);
                return utc.ToUnixTimeSeconds() + microseconds * 1e-6;
            }
            catch (ArgumentOutOfRangeException ex)
            {
                throw new InvalidDataException("Invalid Hesai XT UTC date and time.", ex);
            }
        }
    }

    public int AzimuthHundredths(int block) =>
        BinaryPrimitives.ReadUInt16LittleEndian(_bytes[(BodyOffset + block * BlockLength)..]);

    public double FiringOffsetSeconds(int block, int channel) =>
        (-(Blocks - 1 - block) / Echoes * 50 + 6 + 2.888 * (channel % 16)) * 1e-6;

    public int DistanceMillimetres(int block, int channel) =>
        BinaryPrimitives.ReadUInt16LittleEndian(_bytes[ChannelOffset(block, channel)..]) * _bytes[9];

    public byte Reflectivity(int block, int channel) => _bytes[ChannelOffset(block, channel) + 2];

    private static int ChannelOffset(int block, int channel) => BodyOffset + block * BlockLength + 2 + channel * 4;
}
