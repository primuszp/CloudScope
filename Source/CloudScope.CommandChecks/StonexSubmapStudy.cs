using System.Globalization;
using CloudScope.Loading.Stonex;
using OpenTK.Mathematics;

internal static class StonexSubmapStudy
{
    private sealed record Frame(int Index, double Time, StonexPose Pose, StonexSample[] Points);

    public static void Run(string survey, string trajectory, string start, string duration, int packetStride, TextWriter output)
    {
        var culture = CultureInfo.InvariantCulture;
        double from = double.Parse(start, culture), length = double.Parse(duration, culture);
        if (!double.IsFinite(from) || from < 0 || !double.IsFinite(length) || length <= 0)
            throw new ArgumentException("Expected a nonnegative start and a positive duration in seconds.");
        var options = new StonexSlamOptions
        {
            UseMountCalibration = true, StartSeconds = from, DurationSeconds = length, ReconstructionPacketStride = packetStride
        };
        var poses = ReadPoses(trajectory);
        const int neighbours = 8;
        var frames = new Queue<Frame>();
        int rawIndex = 0, queries = 0;
        double previousEnd = double.NaN;
        output.WriteLine("unix_time_utc,side,order,constraint,overlap,rms_m,x_m,y_m,z_m,qx,qy,qz,qw");
        new StonexScanSource(survey, options).Read(options, scan =>
        {
            int index = rawIndex++;
            if (Math.Abs(scan.Start - previousEnd) > .00001) frames.Clear();
            previousEnd = scan.End;
            if (!poses.TryGetValue(Micros(scan.Start), out var begin) || !poses.TryGetValue(Micros(scan.End), out var end))
            {
                frames.Clear();
                return;
            }
            var points = StonexSlam.Downsample(scan, end.RelativeTo(begin), null, false);
            frames.Enqueue(new(index, scan.End, end, points));
            if (frames.Count != 2 * neighbours + 1) return;
            var window = frames.ToArray();
            frames.Dequeue();
            Frame query = window[neighbours];
            if (query.Index % 10 != 0) return;
            queries++;
            Vector3[] local = query.Points.Select(p => p.Position).ToArray();
            foreach (int side in new[] { -1, 1 })
            foreach (bool nearestFirst in new[] { true, false })
            {
                var map = new StonexSlam.LocalMap();
                for (int n = 1; n <= neighbours; n++)
                {
                    Frame target = window[neighbours + side * (nearestFirst ? n : neighbours + 1 - n)];
                    map.Add(target.Pose, target.Points);
                }
                var targetIndex = map.GetIndex(query.Pose.Position, default);
                foreach (bool bounded in new[] { false, true })
                {
                    // Fix the prior centre as well as the source cloud. This probe measures
                    // sensitivity at the Vehicle angular limit without estimator feedback.
                    var bound = bounded ? new StonexRotationBound(query.Pose.Orientation,
                        StonexSlam.GyroRefinementRadiansPerSecond * (float)(query.Time - window[neighbours - 1].Time)) : (StonexRotationBound?)null;
                    var fit = StonexRegistration.Align(local, targetIndex, query.Pose, .65f, default, bound);
                    var p = fit.Pose.Position;
                    var q = fit.Pose.Orientation;
                    output.WriteLine(FormattableString.Invariant(
                        $"{query.Time:F6},{(side < 0 ? "past" : "future")},{(nearestFirst ? "near" : "far")},{(bounded ? "bounded" : "free")},{fit.Overlap:R},{fit.Rms:R},{p.X:R},{p.Y:R},{p.Z:R},{q.X:R},{q.Y:R},{q.Z:R},{q.W:R}"));
                }
            }
        }, null, default);
        if (queries == 0) throw new InvalidDataException("No complete windows of raw scans share the supplied pose epochs.");
    }

    private static long Micros(double time) => checked((long)Math.Round(time * 1_000_000));

    private static Dictionary<long, StonexPose> ReadPoses(string path)
    {
        using var reader = File.OpenText(path);
        if (reader.ReadLine() != "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw")
            throw new InvalidDataException("Expected a CloudScope trajectory.csv file.");
        var poses = new Dictionary<long, StonexPose>();
        while (reader.ReadLine() is { } line)
        {
            double[] v = line.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            if (v.Length != 8 || !v.All(double.IsFinite)) throw new InvalidDataException("Invalid CloudScope pose.");
            Quaternion q = new((float)v[4], (float)v[5], (float)v[6], (float)v[7]);
            if (Math.Abs(q.LengthSquared - 1) > .0001f) throw new InvalidDataException("Invalid orientation.");
            poses.Add(Micros(v[0]), new(new((float)v[1], (float)v[2], (float)v[3]), q.Normalized()));
        }
        return poses;
    }
}
