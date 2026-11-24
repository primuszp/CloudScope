using System.Buffers.Binary;

namespace CloudScope.Loading.Stonex;

/// <summary>Reads the timestamped Feima raster-1 rotor ticks present in X200GO captures.</summary>
internal sealed class StonexEncoderRecording : IDisposable
{
    private const int HeaderLength = 1024;
    private const int RecordLength = 21;
    private const double Week = 7 * 86400;
    private readonly FileStream _stream;
    private readonly double _weekStart;
    private readonly double _firstTimeOfWeek;
    private long _next;

    public StonexEncoderRecording(string path, double lidarUnixTime)
    {
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        try
        {
            Span<byte> header = stackalloc byte[HeaderLength];
            _stream.ReadExactly(header);
            long payload = _stream.Length - HeaderLength;
            if (!header.StartsWith("feimarobotics-slam-raster"u8) || !header[50..].StartsWith("feima-raster-1"u8) ||
                payload < 2 * RecordLength || payload % RecordLength != 0)
                throw new InvalidDataException("Expected an X200GO raster-1 header followed by complete rotor records.");
            TicksPerTurn = BinaryPrimitives.ReadInt32LittleEndian(header[232..]);
            if (TicksPerTurn is < 2 or > 65_536)
                throw new InvalidDataException("The rotor encoder resolution is invalid.");
            Count = payload / RecordLength;
            _firstTimeOfWeek = ReadRaw(0).Time;

            // Unix time starts on a Thursday. Raster timestamps count from Sunday
            // and lack the calendar date, so choose the week closest to the LiDAR.
            double midnightSunday = Math.Floor((lidarUnixTime + 4 * 86400) / Week) * Week - 4 * 86400;
            _weekStart = midnightSunday + Math.Round((lidarUnixTime - midnightSunday - _firstTimeOfWeek) / Week) * Week;
        }
        catch
        {
            _stream.Dispose();
            throw;
        }
    }

    public int TicksPerTurn { get; }
    public long Count { get; }

    public EncoderSample Read(long index)
    {
        var (time, ticks) = ReadRaw(index);
        if (time < _firstTimeOfWeek - Week / 2) time += Week;
        return new(_weekStart + time, ticks);
    }

    public long FindAtOrAfter(double time)
    {
        long first = 0, end = Count;
        while (first < end)
        {
            long middle = first + (end - first) / 2;
            if (Read(middle).Time < time) first = middle + 1;
            else end = middle;
        }
        return first;
    }

    private EncoderSample ReadRaw(long index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        if (index != _next) _stream.Position = HeaderLength + index * RecordLength;
        Span<byte> record = stackalloc byte[RecordLength];
        _stream.ReadExactly(record);
        _next = index + 1;
        uint nanoseconds = BinaryPrimitives.ReadUInt32LittleEndian(record[9..]);
        int ticks = BinaryPrimitives.ReadUInt16LittleEndian(record[14..]);
        if (!record.StartsWith("FM"u8) || record[5] >= 7 || record[6] >= 24 ||
            record[7] >= 60 || record[8] >= 60 || record[13] != 0 || nanoseconds >= 1_000_000_000 ||
            ticks >= TicksPerTurn)
            throw new InvalidDataException($"Invalid Stonex rotor record at index {index:N0}.");
        double time = record[5] * 86400 + record[6] * 3600 + record[7] * 60 + record[8] + nanoseconds * 1e-9;
        return new(time, ticks);
    }

    public void Dispose() => _stream.Dispose();
}

internal readonly record struct EncoderSample(double Time, int Ticks)
{
    public double AngleAt(EncoderSample next, double time, int resolution)
    {
        double gap = next.Time - Time;
        if (gap <= 0 || gap > 0.05 || time < Time || time > next.Time)
            throw new InvalidDataException("Missing or disordered Stonex encoder samples at a LiDAR firing time.");
        int delta = next.Ticks - Ticks;
        if (delta > resolution / 2) delta -= resolution;
        if (delta < -resolution / 2) delta += resolution;
        return (Ticks + delta * ((time - Time) / gap)) * (2 * Math.PI / resolution);
    }
}
