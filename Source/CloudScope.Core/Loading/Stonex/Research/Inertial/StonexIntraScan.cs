using OpenTK.Mathematics;
using static CloudScope.Loading.Stonex.StonexGyroBiasSmoother;

namespace CloudScope.Loading.Stonex;

// IMU motion between odometry knots. The integrated deviation is expressed in
// the start anchor frame so the same motion can be applied after registration.
internal sealed class StonexIntraScan
{
    internal const int Steps = 20;
    private readonly StonexPose[] curve;
    public int Covered { get; private set; }
    internal double Offset { get; }
    internal string? ClockReport { get; set; }

    internal StonexIntraScan(int count, double offset)
    {
        Offset = offset;
        curve = new StonexPose[checked((count - 1) * Steps)];
        Array.Fill(curve, StonexPose.Identity);
    }

    internal static StonexIntraScan Read(string rawDirectory, StonexPose[] poses, double[] times,
        IReadOnlyList<StonexStationaryBlock> stops, double offset, CancellationToken token)
    {
        var mount = StonexDeviceProfile.MountFor(rawDirectory);
        var imuToBody = Double(mount.ImuToBody);
        using var imu = StonexGyroRecording.Open(rawDirectory, times[0], readAcceleration: true, offset: mount.ImuOffsetSeconds);
        var motion = new StonexIntraScan(times.Length, offset);
        var (up, variance) = StonexJointKeyframes.Gravity(poses, times, stops);
        if (!(variance > 0)) throw new InvalidDataException("Continuous deskew requires stationary gravity observations.");
        var turns = new Quaterniond[Steps];
        var force = new Vector3d[Steps];
        for (int i = 0; i + 1 < times.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            double dt = (times[i + 1] - times[i]) / Steps;
            if (!(dt > 0 && dt < .025)) throw new InvalidDataException("Unexpected continuous trajectory spacing.");
            // A held scan or a gap in IMU coverage keeps ordinary interpolation.
            if (poses[i].Position == poses[i + 1].Position) continue;
            bool valid = true;
            double start = times[i] + offset;
            for (int k = 0; k < Steps; k++)
            {
                double end = times[i] + (k + 1) * dt + offset;
                var rotation = imu.Integrate(start, end, token, out var sample);
                if (rotation == null || sample == null) { valid = false; break; }
                turns[k] = mount.BodyDeltaPrecise(rotation.Value);
                force[k] = Vector3d.Transform((Vector3d)sample.Value, imuToBody);
                start = end;
            }
            if (valid) motion.Integrate(i, dt, poses[i].Orientation, poses[i + 1].Orientation, up, turns, force);
        }
        return motion;
    }

    internal void Integrate(int i, double dt, Quaternion start, Quaternion end, Vector3d up,
        Quaterniond[] turns, Vector3d[] force)
    {
        Span<Quaterniond> rotation = stackalloc Quaterniond[Steps + 1];
        Span<Vector3d> position = stackalloc Vector3d[Steps + 1];
        rotation[0] = Quaterniond.Identity;
        position[0] = default;
        var q = Double(start);
        var target = q.Inverted() * Double(end);
        for (int k = 0; k < Steps; k++) rotation[k + 1] = (rotation[k] * turns[k]).Normalized();
        // Spread the closing angular residual over the interval before rotating
        // the specific forces. End displacement then fixes the initial velocity.
        var error = Log(rotation[Steps].Inverted() * target);
        var velocity = Vector3d.Zero;
        var gravity = Vector3d.Transform(9.80665 * up, q.Inverted());
        for (int k = 1; k <= Steps; k++)
        {
            rotation[k] *= Exp(error * ((double)k / Steps));
            var mid = Quaterniond.Slerp(rotation[k - 1], rotation[k], .5);
            var acceleration = Vector3d.Transform(force[k - 1], mid) - gravity;
            position[k] = position[k - 1] + dt * (velocity + (.5 * dt) * acceleration);
            velocity += dt * acceleration;
        }
        for (int k = 1; k < Steps; k++)
        {
            double f = (double)k / Steps;
            var residual = Quaterniond.Slerp(Quaterniond.Identity, target, f).Inverted() * rotation[k];
            curve[i * Steps + k] = new((Vector3)(position[k] - f * position[Steps]),
                new Quaternion((Vector3)residual.Xyz, (float)residual.W).Normalized());
        }
        Covered++;
    }

    internal void Write(string file, StonexPose[] poses, double[] times, CancellationToken token)
    {
        using var writer = new StreamWriter(File.Open(file, FileMode.CreateNew));
        writer.WriteLine("unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw");
        for (int i = 0; i < poses.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            Row(times[i], poses[i]);
            if (i == poses.Length - 1) break;
            double dt = (times[i + 1] - times[i]) / Steps;
            for (int k = 1; k < Steps; k++)
                Row(times[i] + k * dt, At(poses[i], poses[i + 1], i, (double)k / Steps));
        }

        void Row(double time, StonexPose pose)
        {
            var (p, q) = pose;
            writer.WriteLine(FormattableString.Invariant($"{time:F9},{p.X:R},{p.Y:R},{p.Z:R},{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}"));
        }
    }

    internal StonexPose At(StonexPose a, StonexPose b, int i, double f)
    {
        double u = f * Steps;
        int k = Math.Min((int)u, Steps - 1);
        var left = curve[i * Steps + k];
        var right = k + 1 == Steps ? StonexPose.Identity : curve[i * Steps + k + 1];
        var residual = StonexPose.Interpolate(left, right, (float)(u - k));
        var pose = StonexPose.Interpolate(a, b, (float)f);
        return new(pose.Position + Vector3.Transform(residual.Position, a.Orientation),
            (pose.Orientation * residual.Orientation).Normalized());
    }

    private static Quaterniond Double(Quaternion q) => new Quaterniond((Vector3d)q.Xyz, q.W).Normalized();
}
