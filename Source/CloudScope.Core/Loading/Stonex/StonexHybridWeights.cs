using System.Globalization;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Local plane shares for the height profile and the swing about horizontal axes.
/// These are bounded engineering weights, not a posterior covariance of the two correlated maps.</summary>
internal sealed record StonexHybridWeights(double[] Times, double[] Support, double[] Height, double[] Tilt)
{
    private readonly record struct Anchor(int Index, double Inertial, double Plane);
    private const double AngularFloor = .0005;  // 0.5 mrad, close to the stop gravity noise floor
    private const double HeightSlope = .0015;  // 15 cm per 100 m of travel
    private const double SmoothMetres = 40;

    internal static StonexHybridWeights Estimate(StonexPose[] adaptive, StonexPose[] planes, double[] times,
        IReadOnlyList<StonexStationaryBlock> blocks, Vector3d up, Vector3d planeUp, double[] support, CancellationToken token)
    {
        int n = times.Length;
        if (support.Length != n || support.Any(x => !double.IsFinite(x) || x < 0))
            throw new ArgumentException("Expected a finite nonnegative support score per scan.");
        var distance = new double[n];
        for (int i = 1; i < n; i++)
            distance[i] = distance[i - 1] + (adaptive[i].Position - adaptive[i - 1].Position).Length;

        // Measure the angular disagreement of each independently observed gravity vector
        // with each trajectory. Do not count a block as many independent IMU measurements.
        var anchors = new List<Anchor>();
        foreach (var b in blocks)
        {
            double mid = (b.Start + b.End) / 2;
            if (mid < times[0] || mid > times[^1] || b.Acceleration.LengthSquared == 0) continue;
            var (i, f) = StonexGnssCourse.Interval(times, mid);
            int k = f < .5 ? i : i + 1;
            var gravity = ((Vector3d)b.Acceleration).Normalized();
            double Error(StonexPose pose, Vector3d vertical)
            {
                var rotation = new Quaterniond((Vector3d)pose.Orientation.Xyz, pose.Orientation.W).Normalized();
                return (Vector3d.Transform(gravity, rotation) - vertical).LengthSquared;
            }
            anchors.Add(new(k, Error(adaptive[k], up), Error(planes[k], planeUp)));
        }
        var height = new double[n];
        var tilt = new double[n];
        var weights = new StonexHybridWeights(times, support, height, tilt);
        if (anchors.Count < 2) return weights;

        // Shrink the local squared errors towards the survey mean to limit the effect of
        // one noisy stop. Bias random walk integrated over t has angular variance q² t³/3.
        double meanImu = anchors.Average(a => a.Inertial), meanPlane = anchors.Average(a => a.Plane);
        double walk = StonexGyroBiasSmoother.RandomWalk;
        double total = 0;
        int left = 0, right = 0, next = 0;
        for (int i = 0; i < n; i++)
        {
            token.ThrowIfCancellationRequested();
            while (right < n && times[right] <= times[i] + 5) total += support[right++];
            while (times[left] < times[i] - 5) total -= support[left++];
            double patches = Math.Max(0, total) / (right - left);
            double confidence = patches / (patches + .5);
            while (next < anchors.Count && anchors[next].Index < i) next++;
            var a = anchors[Math.Max(0, next - 1)];
            var b = anchors[Math.Min(next, anchors.Count - 1)];
            double fraction = a.Index == b.Index ? 0 : (times[i] - times[a.Index]) / (times[b.Index] - times[a.Index]);
            double seconds = Math.Min(Math.Abs(times[i] - times[a.Index]), Math.Abs(times[b.Index] - times[i]));
            double metres = Math.Min(Math.Abs(distance[i] - distance[a.Index]), Math.Abs(distance[b.Index] - distance[i]));
            double imu = AngularFloor * AngularFloor + .5 * (meanImu + a.Inertial * (1 - fraction) + b.Inertial * fraction)
                + walk * walk * seconds * seconds * seconds / 3;
            double plane = AngularFloor * AngularFloor + .5 * (meanPlane + a.Plane * (1 - fraction) + b.Plane * fraction);
            // Height uncertainty grows between gravity observations. A strong plane fit
            // may constrain height even when the plane solution itself has poor tilt.
            double vertical = imu + Math.Pow(.001 * metres / 100, 2);
            height[i] = Math.Min(.85, confidence * vertical / (vertical + HeightSlope * HeightSlope));
            tilt[i] = Math.Min(.5, confidence * imu / (imu + plane));
        }
        Smooth(height, distance);
        Smooth(tilt, distance);
        return weights;
    }

    private static void Smooth(double[] values, double[] distance)
    {
        // Two passes in distance, so stationary poses receive exactly the same weight.
        for (int i = 1; i < values.Length; i++)
            values[i] = Blend(values[i - 1], values[i], distance[i] - distance[i - 1]);
        for (int i = values.Length - 2; i >= 0; i--)
            values[i] = Blend(values[i + 1], values[i], distance[i + 1] - distance[i]);
        static double Blend(double previous, double value, double step) =>
            previous + (1 - Math.Exp(-step / SmoothMetres)) * (value - previous);
    }

    internal void Write(string file, CancellationToken token)
    {
        using var writer = new StreamWriter(File.Open(file, FileMode.CreateNew));
        writer.WriteLine("unix_time_utc,plane_support,height_weight,tilt_weight");
        for (int i = 0; i < Times.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{Times[i]:F6},{Support[i]:R},{Height[i]:R},{Tilt[i]:R}"));
        }
    }
}
