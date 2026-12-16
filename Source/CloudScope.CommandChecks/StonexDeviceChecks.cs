using CloudScope.Loading.Stonex;
using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexRotorCalibration;

internal static class StonexDeviceChecks
{
    internal static void Run(Action<string, bool, string> check)
    {
        StonexRigChecks.Run(check);
        string path = Directory.CreateTempSubdirectory("cloudscope-sensor-").FullName;
        try
        {
            string yaml = Path.Combine(path, "slam_calib.yaml");
            const string text = """
                parameters:
                  hardware:
                    deviceType: SLAM200
                    sn: OTHER-UNIT
                    lidar2rasterR: [0,0,0,1]
                    raster2bodyR: [0,0,0,1]
                    pcl2imuR: [0,0,0,1]
                    pcl2imuT: [0.1,0.2,0.3]
                """;
            File.WriteAllText(yaml, text);
            var device = new StonexDeviceCalibration(path);
            check("Unknown SLAM200 devices do not inherit X200GO IMU axes", StonexPclFrame.Inspect(device) == null, path);
            var frame = new StonexPclFrame(Quaternion.FromAxisAngle(Vector3.UnitZ, MathF.PI/2), Vector3.UnitX);
            var probe = new Vector3(.3f, -.8f, 4);
            check("X200GO translation acts in PCL axes before rotation, with a reversible origin",
                (frame.PointInImu(Vector3.Zero)-Vector3.UnitY).Length < 1e-5 &&
                (frame.PointInPcl(frame.PointInImu(probe))-probe).Length < 1e-5, path);
            check("I2000 basis correction precedes inverse PCL rotation",
                (Vector3.Transform(Vector3.UnitY,frame.RawToPose)+Vector3.UnitX).Length < 1e-5 &&
                (Vector3.Transform(frame.LaserOriginInRaw,frame.RawToPose)-Vector3.UnitX).Length < 1e-5, path);
            var observed = new StonexPclFrame(new Quaternion(-.01004146f,-.00230568f,.00502555f,.99993430f).Normalized(),
                new Vector3(.05813f,-.00216f,.10276f));
            check("Reference X200GO YAML resolves the signed lever in raw I2000 coordinates",
                (observed.LaserOriginInRaw - new Vector3(.02602322f,-.00048867f,-.11517783f)).Length < 1e-6,
                observed.Describe());
            check("A different SLAM200 reads its own hardware fields without inheriting a registered mount",
                StonexDeviceProfile.Find(device) == null && device.PclToImu == Quaternion.Identity &&
                device.PclToImuTranslation == new Vector3(.1f,.2f,.3f), device.Hash);
            File.WriteAllText(yaml, text + "\n    sn: DUPLICATE");
            check("Duplicate calibration fields fail closed", Rejects(() => new StonexDeviceCalibration(path)), path);
            CheckFactoryGeometry(path, yaml, text, device, check);
            File.WriteAllText(yaml, text);

            // Two independent observations of the same three planes on a different synthetic rig.
            var random = new Random(2312);
            var head = Quaternion.FromAxisAngle(Vector3.UnitX, MathHelper.DegreesToRadians(2.4f)) *
                Quaternion.FromAxisAngle(Vector3.UnitZ, MathHelper.DegreesToRadians(-28.2f));
            var a = new List<HeadReturn>();
            var b = new List<HeadReturn>();
            for (int i = 0; i < 34000; i++)
            {
                var point = new Vector3(random.NextSingle()*10-5, random.NextSingle()*10-5, random.NextSingle()*10-5);
                point[i%3] = 4;
                foreach (var cloud in new[] {a,b})
                {
                    float angle = random.NextSingle() * MathF.Tau;
                    var local = Vector3.Transform(Vector3.Transform(point, Quaternion.FromAxisAngle(Vector3.UnitY, angle)), head.Inverted());
                    cloud.Add(new(local,angle));
                }
            }
            var fit = Fit(device, 0, a, b, false, default);
            StonexRotorCalibration.Check(fit);
            check("Automatic rotor fit recovers a different yaw and tilt from unsurveyed returns",
                Math.Abs(fit.YawDegrees + 28.2) < .20 && Math.Abs(fit.TiltDegrees-2.4) < .20, fit.ToString());
            check("A different second sweep or poor overlap cannot validate a rotor estimate",
                Rejects(() => StonexRotorCalibration.Check(fit with { CheckYawDegrees = 30 })) &&
                Rejects(() => StonexRotorCalibration.Check(fit with { SweepOverlap = .03 })), fit.ToString());

            fit.Write(Path.Combine(path, FileName));
            check("Cached rotor geometry survives a JSON round trip", Resolve(path, default) == fit, path);
            File.WriteAllText(Path.Combine(path, "lidar_angles.csv"), "changed");
            check("Beam calibration changes invalidate the rotor fit", Rejects(() => Resolve(path, default)), path);
            File.Delete(Path.Combine(path, "lidar_angles.csv"));

            var q = Quaterniond.FromAxisAngle(new Vector3d(1,-2,4).Normalized(), 2.8);
            var motion = Enumerable.Range(0, 100).Select(_ =>
            {
                var u = new Vector3d(random.NextDouble()-.5,random.NextDouble()-.5,random.NextDouble()-.5);
                return new StonexImuAlignment.Motion(u, Vector3d.Transform(u,q));
            }).ToArray();
            var aligned = StonexImuAlignment.Align(motion);
            check("Independent multi-axis motion recovers IMU orientation including a near half turn",
                aligned.ImuToLocal is { } recovered &&
                (Vector3.Transform(Vector3.UnitY, recovered)-(Vector3)Vector3d.Transform(Vector3d.UnitY,q)).Length < 1e-4, aligned.Report);
            check("Single-axis motion cannot calibrate IMU orientation",
                StonexImuAlignment.Align(Enumerable.Repeat(motion[0],100).ToArray()).ImuToLocal == null, path);
            var bad = motion.Select((m,i) => i % 4 == 0 ? m with { Lidar = m.Gyro } : m).ToArray();
            check("Conflicting held-out rotations veto IMU publication", StonexImuAlignment.Align(bad).ImuToLocal == null, path);
            StonexDeviceProfile.WriteAlignment(path, fit, aligned);
            var profile = StonexDeviceProfile.Require(device);
            check("A generated IMU profile is local and supplies no camera correction",
                !profile.BuiltIn && profile.Video == null && profile.Serial == device.Serial &&
                profile.AutoAlignment == aligned.Report && StonexVideo.Inspect(path).Contains("no lever arm"), path);
            string profileFile = Path.Combine(path, StonexDeviceProfile.LocalFile);
            File.Delete(profileFile);
            var lever = new Vector3(.02f,-.04f,.05f);
            StonexDeviceProfile.WriteAlignment(path, fit, aligned with { Clock = -.007, Offset = lever });
            var full = StonexDeviceProfile.Require(device);
            check("Lever arm and clock survive profile export and are used for projection",
                full.HasClock && full.HasLeverArm && full.Mount.ImuOffsetSeconds == -.007 &&
                full.Mount.Project(Vector3.Zero, 1) == lever, path);
            string valid = File.ReadAllText(profileFile);
            File.WriteAllText(profileFile, valid.Replace("-0.007", "-0.072"));
            check("An out-of-range clock offset cannot activate a profile", Rejects(() => StonexDeviceProfile.Find(device)), path);
            File.WriteAllText(profileFile, valid);
            File.WriteAllText(profileFile, File.ReadAllText(profileFile).Replace("OTHER-UNIT","UNRELATED"));
            check("Wrong serial cannot activate a local IMU profile", Rejects(() => StonexDeviceProfile.Find(device)), path);
            string manual = $$"""
                {
                  "version": 1, "serial": "OTHER-UNIT", "calibrationSha256": "{{device.Hash}}",
                  "headAtZero": [0,0,0,1], "rotorAxis": [0,-1,0], "offsetMeters": [0.1,0,0],
                  "imuToBody": [1,0,0,0],
                  "video": {
                    "leftRotationRadians": [0.01,0,0], "rightRotationRadians": [0,0,0],
                    "exposureLagSeconds": 0.015
                  }
                }
                """;
            File.WriteAllText(profileFile, manual);
            var cameraProfile = StonexDeviceProfile.Require(device);
            check("A local camera profile has its own timing and requires an explicit vehicle mask",
                cameraProfile.Video is { Lag: .015, MaskResource: null } && Rejects(() => StonexVideoMask.Read(path)), path);
            File.WriteAllText(profileFile, manual.Replace("0.015", "0.015, \"maskResource\": \"Stonex.vehicle-mask.json\""));
            check("A new instrument cannot select the original rig's built-in mask",
                Rejects(() => StonexDeviceProfile.Find(device)), path);
            File.WriteAllText(profileFile, manual.Replace("0.015", "0.015, \"exposureLagSeconds\": 0.5"));
            check("Duplicate calibration JSON properties fail closed", Rejects(() => StonexDeviceProfile.Find(device)), path);
            File.WriteAllText(yaml, text + "\n# revised");
            check("Changed calibration bytes invalidate a cached rotor", Rejects(() => Resolve(path, default)), path);
            var manifest = new StonexFrameInfo("profile", device.Hash, null, "one");
            manifest.Write(path);
            var csv = Path.Combine(path,"trajectory.csv");
            manifest.VerifyForVideo(csv);
            check("A different mount or a local rotor frame cannot supply camera poses",
                Rejects(() => (manifest with { MountSha256 = "two" }).VerifyForVideo(csv)) &&
                Rejects(() => (manifest with { Frame = "local-rotor" }).VerifyForVideo(csv)), csv);
        }
        finally { Directory.Delete(path, true); }
    }

