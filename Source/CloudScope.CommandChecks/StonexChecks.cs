using System.Buffers.Binary;
using CloudScope;
using CloudScope.Commands;
using CloudScope.Measurements;
using CloudScope.Ui;
using OpenTK.Mathematics;

internal static class StonexChecks
{
    internal static void Run(Action<string, bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), $"cloudscope-stonex-{Guid.NewGuid():N}");
        string survey = Path.Combine(root, "SLAM_PRJ_002");
        string exports = Path.Combine(survey, "REAL_SLAM");
        string cache = Path.Combine(root, "local cache");
        Directory.CreateDirectory(exports);
        try
        {
            const string result = "optimised_2026-07-07_18-25-30_132_2_";
            string part1 = Path.Combine(exports, result + "1.las");
            string part2 = Path.Combine(exports, result + "2.LAS");
            File.WriteAllText(Path.Combine(survey, "Description_File.txt"), "Device Name : X200GO");
            var lidar = new byte[1024 + 820];
            "feimarobotics-slam-lidar"u8.CopyTo(lidar);
            ReadOnlySpan<byte> packetHeader = [0xee, 0xff, 6, 1, 0, 0, 32, 6, 1, 5, 3, 1];
            packetHeader.CopyTo(lidar.AsSpan(1024));
            BinaryPrimitives.WriteUInt16LittleEndian(lidar.AsSpan(1024 + 14), 2000);
            BinaryPrimitives.WriteUInt16LittleEndian(lidar.AsSpan(1024 + 18), 4000);
            File.WriteAllBytes(Path.Combine(survey, "scan.fmlidar"), lidar);
            using (var navigation = File.Create(Path.Combine(survey, "scan.dfnav")))
            {
                var header = new byte[1024];
                "feimarobotics-slam-rtk"u8.CopyTo(header);
                "feima-nav-rtk"u8.CopyTo(header.AsSpan(50));
                navigation.Write(header);
                foreach (int quality in new[] { 1, 4, 5, 0 })
                {
                    string sentence = $"GNGGA,154627.00,4700.0,N,01600.0,E,{quality},12,0.9,20,M,0,M,,";
                    int checksum = sentence.Aggregate(0, (sum, ch) => sum ^ ch);
                    navigation.Write(System.Text.Encoding.ASCII.GetBytes($"${sentence}*{checksum:X2}\r\n"));
                }
                navigation.Write("$GNGGA,1,,,,,4,12*XX\r\n"u8);
            }
            File.WriteAllText(Path.Combine(survey, "slam_calib.yaml"), "calibration");
            WritePart(part1, 0);

            using var viewer = new ViewerController(640, 480, new HeadlessBackend());
            viewer.Load();
            var commands = new ViewerCommandDispatcher(viewer);
            var messages = new List<string>();
            viewer.BackgroundMessage += messages.Add;
            string command = $"OPENSTONEX \"{survey}\" \"{cache}\"";
            string rawInfo = commands.Execute($"STONEXINFO \"{survey}\"").Message;
            string modes = commands.Execute("STONEXMODES").Message;
            check("Stonex separates baseline, mount experiments and survey-tuned vehicle modes",
                modes.Contains("Lidar, Gyro") && modes.Contains("Calibrated") && modes.Contains("StrainGnss") &&
                modes.Contains("no independent validation") && rawInfo.Contains("No matching measured mount"), modes);
            StonexVideoChecks.Run(survey, check);
            check("Stonex diagnostics read raw LiDAR distances and report missing files",
                rawInfo.Contains("X200GO") && rawInfo.Contains("1 Hesai v6.1 packets") &&
                rawInfo.Contains("2/192 nonzero ranges, 10–20 m") &&
                rawInfo.Contains(".fmimr: missing") && rawInfo.Contains("SLAM calibration: present"), rawInfo);
            check("Stonex diagnostics distinguish standalone, fixed and float GNSS epochs and reject a bad checksum",
                rawInfo.Contains("GGA epochs 4, single 1, RTK fixed 1, RTK float 1, other 1, invalid 1"), rawInfo);

            commands.Execute(command);
            Publish();
            check("An incomplete numbered Stonex result never opens or starts indexing",
                viewer.Layers.Count == 0 && !Directory.Exists(cache) &&
                messages.Any(message => message.Contains("Incomplete Stonex result")), string.Join("\n", messages));

            WritePart(part2, 10);
            CommandResult response = commands.Execute(command);
            Publish();
            check("OPENSTONEX loads every RGB part in a shared coordinate frame",
                response.Status == CommandStatus.Ended && viewer.Layers.Count == 2 &&
                viewer.Layers[0].Offset == new Vector3(-5, 0, 0) && viewer.Layers[1].Offset == new Vector3(5, 0, 0) &&
                viewer.Layers.All(layer => layer.Tint == Vector3.One && layer.Store.HasSourceIndices && layer.PointCount == 1),
                string.Join("\n", messages));

            string[] stores = viewer.Layers.Select(layer => layer.Store.Directory).ToArray();
            commands.Execute(command);
            Publish();
            check("Reopening Stonex reuses the cached tile stores",
                viewer.Layers.Select(layer => layer.Store.Directory).SequenceEqual(stores) &&
                Directory.GetDirectories(cache).Length == 2, string.Join("\n", messages));

            viewer.CreateCrossSection(new Vector3(-6, 0, 0), new Vector3(6, 0, 0), 2);
            string section = Path.Combine(root, "section.csv");
            viewer.ExportCrossSection(section, EngineeringExportFormat.Csv);
            viewer.ProcessingCompletion.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            string[] rows = File.ReadAllLines(section);
            check("One section export processes points from both Stonex layers in world coordinates",
                rows.Length == 3 && rows[1].EndsWith(",1001,2002,3003", StringComparison.Ordinal) &&
                rows[2].EndsWith(",1011,2002,3003", StringComparison.Ordinal), string.Join("\n", rows));

            string project = Path.Combine(root, "saved.cloudscope");
            viewer.SaveProject(project);
            viewer.OpenProject(project);
            Publish();
            check("A saved CloudScope project reopens the Stonex layers and section",
                viewer.ProjectPath == project && viewer.Layers.Count == 2 && viewer.Sections.Count == 1, string.Join("\n", messages));

            string rawOnly = Path.Combine(root, "raw");
            Directory.CreateDirectory(rawOnly);
            viewer.OpenStonexProject(rawOnly, cache);
            Publish();
            check("A raw-only Stonex folder reports the export requirement and preserves the current project",
                viewer.ProjectPath == project && viewer.Layers.Count == 2 &&
                messages.Any(message => message.Contains("GOpost or Cube-3d Genesys")), string.Join("\n", messages));

            void Publish()
            {
                viewer.ProjectCompletion.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                viewer.UpdateFrame(1f / 60, new ViewerKeyboardState());
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void WritePart(string path, double shift)
    {
        byte[] bytes = LasChecks.Fixture(3, 2, 34);
        foreach (int offset in new[] { 155, 179, 187 })
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(offset),
                BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(offset)) + shift);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(227 + 28), ushort.MaxValue);
        File.WriteAllBytes(path, bytes);
    }
}
