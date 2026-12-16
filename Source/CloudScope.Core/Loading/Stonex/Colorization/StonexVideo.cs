namespace CloudScope.Loading.Stonex;

/// <summary>Raw camera inventory. Timestamp rows are decoder indices, including repeated times.</summary>
public static class StonexVideo
{
    internal static string CameraPath(string directory, int number, string extension) =>
        Path.Combine(directory, "COLOR_CAM", $"corcam_{number}.{extension}");

    public static string Inspect(string directory)
    {
        string calibration = Path.Combine(directory, "slam_calib.yaml");
        var lines = new List<string>();
        StonexDeviceProfile? profile = null;
        try
        {
            if (File.Exists(calibration))
            {
                var device = new StonexDeviceCalibration(directory);
                lines.Add($"SLAM200 {device.Serial ?? "(no serial)"}, calibration SHA-256 {device.Hash}.");
                if (StonexPclFrame.Inspect(device) is { } frame)
                {
                    lines.Add(frame.Describe());
                    if (frame.LaserOriginInPose.Length < 1)
                        lines.Add(FormattableString.Invariant($"FactoryYaml: experimental X200GO geometry, effective azimuth zero {StonexFactoryGeometry.AzimuthZeroDegrees:F2} degrees."));
                }
                if (File.Exists(Path.Combine(directory, StonexRotorCalibration.FileName)))
                {
                    try { lines.Add($"Cached {StonexRotorCalibration.Read(device)}"); }
                    catch (InvalidDataException ex) { lines.Add($"Auto disabled: {ex.Message}"); }
                }
                profile = StonexDeviceProfile.Find(device);
                if (profile?.AutoAlignment is { } report)
                    lines.Add($"Mount: {profile.Serial} (local experimental IMU, {(profile.HasLeverArm ? "measured lever arm" : "no lever arm")}, no cameras). {report}");
                else if (profile != null)
                    lines.Add($"Mount: {profile.Serial} ({(profile.BuiltIn ? "built-in" : "local")}).");
                if (profile?.HasClock == true)
                    lines.Add($"IMU time = LiDAR time {profile.Mount.ImuOffsetSeconds*1000:+0.000;-0.000;+0.000} ms.");
                if (profile?.Video != null)
                {
                    for (int i = 1; i <= 2; i++) _ = StonexCamera.Read(device, i);
                    lines.Add("Both raw fisheye models pass the radial check through 1.50 rad (slam_calib.yaml).");
                }
            }
        }
        catch (InvalidDataException ex) { lines.Add(ex.Message); }
        if (profile == null) lines.Add("No matching measured mount. Auto, Lidar and Gyro can run without a profile. Check the geometry report above for FactoryYaml support.");
        lines.Add(InspectPanorama(directory, calibration));
        double? first = null;
        for (int number = 1; number <= 2; number++)
        {
            string video = CameraPath(directory, number, "h265");
            string times = CameraPath(directory, number, "ts");
            string prefix = $"corcam_{number}: " + (File.Exists(video) ? $"{new FileInfo(video).Length:N0} bytes" : "missing H.265");
            if (!File.Exists(times)) { lines.Add($"{prefix}, missing .ts."); continue; }
            try
            {
                var clock = StonexCameraTimeline.Read(times, first ?? 315964800);
                if (number == 1) first = clock.Times[0];
                string delta = number == 2 && first.HasValue ? $", start vs camera 1 {(clock.Times[0] - first.Value) * 1000:F2} ms" : "";
                lines.Add($"{prefix}, {clock.Times.Length} timestamps{delta}, " +
                    $"{clock.Duplicates} repeats, {clock.Gaps} gaps over 100 ms.");
            }
            catch (InvalidDataException ex) { lines.Add($"{prefix}, {ex.Message}"); }
        }
        lines.Add(File.Exists(StonexVideoMask.PathIn(directory)) ? "Custom vehicle-mask.json present." :
            profile?.Video?.MaskResource != null ? "Built-in vehicle mask. Check mounting before use." :
            "Video requires a camera profile and COLOR_CAM/vehicle-mask.json.");
        return string.Join(Environment.NewLine, lines);
    }

    private static string InspectPanorama(string directory, string calibration)
    {
        string path = Path.Combine(directory, "pano_calib.yaml");
        if (!File.Exists(path)) return "Optional pano_calib.yaml missing.";
        string? panoSerial = Serial(path);
        string? rawSerial = File.Exists(calibration) ? Serial(calibration) : null;
        if (string.IsNullOrEmpty(panoSerial) || string.IsNullOrEmpty(rawSerial))
            return "pano_calib.yaml present, camera serial unverified.";
        if (panoSerial != rawSerial) return "Warning: pano_calib.yaml and slam_calib.yaml reference different devices.";
        return "pano_calib.yaml serial matches. Panorama coordinates are separate from raw video pixels.";

        static string? Serial(string file) => File.ReadLines(file).Take(32)
            .Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith("sn:", StringComparison.Ordinal))
            ?[3..].Trim().Trim('"');
    }
}
