using OpenTK.Mathematics;

namespace CloudScope.Loading.Stonex;

/// <summary>Repeatability of near-horizontal surfaces in adjacent scans of the plane trajectory.
/// Can be collected during the final replay or from the same raw scans alongside saved poses.</summary>
internal sealed class StonexPlaneSupport
{
    private readonly StonexPose[] poses;
    private readonly double[] times;
    private readonly Vector3d east, north, up;
    private readonly Dictionary<Cell, Samples> cells = [];
    private Dictionary<Cell, Plane> previous = [], current = [];
    private readonly double[] scores;
    private int index;

    public StonexPlaneSupport(StonexPose[] poses, double[] times, IReadOnlyList<StonexStationaryBlock> blocks)
    {
        if (poses.Length != times.Length || times.Length < 2) throw new ArgumentException("Expected simultaneous poses.");
        this.poses = poses;
        this.times = times;
        scores = new double[times.Length];
        up = StonexGnssCourse.FirstStopUp(poses, times, blocks) ?? Vector3d.Zero;
        if (up.LengthSquared == 0) return;
        east = Vector3d.Cross(Math.Abs(up.Y) < .9 ? Vector3d.UnitY : Vector3d.UnitX, up).Normalized();
        north = Vector3d.Cross(up, east);
    }

    public void Observe(StonexScan scan)
    {
        int i = index++;
        if (i >= poses.Length || Math.Abs(times[i] - scan.End) > .000002)
            throw new InvalidDataException("LiDAR and plane trajectory timestamps differ.");
        if (up.LengthSquared == 0) return;
        var start = poses[Math.Max(0, i - 1)];
        cells.Clear();
        foreach (var point in scan.Points)
        {
            if (point.Position.LengthSquared > 15 * 15) continue;
            float fraction = (float)Math.Clamp((point.Time - scan.Start) / (scan.End - scan.Start), 0, 1);
            Vector3d world = (Vector3d)StonexPose.Interpolate(start, poses[i], fraction).Transform(point.Position);
            Vector3d p = new(Vector3d.Dot(world, east), Vector3d.Dot(world, north), Vector3d.Dot(world, up));
            var cell = new Cell((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z));
            cells.TryGetValue(cell, out var group);
            group.Add(p);
            cells[cell] = group;
        }
        current.Clear();
        double support = 0;
        foreach (var (cell, group) in cells)
        {
            if (!group.TryFit(out var plane)) continue;
            current.Add(cell, plane);
            if (!previous.TryGetValue(cell, out var other)) continue;
            double cosine = Vector3d.Dot(plane.Normal, other.Normal);
            if (cosine < .995) continue;
            double error = .5 * Vector3d.Dot(plane.Centre - other.Centre, plane.Normal + other.Normal);
            // Count each square metre once. A 3 cm mismatch halves its contribution.
            support += 1 / (1 + error * error / (.03 * .03));
        }
        (previous, current) = (current, previous);
        scores[i] = support;
    }

    public double[] Complete() => index == times.Length ? scores :
        throw new InvalidDataException("Incomplete plane support coverage.");

    private readonly record struct Cell(int X, int Y, int Z);
    private readonly record struct Plane(Vector3d Centre, Vector3d Normal);

    // Regress height on two horizontal coordinates. Reject lines, walls and rough patches.
    private struct Samples
    {
        private int count;
        private Vector3d sum;
        private double xx, xy, yy, xz, yz, zz;

        public void Add(Vector3d p)
        {
            count++;
            sum += p;
            xx += p.X * p.X; xy += p.X * p.Y; yy += p.Y * p.Y;
            xz += p.X * p.Z; yz += p.Y * p.Z; zz += p.Z * p.Z;
        }

        public readonly bool TryFit(out Plane plane)
        {
            plane = default;
            if (count < 8) return false;
            Vector3d c = sum / count;
            double a = xx / count - c.X * c.X, b = xy / count - c.X * c.Y, d = yy / count - c.Y * c.Y;
            double det = a * d - b * b;
            if (det <= .003 * (a + d) || a + d <= 0) return false;
            double x = xz / count - c.X * c.Z, y = yz / count - c.Y * c.Z;
            double sx = (d * x - b * y) / det, sy = (a * y - b * x) / det;
            if (sx * sx + sy * sy > .36 || zz / count - c.Z * c.Z - sx * x - sy * y > .025 * .025) return false;
            plane = new(c, new Vector3d(-sx, -sy, 1).Normalized());
            return true;
        }
    }
}
