using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Fisheye model observed in the SLAM200 calibration, in the measured return frame.</summary>
internal sealed class StonexCamera(double[] intrinsics, double[] transform)
{
    internal int Width => (int)intrinsics[0];
    internal int Height => (int)intrinsics[1];

    internal static StonexCamera Read(StonexDeviceCalibration device, int number)
    {
        string name = number == 1 ? "left_cam00" : "right_cam01";
        double[] lens = device.Numbers("camera_instrinsic_parameters_" + name, 11);
        double[] pose = device.Numbers("T_imu2" + name.Replace("_", "") + "_refine", 16);
        Validate(lens);
        var x = new Vector3d(pose[0], pose[1], pose[2]);
        var y = new Vector3d(pose[4], pose[5], pose[6]);
        var z = new Vector3d(pose[8], pose[9], pose[10]);
        if (Math.Abs(x.LengthSquared - 1) > .002 || Math.Abs(y.LengthSquared - 1) > .002 ||
            Math.Abs(Vector3d.Dot(x, y)) > .002 || (Vector3d.Cross(x, y) - z).Length > .002 ||
            pose[12] != 0 || pose[13] != 0 || pose[14] != 0 || pose[15] != 1)
            throw new InvalidDataException($"Invalid rigid camera transform for {name}.");
        return new(lens, pose);
    }

    // A research replay may change the lens, but never the sensor dimensions or mount.
    internal StonexCamera TrialLens(double[] parameters)
    {
        if (parameters is not { Length: 8 }) throw new InvalidDataException("Expected cx, cy, fx, fy and four fisheye coefficients.");
        double[] trial = [.. intrinsics[..3], .. parameters];
        Validate(trial);
        return new(trial, transform);
    }

    private static void Validate(double[] lens)
    {
        if (lens.Length != 11 || lens.Any(x => !double.IsFinite(x)) || lens[2] != 2 ||
            lens[0] != 3000 || lens[1] != 3000 || lens[3] < 0 || lens[3] >= lens[0] ||
            lens[4] < 0 || lens[4] >= lens[1] || lens[5] <= 0 || lens[6] <= 0)
            throw new InvalidDataException("Unsupported Stonex camera calibration.");
        // Check for a fold or clipped image circle over the actual angular range.
        for (int i = 0; i <= 1500; i++)
        {
            double k = i * i / 1e6;
            double slope = 1 + k*(3*lens[7] + k*(5*lens[8] + k*(7*lens[9] + k*9*lens[10])));
            if (!double.IsFinite(slope) || slope <= 0)
                throw new InvalidDataException("Non-monotone fisheye radius in the active field of view.");
        }
        double radius = 1.5 * RadialFactor(lens, 2.25);
        if (!double.IsFinite(radius) || radius * lens[5] >= Math.Min(lens[3], lens[0] - lens[3]) ||
            radius * lens[6] >= Math.Min(lens[4], lens[1] - lens[4]))
            throw new InvalidDataException("The active projection would extend outside the camera image.");
    }

    private static double RadialFactor(double[] f, double k) =>
        1 + k*(f[7] + k*(f[8] + k*(f[9] + k*f[10])));

    // Apply a rotation in camera axes after the nominal body-to-camera transform.
    internal StonexCamera Refine(Vector3d radians)
    {
        if (radians.Length == 0) return this;
        var q = Quaterniond.FromAxisAngle(radians.Normalized(), radians.Length);
        var matrix = (double[])transform.Clone();
        for (int i = 0; i < 12; i += 4)
        {
            var row = Vector3d.Transform(new Vector3d(matrix[i], matrix[i+1], matrix[i+2]), q);
            (matrix[i], matrix[i+1], matrix[i+2]) = (row.X, row.Y, row.Z);
        }
        return new(intrinsics, matrix);
    }

    internal int Pixel(Vector3 body, out float depth, out float angle)
    {
        // Despite the field name the observed projection uses R^T (p - t).
        var m = transform;
        double a = body.X - m[3], b = body.Y - m[7], c = body.Z - m[11];
        double x = a*m[0] + b*m[4] + c*m[8], y = a*m[1] + b*m[5] + c*m[9], z = a*m[2] + b*m[6] + c*m[10];
        depth = angle = 0;
        if (z <= 0) return -1;
        double r = Math.Sqrt(x*x + y*y), theta = Math.Atan2(r, z);
        if (theta > 1.5) return -1; // avoid black fisheye rim
        depth = (float)Math.Sqrt(x*x + y*y + z*z);
        angle = (float)theta;
        var f = intrinsics;
        double k = theta * theta;
        double scale = r == 0 ? 0 : theta / r * RadialFactor(f, k);
        int u = (int)Math.Round(f[3] + f[5]*x*scale), v = (int)Math.Round(f[4] + f[6]*y*scale);
        return (uint)u < Width && (uint)v < Height ? v * Width + u : -1;
    }
}
