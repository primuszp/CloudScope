using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Recover the vertical component of each adaptive odometry step from
/// low-pass specific force minus the time derivative of low-pass velocity.</summary>
internal static class StonexMotionHeight
{
    internal const double StandardSigma = 15; // seconds
    internal const double LocalSigma = 4.8; // one stationary IMU block

    internal static double[]? Read(string survey, StonexPose[] poses, double[] times,
        Vector3d up, CancellationToken token, double sigma = StandardSigma)
    {
        var mount = StonexMountCalibration.ForCalibrationFile(Path.Combine(survey, "slam_calib.yaml"));
        var rotation = new Quaterniond((Vector3d)mount.ImuToBody.Xyz, mount.ImuToBody.W).Normalized();
        using var imu = StonexGyroRecording.Open(survey, times[0], readAcceleration: true);
        var force = new Vector3d[times.Length - 1];
        for (int i = 0; i < force.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            imu.Integrate(times[i], times[i + 1], token, out var sample);
            if (sample == null) return null;
            var mid = Quaterniond.Slerp(Attitude(poses[i]), Attitude(poses[i + 1]), .5);
            force[i] = Vector3d.Transform((Vector3d)sample.Value, mid * rotation);
        }
        return Integrate(poses, times, up, force, token, sigma);

        static Quaterniond Attitude(StonexPose pose) =>
            new Quaterniond((Vector3d)pose.Orientation.Xyz, pose.Orientation.W).Normalized();
    }

    internal static double[]? Integrate(StonexPose[] poses, double[] times, Vector3d up,
        Vector3d[] worldForce, CancellationToken token, double sigma = StandardSigma)
    {
        int n = worldForce.Length;
        if (n < 2 || poses.Length != n + 1 || times.Length != n + 1)
            throw new ArgumentException("Expected one force per scan interval.");
        double dt = times[1] - times[0];
        if (!(dt >= .01 && dt <= .5 && sigma > 0) || times[^1] - times[0] < 4 * sigma) return null;
        var velocity = new Vector3d[n];
        for (int i = 0; i < n; i++)
        {
            double duration = times[i + 1] - times[i];
            // The final scan can be shorter than the nominal scan period.
            if (!(duration > 0 && duration <= dt + 1e-5) || i < n - 1 && duration < dt - 1e-5) return null;
            velocity[i] = ((Vector3d)poses[i + 1].Position - (Vector3d)poses[i].Position) / duration;
        }

        // Same symmetric Gaussian for both signals. Differentiate the kernel rather
        // than differencing successive noisy velocities. Extend end samples flat.
        int radius = (int)Math.Round(4 * sigma / dt);
        var weights = new double[radius + 1];
        for (int k = 0; k <= radius; k++) weights[k] = Math.Exp(-.5 * Math.Pow(k * dt / sigma, 2));
        double total = 2 * weights.Sum() - 1;
        var correction = new double[n + 1];
        for (int i = 0; i < n; i++)
        {
            token.ThrowIfCancellationRequested();
            Vector3d gravity = worldForce[i];
            for (int k = 1; k <= radius; k++)
            {
                int left = Math.Max(0, i - k), right = Math.Min(n - 1, i + k);
                gravity += weights[k] * (worldForce[left] + worldForce[right] -
                    (k * dt / (sigma * sigma)) * (velocity[right] - velocity[left]));
            }
            gravity /= total;
            if (!(Math.Abs(gravity.Length - 9.80665) < .3)) return null;
            var delta = gravity.Normalized() - up;
            if (!(delta.Length < .05)) return null;
            var step = (Vector3d)poses[i + 1].Position - (Vector3d)poses[i].Position;
            correction[i + 1] = correction[i] + Vector3d.Dot(step, delta);
        }
        return correction;
    }
}
