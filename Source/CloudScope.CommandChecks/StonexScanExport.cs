using System.Globalization;
using CloudScope.Loading.Stonex;
using OpenTK.Mathematics;

internal static class StonexScanExport
{
    public static void ExportImu(string survey, string file, bool rawAxes = false)
    {
        using var lidar = new StonexLidarRecording(Directory.GetFiles(survey, "*.fmlidar").Single());
        // Calibration checks need the original sensor axes and clock even if a local profile exists.
        var mount = rawAxes ? null : StonexDeviceProfile.MountFor(survey);
        var rotation = mount == null ? Quaterniond.Identity :
            new Quaterniond((Vector3d)mount.ImuToBody.Xyz, mount.ImuToBody.W).Normalized();
        using var imu = StonexGyroRecording.Open(survey, lidar.Read(0).UnixTime, readAcceleration: true, offset: mount?.ImuOffsetSeconds ?? 0);
        using var output = new BinaryWriter(File.Open(file, FileMode.CreateNew));
        imu.ReadSamples((time, rate, acceleration) =>
        {
            output.Write(time);
            WriteVector(Vector3d.Transform(rate, rotation));
            WriteVector(Vector3d.Transform(acceleration, rotation));
        }, default);

        void WriteVector(Vector3d value)
        {
            output.Write(value.X);
            output.Write(value.Y);
            output.Write(value.Z);
        }
    }

    // Head-frame returns with their rotor angle, for fitting the mounting profile to a reference cloud.
    public static void ExportHead(string survey, string file, string start, string duration)
    {
        var options = new StonexSlamOptions
        {
            StartSeconds = double.Parse(start, CultureInfo.InvariantCulture),
            DurationSeconds = double.Parse(duration, CultureInfo.InvariantCulture),
            ReconstructionPacketStride = 1
        };
        if (!double.IsFinite(options.StartSeconds) || options.StartSeconds < 0 ||
            !double.IsFinite(options.DurationSeconds) || options.DurationSeconds <= 0)
            throw new ArgumentException("Expected a nonnegative start and a positive duration in seconds.");
        using var output = new BinaryWriter(File.Open(file, FileMode.CreateNew));
        output.Write("X200HEAD"u8);
        long count = 0;
        var source = new StonexScanSource(survey, options)
        {
            HeadSampleObserver = (time, head, angle) =>
            {
                output.Write(time);
                output.Write(head.X);
                output.Write(head.Y);
                output.Write(head.Z);
                output.Write(angle);
                count++;
            }
        };
        source.Read(options, _ => { }, null, default, readGyro: false);
        if (count == 0) throw new InvalidDataException("No LiDAR returns exported.");
        Console.WriteLine($"Exported {count} head-frame returns.");
    }

    public static void Run(string survey, string file, string duration, string stride, bool factoryReturns = false,
        string start = "0", string mode = "Calibrated")
    {
        double seconds = double.Parse(duration, CultureInfo.InvariantCulture);
        double from = double.Parse(start, CultureInfo.InvariantCulture);
        int packetStride = int.Parse(stride, CultureInfo.InvariantCulture);
        if (!double.IsFinite(seconds) || seconds < 0 || packetStride < 1)
            throw new ArgumentException("Expected a nonnegative duration (0 = full survey) and a positive packet stride.");
        if (!double.IsFinite(from) || from < 0 || StonexSlamMode.Find(mode).Name is not ("Calibrated" or "FactoryYaml"))
            throw new ArgumentException("Expected a nonnegative start and either Calibrated or FactoryYaml geometry.");
        var options = StonexSlamMode.Find(mode).Options with
        {
            StartSeconds = from, DurationSeconds = seconds, ReconstructionPacketStride = packetStride,
            FrameSeconds = factoryReturns ? .1 : .2
        };
        using var output = new BinaryWriter(File.Open(file, FileMode.CreateNew));
        output.Write(factoryReturns ? "X200XYZI"u8 : "X200XYZ1"u8);
        int scans = 0;
        var source = new StonexScanSource(survey, options);
        source.Read(options, scan =>
        {
            output.Write(scan.Start);
            output.Write(scan.End);
            output.Write(scan.Points.Length);
            foreach (var point in scan.Points)
            {
                output.Write(point.Position.X);
                output.Write(point.Position.Y);
                output.Write(point.Position.Z);
                output.Write((float)(point.Time - scan.Start));
                if (factoryReturns) output.Write(point.Reflectivity);
            }
            scans++;
        }, null, default, readGyro: false);
        if (scans == 0) throw new InvalidDataException("No LiDAR scans exported.");
        Console.WriteLine($"Exported {scans} timestamped scans.");
    }
}
