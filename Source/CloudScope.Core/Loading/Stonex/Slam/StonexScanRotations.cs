using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Interpolates the measured body rotation from each firing time into the scan-end frame.</summary>
internal sealed class StonexScanRotations
{
    private readonly Quaternion[] _toEnd;

    private StonexScanRotations(Quaternion[] fromStart)
    {
        var endInverse = fromStart[^1].Inverted();
        _toEnd = Array.ConvertAll(fromStart, q => (endInverse * q).Normalized());
    }

    public Quaternion AtFraction(double elapsed)
    {
        double step = Math.Clamp(elapsed, 0, 1) * (_toEnd.Length - 1);
        int i = Math.Min((int)step, _toEnd.Length - 2);
        return Quaternion.Slerp(_toEnd[i], _toEnd[i + 1], (float)(step - i));
    }

    public StonexScanRotations RemoveBias(Vector3 rate, double seconds, out Quaternion total)
    {
        Quaternion correction = StonexGyroBias.Correction(rate, seconds / (_toEnd.Length - 1));
        var fromStart = new Quaternion[_toEnd.Length];
        fromStart[0] = Quaternion.Identity;
        for (int i = 1; i < fromStart.Length; i++)
        {
            Quaternion step = _toEnd[i - 1].Inverted() * _toEnd[i];
            fromStart[i] = (fromStart[i - 1] * step * correction).Normalized();
        }
        total = fromStart[^1];
        return new(fromStart);
    }

    public static StonexScanRotations? Read(StonexGyroRecording gyro, StonexMountCalibration mount,
        double start, double end, CancellationToken cancellation, out Quaterniond? total)
    {
        int steps = Math.Max(1, (int)Math.Ceiling((end - start) / .01));
        var fromStart = new Quaternion[steps + 1];
        fromStart[0] = Quaternion.Identity;
        Quaterniond cumulative = Quaterniond.Identity;
        double previous = start;
        for (int i = 1; i <= steps; i++)
        {
            double next = i == steps ? end : start + (end - start) * i / steps;
            if (gyro.Integrate(previous, next, cancellation) is not { } measured)
            {
                total = null;
                return null;
            }
            cumulative = (cumulative * measured).Normalized();
            fromStart[i] = mount.BodyDelta(cumulative);
            previous = next;
        }
        total = cumulative;
        return new(fromStart);
    }
}
