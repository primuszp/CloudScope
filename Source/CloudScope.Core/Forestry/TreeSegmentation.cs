using OpenTK.Mathematics;

namespace CloudScope.Forestry;

/// <summary>Parameters for seed-assisted segmentation of terrestrial/SLAM tree clouds.</summary>
public sealed record TreeSegmentationOptions
{
    public float VoxelSize { get; init; } = 0.10f;
    public float ConnectionRadius { get; init; } = 0.28f;
    public float MaximumCrownRadius { get; init; } = 12f;
    public float MaximumSeedDistance { get; init; } = 0.75f;
    public float CompetitorCellSize { get; init; } = 0.35f;
    public float MinimumTrunkSpan { get; init; } = 1.5f;
    public int MinimumTrunkPoints { get; init; } = 8;
}

public sealed record TreeSegmentationResult(
    IReadOnlyList<int> PointIndices,
    Vector3 SeedPoint,
    int CompetitorCount,
    string? FailureReason = null)
{
    public bool Succeeded => FailureReason is null && PointIndices.Count > 0;
}

/// <summary>
/// Seeded, multi-source 3D graph growth for terrestrial laser scans. Vertical point columns
/// become competing trunk markers; Dijkstra growth then assigns connected voxels to the closest
/// marker. This deliberately leaves disconnected vegetation out instead of swallowing a nearby tree.
/// </summary>
public static class TreeSegmentation
{
    public static TreeSegmentationResult Segment(
        IReadOnlyList<PointData> points, Vector3 requestedSeed, TreeSegmentationOptions? options = null,
        IReadOnlySet<int>? excludedPointIndices = null, CancellationToken cancellation = default, IProgress<int>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        progress?.Report(0);
        options ??= new TreeSegmentationOptions();
        if (points.Count == 0)
            return new([], requestedSeed, 0, "No resident point cloud is loaded.");

        if (!float.IsFinite(requestedSeed.X) || !float.IsFinite(requestedSeed.Y) || !float.IsFinite(requestedSeed.Z) ||
            !Positive(options.VoxelSize) || !Positive(options.ConnectionRadius) || !Positive(options.MaximumCrownRadius) ||
            !Positive(options.MaximumSeedDistance) || !Positive(options.CompetitorCellSize) ||
            !Positive(options.MinimumTrunkSpan) || options.MinimumTrunkPoints < 1)
            return new([], requestedSeed, 0, "Tree segmentation requires finite coordinates and positive parameters.");
        if (points.Any(p => { cancellation.ThrowIfCancellationRequested(); return !p.HasFinitePosition; }))
            return new([], requestedSeed, 0, "Tree segmentation requires finite point coordinates.");

        int seedIndex = Nearest(points, requestedSeed, options.MaximumSeedDistance, excludedPointIndices, cancellation);
        if (seedIndex < 0)
            return new([], requestedSeed, 0, $"No eligible point lies within {options.MaximumSeedDistance:0.##} m of the seed.");

        progress?.Report(20);
        Vector3 seed = Position(points[seedIndex]);
        float maxR2 = options.MaximumCrownRadius * options.MaximumCrownRadius;
        var candidates = new List<int>();
        for (int i = 0; i < points.Count; i++)
        {
            if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
            if (excludedPointIndices?.Contains(i) == true) continue;
            if (DistanceSquaredXY(points[i], seed) <= maxR2) candidates.Add(i);
        }

        float voxel = MathF.Max(options.VoxelSize, 0.02f);
        Cell ownCell = Cell.Of(points[seedIndex], voxel);
        var cells = new Dictionary<Cell, Box3>();
        foreach (int index in candidates)
        {
            cancellation.ThrowIfCancellationRequested();
            Vector3 position = Position(points[index]);
            Cell cell = Cell.Of(position, voxel);
            cells[cell] = cells.TryGetValue(cell, out Box3 bounds) ? bounds.Extended(position) : new Box3(position, position);
        }

        var stem = new HashSet<Cell> { ownCell };
        ExtendStem(stem);
        var competitors = FindCompetingTrunks(points, candidates, seed, options, voxel, cancellation)
            .Where(c => !stem.Contains(c)).ToHashSet();
        int competitorCount = competitors.Count;
        ExtendStem(competitors);

        progress?.Report(50);
        var owner = new Dictionary<Cell, int>();
        var distance = new Dictionary<Cell, float>();
        var queue = new PriorityQueue<(Cell cell, int owner), float>();
        foreach (Cell cell in stem) AddSource(cell, 0);
        foreach (Cell cell in competitors) AddSource(cell, 1);

        int reach = Math.Max(1, (int)MathF.Ceiling(options.ConnectionRadius / voxel));
        while (queue.TryDequeue(out var item, out float cost))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!distance.TryGetValue(item.cell, out float best) || cost > best + 1e-5f || owner[item.cell] != item.owner) continue;
            // Measure between occupied extents' centers. Grid centers can be 30 cm apart
            // for two samples just 24 cm apart on opposite sides of a voxel boundary.
            Vector3 center = cells[item.cell].Center;
            for (int x = -reach; x <= reach; x++) for (int y = -reach; y <= reach; y++) for (int z = -reach; z <= reach; z++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (x == 0 && y == 0 && z == 0) continue;
                Cell next = new(item.cell.X + x, item.cell.Y + y, item.cell.Z + z);
                if (!cells.TryGetValue(next, out Box3 bounds)) continue;
                float step = (bounds.Center - center).Length;
                if (step > options.ConnectionRadius) continue;
                float nextCost = cost + step * (z < 0 ? 1.15f : 1f);
                if (distance.TryGetValue(next, out float old) && old <= nextCost) continue;
                distance[next] = nextCost; owner[next] = item.owner; queue.Enqueue((next, item.owner), nextCost);
            }
        }

        var result = new List<int>();
        foreach (int index in candidates)
        {
            cancellation.ThrowIfCancellationRequested();
            if (owner.TryGetValue(Cell.Of(points[index], voxel), out int marker) && marker == 0) result.Add(index);
        }
        progress?.Report(100);
        return result.Count == 0
            ? new([], seed, competitorCount, "The seed is not connected to a tree-sized point cluster.")
            : new(result, seed, competitorCount);

        // A trunk can span multiple marker columns. Start both sides of the
        // competition from their connected cross sections at the pick height.
        void ExtendStem(HashSet<Cell> markers)
        {
            float limitSquared = MathF.Min(3 * voxel * voxel, options.ConnectionRadius * options.ConnectionRadius);
            var pending = new Queue<Cell>(markers.Where(c => c.Z == ownCell.Z));
            while (pending.TryDequeue(out Cell from))
            {
                cancellation.ThrowIfCancellationRequested();
                Vector3 center = cells[from].Center;
                // A voxel diagonal can reach samples two cells away.
                for (int x = -2; x <= 2; x++) for (int y = -2; y <= 2; y++)
                {
                    Cell next = new(from.X + x, from.Y + y, from.Z);
                    if (cells.TryGetValue(next, out Box3 bounds) &&
                        (center - bounds.Center).LengthSquared <= limitSquared && markers.Add(next))
                        pending.Enqueue(next);
                }
            }
        }

        void AddSource(Cell cell, int marker)
        {
            owner[cell] = marker; distance[cell] = 0f; queue.Enqueue((cell, marker), 0f);
        }
    }

    private static IEnumerable<Cell> FindCompetingTrunks(IReadOnlyList<PointData> points,
        IReadOnlyList<int> candidates, Vector3 seed, TreeSegmentationOptions o, float voxel, CancellationToken cancellation)
    {
        float size = MathF.Max(o.CompetitorCellSize, 0.1f);
        var columns = new Dictionary<(int x, int y), (float min, float max, int count, double sx, double sy, int nearest)>();
        foreach (int index in candidates)
        {
            cancellation.ThrowIfCancellationRequested();
            PointData p = points[index];
            var key = ((int)MathF.Floor(p.X / size), (int)MathF.Floor(p.Y / size));
            if (!columns.TryGetValue(key, out var c)) c = (p.Z, p.Z, 0, 0, 0, index);
            // Compare in 3D so a vertical column starts near the pick height.
            PointData current = points[c.nearest];
            float oldD = (Position(current) - seed).LengthSquared;
            float newD = (Position(p) - seed).LengthSquared;
            bool nearer = newD < oldD || (newD == oldD && ComesFirst(p, current));
            columns[key] = (MathF.Min(c.min, p.Z), MathF.Max(c.max, p.Z), c.count + 1,
                c.sx + p.X, c.sy + p.Y, nearer ? index : c.nearest);
        }

        int pickLayer = Cell.Of(seed, voxel).Z;
        foreach (var c in columns.Values)
        {
            cancellation.ThrowIfCancellationRequested();
            if (c.count < o.MinimumTrunkPoints || c.max - c.min < o.MinimumTrunkSpan) continue;
            var center = new Vector3((float)(c.sx / c.count), (float)(c.sy / c.count), points[c.nearest].Z);
            Cell marker = Cell.Of(points[c.nearest], voxel);
            // Outside the pick layer there is no cross section to distinguish nearby stems.
            if (marker.Z != pickLayer && DistanceSquaredXY(center, seed) < size * size * 2.25f) continue;
            yield return marker;
        }
    }

    private static bool Positive(float value) => float.IsFinite(value) && value > 0;

    private static int Nearest(IReadOnlyList<PointData> points, Vector3 target, float maximum, IReadOnlySet<int>? excluded, CancellationToken cancellation)
    {
        float best = maximum * maximum; int found = -1;
        for (int i = 0; i < points.Count; i++)
        {
            if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
            if (excluded?.Contains(i) == true) continue;
            Vector3 d = Position(points[i]) - target; float d2 = d.LengthSquared;
            if (d2 < best || (d2 == best && (found < 0 || ComesFirst(points[i], points[found]))))
            { best = d2; found = i; }
        }
        return found;
    }

    private static bool ComesFirst(PointData p, PointData q) => (p.X, p.Y, p.Z).CompareTo((q.X, q.Y, q.Z)) < 0;
    private static float DistanceSquaredXY(PointData p, Vector3 q) => DistanceSquaredXY(Position(p), q);
    private static float DistanceSquaredXY(Vector3 p, Vector3 q) =>
        (p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y);
    private static Vector3 Position(PointData p) => new(p.X, p.Y, p.Z);

    private readonly record struct Cell(int X, int Y, int Z)
    {
        public static Cell Of(PointData p, float s) => Of(Position(p), s);
        public static Cell Of(Vector3 p, float s) => new((int)MathF.Floor(p.X / s), (int)MathF.Floor(p.Y / s), (int)MathF.Floor(p.Z / s));
    }
}
