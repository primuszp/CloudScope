using System.Diagnostics;
using System.Text.Json;
using CloudScope;
using CloudScope.Commands;
using CloudScope.Drawing;
using CloudScope.Labeling;
using CloudScope.Sections;
using CloudScope.Selection;
using CloudScope.Rendering;
using CloudScope.Loading;
using OpenTK.Mathematics;

internal static class PerformanceChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        var runtime = new CommandRuntime(new object(), new ReviewProbe());
        var editor = new SceneEditor();
        int displayLength = ColorSource.Height.ToDisplayName().Length;
        long uiBefore = GC.GetAllocatedBytesForCurrentThread();
        int entries = 0;
        for (int i = 0; i < 100; i++)
            entries += runtime.Commands.Count + editor.Sections.Items.Count + editor.Measurements.Items.Count + ColorSource.Height.ToDisplayName().Length;
        long uiBytes = GC.GetAllocatedBytesForCurrentThread() - uiBefore;
        check("Repeated command, catalog and color lookups reuse their read-only views",
            entries == 100 * (runtime.Commands.Count + displayLength) && uiBytes < 1024, uiBytes.ToString());
        var path = new PlanarPolyline(1, "Taper", Vector3.Zero, Vector3.UnitX, Vector3.UnitY,
            Enumerable.Range(0, 1000).Select(i => new PlanarPolylineVertex(new(i, 0), 0, 2, 4)).ToArray());
        long start = GC.GetAllocatedBytesForCurrentThread();
        var edges = PlanarPolylineGeometry.TessellateWidthEdges(path);
        long edgeBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        check("Tapered strokes share a single centre path and keep incoming widths at joints",
            edges.Left.Length == 1000 && edges.Left[0].Y == 1 && edges.Right[1].Y == -2
            && edges.Left[^1].Y == 2 && edgeBytes < 80_000, edgeBytes.ToString());
        const int pointCount = 100_000, selectedCount = pointCount / 2;
        var source = Enumerable.Range(0, pointCount).Select(i => new PointData { Z = i }).ToArray();
        var data = new PointCloudDataset(source, pointCount, pointCount, false, 1,
            new PointCloudAttributes(new byte[pointCount], new ushort[pointCount], new byte[pointCount],
                Enumerable.Range(0, pointCount).Select(i => (double)i).ToArray(), 0, pointCount - 1));
        long filterBefore = GC.GetAllocatedBytesForCurrentThread();
        data.ApplyFilter(new ZFilter(0, selectedCount - 1), recolor: false);
        long filterBytes = GC.GetAllocatedBytesForCurrentThread() - filterBefore;
        check("Filtered views allocate their final point and source-map arrays without growing temporary lists",
            filterBytes <= selectedCount * (24L + sizeof(int)) + 8192, filterBytes.ToString());
        check("Exact-sized filtered views preserve stable source indices and source geometry", data.VisibleCount == selectedCount
            && data.ViewToSource!.Length == selectedCount && data.ViewToSource[0] == 0 && data.ViewToSource[^1] == selectedCount - 1
            && data.ViewPoints[^1].Z == selectedCount - 1 && source.Length == pointCount && source[^1].Z == pointCount - 1, "");
        long thinBefore = GC.GetAllocatedBytesForCurrentThread();
        data.SetThinning(1);
        long thinBytes = GC.GetAllocatedBytesForCurrentThread() - thinBefore;
        check("Thinning allocates only the sample and source map plus fixed overhead",
            data.VisibleCount == 500 && thinBytes <= 500 * (24L + sizeof(int)) + 8192, thinBytes.ToString());
        var plane = Enumerable.Range(0, 1024).Select(i => new PointData { X = i % 32, Y = i / 32 }).ToArray();
        var grid = new PointCloudDataset(plane, plane.Length, 32, false, 1, data.Attributes);
        long meshBefore = GC.GetAllocatedBytesForCurrentThread();
        var mesh = SurfaceReconstruction.Build(grid, 8, 1.5f);
        long meshBytes = GC.GetAllocatedBytesForCurrentThread() - meshBefore;
        check("Reconstruction stays below 2 KiB allocated per point for an eight-neighbour grid",
            mesh.Indices.Length > 0 && meshBytes < 2048L * plane.Length, meshBytes.ToString());
        int value = 0, notices = 0;
        var undo = new UndoManager(memoryBudgetBytes: 1024, maximumCommands: 10);
        undo.HistoryTrimmed += () => notices++;
        for (int i = 1; i <= 3; i++)
        {
            int before = value, after = i; value = after;
            undo.Record(new DelegateUndoAction("Edit", () => value = before, () => value = after, 512));
        }
        check("Undo history evicts old groups within its memory budget", undo.Depth == 2 && undo.EstimatedRetainedBytes == 1024 && notices == 1, "");
        check("Retained undo and redo remain coherent after eviction", undo.Undo(3) == 2 && value == 1 && undo.Redo(2) == 2 && value == 3, "");
        undo.SetMark();
        undo.BeginMark("Large edit");
        undo.Record(new DelegateUndoAction("First", () => { }, () => { }, long.MaxValue));
        undo.Record(new DelegateUndoAction("Second", () => { }, () => { }, 1));
        bool overflow = false;
        try { undo.Commit(); } catch (OverflowException) { overflow = true; }
        check("An oversized undo group is evicted atomically without overflowing the memory total",
            !overflow && undo.Depth == 0 && undo.Back() == 0 && notices == 2, "");
        undo.Clear();
        var labels = new LabelManager(trackLocalHistory: false);
        labels.ActionRecorded += undo.Record;
        labels.ApplyLabel([0, 1, 2], "Tree");
        check("Viewer label changes use only the common bounded history", !labels.Undo(), "");
        var segmentationHistory = new UndoManager(memoryBudgetBytes: 96 * 1024);
        var segment = new LabelManager(trackLocalHistory: false);
        segment.LoadFromAnnotations(new() { [4] = new("Tree", 7) });
        segment.ActionRecorded += segmentationHistory.Record;
        segment.ApplyLabel(Enumerable.Range(0, 1024).ToArray(), "Ground");
        check("A uniform CSF label batch fits a single change per point and restores prior instances",
            segmentationHistory.Undo() == 1 && segment.Count == 1 && segment.GetAnnotation(4) == new PointAnnotation("Tree", 7)
            && !segment.HasUnsavedChanges && segmentationHistory.Redo() == 1 && segment.Count == 1024
            && segment.AllAnnotations.Values.All(a => a == new PointAnnotation("Ground", null)) && segment.HasUnsavedChanges, "");
        var original = Enumerable.Range(0, 1000).ToDictionary(i => i, i => new PointAnnotation("Tree", i));
        labels.LoadFromAnnotations(original);
        undo.Clear();
        var replacement = new Dictionary<int, PointAnnotation>(original) { [4] = new("Ground", null), [1000] = new("Tree", 7) };
        replacement.Remove(6);
        labels.ReplaceAnnotations(replacement);
        labels.ReplaceAnnotations(replacement);
        check("Sparse label import retains one undo group for only the changed indices",
            undo.Depth == 1 && undo.Undo() == 1 && !labels.HasUnsavedChanges && labels.Count == original.Count &&
            original.All(p => labels.GetAnnotation(p.Key) == p.Value) && undo.Redo() == 1 && labels.HasUnsavedChanges &&
            labels.Count == replacement.Count && replacement.All(p => labels.GetAnnotation(p.Key) == p.Value), "");
        int freed = 0;
        using (var pool = new FrameResourcePool<byte[]>(n => new byte[n], a => a.Length, _ => freed++, maximumCachedBytes: 64))
        {
            pool.BeginFrame(); for (int i = 0; i < 10; i++) pool.Rent(16);
            pool.Submit(1, () => true, () => { }, () => { });
            pool.BeginFrame();
            check("Completed GPU resource caches honor their byte limit", pool.CachedBytes == 64 && freed == 6, "");
        }
        check("Bounded GPU cache releases each resource once", freed == 10, "");
        var line = Fixture(50);
        IGripTarget[] targets = [new PlanarPolylineGripTarget(line),
            new PolylineGripTarget(new(2, "3D", [Vector3.Zero, Vector3.One], true)),
            new CrossSectionGripTarget(new(3, "Section", Vector3.Zero, Vector3.UnitX, 2))];
        long gripStart = GC.GetAllocatedBytesForCurrentThread();
        bool consistent = true;
        foreach (var target in targets)
        {
            consistent &= !target.TryGetGrip(-1, out _) && !target.TryGetGrip(target.Grips.Count, out _);
            for (int i = 0; i < target.Grips.Count; i++)
                consistent &= target.TryGetGrip(i, out var grip) && grip == target.Grips[i] && grip.Index == i;
        }
        long gripBytes = GC.GetAllocatedBytesForCurrentThread() - gripStart;
        check("Drawing and section handles resolve directly without per-grip allocations", consistent && gripBytes < 1024, gripBytes.ToString());
        long parseStart = GC.GetAllocatedBytesForCurrentThread();
        bool valid = true;
        for (int i = 0; i < 100; i++)
            valid &= PromptPointStep.TryParsePoint(" @ 1, -2, 3 ", Vector3.One, 0, out var point) && point == new Vector3(2, -1, 4);
        long parseBytes = GC.GetAllocatedBytesForCurrentThread() - parseStart;
        check("Scripted coordinates avoid per-point arrays and reject trailing fields",
            valid && parseBytes < 1024 && !PromptPointStep.TryParsePoint("1,2,3,4", out _), parseBytes.ToString());
        var cache = new PolylineGeometryCache();
        for (int frame = 0; frame < 10; frame++)
        {
            cache.BeginFrame(); for (int view = 0; view < 9; view++) cache.Get(line);
        }
        check("Nine viewports share one tessellation across unchanged frames", cache.BuildCount == 1, "");
        line.Vertices[1] = line.Vertices[1] with { Position = new Vector2(2, 3) };
        cache.BeginFrame(); var rebuilt = cache.Get(line);
        var expected = PlanarPolylineGeometry.TessellateWidthEdges(line);
        check("In-place vertex edits invalidate cached geometry exactly", cache.BuildCount == 2 && rebuilt.Left.SequenceEqual(expected.Left) && rebuilt.Right.SequenceEqual(expected.Right), "");
        var bounded = new PolylineGeometryCache(maximumBytes: 1024);
        bounded.BeginFrame(); bounded.Get(Fixture(500));
        check("Oversized line geometry cannot fill the persistent cache", bounded.CachedBytes == 0, "");
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 20; frame++)
        {
            cache.BeginFrame(); for (int view = 0; view < 9; view++) cache.Get(line);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        check("Warm multi-viewport geometry lookup avoids repeated allocations", allocated < 1024, allocated.ToString());
    }

    public static void Benchmark()
    {
        var line = Fixture(500);
        var cache = new PolylineGeometryCache();
        cache.BeginFrame(); cache.Get(line);
        PlanarPolylineGeometry.TessellateWidthEdges(line);
        var baseline = Measure(() => { for (int i = 0; i < 270; i++) PlanarPolylineGeometry.TessellateWidthEdges(line); });
        var cached = Measure(() =>
        {
            for (int frame = 0; frame < 30; frame++)
            { cache.BeginFrame(); for (int view = 0; view < 9; view++) cache.Get(line); }
        });
        const int pointCount = 1_000_000;
        var points = Enumerable.Range(0, pointCount).Select(i => new PointData { X = i % 1000, Y = i / 1000 }).ToArray();
        var attributes = new PointCloudAttributes(new byte[pointCount], new ushort[pointCount], new byte[pointCount],
            Enumerable.Range(0, pointCount).Select(i => (double)i).ToArray(), 0, pointCount - 1);
        var cloud = new PointCloudDataset(points, pointCount, 1500, false, 1, attributes);
        cloud.ApplyFilter(new ZFilter(0, 749999), recolor: false);
        cloud.SetThinning(5);
        var thinning = Measure(() => cloud.SetThinning(5));
        var grid = new PointCloudDataset(Enumerable.Range(0, 16384)
            .Select(i => new PointData { X = i % 128, Y = i / 128 }).ToArray(), 16384, 100, false, 1, attributes);
        SurfaceReconstruction.Build(grid, 8, 1.5f);
        SurfaceMesh? mesh = null;
        var reconstruction = Measure(() => mesh = SurfaceReconstruction.Build(grid, 8, 1.5f));
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            scenario = "500-vertex arc/width polyline, 30 frames, 9 viewports",
            baseline,
            cached,
            geometryBuilds = cache.BuildCount,
            cacheBytes = cache.CachedBytes,
            filteredSample = new { pointCount, eligible = 750000, keepPercent = 5, cloud.VisibleCount, thinning },
            surface = new { grid.LoadedCount, neighbors = 8, triangles = mesh!.Indices.Length / 3, reconstruction }
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private static object Measure(Action action)
    {
        long before = GC.GetAllocatedBytesForCurrentThread(); var timer = Stopwatch.StartNew(); action();
        return new { milliseconds = timer.Elapsed.TotalMilliseconds, allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before };
    }
    private static PlanarPolyline Fixture(int count) => new(1, "Benchmark", Vector3.Zero, Vector3.UnitX, Vector3.UnitY,
        Enumerable.Range(0, count).Select(i => new PlanarPolylineVertex(new Vector2(i, i % 3), 0.2f, 0.2f, 0.3f)).ToArray());
}
