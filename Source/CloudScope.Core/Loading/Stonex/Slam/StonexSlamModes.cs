namespace CloudScope.Loading.Stonex;

public enum StonexModeGroup { Baseline, ProfileExperiment, SurveyTuned }

/// <summary>Shared presets for interactive reconstruction and reproducible headless replays.</summary>
public sealed record StonexSlamMode(string Name, StonexModeGroup Group, StonexSlamOptions Options)
{
    public static IReadOnlyList<StonexSlamMode> All { get; } = Array.AsReadOnly<StonexSlamMode>(
    [
        new("Lidar", StonexModeGroup.Baseline, new StonexSlamOptions()),
        new("Gyro", StonexModeGroup.Baseline, new StonexSlamOptions { UseGyro = true }),
        new("Auto", StonexModeGroup.Baseline, new StonexSlamOptions { AutoCalibrate = true }),
        new("FactoryYaml", StonexModeGroup.Baseline, new StonexSlamOptions { UseFactoryYaml = true }),
        new("FactoryGnss", StonexModeGroup.Baseline, new StonexSlamOptions { UseFactoryYaml = true, UseFactoryGnss = true }),
        .. StonexResearchModes.All
    ]);

    public static StonexSlamMode Find(string name) =>
        All.FirstOrDefault(mode => mode.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Unknown Stonex mode '{name}'.");

    public static string Describe() =>
        "Established workflows: OPENSTONEX (processed LAS/LAZ), STONEXINFO (inventory)." + Environment.NewLine +
        "Experimental: STONEXCALIBRATE (rotor), STONEXCOLOR (video), all STONEXSLAM modes." + Environment.NewLine +
        "Auto: stationary rotor fit, then motion-based LiDAR/IMU rotation, lever arm and clock checks." + Environment.NewLine +
        "FactoryYaml: experimental X200GO geometry from slam_calib.yaml, no measured profile or camera correction." + Environment.NewLine +
        "FactoryGnss: X200GO YAML, stationary IMU and robust RMC heading for rigid vehicle mounts." + Environment.NewLine +
        string.Join(Environment.NewLine, All.GroupBy(mode => mode.Group).Select(group =>
        $"{Label(group.Key)}: {string.Join(", ", group.Select(mode => mode.Name))}."));

    public static string Label(StonexModeGroup group) => group switch
    {
        StonexModeGroup.Baseline => "Experimental SLAM200 baseline, no measured mount required",
        StonexModeGroup.ProfileExperiment => "Research, requires a verified LiDAR/IMU mounting profile",
        StonexModeGroup.SurveyTuned => "Research, vehicle GNSS developed on SN56/SN57, no independent validation",
        _ => throw new ArgumentOutOfRangeException(nameof(group))
    };
}
