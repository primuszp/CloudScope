using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

// Opt-in research estimators.
public sealed partial record StonexSlamOptions
{
    internal bool TraceRotations { get; init; }
    internal bool HalveVehicleIcpCorrection { get; init; }
    public bool UseGnssCourse { get; private init; }
    public StonexSlamOptions WithDenseGnssCourse() => this with
    {
        UseVehicleTurn = true, UseGnssCourse = true, FrameSeconds = .1, ReconstructionPacketStride = 1
    };
    public bool UseTwoPass { get; init; }
    public bool UseVehicle { get; init; }
    public bool UseVehicleTurn { get; init; }
    // Replay the selected Vehicle interval from the last scan to the first.
    public bool ReverseVehicleReplay { get; init; }
    public bool UseSurfaceFusion { get; init; }
    // Level the finished trajectory with the accelerometer vertical at every verified stop.
    public bool UseStopGravity { get; init; }
    // Hold the orientation on the bias-corrected gyro, with the zero-rate offset interpolated between stops.
    public bool UseGyroAttitude { get; init; }
    internal float GyroAttitudeRefinementRadiansPerSecond { get; init; }
    // Estimate the gyro zero-rate offset online from registered rotation and verified stops (random walk).
    public bool UseGyroBiasFilter { get; init; }
    // Random-walk density of the bias filter (rad/s per square-root second); zero keeps the slow default.
    internal double GyroBiasRandomWalk { get; init; }
    // Two passes: the bias filter registers the recording, a batch smoother fits the gyro offset over the whole
    // recording (stops, gravity between stops, LiDAR residuals), and the second pass follows the corrected gyro.
    public bool UseGyroBiasSmoother { get; init; }
    // Let the smoother also use the GNSS RMC course in straight travel as a heading anchor.
    internal bool SmootherUsesGnss { get; init; }
    public bool AdaptiveGnss { get; private init; }
    public bool HybridRegistration { get; private init; }
    public bool AdaptivePlaneWeights { get; private init; }
    public bool JointKeyframes { get; private init; }
    public bool MotionHeight { get; private init; }
    public bool HorizontalFusion { get; private init; }
    public bool LocalFusion { get; private init; }
    public bool PoseFusion { get; private init; }
    public bool LateralConstraint { get; private init; }
    public bool SubmapRegistration { get; private init; }
    public bool LongRangeRegistration { get; private init; }
    public bool PlaneConfidence { get; private init; }
    public bool ContinuousGnss { get; private init; }
    public bool MultiScaleGnss { get; private init; }
    public bool DeformGnss { get; private init; }
    public bool RobustGnss { get; private init; }
    public bool StrainGnss { get; private init; }
    public StonexSlamOptions WithStrainGnss() => WithRobustGnss() with { StrainGnss = true };
    public StonexSlamOptions WithRobustGnss() => WithDeformGnss() with { RobustGnss = true };
    public StonexSlamOptions WithDeformGnss() => WithMultiScaleGnss() with { DeformGnss = true };
    public StonexSlamOptions WithMultiScaleGnss() => WithContinuousGnss() with { MultiScaleGnss = true };
    public StonexSlamOptions WithContinuousGnss() => WithPlaneConfidence() with { ContinuousGnss = true };
    public StonexSlamOptions WithPlaneConfidence() => WithLongRangeRegistration() with { PlaneConfidence = true };
    public StonexSlamOptions WithLongRangeRegistration() => WithSubmapRegistration() with { LongRangeRegistration = true };
    public StonexSlamOptions WithSubmapRegistration() => WithLateralConstraint() with { SubmapRegistration = true };
    public StonexSlamOptions WithLateralConstraint() => WithPoseFusion() with { LateralConstraint = true };
    public StonexSlamOptions WithPoseFusion() => WithLocalFusion() with { PoseFusion = true };
    public StonexSlamOptions WithLocalFusion() => WithHorizontalFusion() with { LocalFusion = true };
    public StonexSlamOptions WithHorizontalFusion() => WithMotionHeight() with { HorizontalFusion = true };
    public StonexSlamOptions WithMotionHeight() => WithAdaptiveGnss() with { JointKeyframes = true, MotionHeight = true };
    public StonexSlamOptions WithJointKeyframes() => WithAdaptiveGnss(weighted: true) with { JointKeyframes = true };
    public StonexSlamOptions WithAdaptiveGnss(bool hybrid = false, bool weighted = false) => this with
    {
        UseGyroBiasSmoother = true, AdaptiveGnss = true, HybridRegistration = hybrid || weighted,
        AdaptivePlaneWeights = weighted, JointKeyframes = false, MotionHeight = false, HorizontalFusion = false,
        LocalFusion = false, PoseFusion = false, LateralConstraint = false, SubmapRegistration = false, LongRangeRegistration = false,
        PlaneConfidence = false, ContinuousGnss = false, MultiScaleGnss = false, DeformGnss = false,
        RobustGnss = false, StrainGnss = false
    };
    // Rotate the finished trajectory as one rigid body so the duration-weighted stop vertical is world up.
    public bool UseGlobalStopLevel { get; init; }
    // Refine a usable point-to-point match against the local map's surfaces.
    internal bool UsePlaneRegistration { get; init; }
    public bool UsesVehicleEstimator => UseVehicle || UseVehicleTurn || ReverseVehicleReplay;
    public bool UsesSurveyCalibration => UseTwoPass || UsesVehicleEstimator || UseSurfaceFusion || UseGyroAttitude || UseGyroBiasFilter;
    // Used by the headless attitude-ablation check. A normal reconstruction estimates its own poses.
    internal IReadOnlyList<(double Time, Quaternion Rotation)>? DiagnosticOrientations { get; init; }
    internal StonexBiasObservations PriorBias { get; init; }
}
