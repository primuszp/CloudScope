using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using CloudScope.Library;
using CloudScope.Loading;

namespace CloudScope.Store;

/// <summary>A point on its way into the store: already in the packed layout the GPU reads.</summary>
/// <remarks>
/// <see cref="SourceIndex"/> rides along through the chunk files and the cell builder, which
/// shuffle points about; carrying it inside the point is what keeps it attached to the right
/// one without teaching every stage to permute a second array in step. Packed to four bytes so
/// the record is thirty-six rather than forty, since the scratch files are sized by it.
/// </remarks>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct StorePoint
{
    /// <summary>Bytes of a point written to a chunk file when the source column is wanted.</summary>
    public const int Stride = GpuPointVertex.Stride + GpuPointAttribute.Stride + sizeof(long);

    /// <summary>Bytes when it is not, which is what a build that never needs it pays.</summary>
    public const int CompactStride = GpuPointVertex.Stride + GpuPointAttribute.Stride;

    public GpuPointVertex Vertex;
    public GpuPointAttribute Attribute;

    /// <summary>Which record of the source LAS this point was read from.</summary>
    public long SourceIndex;
}

/// <summary>The cloud's extent, and the origin its stored float coordinates are measured from.</summary>
internal readonly record struct CloudBounds(
    double OriginX, double OriginY, double OriginZ,
    double MinX, double MinY, double MinZ,
    double MaxX, double MaxY, double MaxZ)
{
    public static CloudBounds FromHeader(LasHeader header)
    {
        var frame = PointCloudFrame.FromBounds(header.MinX, header.MinY, header.MinZ, header.MaxX, header.MaxY, header.MaxZ);
        return new(frame.X, frame.Y, frame.Z, header.MinX, header.MinY, header.MinZ, header.MaxX, header.MaxY, header.MaxZ);
    }

    public float LocalMinX => (float)(MinX - OriginX);
    public float LocalMinY => (float)(MinY - OriginY);
    public float LocalMinZ => (float)(MinZ - OriginZ);
    public float LocalMaxX => (float)(MaxX - OriginX);
    public float LocalMaxY => (float)(MaxY - OriginY);
    public float LocalMaxZ => (float)(MaxZ - OriginZ);

    /// <summary>
    /// The cube the octree subdivides: a cube, so a cell stays a cube at every level and the
    /// sampling grid inside it stays isotropic.
    /// </summary>
    public (float Min, float Max)[] RootCube()
    {
        float sizeX = LocalMaxX - LocalMinX;
        float sizeY = LocalMaxY - LocalMinY;
        float sizeZ = LocalMaxZ - LocalMinZ;
        float size = MathF.Max(MathF.Max(sizeX, sizeY), MathF.Max(sizeZ, 1e-3f));
        float centreX = (LocalMinX + LocalMaxX) * 0.5f;
        float centreY = (LocalMinY + LocalMaxY) * 0.5f;
        float centreZ = (LocalMinZ + LocalMaxZ) * 0.5f;
        float half = size * 0.5f;
        return
        [
            (centreX - half, centreX + half),
            (centreY - half, centreY + half),
            (centreZ - half, centreZ + half)
        ];
    }
}

/// <summary>
/// Streams a LAS file as <see cref="StorePoint"/> values and places each on the survey grid.
/// </summary>
internal sealed class LasPointStream
{
    private readonly LasReader _reader;
    private readonly CloudBounds _bounds;
    private readonly LasPoint[] _batch;
    private readonly byte[] _raw;
    private float _colorScale;
    private readonly double _zSpan;
    private readonly float _cubeMinX, _cubeMinY, _cubeMinZ;
    private readonly float _cubeSize;

    public LasPointStream(LasReader reader, CloudBounds bounds)
    {
        _reader = reader;
        _bounds = bounds;
        LasHeader header = reader.Header;
        HasColor = header.HasRgb;
        _batch = new LasPoint[(int)Math.Min(reader.PreferredBatchPoints(1 << 18), Math.Max(1, reader.PointCount))];
        _raw = reader.IsCompressed ? Array.Empty<byte>() : new byte[checked(_batch.Length * header.PointDataRecordLength)];
        _colorScale = HasColor ? PointCloudLoader.ByteRgb : PointCloudLoader.WideRgb;
        _zSpan = bounds.MaxZ - bounds.MinZ;

        (float Min, float Max)[] cube = bounds.RootCube();
        _cubeMinX = cube[0].Min;
        _cubeSize = MathF.Max(cube[0].Max - cube[0].Min, 1e-6f);
        _cubeMinY = cube[1].Min;
        _cubeMinZ = cube[2].Min;
    }

    private bool HasColor { get; }

