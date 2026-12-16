using System.Buffers.Binary;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Integrates scan-interval rotations on the observed Feima I2000 wire layout.</summary>
internal sealed class StonexGyroRecording : IDisposable
{
    private const long WeekMicros = 604800_000000L;
    private const int ClockPeriod = 1 << 24;
    private const int AnchorLength = 22;
    private readonly FileStream _stream;
    private readonly double _scale;
    private readonly double _accelerationScale;
    // IMU reading at lidarTime + offset belongs to lidarTime.
    private readonly double _offset;
    private readonly byte[] _frame = new byte[87];
    private long _anchor;
    private Sample? _left, _right;
    private byte? _lastSequence;
    private bool _finished;

    public static StonexGyroRecording Open(string directory, double lidarTime, bool readAcceleration = false, double offset = 0)
    {
        string[] files = Directory.GetFiles(directory, "*.fmimr");
        if (files.Length > 1)
            files = files.Where(f => f.EndsWith("_Hp_Imu.fmimr", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (files.Length != 1)
            throw new InvalidDataException("Cannot identify one high-precision Stonex IMU. Select Lidar mode to use LiDAR alone.");
        return new(files[0], lidarTime, readAcceleration, offset);
    }

    internal StonexGyroRecording(string path, double lidarTime, bool readAcceleration = false, double offset = 0)
    {
        _offset = offset;
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        try
        {
            Span<byte> header = stackalloc byte[1024];
            _stream.ReadExactly(header);
            if (!header.StartsWith("feimarobotics-slam-imu\0"u8) || !header[50..].StartsWith("feima-i2000-imu\0"u8))
                throw new InvalidDataException("Unsupported Stonex IMU model. Select Lidar mode for this recording.");
            _scale = BinaryPrimitives.ReadDoubleLittleEndian(header[248..]) * 0.001;
            if (!double.IsFinite(_scale) || Math.Abs(_scale - 6.10865e-7) > 1e-9)
                throw new InvalidDataException("Unverified I2000 gyro scale. Select Lidar mode for this recording.");
            if (readAcceleration)
            {
                _accelerationScale = BinaryPrimitives.ReadDoubleLittleEndian(header[256..]);
                if (!double.IsFinite(_accelerationScale) || Math.Abs(_accelerationScale - .00015322890249) > 1e-9)
                    throw new InvalidDataException("Unverified I2000 accelerometer scale for two-pass reconstruction.");
            }

            // Captures may begin within a frame. Start at the first checksum-valid absolute clock anchor.
            byte[] prefix = new byte[16 * 1024];
            int count = _stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
            for (int i = 0; i <= count - AnchorLength; i++)
            {
                var frame = prefix.AsSpan(i, AnchorLength);
                if (!frame.StartsWith("FM"u8) || frame[3] != 0x41 || frame[4] != 0x10 || !ValidChecksum(frame)) continue;
                long time = BinaryPrimitives.ReadInt64LittleEndian(frame[5..]);
                if (time is < 0 or >= WeekMicros) continue;
                _anchor = UnixAnchor(time, checked((long)Math.Round(lidarTime * 1e6)));
                _stream.Position = 1024 + i + AnchorLength;
                return;
            }
            throw new InvalidDataException("No valid I2000 clock anchor near the start of the IMU recording.");
        }
        catch
        {
            _stream.Dispose();
            throw;
        }
    }

    // Calls follow scan order. Only fully bracketed intervals with consecutive samples supply a bound.
    public Quaterniond? Integrate(double start, double end, CancellationToken cancellation) =>
        Integrate(start, end, cancellation, out _);

    public Quaterniond? Integrate(double start, double end, CancellationToken cancellation, out Vector3? meanAcceleration)
    {
        meanAcceleration = null;
        if (end <= start) return null;
        _right ??= Next(cancellation);
        while (_right is { } before && before.Time <= start) Advance(cancellation);
        bool covered = _left.HasValue;
        Quaterniond rotation = Quaterniond.Identity;
        Vector3d accelerationIntegral = Vector3d.Zero;
        while (_right is { } b)
        {
            if (_left is { } a)
            {
                double dt = b.Time - a.Time;
                covered &= b.Consecutive && dt > 0 && dt <= .003;
                double lo = Math.Max(start, a.Time), hi = Math.Min(end, b.Time);
                if (hi > lo && dt > 0)
                {
                    double fraction = ((lo - a.Time) + (hi - a.Time)) / (2 * dt);
                    Vector3d rate = a.Rate + (b.Rate - a.Rate) * fraction;
                    // Midpoint integration in sensor axes. Opposing vibration samples cancel.
                    rotation *= new Quaterniond(rate * ((hi - lo) / 2), 1).Normalized();
                    if (_accelerationScale != 0)
                        accelerationIntegral += (a.Acceleration + (b.Acceleration - a.Acceleration) * fraction) * (hi - lo);
                }
            }
            if (b.Time >= end)
            {
                if (covered && _accelerationScale != 0) meanAcceleration = (Vector3)(accelerationIntegral / (end - start));
                return covered ? rotation.Normalized() : null;
            }
            Advance(cancellation);
        }
        return null;
    }

    private void Advance(CancellationToken cancellation)
    {
        _left = _right;
        _right = Next(cancellation);
    }

    // Start from a freshly opened reader to export the original samples in clock order.
    internal void ReadSamples(Action<double, Vector3d, Vector3d> accept, CancellationToken cancellation)
    {
        double previous = double.NegativeInfinity;
        while (Next(cancellation) is { } sample)
        {
            if (sample.Time <= previous) throw new InvalidDataException("Disordered I2000 sample timestamps.");
            accept(sample.Time, sample.Rate, sample.Acceleration);
            previous = sample.Time;
        }
    }

    private Sample? Next(CancellationToken cancellation)
    {
        while (!_finished)
        {
            cancellation.ThrowIfCancellationRequested();
            Span<byte> frame = _frame;
            if (_stream.ReadAtLeast(frame[..5], 5, false) < 5) break;
            int type = BinaryPrimitives.ReadUInt16LittleEndian(frame[3..]);
            // Known message IDs and payload sizes observed in X200GO recordings.
            // Auxiliary messages have their own sequence and do not advance the sample clock.
            int length = type switch
            {
                0x1b39 or 0x1041 or 0x1033 or 0x0ac8 or 0x5158 or 0x1659 or 0x1255 => frame[4] + 6,
                _ => 0
            };
            if (length == 0 || !frame.StartsWith("FM"u8))
                throw new InvalidDataException($"Unsupported I2000 frame at byte {_stream.Position - 5}.");
            frame = frame[..length];
            if (_stream.ReadAtLeast(frame[5..], length - 5, false) < length - 5) break;
            if (!ValidChecksum(frame)) throw new InvalidDataException($"Invalid I2000 checksum at byte {_stream.Position - length}.");
            if (type == 0x1041)
            {
                long micros = BinaryPrimitives.ReadInt64LittleEndian(frame[5..]);
                if (micros is < 0 or >= WeekMicros) throw new InvalidDataException("Invalid I2000 week timestamp.");
                long next = UnixAnchor(micros, _anchor);
                if (next <= _anchor) throw new InvalidDataException("Disordered I2000 clock anchors.");
                _anchor = next;
            }
            if (type != 0x1b39) continue;
            int tick = frame[5] | frame[6] << 8 | frame[7] << 16;
            const long sundayUnixMicros = -4L * 86400_000000L;
            long weekTime = (_anchor - sundayUnixMicros) % WeekMicros;
            long offset = TickOffset(tick, weekTime);
            double x = Channel(frame[20..]), y = Channel(frame[24..]), z = Channel(frame[28..]);
            bool consecutive = _lastSequence.HasValue && frame[2] == unchecked((byte)(_lastSequence.Value + 1));
            _lastSequence = frame[2];
            Vector3d acceleration = _accelerationScale == 0 ? Vector3d.Zero :
                new Vector3d(Channel(frame[8..]), Channel(frame[12..]), Channel(frame[16..])) * _accelerationScale;
            var sample = new Sample((_anchor + offset) * 1e-6 - _offset, new Vector3d(x, y, z) * _scale, acceleration, consecutive);
            if (_left is { } last && sample.Time <= last.Time)
                throw new InvalidDataException("Disordered I2000 sample timestamps.");
            return sample;
        }
        _finished = true;
        return null;
    }

    private static int Channel(ReadOnlySpan<byte> bytes) => (BinaryPrimitives.ReadInt32LittleEndian(bytes) << 4) >> 4;

    private static long TickOffset(int tick, long weekTime)
    {
        const int maxAge = 250_000;
        long offset = Nearest(tick - weekTime);
        if (Math.Abs(offset) <= maxAge && weekTime + offset is >= 0 and < WeekMicros) return offset;
        // The low 24 bits reset at Sunday midnight along with the full time of week.
        if (weekTime > WeekMicros - maxAge && tick < maxAge && WeekMicros - weekTime + tick <= maxAge)
            return WeekMicros - weekTime + tick;
        long previous = Nearest(tick - WeekMicros);
        if (weekTime < maxAge && previous < 0 && weekTime - previous <= maxAge)
            return previous - weekTime;
        throw new InvalidDataException("I2000 samples lost their absolute time anchor.");

        static long Nearest(long difference) => ((difference + ClockPeriod / 2) & (ClockPeriod - 1)) - ClockPeriod / 2;
    }

    private static long UnixAnchor(long weekTime, long near)
    {
        const long sundayUnixMicros = -4L * 86400_000000L;
        long epoch = sundayUnixMicros + weekTime;
        return epoch + (long)Math.Round((near - epoch) / (double)WeekMicros) * WeekMicros;
    }

    private static bool ValidChecksum(ReadOnlySpan<byte> frame)
    {
        int sum = 0;
        foreach (byte value in frame[..^1]) sum += value;
        return (byte)sum == frame[^1];
    }

    private readonly record struct Sample(double Time, Vector3d Rate, Vector3d Acceleration, bool Consecutive);
    public void Dispose() => _stream.Dispose();
}
