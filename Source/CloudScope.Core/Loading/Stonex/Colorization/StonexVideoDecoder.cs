using System.Diagnostics;
using System.Text;

namespace CloudScope.Loading.Stonex;

internal interface IStonexVideoFrames : IDisposable
{
    ReadOnlySpan<byte> Frame(int index);
}

/// <summary>Sequential HEVC decoder. PPM headers check the raster size before applying a pixel mask.</summary>
internal sealed class StonexVideoDecoder(string path, int width, int height, CancellationToken token) : IStonexVideoFrames
{
    private readonly byte[] _header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
    private readonly byte[] _buffer = new byte[checked(width * height * 3)];
    private Process? _process;
    private Task<string>? _errors;
    private CancellationTokenRegistration _registration;
    private int _index = -1;

    public ReadOnlySpan<byte> Frame(int index)
    {
        token.ThrowIfCancellationRequested();
        if (_process == null)
        {
            // Raw HEVC cannot be accurately sought by seconds. Trim by decode order, never by nominal fps.
            var start = new ProcessStartInfo("ffmpeg")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList =
                {
                    "-nostdin", "-loglevel", "error", "-xerror", "-threads", "3", "-i", path, "-an",
                    "-vf", $"trim=start_frame={index}", "-fps_mode", "passthrough", "-pix_fmt", "rgb24",
                    "-threads", "1", "-c:v", "ppm", "-f", "image2pipe", "pipe:1"
                }
            };
            _process = Process.Start(start) ?? throw new IOException("Unable to start ffmpeg.");
            _errors = _process.StandardError.ReadToEndAsync();
            _registration = token.Register(Stop);
            _index = index - 1;
        }
        if (index < _index) throw new InvalidDataException("Camera frames requested out of order.");
        if (index == _index) return _buffer;
        var stream = _process.StandardOutput.BaseStream;
        Span<byte> header = stackalloc byte[_header.Length];
        while (_index < index)
        {
            try
            {
                stream.ReadExactly(header);
                if (!header.SequenceEqual(_header)) throw new InvalidDataException($"Video size differs from calibration: {path}.");
                stream.ReadExactly(_buffer);
                _index++;
            }
            catch (EndOfStreamException ex)
            {
                token.ThrowIfCancellationRequested();
                throw new InvalidDataException($"Missing frame {_index + 1} in {path}. {_errors!.GetAwaiter().GetResult()}", ex);
            }
        }
        return _buffer;
    }

    private void Stop()
    {
        try { if (_process is { HasExited: false }) _process.Kill(); }
        catch (InvalidOperationException) { } // decoder stopped while cancelling
    }

    public void Dispose()
    {
        _registration.Dispose();
        Stop();
        _process?.WaitForExit();
        _process?.Dispose();
    }
}