    public void ForEachBatch(PointTileBuildStage stage, IProgress<PointTileBuildProgress>? progress,
        CancellationToken cancellation, Action<ReadOnlySpan<StorePoint>> process)
    {
        var batch = new StorePoint[_batch.Length];
        long done = 0;
        while (done < _reader.PointCount)
        {
            cancellation.ThrowIfCancellationRequested();
            int read = Read(done, batch);
            if (read == 0) break;

            process(batch.AsSpan(0, read));
            done += read;
            progress?.Report(new PointTileBuildProgress(stage, done, _reader.PointCount));
        }
    }

    /// <summary>Reads a run of points starting at <paramref name="startIndex"/>.</summary>
    public int Read(long startIndex, StorePoint[] destination)
    {
        int wanted = Math.Min(destination.Length, _batch.Length);
        int read = _reader.ReadBatch(startIndex, _batch, wanted, _raw);
        // The survey pass sees every channel before distribution writes any vertices.
        if (_colorScale == PointCloudLoader.ByteRgb && PointCloudLoader.HasWideRgb(_batch.AsSpan(0, read)))
            _colorScale = PointCloudLoader.WideRgb;
        for (int i = 0; i < read; i++)
        {
            destination[i] = Convert(_batch[i]);
            // The reader walks the file in order, so a point's record number is where it sits
            // in the run that was asked for.
            destination[i].SourceIndex = startIndex + i;
        }

        return read;
    }

    private StorePoint Convert(in LasPoint source)
    {
        PointData point = default;
        PointCloudLoader.WritePoint(ref point, source, _bounds.OriginX, _bounds.OriginY, _bounds.OriginZ,
            _zSpan, HasColor, _colorScale, _bounds.MinZ);
        float height = PointData.NormalizedHeight(source.Z, _bounds.MinZ, _zSpan);
        return new StorePoint
        {
            Vertex = new GpuPointVertex(point.X, point.Y, point.Z, point.R, point.G, point.B),
            Attribute = new GpuPointAttribute(height, source.Intensity / 65535f,
                (byte)source.Classification, source.ReturnNumber, point.R, point.G, point.B)
        };
    }

    /// <summary>Index of the survey cell a point falls in.</summary>
    public int SurveyCell(in StorePoint point)
    {
        int x = Axis(point.Vertex.X, _cubeMinX);
        int y = Axis(point.Vertex.Y, _cubeMinY);
        int z = Axis(point.Vertex.Z, _cubeMinZ);
        return ChunkPlan.CellIndex(x, y, z);
    }

    private int Axis(float value, float min)
    {
        int index = (int)((value - min) / _cubeSize * ChunkPlan.SurveyResolution);
        return Math.Clamp(index, 0, ChunkPlan.SurveyResolution - 1);
    }
}

/// <summary>
/// Splits the survey grid into chunks small enough to build in memory one at a time.
/// </summary>
/// <remarks>
/// The survey grid is walked as an octree and cut wherever a subtree holds no more than the
/// target. Dense regions therefore end up as small, deep chunks and empty regions cost
/// nothing, which is what keeps the peak memory of the build flat across very uneven clouds.
/// </remarks>
internal sealed class ChunkPlan
{
    private const int SurveyLevels = 7;
    internal const int SurveyResolution = 1 << SurveyLevels;
    internal const int SurveyCellCount = SurveyResolution * SurveyResolution * SurveyResolution;

    private readonly int[] _chunkOfCell;
    private readonly List<ChunkRegion> _regions;

    private ChunkPlan(int[] chunkOfCell, List<ChunkRegion> regions)
    {
        _chunkOfCell = chunkOfCell;
        _regions = regions;
    }

    public int ChunkCount => _regions.Count;

    public int ChunkOf(int surveyCell) => _chunkOfCell[surveyCell];

    public int LevelOf(int chunkIndex) => _regions[chunkIndex].Level;

    /// <summary>The cube a chunk covers, in store-local coordinates.</summary>
    public (float Min, float Max)[] ChunkCube(int chunkIndex, CloudBounds bounds)
    {
        ChunkRegion region = _regions[chunkIndex];
        (float Min, float Max)[] root = bounds.RootCube();
        int span = 1 << region.Level;
        var cube = new (float Min, float Max)[3];
        Span<int> index = stackalloc int[3] { region.X, region.Y, region.Z };
        for (int axis = 0; axis < 3; axis++)
        {
            float size = (root[axis].Max - root[axis].Min) / span;
            float min = root[axis].Min + index[axis] * size;
            cube[axis] = (min, min + size);
        }

        return cube;
    }

    /// <summary>
    /// A build holds one file open per chunk while distributing, so the plan is re-cut with a
    /// larger target until it stays within a number of files any platform will allow.
    /// </summary>
    private const int MaximumChunks = 512;

    public static ChunkPlan FromSurvey(long[] surveyCounts, int chunkTargetPoints)
    {
        while (true)
        {
            var chunkOfCell = new int[surveyCounts.Length];
            var regions = new List<ChunkRegion>();
            Subdivide(surveyCounts, chunkOfCell, regions, 0, 0, 0, 0, chunkTargetPoints);
            if (regions.Count <= MaximumChunks || chunkTargetPoints >= int.MaxValue / 2)
                return new ChunkPlan(chunkOfCell, regions);

            chunkTargetPoints *= 2;
        }
    }

