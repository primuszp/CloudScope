using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

internal readonly record struct StonexBiasObservations(Vector3d Angles, double Seconds)
{
    public Vector3 Rate => Seconds > 0 ? (Vector3)(Angles / Seconds) : Vector3.Zero;
}

/// <summary>Estimates the body-frame zero-rate offset from consecutive stationary scans.</summary>
internal sealed class StonexGyroBias(double stationaryAngularResolution, StonexBiasObservations prior = default)
{
    private const double BlockSeconds = 4.8;
    private double _end = double.NaN, _blockSeconds;
    private Vector3d _blockAngles;
    public StonexBiasObservations Observations { get; private set; } = prior;
    public double ObservationSeconds => Observations.Seconds;
    public Vector3 Rate { get; private set; } = prior.Rate;

    public void Observe(double start, double end, Quaternion? stationaryDelta)
    {
        if (!stationaryDelta.HasValue || Math.Abs(start - _end) > .0001)
        {
            _blockSeconds = 0;
            _blockAngles = Vector3d.Zero;
        }
        _end = end;
        if (stationaryDelta is not { } q) return;
        double sine = q.Xyz.Length;
        if (sine > 0)
            _blockAngles += (Vector3d)q.Xyz * (Math.CopySign(2 * Math.Atan2(sine, Math.Abs(q.W)), q.W) / sine);
        _blockSeconds += end - start;
        if (_blockSeconds < BlockSeconds - .0001) return;
        // A resolved net turn over three motion-check windows invalidates this block.
        if (_blockAngles.Length < stationaryAngularResolution)
        {
            Observations = new(Observations.Angles + _blockAngles, ObservationSeconds + _blockSeconds);
            Rate = Observations.Rate;
        }
        _blockSeconds = 0;
        _blockAngles = Vector3d.Zero;
    }

    public Quaternion Correction(double seconds) => Correction(Rate, seconds);

    public static Quaternion Correction(Vector3 rate, double seconds)
    {
        float speed = rate.Length;
        return speed > 0 ? Quaternion.FromAxisAngle(rate / speed, (float)(-speed * seconds)) : Quaternion.Identity;
    }
}
