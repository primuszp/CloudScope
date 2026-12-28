using System;
using System.Collections.Generic;

namespace CloudScope.Store;

/// <summary>One finished octree cell, before it is given its place in the store.</summary>
internal sealed class PointTileCell
{
    public required ReadOnlyMemory<StorePoint> Points { get; init; }
    public int PointCount => Points.Length;
    public required (float Min, float Max)[] Cube { get; init; }
    public required byte Level { get; init; }

    /// <summary>Indices into the chunk's own cell list; rebased when the chunk is appended.</summary>
    public List<int> Children { get; } = [];
}

/// <summary>
/// Turns one chunk's points into octree cells by additive sampling.
/// </summary>
/// <remarks>
/// At each cell the space is divided into a grid, and a point is kept by the cell when its
/// square is still free; the rest are handed down to the octant they fall in and the same
/// rule is applied one level deeper. So a cell holds an even, grid-spaced sample of
/// everything beneath it, its children hold what the grid could not fit, and no point is
/// stored twice. Drawing a cell together with its ancestors is then an even sample of the
/// region at whatever depth the traversal reached - which is what lets the renderer stop
/// descending as soon as the screen cannot show more detail.
/// </remarks>
internal static class PointTileCellBuilder
{
    public static List<PointTileCell> Build(StorePoint[] points, (float Min, float Max)[] cube, int level,
        PointTileBuildOptions options, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var cells = new List<PointTileCell>();
        int resolution = options.CellGridResolution;
        bool split = points.Length > options.MinimumCellPoints;
        var occupied = split ? new bool[checked(resolution * resolution * resolution)] : [];
        var buckets = split ? new byte[points.Length] : [];
        BuildCell(points, split ? new StorePoint[points.Length] : Memory<StorePoint>.Empty, cube, (byte)level);
        return cells;

        int BuildCell(Memory<StorePoint> input, Memory<StorePoint> output, (float Min, float Max)[] bounds, byte depth)
        {
            cancellation.ThrowIfCancellationRequested();
            int index = cells.Count;
            if (input.Length <= options.MinimumCellPoints || depth >= byte.MaxValue - 1)
            {
                cells.Add(new PointTileCell { Points = input, Cube = bounds, Level = depth });
                return index;
            }

            Array.Clear(occupied);
            Span<int> counts = stackalloc int[9];
            counts.Clear();
            float sizeX = MathF.Max(bounds[0].Max - bounds[0].Min, 1e-6f);
            float sizeY = MathF.Max(bounds[1].Max - bounds[1].Min, 1e-6f);
            float sizeZ = MathF.Max(bounds[2].Max - bounds[2].Min, 1e-6f);
            float centreX = (bounds[0].Min + bounds[0].Max) * 0.5f;
            float centreY = (bounds[1].Min + bounds[1].Max) * 0.5f;
            float centreZ = (bounds[2].Min + bounds[2].Max) * 0.5f;
            var source = input.Span;
            var first = source[0].Vertex;
            bool coincident = true;
            for (int i = 0; i < source.Length; i++)
            {
                if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                var p = source[i].Vertex;
                if (p.X != first.X || p.Y != first.Y || p.Z != first.Z) coincident = false;
                int gx = Axis(p.X, bounds[0].Min, sizeX, resolution);
                int gy = Axis(p.Y, bounds[1].Min, sizeY, resolution);
                int gz = Axis(p.Z, bounds[2].Min, sizeZ, resolution);
                int cell = gx + resolution * (gy + resolution * gz);
                int octant = (p.X >= centreX ? 1 : 0) | (p.Y >= centreY ? 2 : 0) | (p.Z >= centreZ ? 4 : 0);
                int bucket = occupied[cell] ? octant + 1 : 0;
                occupied[cell] = true;
                buckets[i] = (byte)bucket;
                counts[bucket]++;
            }

            if (coincident)
            {
                // Further subdivision cannot separate these returns. Keep all attributes and indices in source order.
                int size = options.MinimumCellPoints;
                var root = new PointTileCell { Points = input[..size], Cube = bounds, Level = depth };
                cells.Add(root);
                for (int start = size; start < input.Length; start += size)
                {
                    cancellation.ThrowIfCancellationRequested();
                    root.Children.Add(cells.Count);
                    cells.Add(new PointTileCell { Points = input.Slice(start, Math.Min(size, input.Length - start)),
                        Cube = bounds, Level = (byte)(depth + 1) });
                }
                return index;
            }

            // Stable partition into the sample and eight octants. Each child can reuse its own input slice.
            Span<int> ends = stackalloc int[9];
            ends[0] = 0;
            for (int b = 1; b < ends.Length; b++) ends[b] = ends[b - 1] + counts[b - 1];
            var target = output.Span;
            for (int i = 0; i < source.Length; i++)
            {
                if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                target[ends[buckets[i]]++] = source[i];
            }

            var self = new PointTileCell { Points = output[..counts[0]], Cube = bounds, Level = depth };
            cells.Add(self);
            for (int b = 1; b < counts.Length; b++)
            {
                if (counts[b] == 0) continue;
                var range = ends[b - 1]..ends[b];
                self.Children.Add(BuildCell(output[range], input[range], OctantCube(bounds, b - 1), (byte)(depth + 1)));
            }
            return index;
        }
    }

    private static int Axis(float value, float min, float size, int resolution)
    {
        int index = (int)((value - min) / size * resolution);
        return Math.Clamp(index, 0, resolution - 1);
    }

    private static (float Min, float Max)[] OctantCube((float Min, float Max)[] cube, int octant)
    {
        var child = new (float Min, float Max)[3];
        for (int axis = 0; axis < 3; axis++)
        {
            float centre = (cube[axis].Min + cube[axis].Max) * 0.5f;
            bool upper = (octant & (1 << axis)) != 0;
            child[axis] = upper ? (centre, cube[axis].Max) : (cube[axis].Min, centre);
        }

        return child;
    }
}
