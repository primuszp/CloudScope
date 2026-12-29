using OpenTK.Mathematics;
using CloudScope.Spatial;

namespace CloudScope.Loading;

public sealed record SurfaceMesh(Vector3[] Vertices, int[] Indices, double OriginX, double OriginY, double OriginZ)
{
    public Vector3[] Normals { get; init; } = [];
    public Vector3[] Colors { get; init; } = [];
}

/// <summary>
/// Exact nearest-neighbour queries, analytic PCA and angular fan reconstruction, based on
/// Open Pointcloud Studio's algorithm. Independently expressed in C# with cancellation
/// throughout; coordinates retain CloudScope's Z-up frame.
/// </summary>
public static class SurfaceReconstruction
{
    public static SurfaceMesh Build(PointCloudDataset dataset, int neighbors = 15, float maximumEdge = 0,
        CancellationToken cancellation = default, IProgress<int>? progress = null)
        => Build(dataset.ViewPoints, new CoordinateFrame(dataset.OriginX, dataset.OriginY, dataset.OriginZ),
            dataset.HasColor, neighbors, maximumEdge, cancellation, progress);

    public static SurfaceMesh Build(ReadOnlySpan<PointData> points, CoordinateFrame origin, bool hasColor,
        int neighbors, float maximumEdge, CancellationToken cancellation, IProgress<int>? progress)
    {
        cancellation.ThrowIfCancellationRequested();
        origin.Validate();
        if (points.Length < 3) throw new InvalidOperationException("At least three visible points are required.");
        if (neighbors < 3) throw new ArgumentOutOfRangeException(nameof(neighbors));
        if (maximumEdge < 0 || !float.IsFinite(maximumEdge)) throw new ArgumentOutOfRangeException(nameof(maximumEdge));
        var vertices = new Vector3[points.Length];
        Vector3[] colors = hasColor ? new Vector3[points.Length] : [];
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        for (int i = 0; i < vertices.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            ref readonly var source = ref points[i];
            var p = new Vector3(source.X, source.Y, source.Z);
            vertices[i] = p;
            if (hasColor) colors[i] = new Vector3(source.R, source.G, source.B);
            if (!source.HasFinitePosition)
                throw new InvalidDataException("Reconstruction requires finite point coordinates.");
            min = Vector3.ComponentMin(min, p); max = Vector3.ComponentMax(max, p);
        }
        double extent = Math.Max((double)max.X - min.X, Math.Max((double)max.Y - min.Y, (double)max.Z - min.Z));
        double cellSize = extent / Math.Cbrt((double)vertices.Length / neighbors);
        if (cellSize == 0) cellSize = 1;
        double edge = maximumEdge == 0 ? 2 * cellSize : maximumEdge;
        progress?.Report(10);
        // Preserve the established cell-order tie break while making the search exact.
        var cells = new (double X, double Y, double Z)[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            Vector3 p = vertices[i];
            cells[i] = (Math.Floor(p.X / cellSize), Math.Floor(p.Y / cellSize), Math.Floor(p.Z / cellSize));
        }
        var grid = new PointSpatialIndex(vertices, (a, b) =>
        {
            int order = cells[a].CompareTo(cells[b]);
            return order != 0 ? order : a.CompareTo(b);
        }, cancellation);
        var normals = new Vector3[vertices.Length];
        var ring = new (double Angle, int Rank, int Index)[Math.Min(neighbors, vertices.Length - 1)];
        var faces = new List<int>();
        var keys = new HashSet<(int, int, int)>();
        double maxSquared = edge * edge;
        for (int i = 0; i < vertices.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (i % 1000 == 0) progress?.Report(30 + (int)(69L * i / vertices.Length));
            var nearest = grid.Nearest(i, neighbors, cancellation);
            Vector3 n = Normal(vertices, i, nearest);
            normals[i] = n;
            // Compute the tangent frame in double precision, as in JavaScript's Number arithmetic.
            Vector3d nd = new(n.X, n.Y, n.Z);
            Vector3d u = Vector3d.Cross(nd, Math.Abs(n.X) < 0.9 ? Vector3d.UnitX : Vector3d.UnitY);
            if (u.Length < 1e-12) continue;
            u.Normalize();
            Vector3d v = Vector3d.Cross(nd, u);
            int size = 0;
            for (int rank = 0; rank < nearest.Length; rank++)
            {
                int index = nearest[rank];
                Vector3d delta = Difference(vertices[index], vertices[i]);
                if (delta.LengthSquared > maxSquared) continue;
                // Rank preserves nearest-first order when projected angles coincide.
                ring[size++] = (Math.Atan2(Vector3d.Dot(delta, v), Vector3d.Dot(delta, u)), rank, index);
            }
            if (size < 2) continue;
            ring.AsSpan(0, size).Sort();
            for (int j = 0; j < size; j++)
            {
                int next = (j + 1) % size;
                int b = ring[j].Index, c = ring[next].Index;
                double gap = ring[next].Angle - ring[j].Angle;
                if (gap < 0) gap += 2 * Math.PI;
                if (gap > Math.PI / 2 || b == c || Difference(vertices[b], vertices[c]).LengthSquared > maxSquared) continue;
                Vector3d cross = Vector3d.Cross(Difference(vertices[b], vertices[i]), Difference(vertices[c], vertices[i]));
                if (cross.LengthSquared == 0) continue;
                if (!keys.Add(FaceKey(i, b, c))) continue;
                faces.Add(i);
                if (Vector3d.Dot(cross, nd) >= 0) { faces.Add(b); faces.Add(c); }
                else { faces.Add(c); faces.Add(b); }
            }
        }
        cancellation.ThrowIfCancellationRequested();
        if (faces.Count == 0) throw new InvalidOperationException("No triangles found; increase the neighbor count or maximum edge length.");
        if (faces.Count >= 12) RemoveCrossingDiagonals(vertices, faces, keys, cancellation);
        progress?.Report(100);
        return new SurfaceMesh(vertices, faces.ToArray(), origin.X, origin.Y, origin.Z) { Normals = normals, Colors = colors };
    }

