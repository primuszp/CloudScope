using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>
/// Causal gyro zero-rate estimate with a random-walk model, in the manner of LIO-SAM's IMU preintegration:
/// the bias may drift slowly, every LiDAR-registered window measures it from the difference between the
/// raw gyro rotation and the registered rotation, and every verified stop measures it directly.
/// </summary>
internal sealed class StonexGyroBiasFilter
{
    // Random-walk density of the zero-rate offset, rad/s per square-root second.
    internal const double RandomWalk = 1e-5;
    // Registered rotation noise per motion window, radians.
    internal const double RegistrationNoise = .002;
    // Rate noise of a verified 4.8 s stationary block, rad/s.
    internal const double StopNoise = 1e-4;
    internal const double WindowSeconds = 1;
    // A measurement further than this many standard deviations from the estimate is rejected.
    internal const double Gate = 3;

    private readonly IReadOnlyList<StonexStationaryBlock> _stops;
    private readonly double _randomWalk;
    private int _nextStop;
    private Vector3d _bias;
    private Vector3d _variance;
    // Sum of per-scan body-frame residual rotation vectors; each one is the offset times the scan duration.
    private Vector3d _residual;
    private double _windowSeconds;

    /// <param name="randomWalk">Random-walk density in rad/s per square-root second. The slow default suits a
    /// gyro-led attitude; the vendor engine follows a step within seconds, about 7e-4 with this window noise.</param>
    public StonexGyroBiasFilter(Vector3 initial, double initialSigma, IReadOnlyList<StonexStationaryBlock> stops,
        double randomWalk = RandomWalk)
    {
        if (!(randomWalk > 0) || !double.IsFinite(randomWalk)) throw new ArgumentOutOfRangeException(nameof(randomWalk));
        _randomWalk = randomWalk;
        _bias = (Vector3d)initial;
        _variance = new Vector3d(initialSigma * initialSigma);
        _stops = stops;
    }

    public Vector3 Rate => (Vector3)_bias;
    public int AcceptedStops { get; private set; }
    public int RejectedStops { get; private set; }
    public int AcceptedWindows { get; private set; }
    public int RejectedWindows { get; private set; }

    /// <summary>Lets the offset drift over an interval and applies every stop that ends by <paramref name="time"/>.</summary>
    public void Advance(double seconds, double time)
    {
        _variance += new Vector3d(_randomWalk * _randomWalk * Math.Max(0, seconds));
        while (_nextStop < _stops.Count && _stops[_nextStop].End <= time)
        {
            var stop = _stops[_nextStop++];
            if (Update((Vector3d)stop.GyroRate, StopNoise * StopNoise)) AcceptedStops++;
            else RejectedStops++;
        }
    }

    /// <summary>Accumulates one moving scan: raw body gyro rotation and registered body rotation.</summary>
    public void ObserveMotion(Quaternion rawGyro, Quaternion registered, double seconds)
    {
        // raw = registered * exp(bias * dt) in the scan's own body frame. Summing the per-scan vectors keeps a
        // constant body-frame offset whole while the body turns, which a product of window rotations would not.
        _residual += RotationVector((registered.Inverted() * rawGyro).Normalized());
        _windowSeconds += seconds;
        if (_windowSeconds < WindowSeconds) return;
        Vector3d measured = _residual / _windowSeconds;
        double noise = RegistrationNoise / _windowSeconds;
        if (Update(measured, noise * noise)) AcceptedWindows++;
        else RejectedWindows++;
        BreakWindow();
    }

    /// <summary>Discards a partial window, for example at a stop or a gyro gap.</summary>
    public void BreakWindow()
    {
        _residual = Vector3d.Zero;
        _windowSeconds = 0;
    }

    private bool Update(Vector3d measured, double noiseVariance)
    {
        Vector3d innovation = measured - _bias;
        for (int axis = 0; axis < 3; axis++)
            if (innovation[axis] * innovation[axis] > Gate * Gate * (_variance[axis] + noiseVariance)) return false;
        for (int axis = 0; axis < 3; axis++)
        {
            double gain = _variance[axis] / (_variance[axis] + noiseVariance);
            _bias[axis] += gain * innovation[axis];
            _variance[axis] *= 1 - gain;
        }
        return true;
    }

    internal static Vector3d RotationVector(Quaternion q)
    {
        double sine = q.Xyz.Length;
        return sine > 0 ? (Vector3d)q.Xyz * (Math.CopySign(2 * Math.Atan2(sine, Math.Abs(q.W)), q.W) / sine) : Vector3d.Zero;
    }
}
