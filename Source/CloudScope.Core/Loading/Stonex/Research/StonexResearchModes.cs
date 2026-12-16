namespace CloudScope.Loading.Stonex;

/// <summary>Explicit opt-in only. Never used to choose the default estimator or a calibration.</summary>
internal static class StonexResearchModes
{
    internal static IReadOnlyList<StonexSlamMode> All { get; } = Array.AsReadOnly<StonexSlamMode>(
    [
        new("Calibrated", StonexModeGroup.ProfileExperiment, new StonexSlamOptions { UseMountCalibration = true }),
        new("Timed", StonexModeGroup.ProfileExperiment, new StonexSlamOptions { UseTimedDeskew = true }),
        new("TwoPass", StonexModeGroup.ProfileExperiment, new StonexSlamOptions { UseTwoPass = true }),
        new("Vehicle", StonexModeGroup.ProfileExperiment, new StonexSlamOptions { UseVehicle = true }),
        new("VehicleTurn", StonexModeGroup.ProfileExperiment, new StonexSlamOptions { UseVehicleTurn = true }),
        new("VehicleTurnDenseGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithDenseGnssCourse()),
        new("AdaptiveGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithAdaptiveGnss()),
        new("HybridGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithAdaptiveGnss(hybrid: true)),
        new("WeightedHybridGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithAdaptiveGnss(weighted: true)),
        new("JointGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithJointKeyframes()),
        new("MotionGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithMotionHeight()),
        new("FusionGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithHorizontalFusion()),
        new("LocalFusionGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithLocalFusion()),
        new("PoseFusionGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithPoseFusion()),
        new("LateralGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithLateralConstraint()),
        new("SubmapGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithSubmapRegistration()),
        new("LongRangeGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithLongRangeRegistration()),
        new("PlaneConfidenceGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithPlaneConfidence()),
        new("ContinuousGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithContinuousGnss()),
        new("MultiScaleGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithMultiScaleGnss()),
        new("DeformGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithDeformGnss()),
        new("RobustGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithRobustGnss()),
        new("StrainGnss", StonexModeGroup.SurveyTuned, new StonexSlamOptions().WithStrainGnss()),
        new("ReverseVehicle", StonexModeGroup.ProfileExperiment, new StonexSlamOptions { ReverseVehicleReplay = true }),
        new("Surface", StonexModeGroup.ProfileExperiment, new StonexSlamOptions { UseSurfaceFusion = true }),
    ]);
}
