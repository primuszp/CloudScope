using System.Buffers.Binary;
using CloudScope;
using CloudScope.Commands;
using CloudScope.Loading;
using CloudScope.Loading.Stonex;
using CloudScope.Spatial;
using CloudScope.Ui;
using OpenTK.Mathematics;

internal static class StonexSlamChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        var encoder = new EncoderSample(0, 2047);
        double wrapped = encoder.AngleAt(new EncoderSample(.001, 0), .0005, 2048);
        check("Stonex rotor interpolation crosses the tick wrap along the short arc",
            Math.Abs(wrapped - 2047.5 * (2 * Math.PI / 2048)) < 1e-10, "");

        CheckStationaryRotation(check);
        CheckLocalMap(check);

        // These independent samples come from held-out laser echoes and poses of SLAM_PRJ_002.
        var mount = StonexMountCalibration.X200Go2601217;
        Vector3 body = mount.Project(new(-14.390874f, 2.582684f, -2.683417f), 3.784927f);
        check("Calibrated head and encoder geometry recover a matched LAS return in body coordinates",
            (body - new Vector3(-.365090f, -10.982891f, 10.135977f)).Length < .10f, body.ToString());
        Quaternion turn = mount.BodyDelta(new(.40449570, .04209724, .52639558, .74667178));
        Quaternion referenceTurn = new(.23391024f, -.02869735f, -.62086606f, .74765487f);
        Quaternion difference = referenceTurn.Inverted() * turn;
        check("Calibrated gyro preserves the axis and sign of the held-out turn",
            2 * Math.Atan2(difference.Xyz.Length, Math.Abs(difference.W)) < Math.PI / 180, turn.ToString());

        var random = new Random(163);
        Vector3[] points = Enumerable.Range(0, 180).Select(_ =>
            new Vector3(random.NextSingle() * 8, random.NextSingle() * 6, random.NextSingle() * 5)).ToArray();
        var expected = new StonexPose(new Vector3(.15f, -.11f, .03f), Quaternion.FromAxisAngle(new Vector3(1, 2, 3).Normalized(), .05f));
        var reference = new PointSpatialIndex(points.Select(expected.Transform).ToArray());
        StonexAlignment fit = StonexRegistration.Align(points, reference, StonexPose.Identity, .7f, default);
        check("Stonex registration estimates a known six-degree rigid motion",
            (fit.Pose.Position - expected.Position).Length < .001f &&
            (fit.Pose.Transform(new Vector3(1, 2, 3)) - expected.Transform(new Vector3(1, 2, 3))).Length < .001f &&
            fit.Overlap > .99f && fit.Rms < .001f, fit.ToString());

        var graph = Enumerable.Range(0, 8).Select(i =>
            new StonexPose(new Vector3(i == 7 ? .8f : i, 0, 0), Quaternion.Identity)).ToArray();
        StonexPoseGraph.Optimize(graph, [new(0, 7, StonexPose.Identity, 5)], default);
        check("A loop constraint closes drift with the first pose fixed",
            graph[0] == StonexPose.Identity && graph[^1].Position.Length < .05f && graph[4].Position.X < 4, "");

        string directory = Path.Combine(Path.GetTempPath(), $"cloudscope-stonex-slam-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            WriteCapture(directory);
            using (var recording = new StonexLidarRecording(Path.Combine(directory, "scan.fmlidar")))
            {
                StonexLidarPacket packet = recording.Read(210);
                double unix = new DateTimeOffset(2026, 7, 7, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
                check("Hesai packet decoding preserves subsecond UTC time, sequence, return mode and firing time",
                    Math.Abs(packet.UnixTime - (unix + .210)) < 1e-6 && packet.Sequence == 210 &&
                    packet.Echoes == 3 && Math.Abs(packet.FiringOffsetSeconds(0, 0) + .000044) < 1e-10, "");
            }
            using var viewer = new ViewerController(640, 480, new HeadlessBackend());
            viewer.Load();
            var commands = new ViewerCommandDispatcher(viewer);
            var messages = new List<string>();
            viewer.BackgroundMessage += messages.Add;
            string output = Path.Combine(directory, "results");
            commands.Execute($"STONEXSLAM \"{directory}\" \"{output}-unknown\" 0 1 Calibrated");
            viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            check("Calibrated mode refuses a mismatched instrument before publishing a map",
                !Directory.Exists(output + "-unknown") && messages.Any(m => m.Contains("No measured mounting profile")), string.Join("\n", messages));
            messages.Clear();
            commands.Execute($"STONEXSLAM \"{directory}\" \"{output}-timed\" 0 1 Timed");
            viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            check("Timed reconstruction selects the instrument profile through the command dispatcher",
                !Directory.Exists(output + "-timed") && messages.Any(m => m.Contains("No measured mounting profile")), string.Join("\n", messages));
            CommandResult result = commands.Execute($"STONEXSLAM \"{directory}\" \"{output}\" 0 0");
            viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            string map = Path.Combine(output, "map.ply");
            check("The STONEXSLAM command reconstructs raw sensor captures into a readable PLY and pose CSV",
                result.Status == CommandStatus.Ended && File.Exists(map) && PlyPointCloudLoader.Load(map).LoadedCount > 100 &&
                File.ReadLines(Path.Combine(output, "trajectory.csv")).Count() >= 4, string.Join("\n", messages));

            CheckGyro(directory, check);
            result = commands.Execute($"STONEXSLAM \"{directory}\" \"{output}-gyro\" 0 0 Gyro");
            viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            check("Gyro mode reconstructs with synchronized gyro coverage",
                result.Status == CommandStatus.Ended && messages.Any(m => m.Contains("Gyro coverage 15/15 scans")) &&
                File.ReadAllLines(Path.Combine(output + "-gyro", "gyro_deltas.csv")).Length == 16, string.Join("\n", messages));
            File.WriteAllBytes(Path.Combine(directory, "scan.fmimr"), [1, 2]);
            result = commands.Execute($"STONEXSLAM \"{directory}\" \"{output}-lidar\" 0 0 Lidar");
            viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            check("Explicit Lidar reconstructs even with an unreadable optional IMU",
                result.Status == CommandStatus.Ended && File.Exists(Path.Combine(output + "-lidar", "map.ply")), result.Message);

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            string abandoned = Path.Combine(directory, "cancelled");
            bool interrupted = false;
            try { StonexSlam.Reconstruct(directory, abandoned, new(), cancellation: cancelled.Token); }
            catch (OperationCanceledException) { interrupted = true; }
            check("Cancelled Stonex reconstruction publishes no output", interrupted && !Directory.Exists(abandoned), "");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static void CheckStationaryRotation(Action<string, bool, string> check)
    {
        static StonexScan Scan(int i, double angle) => new(i * .2, (i + 1) * .2, [],
            Quaterniond.FromAxisAngle(Vector3d.UnitZ, angle));
        var slowTurn = Enumerable.Range(0, 8).Select(i => Scan(i, .002)).ToArray();
        check("A coherent slow turn vetoes the stationary pose even below the per-scan rate threshold",
            StonexSlam.HasResolvedRotation(slowTurn), "");
        var vibration = Enumerable.Range(0, 8).Select(i => Scan(i, i % 2 == 0 ? .002 : -.002)).ToArray();
        check("Opposing gyro increments stay below stationary geometry resolution",
            !StonexSlam.HasResolvedRotation(vibration), "");
        check("Uncovered and non-contiguous intervals break gyro accumulation",
            !StonexSlam.HasResolvedRotation([Scan(0, .005), new(.2, .4, [], null), Scan(2, .005), Scan(4, .005)]), "");
    }

    private static void CheckLocalMap(Action<string, bool, string> check)
    {
        var map = new StonexSlam.LocalMap();
        Vector3 wall = new(4, 0, 0);
        map.Add(StonexPose.Identity, [new(wall, 0, 0)]);
        for (int i = 0; i < 10; i++)
            map.Add(StonexPose.Identity, [new(wall + new Vector3(.04f, 0, 0), 0, i + 1)]);
        var index = map.GetIndex(Vector3.Zero, default);
        check("Calibrated map retains the first observation of a nearby voxel across rotor sweeps",
            index.TryNearest(wall, .01f, out var retained) && retained == wall, "");
        Vector3 newPoint = new(5, 2, 0);
        map.Add(StonexPose.Identity, [new(newPoint, 0, 12)]);
        check("An immediate registration retry can use newly acquired geometry",
            !index.TryNearest(newPoint, .1f, out _) &&
            map.GetIndex(Vector3.Zero, default, refresh: true).TryNearest(newPoint, .1f, out _), "");
        Vector3 moved = new(70, 0, 0);
        map.Add(new(moved, Quaternion.Identity), [new(wall, 0, 13)]);
        index = map.GetIndex(moved, default);
        check("Moving the scanner evicts out-of-range geometry and indexes the new scan in world coordinates",
            !index.TryNearest(wall, .1f, out _) && index.TryNearest(wall + moved, .1f, out _), "");
    }

    private static void CheckGyro(string directory, Action<string, bool, string> check)
    {
        string path = Path.Combine(directory, "scan.fmimr");
        const long week = 604800_000000L;
        double sunday = new DateTimeOffset(2026, 7, 5, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        const double scale = .0006108652451075613;
        foreach (long start in new[] { (1L << 24) - 10_000, week - 10_000 })
        {
            Write(start, 35, skip: 21);
            using var gyro = new StonexGyroRecording(path, sunday + start * 1e-6);
            double time = sunday + start * 1e-6;
            Quaterniond? rotation = gyro.Integrate(time + .0025, time + .0185, default);
            check("Signed I2000 integration survives counter and UTC week boundaries",
                rotation is { } q && Math.Abs(2 * Math.Atan2(q.X, q.W) + .016 * scale * 1000) < 2e-6, $"start {start} rotation {rotation}");
            check("An IMU sequence gap excludes only its interval",
                gyro.Integrate(time + .019, time + .024, default) == null &&
                gyro.Integrate(time + .025, time + .030, default).HasValue &&
                gyro.Integrate(time + .031, time + .045, default) == null, "");
        }
        Write(0, 50, reverseAt: 21);
        var mount = StonexMountCalibration.X200Go2601217;
        using (var gyro = new StonexGyroRecording(path, sunday))
        {
            var profile = StonexScanRotations.Read(gyro, mount, sunday + .001, sunday + .041, default, out var delta);
            var expected = mount.BodyDelta(Quaterniond.FromAxisAngle(Vector3d.UnitX, -.0195 * scale * 1000));
            Vector3 probe = Vector3.Transform(Vector3.UnitZ, expected);
            check("Firing-time deskew resolves a turn that reverses before scan end",
                profile != null && delta is { } q && q.Xyz.Length < .00001 &&
                (Vector3.Transform(Vector3.UnitZ, profile.AtFraction(.5)) - probe).Length < .0005 &&
                (Vector3.Transform(Vector3.UnitZ, profile.AtFraction(0)) - Vector3.UnitZ).Length < .0001 &&
                (Vector3.Transform(Vector3.UnitZ, profile.AtFraction(1)) - Vector3.UnitZ).Length < .0001, "");
        }
        Write(0, 60, skip: 16);
        using (var gyro = new StonexGyroRecording(path, sunday))
        {
            var missing = StonexScanRotations.Read(gyro, mount, sunday + .001, sunday + .031, default, out var delta);
            var covered = StonexScanRotations.Read(gyro, mount, sunday + .031, sunday + .051, default, out var nextDelta);
            check("Timed deskew rejects a partial profile and resumes on the next covered scan",
                missing == null && !delta.HasValue && covered != null && nextDelta.HasValue, "");
        }
        Write(0, 20);
        byte[] damaged = File.ReadAllBytes(path);
        damaged[^1] ^= 1;
        File.WriteAllBytes(path, damaged);
        using (var gyro = new StonexGyroRecording(path, sunday))
        {
            bool rejected = false;
            try { gyro.Integrate(sunday + .001, sunday + .025, default); }
            catch (InvalidDataException ex) when (ex.Message.Contains("checksum")) { rejected = true; }
            check("A corrupted I2000 frame fails before it can constrain a pose", rejected, "");
        }
        Write(216000_000000L - 10_000, 3030);

        void Write(long start, int count, int skip = -1, int reverseAt = -1)
        {
            using var stream = File.Create(path);
            var header = new byte[1024];
            "feimarobotics-slam-imu"u8.CopyTo(header);
            "feima-i2000-imu"u8.CopyTo(header.AsSpan(50));
            BinaryPrimitives.WriteDoubleLittleEndian(header.AsSpan(248), scale);
            stream.Write(header);
            for (int i = 0; i < count; i++)
            {
                long stamp = (start + i * 1000) % week;
                if (i % 100 == 0)
                {
                    byte[] anchor = Frame(22, 0x1041, i / 100);
                    BinaryPrimitives.WriteInt64LittleEndian(anchor.AsSpan(5), stamp);
                    Emit(anchor);
                }
                if (i == skip) continue;
                byte[] sample = Frame(33, 0x1b39, i);
                BinaryPrimitives.WriteInt32LittleEndian(sample.AsSpan(5), (int)(stamp & 0xffffff));
                int rate = reverseAt < 0 || i < reverseAt ? -1_000_000 : i == reverseAt ? 0 : 1_000_000;
                BinaryPrimitives.WriteUInt32LittleEndian(sample.AsSpan(20), 0x70000000 | (unchecked((uint)rate) & 0x0fffffff));
                Emit(sample);
            }
            byte[] Frame(int size, ushort type, int sequence)
            {
                var frame = new byte[size];
                "FM"u8.CopyTo(frame);
                frame[2] = unchecked((byte)sequence);
                BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(3), type);
                return frame;
            }
            void Emit(byte[] frame)
            {
                frame[^1] = unchecked((byte)frame.Sum(x => (int)x));
                stream.Write(frame);
            }
        }
    }

    private static void WriteCapture(string directory)
    {
        File.WriteAllText(Path.Combine(directory, "slam_calib.yaml"),
            "parameters:\n  hardware:\n    deviceType: SLAM200\n    lidar2rasterR: [0, 0, 0, 1]\n    raster2bodyR: [0, 0, 0, 1]\n");
        using (var lidar = File.Create(Path.Combine(directory, "scan.fmlidar")))
        {
            var header = new byte[1024];
            "feimarobotics-slam-lidar"u8.CopyTo(header);
            lidar.Write(header);
            var packet = new byte[820];
            ReadOnlySpan<byte> packetHeader = [0xee, 0xff, 6, 1, 0, 0, 32, 6, 1, 5, 3, 1];
            packetHeader.CopyTo(packet);
            packet[802] = 0x3d;
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(803), 600);
            ReadOnlySpan<byte> utc = [126, 7, 7, 12, 0, 0];
            utc.CopyTo(packet.AsSpan(805));
            for (uint i = 0; i < 3000; i++)
            {
                packet[810] = (byte)(i / 1000);
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(811), i % 1000 * 1000);
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(816), i);
                for (int block = 0; block < 6; block++)
                {
                    int bin = (int)(i % 200);
                    int azimuth = (bin * 180 + (block / 3) * 90) % 36000;
                    int offset = 12 + 130 * block;
                    BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(offset), (ushort)azimuth);
                    for (int channel = 0; channel < 32; channel++)
                    {
                        int entry = offset + 2 + channel * 4;
                        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(entry), (ushort)(800 + (bin * 19 + channel * 13) % 440));
                        packet[entry + 2] = 170;
                    }
                }
                lidar.Write(packet);
            }
        }
        using var rotor = File.Create(Path.Combine(directory, "scan.fmraster"));
        var rasterHeader = new byte[1024];
        "feimarobotics-slam-raster"u8.CopyTo(rasterHeader);
        "feima-raster-1"u8.CopyTo(rasterHeader.AsSpan(50));
        BinaryPrimitives.WriteInt32LittleEndian(rasterHeader.AsSpan(232), 2048);
        rotor.Write(rasterHeader);
        var sample = new byte[21];
        "FM"u8.CopyTo(sample);
        sample[5] = 2;
        sample[6] = 12;
        for (uint i = 0; i <= 3000; i++)
        {
            sample[8] = (byte)(i / 1000);
            BinaryPrimitives.WriteUInt32LittleEndian(sample.AsSpan(9), i % 1000 * 1_000_000);
            rotor.Write(sample);
        }
    }
}
