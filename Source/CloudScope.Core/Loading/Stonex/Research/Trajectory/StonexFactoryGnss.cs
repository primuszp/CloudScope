using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Refine registered body-frame steps without using a measured profile or a route-specific preset.</summary>
internal static class StonexFactoryGnss
{
    internal static string Refine(string survey, StonexMountCalibration mount, StonexPose[] poses,
        double[] times, CancellationToken token, bool useGnss = true)
    {
        token.ThrowIfCancellationRequested();
        if (poses.Length != times.Length || poses.Length < 3)
            throw new ArgumentException("FactoryGnss requires at least three timestamped poses.");
        var scans = new StonexSmootherScan[poses.Length];
        var inertial = new StonexInertialScan[poses.Length];
        var force = new Vector3d[poses.Length - 1];
        using var imu = StonexGyroRecording.Open(survey, times[0], readAcceleration: true, offset: mount.ImuOffsetSeconds);
        for (int i = 0; i < times.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            double start = i == 0 ? times[0] - (times[1] - times[0]) : times[i - 1];
            if (!(times[i] > start && times[i] - start <= .5))
                throw new InvalidDataException("FactoryGnss requires consecutive scan times.");
            var delta = imu.Integrate(start, times[i], token, out var acceleration);
            if (i > 0 && (delta == null || acceleration == null))
                throw new InvalidDataException($"Missing IMU coverage at scan {i}.");
            bool held = i > 0 && poses[i].Position == poses[i - 1].Position;
            Vector3? body = acceleration.HasValue ? Vector3.Transform(acceleration.Value, mount.ImuToBody) : null;
            if (i > 0) force[i - 1] = (Vector3d)body!.Value;
            inertial[i] = new(start, times[i], delta.HasValue ? mount.BodyDelta(delta.Value) : null, body, held);
            scans[i] = new(start, times[i], delta.HasValue ? mount.BodyDeltaPrecise(delta.Value) : null,
                Double(poses[i].Orientation), (Vector3d)poses[i].Position);
        }
        var blocks = StonexGravityProfile.Build(inertial, StonexSlam.StationaryAngularResolution, token).Blocks;
        // A long section without a stop disables direct heading constraints in Assess,
        // but two well-separated end anchors still constrain integrated tilt.
        double span = times[^1] - times[0];
        if (blocks.Count < 2 || blocks[^1].Start - blocks[0].End < span / 2 ||
            !poses.Any(p => p.Position != poses[0].Position))
            return "FactoryGnss skipped: insufficient stationary IMU coverage. Kept FactoryYaml poses.";

        var fixes = useGnss ? StonexGnssCourse.ReadFixes(survey, token) : [];
        // First remove tilt and gyro drift. Testing raw headings here would reject precisely
        // the long recordings on which inertial drift has accumulated before the last stop.
        var bias = StonexGyroBiasSmoother.Solve(scans, blocks, null, token);
        var track = Transport(poses, bias.Integrate(scans));
        var support = StonexAdaptiveCourse.Assess(track, times, blocks, fixes, token);
        if (support.Accepted)
        {
            bias = StonexGyroBiasSmoother.Solve(scans, blocks, fixes, token);
            track = Transport(poses, bias.Integrate(scans));
        }
        var fit = StonexAdaptiveCourse.Refine(track, times, blocks, fixes, support, token);
        var up = StonexGnssCourse.FirstStopUp(track, times, blocks)
            ?? throw new InvalidDataException("Cannot resolve stationary vertical.");
        // Compare LiDAR yaw against smoothed yaw with identical pitch/roll. The
        // receiver only chooses a weight, never a translation, scale or absolute azimuth.
        var lidarHeading = (StonexPose[])track.Clone();
        double[] yaw = new double[track.Length];
        for (int i = 1; i < track.Length; i++)
        {
            var change = Double(poses[i].Orientation) * Double(track[i].Orientation).Inverted();
            double angle = 2 * Math.Atan2(Vector3d.Dot(change.Xyz, up), change.W);
            yaw[i] = yaw[i - 1] + Math.IEEERemainder(angle - yaw[i - 1], 2 * Math.PI);
        }
        StonexGnssCourse.Reproject(lidarHeading, up, i => yaw[i], token);
        var (windows, share) = StonexHorizontalFusion.SmoothedYawShare(lidarHeading, track, times, up, fixes, token);
        if (share < 1)
            StonexGnssCourse.Reproject(track, up, i => (1 - share) * yaw[i], token);
        for (int i = 0; i < force.Length; i++)
        {
            var mid = Quaterniond.Slerp(Double(track[i].Orientation), Double(track[i + 1].Orientation), .5);
            force[i] = Vector3d.Transform(force[i], mid);
        }
        var height = StonexMotionHeight.Integrate(track, times, up, force, token);
        if (height != null)
            for (int i = 0; i < track.Length; i++)
                track[i] = track[i] with { Position = (Vector3)((Vector3d)track[i].Position + height[i] * up) };
        token.ThrowIfCancellationRequested();
        if (track.Any(p => !float.IsFinite(p.Position.LengthSquared) ||
            !float.IsFinite(p.Orientation.LengthSquared) || Math.Abs(p.Orientation.LengthSquared - 1) > 1e-4))
            throw new InvalidDataException("Invalid pose after FactoryGnss fusion.");
        track.CopyTo(poses, 0);
        string heading = support.Accepted ? fit.ToString() : $"Direct heading skipped ({support.Rejection}).";
        return $"FactoryGnss: {blocks.Count} gravity blocks, {bias.CourseSamples} course observations. {heading} " +
            FormattableString.Invariant($"RMC position windows {windows}, smoothed yaw share {share:P0}. ") +
            (height == null ? "Motion height unavailable." : "Motion-compensated height.");
    }

    // Rotate each LiDAR increment by the mid-interval change of attitude, preserving
    // its measured length. Work in double precision until the output pose is stored.
    internal static StonexPose[] Transport(StonexPose[] poses, IReadOnlyList<(double Time, Quaternion Rotation)> rotations)
    {
        var result = new StonexPose[poses.Length];
        result[0] = poses[0];
        Vector3d position = (Vector3d)poses[0].Position;
        Quaterniond previous = Quaterniond.Identity;
        for (int i = 1; i < poses.Length; i++)
        {
            var orientation = (poses[0].Orientation * rotations[i].Rotation).Normalized();
            var change = (Double(orientation) * Double(poses[i].Orientation).Inverted()).Normalized();
            var step = (Vector3d)poses[i].Position - (Vector3d)poses[i - 1].Position;
            position += Vector3d.Transform(step, Quaterniond.Slerp(previous, change, .5));
            result[i] = new((Vector3)position, orientation);
            previous = change;
        }
        return result;
    }

    private static Quaterniond Double(Quaternion q) => new Quaterniond((Vector3d)q.Xyz, q.W).Normalized();
}
