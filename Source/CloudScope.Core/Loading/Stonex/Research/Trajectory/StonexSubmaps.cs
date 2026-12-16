using System.Runtime.InteropServices;
using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Time-corrected, multi-scan submaps. Keep a rolling window rather than
/// retaining the full return stream. A cell contributes at most one plane per submap.</summary>
internal sealed class StonexSubmaps
{
    internal const int MaxPoints = 5000; // uniform samples per 100 ms
    internal static int SampleIndex(int k, int count) => (int)((2L * k + 1) * count / (2 * Math.Min(count, MaxPoints)));
    internal const int Neighbours = 4;
    internal const int LongNeighbours = 10;
    internal const double LongBaseline = 12;
    internal bool LongRange => Horizon == LongNeighbours;
    internal bool PlaneConfidence { get; }
    internal const double DirectionSigma = 120;
    private readonly StonexIntraScan? motion;
    // A complete Gaussian neighbourhood spans four standard deviations on each side.
    internal bool ShortTrack => Distance[^1] < 8 * DirectionSigma;
    internal bool Continuous => motion is { Covered: > 0 } && !ShortTrack;
    internal string ClockReport(bool multiScale)
    {
        if (motion == null) return "";
        if (Continuous) return motion.ClockReport ?? "";
        if (!ShortTrack) return motion.ClockReport + " No IMU coverage: using PlaneConfidenceGnss anchors.";
        return motion.ClockReport + (multiScale ? " Short track: checking horizontal scale." :
            " Short track: using PlaneConfidenceGnss anchors.");
    }

    internal int Horizon { get; }
    internal readonly record struct Match(int A, int B, Vector3d Centre, Vector3d Normal, double Error,
        double Variance, double From, double To, bool Holdout, double FitVariance = 0, double SupportWeight = 1);
    internal static uint SpatialHash(int x, int y, int z) =>
        unchecked((uint)(x * 73856093 ^ y * 19349663 ^ z * 83492791));

    private enum Scale { HalfMetre, Metre, TwoMetres }
    private readonly record struct Cell(int X, int Y, int Z, Scale Size)
    {
        public bool Fine => Size == Scale.HalfMetre;
        public bool Coarse => Size == Scale.TwoMetres;
        public bool Holdout
        {
            get
            {
                int shift = Fine ? 1 : 0;
                return !Coarse && SpatialHash(X >> shift, Y >> shift, Z >> shift) % 5 == 0;
            }
        }
    }
    internal readonly record struct Plane(Vector3d Centre, Vector3d Normal, double Variance, double Distance,
        double Minor, int Scans);

    private readonly StonexPose[] poses;
    private readonly double[] times;
    private readonly Dictionary<Cell, Samples> cells = [];
    private readonly Queue<(int Index, Dictionary<Cell, Plane> Planes)> previous = new();
    private int index, scanNumber, interval;
    private double lastStart = double.NegativeInfinity;
    public double[] Distance { get; }
    public Vector3d[] Centres { get; }
    public double Step { get; }
    public List<Match> Matches { get; } = [];

    public StonexSubmaps(StonexPose[] poses, double[] times, bool longRange = false, bool planeConfidence = false, StonexIntraScan? motion = null)
    {
        this.motion = motion;
        PlaneConfidence = planeConfidence;
        Horizon = longRange || planeConfidence ? LongNeighbours : Neighbours;
        if (poses.Length != times.Length || poses.Length < 2) throw new InvalidDataException("Expected timestamped poses.");
        this.poses = poses;
        this.times = times;
        Distance = new double[times.Length];
        for (int i = 1; i < times.Length; i++)
        {
            if (!(times[i] > times[i - 1])) throw new InvalidDataException("Unordered scan trajectory.");
            Distance[i] = Distance[i - 1] + ((Vector3d)poses[i].Position - (Vector3d)poses[i - 1].Position).Length;
        }
        double length = Distance[^1];
        if (!double.IsFinite(length) || length > poses.Length * 10) throw new InvalidDataException("Invalid submap spacing.");
        int count = Math.Max(2, (int)Math.Round(length / 6) + 1);
        Step = length / (count - 1);
        Centres = new Vector3d[count];
        if (length < 100) return;
        int right = 1;
        for (int k = 0; k < count; k++)
        {
            double f = StonexJointKeyframes.Locate(Distance, k == count - 1 ? length : k * Step, ref right);
            Centres[k] = Vector3d.Lerp((Vector3d)poses[right - 1].Position, (Vector3d)poses[right].Position, f);
        }
    }

