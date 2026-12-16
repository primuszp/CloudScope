using System.Globalization;
using CloudScope.Spatial;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

public static partial class StonexSlam
{
    private static void WriteOutput(string output, PointCloudDataset? data, List<LocatedScan> scans, StonexPose[] trajectory,
        bool writeGyro, bool reverse, IReadOnlyList<StonexStationaryBlock>? blocks,
        List<(bool Stationary, Quaternion? Prediction)>? rotationTrace, CancellationToken cancellation, StonexIntraScan? motion,
        StonexRotorFit? rotor, StonexImuAlignment? alignment, StonexFrameInfo frame)
    {
        string parent = Path.GetDirectoryName(output) ?? throw new IOException("Choose a directory below a volume root.");
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, $".cloudscope-slam-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            frame.Write(staging);
            rotor?.Write(Path.Combine(staging, StonexRotorCalibration.FileName));
            if (rotor != null && alignment != null) StonexDeviceProfile.WriteAlignment(staging, rotor, alignment);
            if (data != null)
            {
                using FileStream map = File.Create(Path.Combine(staging, "map.ply"));
                PointCloudExporter.Write(map, data, PointCloudExportFormat.PlyBinary, cancellation: cancellation);
            }
            motion?.Write(Path.Combine(staging, "continuous_trajectory.csv"), trajectory, scans.Select(s => s.End).ToArray(), cancellation);
            using (var poses = new StreamWriter(Path.Combine(staging, "trajectory.csv")))
            {
                poses.WriteLine("unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw");
                for (int i = 0; i < scans.Count; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Vector3 p = trajectory[i].Position;
                    Quaternion q = trajectory[i].Orientation;
                    poses.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"{(reverse ? scans[i].Start : scans[i].End):F6},{p.X:R},{p.Y:R},{p.Z:R},{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}"));
                }
            }
            if (rotationTrace != null)
            {
                using var trace = new StreamWriter(Path.Combine(staging, "rotation_trace.csv"));
                trace.WriteLine("start_unix_time_utc,end_unix_time_utc,stationary,pred_qx,pred_qy,pred_qz,pred_qw,icp_qx,icp_qy,icp_qz,icp_qw");
                for (int i = 0; i < scans.Count; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var scan = scans[i];
                    var (stationary, prediction) = rotationTrace[i];
                    // Prediction starts at the preceding accepted ICP pose. Scan.Pose
                    // precedes vehicle refinement and pose graph optimization.
                    string predicted = prediction is { } p
                        ? FormattableString.Invariant($"{p.X:R},{p.Y:R},{p.Z:R},{p.W:R}") : ",,,";
                    var q = scan.Pose.Orientation;
                    trace.WriteLine(FormattableString.Invariant($"{scan.Start:F6},{scan.End:F6},{(stationary ? 1 : 0)},{predicted},{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}"));
                }
            }
            if (blocks != null)
            {
                using var observations = new StreamWriter(Path.Combine(staging, "stationary_imu.csv"));
                observations.WriteLine("start_unix_time_utc,end_unix_time_utc,body_ax_m_s2,body_ay_m_s2,body_az_m_s2,body_wx_rad_s,body_wy_rad_s,body_wz_rad_s");
                foreach (var block in blocks)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Vector3 a = block.Acceleration, w = block.GyroRate;
                    observations.WriteLine(FormattableString.Invariant($"{block.Start:F6},{block.End:F6},{a.X:R},{a.Y:R},{a.Z:R},{w.X:R},{w.Y:R},{w.Z:R}"));
                }
            }
            if (writeGyro)
            {
                using var gyro = new StreamWriter(Path.Combine(staging, "gyro_deltas.csv"));
                gyro.WriteLine("start_unix_time_utc,end_unix_time_utc,imu_dqx,imu_dqy,imu_dqz,imu_dqw");
                foreach (LocatedScan scan in scans)
                {
                    cancellation.ThrowIfCancellationRequested();
                    gyro.Write(string.Create(CultureInfo.InvariantCulture, $"{scan.Start:F6},{scan.End:F6}"));
                    gyro.WriteLine(scan.GyroDelta is { } q
                        ? string.Create(CultureInfo.InvariantCulture, $",{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}") : ",,,,");
                }
            }
            cancellation.ThrowIfCancellationRequested();
            if (Directory.Exists(output)) Directory.Delete(output);
            Directory.Move(staging, output);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }
}