    private static void Subdivide(
        long[] counts,
        int[] chunkOfCell,
        List<ChunkRegion> regions,
        int level,
        int x, int y, int z,
        int chunkTargetPoints)
    {
        int span = SurveyResolution >> level;
        long total = 0;
        int originX = x * span, originY = y * span, originZ = z * span;
        for (int cz = 0; cz < span; cz++)
            for (int cy = 0; cy < span; cy++)
                for (int cx = 0; cx < span; cx++)
                    total += counts[CellIndex(originX + cx, originY + cy, originZ + cz)];

        if (total == 0)
            return;

        // A region that fits in memory, or a single survey cell that does not fit but cannot
        // be split any further, becomes a chunk.
        if (total <= chunkTargetPoints || level == SurveyLevels)
        {
            int chunkIndex = regions.Count;
            regions.Add(new ChunkRegion(level, x, y, z));
            for (int cz = 0; cz < span; cz++)
                for (int cy = 0; cy < span; cy++)
                    for (int cx = 0; cx < span; cx++)
                        chunkOfCell[CellIndex(originX + cx, originY + cy, originZ + cz)] = chunkIndex;
            return;
        }

        for (int octant = 0; octant < 8; octant++)
        {
            Subdivide(counts, chunkOfCell, regions, level + 1,
                x * 2 + (octant & 1),
                y * 2 + ((octant >> 1) & 1),
                z * 2 + ((octant >> 2) & 1),
                chunkTargetPoints);
        }
    }

    internal static int CellIndex(int x, int y, int z) =>
        x + SurveyResolution * (y + SurveyResolution * z);

    private readonly record struct ChunkRegion(int Level, int X, int Y, int Z);
}

/// <summary>Buffered append of the points belonging to one chunk.</summary>
internal sealed class ChunkWriter : IDisposable
{
    private const int BufferPoints = 1 << 14;

    private readonly FileStream _stream;
    private readonly StorePoint[] _buffer = new StorePoint[BufferPoints];
    private readonly byte[]? _record;
    private int _pending;

    /// <param name="withSourceIndices">
    /// Whether each point's source record travels with it. When it does not, the record on
    /// disk is the same twenty-eight bytes it always was — a build that will never write the
    /// source column pays nothing in scratch space for the field existing.
    /// </param>
    public ChunkWriter(string path, bool withSourceIndices)
    {
        _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        _record = withSourceIndices ? null : new byte[BufferPoints * StorePoint.CompactStride];
    }

    public long Count { get; private set; }

    public void Add(in StorePoint point)
    {
        _buffer[_pending++] = point;
        Count++;
        if (_pending == _buffer.Length)
            Flush();
    }

    private void Flush()
    {
        if (_pending == 0)
            return;

        ReadOnlySpan<byte> source = MemoryMarshal.AsBytes(_buffer.AsSpan(0, _pending));
        if (_record == null)
        {
            _stream.Write(source);
        }
        else
        {
            // Drop the tail of each record rather than the field: the struct is one shape, the
            // file is two.
            Span<byte> compact = _record.AsSpan(0, _pending * StorePoint.CompactStride);
            for (int i = 0; i < _pending; i++)
            {
                source.Slice(i * StorePoint.Stride, StorePoint.CompactStride)
                    .CopyTo(compact[(i * StorePoint.CompactStride)..]);
            }

            _stream.Write(compact);
        }

        _pending = 0;
    }

    private static void ReadCancellable(Stream stream, Span<byte> bytes, CancellationToken cancellation)
    {
        while (!bytes.IsEmpty)
        {
            cancellation.ThrowIfCancellationRequested();
            int length = Math.Min(bytes.Length, 1 << 20);
            stream.ReadExactly(bytes[..length]);
            bytes = bytes[length..];
        }
    }

    public static StorePoint[] ReadAll(string path, int count, bool withSourceIndices, CancellationToken cancellation = default)
    {
        var points = new StorePoint[count];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        Span<byte> destination = MemoryMarshal.AsBytes(points.AsSpan());
        if (withSourceIndices)
        {
            ReadCancellable(stream, destination, cancellation);
            return points;
        }

        // Expand compact records backwards in the final array so no unread record is overwritten.
        ReadCancellable(stream, destination[..(count * StorePoint.CompactStride)], cancellation);
        for (int i = count - 1; i >= 0; i--)
        {
            if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            destination.Slice(i * StorePoint.CompactStride, StorePoint.CompactStride)
                .CopyTo(destination[(i * StorePoint.Stride)..]);
            points[i].SourceIndex = 0;
        }

        return points;
    }

    public void Dispose()
    {
        Flush();
        _stream.Dispose();
    }
}
