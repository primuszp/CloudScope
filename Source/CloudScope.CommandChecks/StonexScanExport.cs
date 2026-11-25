using System.Globalization;
using CloudScope.Loading.Stonex;
using OpenTK.Mathematics;

internal static class StonexScanExport
{
    public static void ExportImu(string survey, string file)
    {
        using var lidar = new StonexLidarRecording(Directory.GetFiles(survey, "*.fmlidar").Single());
        var mount = StonexMountCalibration.ForCalibrationFile(Path.Combine(survey, "slam_calib.yaml"));
        var rotation = new Quaterniond((Vector3d)mount.ImuToBody.Xyz, mount.ImuToBody.W).Normalized();
        using var imu = StonexGyroRecording.Open(survey, lidar.Read(0).UnixTime, readAcceleration: true);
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

    public static void Run(string survey, string file, string duration, string stride)
    {
        double seconds = double.Parse(duration, CultureInfo.InvariantCulture);
        int packetStride = int.Parse(stride, CultureInfo.InvariantCulture);
        if (!double.IsFinite(seconds) || seconds < 0 || packetStride < 1)
            throw new ArgumentException("Expected a nonnegative duration (0 = full survey) and a positive packet stride.");
        var options = new StonexSlamOptions
        {
            UseMountCalibration = true, DurationSeconds = seconds, ReconstructionPacketStride = packetStride
        };
        using var output = new BinaryWriter(File.Open(file, FileMode.CreateNew));
        output.Write("X200XYZ1"u8);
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
            }
            scans++;
        }, null, default, readGyro: false);
        if (scans == 0) throw new InvalidDataException("No LiDAR scans exported.");
        Console.WriteLine($"Exported {scans} timestamped scans.");
    }
}
