namespace CloudScope.Loading.Stonex;

public enum StonexRotorAxis { X, Y, Z }

public sealed partial record StonexSlamOptions
{
    public double StartSeconds { get; init; }
    public double FrameSeconds { get; init; } = .2;
    internal bool TrajectoryOnly { get; init; }
    public double DurationSeconds { get; init; } = 30;
    public StonexRotorAxis Axis { get; init; } = StonexRotorAxis.Y;
    public bool ReverseRotor { get; init; } = true;
    public float PhaseDegrees { get; init; }
    public double EncoderOffsetSeconds { get; init; }
    public bool UseGyro { get; init; }
    public bool UseMountCalibration { get; init; }
    public bool UseFactoryYaml { get; init; }
    public bool UseFactoryGnss { get; internal init; }
    public bool UseTimedDeskew { get; init; }
    public bool AutoCalibrate { get; init; }
    internal StonexRotorFit? AutomaticFit { get; init; }
    public bool ReadGyro => UseGyro || UseMountCalibration || UseFactoryYaml || UseTimedDeskew || UseGyroBiasSmoother || UsesSurveyCalibration;
    internal int? ReconstructionPacketStride { get; init; }
}
