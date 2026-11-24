using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Estimates the body-frame zero-rate offset from consecutive stationary scans.</summary>
internal sealed class StonexGyroBias(double stationaryAngularResolution)
{
    private const double BlockSeconds = 4.8;
    private double _end = double.NaN, _blockSeconds;
    private Vector3d _blockAngles, _acceptedAngles;
    public double ObservationSeconds { get; private set; }
    public Vector3 Rate { get; private set; }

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
            ObservationSeconds += _blockSeconds;
            _acceptedAngles += _blockAngles;
            Rate = (Vector3)(_acceptedAngles / ObservationSeconds);
        }
        _blockSeconds = 0;
        _blockAngles = Vector3d.Zero;
    }

    public Quaternion Correction(double seconds)
    {
        float speed = Rate.Length;
        return speed > 0 ? Quaternion.FromAxisAngle(Rate / speed, (float)(-speed * seconds)) : Quaternion.Identity;
    }
}