    private static Vector3d Difference(Vector3 a, Vector3 b) => new((double)a.X - b.X, (double)a.Y - b.Y, (double)a.Z - b.Z);

    private static (int, int, int) FaceKey(int a, int b, int c)
    {
        int first = Math.Min(a, Math.Min(b, c)), last = Math.Max(a, Math.Max(b, c));
        return (first, (int)((long)a + b + c - first - last), last);
    }

    // Fans from opposite corners of a regular cell can produce both triangulations.
    // Only remove the longer diagonal when all four faces of an exact parallelogram exist.
    private static void RemoveCrossingDiagonals(Vector3[] vertices, List<int> faces,
        HashSet<(int, int, int)> keys, CancellationToken cancellation)
    {
        var sites = new Dictionary<Vector3d, int>(vertices.Length);
        for (int i = 0; i < vertices.Length; i++)
        {
            if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            sites.TryAdd((Vector3d)vertices[i], i);
        }
        int write = 0;
        for (int i = 0; i < faces.Count; i += 3)
        {
            if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            int a = faces[i], b = faces[i + 1], c = faces[i + 2];
            double ab = Difference(vertices[a], vertices[b]).LengthSquared;
            double bc = Difference(vertices[b], vertices[c]).LengthSquared;
            double ca = Difference(vertices[c], vertices[a]).LengthSquared;
            if (bc > ab && bc >= ca) (a, b, c) = (b, c, a);
            else if (ca > ab) (a, b, c) = (c, a, b);
            var opposite = (Vector3d)vertices[a] + Difference(vertices[b], vertices[c]);
            if (sites.TryGetValue(opposite, out int d) && keys.Contains(FaceKey(a, b, d)) &&
                keys.Contains(FaceKey(a, c, d)) && keys.Contains(FaceKey(b, c, d)))
            {
                double diagonal = Math.Max(ab, Math.Max(bc, ca));
                double other = Difference(vertices[c], vertices[d]).LengthSquared;
                if (diagonal > other || diagonal == other && Math.Min(a, b) > Math.Min(c, d)) continue;
            }
            faces[write++] = faces[i];
            faces[write++] = faces[i + 1];
            faces[write++] = faces[i + 2];
        }
        faces.RemoveRange(write, faces.Count - write);
    }