    private static void CheckFactoryGeometry(string folder, string yaml, string template,
        StonexDeviceCalibration unknown, Action<string, bool, string> check)
    {
        check("FactoryYaml rejects an unverified device family",
            Rejects(() => StonexFactoryGeometry.Resolve(unknown)), folder);
        string mock = template.Replace("OTHER-UNIT", "X200GO-SYNTHETIC")
            .Replace("lidar2rasterR: [0,0,0,1]", "lidar2rasterR: [0,0.6,0,0.8]")
            .Replace("raster2bodyR: [0,0,0,1]", "raster2bodyR: [0.6,0,0,0.8]");
        File.WriteAllText(yaml, mock);
        var device = new StonexDeviceCalibration(folder);
        var factory = StonexFactoryGeometry.Resolve(device);
        var probe = new Vector3(.3f, -2, 4);
        var zero = Vector3.Transform(probe, Quaternion.FromAxisAngle(Vector3.UnitZ, MathHelper.DegreesToRadians(107.55f)));
        var spindle = Vector3.Transform(zero, device.LidarToRotor);
        foreach (float encoder in new[] { 0f, .43f, 4.12f })
        {
            var rotated = Vector3.Transform(spindle, Quaternion.FromAxisAngle(Vector3.UnitX, MathF.PI/2 + encoder));
            var pitched = Vector3.Transform(rotated, Quaternion.FromAxisAngle(Vector3.UnitY, -MathF.PI/12));
            var expected = Vector3.Transform(pitched, device.RotorToBody) + new Vector3(.1f,.2f,.3f);
            check("FactoryYaml applies the noncommuting YAML transforms on opposite sides of the encoder",
                (factory.Project(probe,encoder)-expected).Length < .00001f, expected.ToString());
        }
        File.WriteAllText(yaml, mock.Replace("pcl2imuT:", "missing:"));
        check("FactoryYaml does not guess an absent lever arm",
            Rejects(() => StonexFactoryGeometry.Resolve(new(folder))), folder);
    }

    private static bool Rejects(Action action)
    {
        try { action(); return false; }
        catch (InvalidDataException) { return true; }
    }
}
