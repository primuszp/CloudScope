using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

public readonly record struct StonexSlamResult(int Points, int Scans, int StationaryScans, int Loops, float? WorstRms)
{
    public int GyroCoveredScans { get; init; }
    public string? CalibrationReport { get; init; }
    public int GravityBlocks { get; init; }
    public int GravityConstrainedScans { get; init; }
    public int SurfaceRefinedScans { get; init; }
    public int SurfaceScansWithoutPlanes { get; init; }
    public int VehicleRefinedScans { get; init; }
    internal StonexCourseFit CourseFit { get; init; }
    public double GnssDriftDegreesPer1000Seconds => CourseFit.Rate * 180000 / Math.PI;
    public int StopGravityObservations { get; init; }
    public int GlobalLevelObservations { get; init; }
    public double GlobalLevelRadians { get; init; }
    public double BiasObservationSeconds { get; init; }
    public Vector3 BodyGyroBiasRadiansPerSecond { get; init; }
    internal StonexBiasObservations BiasObservations { get; init; }
    // Online gyro-bias filter: accepted / rejected stops and registered motion windows.
    public (int Stops, int RejectedStops, int Windows, int RejectedWindows) BiasFilterUpdates { get; init; }
    internal StonexGyroBiasSchedule? BiasSchedule { get; init; }
    internal StonexAdaptiveFit? AdaptiveFit { get; init; }
    public string? AdaptiveGnssReport => AdaptiveFit?.ToString();
    internal StonexHybridFit? HybridFit { get; init; }
    public string? HybridReport => HybridFit?.ToString();
    internal StonexKeyframeFit? KeyframeFit { get; init; }
    public string? KeyframeReport => KeyframeFit?.ToString();
    public string? SubmapReport { get; internal init; }
}