    internal static StonexSubmaps Build(StonexPose[] track, double[] times, IReadOnlyList<StonexStationaryBlock> stops,
        bool longRange, bool planeConfidence, string? continuousSurvey, Action<Action<StonexScan>> read,
        CancellationToken token, out StonexIntraScan? curve)
    {
        curve = null;
        if (continuousSurvey != null)
        {
            var sync = new StonexImuSync(continuousSurvey, track, times, stops, token);
            read(scan => sync.Observe(scan, token));
            curve = sync.Finish(continuousSurvey, stops, token);
            if (curve.Covered == 0 && track.Any(p => p.Position != track[0].Position))
                throw new InvalidDataException("No moving intervals have synchronized IMU coverage.");
        }
        var maps = new StonexSubmaps(track, times, longRange, planeConfidence, curve);
        read(scan => maps.Observe(scan, token));
        maps.Complete(token);
        return maps;
    }

    public void Observe(StonexScan scan, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Distance[^1] < 100 || scan.End < times[0] || scan.Start > times[^1]) return;
        if (!(scan.Start > lastStart && scan.End > scan.Start)) throw new InvalidDataException("Unordered LiDAR blocks.");
        lastStart = scan.Start;
        scanNumber++;
        while (interval < times.Length - 2 && times[interval + 1] < scan.Start) interval++;
        int n = Math.Min(scan.Points.Length, MaxPoints);
        for (int k = 0; k < n; k++)
        {
            var sample = scan.Points[SampleIndex(k, scan.Points.Length)];
            if (!(sample.Time >= times[0] && sample.Time <= times[^1]) ||
                !(sample.Position.LengthSquared is >= 1 and <= 1600)) continue;
            int i = interval;
            while (i < times.Length - 2 && times[i + 1] < sample.Time) i++;
            double f = Math.Clamp((sample.Time - times[i]) / (times[i + 1] - times[i]), 0, 1);
            double distance = Distance[i] + f * (Distance[i + 1] - Distance[i]);
            int bin = Math.Clamp((int)Math.Round(distance / Step), 0, Centres.Length - 1);
            if (bin < index) continue; // a packet may straddle a submap boundary
            if (bin > index)
            {
                Flush(token);
                index = bin;
            }
            var pose = !Continuous ? StonexPose.Interpolate(poses[i], poses[i + 1], (float)f)
                : motion!.At(poses[i], poses[i + 1], i, f);
            var p = (Vector3d)pose.Transform(sample.Position);
            int x = (int)Math.Floor(p.X * 2), y = (int)Math.Floor(p.Y * 2), z = (int)Math.Floor(p.Z * 2);
            var parent = new Cell(x >> 1, y >> 1, z >> 1, Scale.Metre);
            CollectionsMarshal.GetValueRefOrAddDefault(cells, parent, out _).Add(p, scanNumber, distance);
            CollectionsMarshal.GetValueRefOrAddDefault(cells, new(x, y, z, Scale.HalfMetre), out _).Add(p, scanNumber, distance);
            // The extra 2 m fit uses training points only. Its eight 1 m children
            // may have different validation assignments.
            if (LongRange && !parent.Holdout)
                CollectionsMarshal.GetValueRefOrAddDefault(cells, new(x >> 2, y >> 2, z >> 2, Scale.TwoMetres), out _).Add(p, scanNumber, distance);
        }
    }

    public void Complete(CancellationToken token)
    {
        if (cells.Count > 0) Flush(token);
        previous.Clear();
    }

    private void Flush(CancellationToken token)
    {
        while (previous.Count > 0 && index - previous.Peek().Index > Horizon) previous.Dequeue();
        var planes = new Dictionary<Cell, Plane>();
        foreach (var (key, samples) in cells)
        {
            token.ThrowIfCancellationRequested();
            if (!samples.TryFit(key.Fine, out var b)) continue;
            planes.Add(key, b);
            foreach (var (other, map) in previous)
            {
                if (!map.TryGetValue(key, out var a) || b.Distance - a.Distance < (key.Coarse ? LongBaseline : 2)) continue;
                double cosine = Vector3d.Dot(a.Normal, b.Normal);
                if (Math.Abs(cosine) < .985) continue;
                var normal = (a.Normal + Math.Sign(cosine) * b.Normal).Normalized();
                var delta = b.Centre - a.Centre;
                double error = Vector3d.Dot(delta, normal);
                if (delta.LengthSquared > (key.Fine ? .09 : key.Coarse ? 1.44 : .36) || Math.Abs(error) > .12) continue;
                // The centroid is sufficient for the mean signed point-to-plane
                // distance of all returns in the other cell.
                double variance = a.Variance + b.Variance;
                var match = new Match(other, index, .5 * (a.Centre + b.Centre), normal, error,
                    variance, a.Distance, b.Distance, key.Holdout);
                if (PlaneConfidence && !match.Holdout)
                {
                    // Treat a scan as one observation. Project the estimated normal
                    // uncertainty to the common midpoint using the smaller in-plane spread.
                    double centre = a.Variance / a.Scans + b.Variance / b.Scans;
                    double angular = a.Variance / (a.Scans * a.Minor) + b.Variance / (b.Scans * b.Minor);
                    double support = 2 / (1.0 / a.Scans + 1.0 / b.Scans);
                    match = match with { FitVariance = centre + .25 * delta.LengthSquared * angular,
                        SupportWeight = Math.Sqrt(support / 10) };
                }
                Matches.Add(match);
            }
        }
        previous.Enqueue((index, planes));
        cells.Clear();
    }

    internal struct Samples
    {
        private int count, scans, last;
        private Vector3d sum;
        private double xx, xy, xz, yy, yz, zz, distance;
        public void Add(Vector3d p, int scan, double s)
        {
            count++;
            if (scan != last) { last = scan; scans++; }
            sum += p;
            distance += s;
            xx += p.X * p.X; xy += p.X * p.Y; xz += p.X * p.Z;
            yy += p.Y * p.Y; yz += p.Y * p.Z; zz += p.Z * p.Z;
        }

        public readonly bool TryFit(bool fine, out Plane plane)
        {
            plane = default;
            if (count < (fine ? 7 : 12) || scans < (fine ? 2 : 3)) return false;
            var c = sum / count;
            double a = xx / count - c.X * c.X, b = xy / count - c.X * c.Y, d = xz / count - c.X * c.Z;
            double e = yy / count - c.Y * c.Y, f = yz / count - c.Y * c.Z, g = zz / count - c.Z * c.Z;
            var normal = SurfaceReconstruction.SmallestEigenvector(a, b, d, e, f, g);
            double v = Math.Max(0, a * normal.X * normal.X + e * normal.Y * normal.Y + g * normal.Z * normal.Z +
                2 * (b * normal.X * normal.Y + d * normal.X * normal.Z + f * normal.Y * normal.Z));
            double trace = a + e + g - v;
            double square = a * a + e * e + g * g + 2 * (b * b + d * d + f * f) - v * v;
            double minor = .5 * (trace - Math.Sqrt(Math.Max(0, 2 * square - trace * trace)));
            if (!(v < (fine ? .000625 : .0016) && minor > Math.Max(fine ? .00075 : .003, 5 * v))) return false;
            plane = new(c, normal, v, distance / count, minor, scans);
            return true;
        }
    }
}