    private static Vector3 Normal(Vector3[] points, int index, int[] neighbors)
    {
        Vector3d mean = Vector3d.Zero;
        foreach (int i in neighbors) mean += new Vector3d(points[i].X, points[i].Y, points[i].Z);
        mean /= neighbors.Length;
        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (int i in neighbors)
        {
            Vector3d d = new Vector3d(points[i].X, points[i].Y, points[i].Z) - mean;
            xx += d.X * d.X; xy += d.X * d.Y; xz += d.X * d.Z;
            yy += d.Y * d.Y; yz += d.Y * d.Z; zz += d.Z * d.Z;
        }
        // A line of neighbours still defines a plane with an off-line query point.
        double trace = xx + yy + zz;
        if (neighbors.Length == 2 || xx * yy + xx * zz + yy * zz - xy * xy - xz * xz - yz * yz <= 1e-15 * trace * trace)
        {
            Vector3d farthest = Difference(points[neighbors[^1]], points[index]);
            Vector3d n = default;
            foreach (int i in neighbors)
            {
                var candidate = Vector3d.Cross(farthest, Difference(points[i], points[index]));
                if (candidate.LengthSquared > n.LengthSquared) n = candidate;
            }
            if (n.LengthSquared == 0) return Vector3.UnitZ;
            if (n.Z < 0 || n.Z == 0 && (n.Y < 0 || n.Y == 0 && n.X < 0)) n = -n;
            return (Vector3)n.Normalized();
        }
        Vector3d normal = SmallestEigenvector(xx, xy, xz, yy, yz, zz);
        Vector3d fromMean = new Vector3d(points[index].X, points[index].Y, points[index].Z) - mean;
        if (Vector3d.Dot(normal, fromMean) < 0) normal = -normal;
        return new Vector3((float)normal.X, (float)normal.Y, (float)normal.Z);
    }

    internal static Vector3d SmallestEigenvector(double xx, double xy, double xz, double yy, double yz, double zz)
    {
        // Normalize before the eigensolve: the normal must be independent of units.
        double diagonal = Math.Max(Math.Abs(xx), Math.Max(Math.Abs(yy), Math.Abs(zz)));
        double offDiagonal = Math.Max(Math.Abs(xy), Math.Max(Math.Abs(xz), Math.Abs(yz)));
        double magnitude = Math.Max(diagonal, offDiagonal);
        if (magnitude == 0) return Vector3d.UnitZ;
        xx /= magnitude; xy /= magnitude; xz /= magnitude;
        yy /= magnitude; yz /= magnitude; zz /= magnitude;
        double center = (xx + yy + zz) / 3;
        double sx = xx - center, sy = yy - center, sz = zz - center;
        double scale = Math.Sqrt((sx * sx + sy * sy + sz * sz + 2 * (xy * xy + xz * xz + yz * yz)) / 6);
        if (scale < 1e-15) return Vector3d.UnitZ;
        double a = sx / scale, b = xy / scale, c = xz / scale, d = sy / scale, e = yz / scale, f = sz / scale;
        double determinant = a * (d * f - e * e) - b * (b * f - e * c) + c * (b * e - d * c);
        double angle = Math.Acos(Math.Clamp(determinant / 2, -1, 1)) / 3;
        // When the two smaller roots coalesce, resolve the dominant axis first
        // and diagonalize the covariance in its perpendicular plane.
        bool closePair = determinant > 2 - 1e-8;
        double eigenvalue = center + 2 * scale * Math.Cos(closePair ? angle : angle + 2 * Math.PI / 3);
        Vector3d r0 = new(xx - eigenvalue, xy, xz), r1 = new(xy, yy - eigenvalue, yz), r2 = new(xz, yz, zz - eigenvalue);
        Vector3d vector = Vector3d.Cross(r0, r1);
        Vector3d alternative = Vector3d.Cross(r1, r2);
        if (alternative.LengthSquared > vector.LengthSquared) vector = alternative;
        alternative = Vector3d.Cross(r0, r2);
        if (alternative.LengthSquared > vector.LengthSquared) vector = alternative;
        if (vector.Length < 1e-12) return Vector3d.UnitZ;
        vector.Normalize();
        if (!closePair) return vector;

        var u = Vector3d.Cross(vector, Math.Abs(vector.X) < .9 ? Vector3d.UnitX : Vector3d.UnitY).Normalized();
        var v = Vector3d.Cross(vector, u);
        var covariance = new Matrix3d(xx, xy, xz, xy, yy, yz, xz, yz, zz);
        var cu = Vector3d.TransformColumn(covariance, u);
        var cv = Vector3d.TransformColumn(covariance, v);
        double difference = Vector3d.Dot(v, cv) - Vector3d.Dot(u, cu);
        double coupling = 2 * Vector3d.Dot(u, cv);
        double gap = Math.Sqrt(difference * difference + coupling * coupling);
        if (gap < 1e-15) return Vector3d.UnitZ;
        return (difference >= 0 ? (gap + difference) * u - coupling * v
                                : (gap - difference) * v - coupling * u).Normalized();
    }

}
