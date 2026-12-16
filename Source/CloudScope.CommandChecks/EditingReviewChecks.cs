using System.Runtime.InteropServices;
using CloudScope;
using CloudScope.Drawing;
using CloudScope.Forestry;
using CloudScope.Labeling;
using CloudScope.Rendering;
using CloudScope.Selection;
using CloudScope.Store;
using OpenTK.Mathematics;

internal static class EditingReviewChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        var points = new PointData[] { new() { Z = 0f }, new() { Z = 0.1f } };
        var tree = TreeSegmentation.Segment(points, Vector3.Zero, excludedPointIndices: new HashSet<int> { 0 });
        check("TREESEG picks an eligible trunk seed near classified ground",
            tree.SeedPoint.Z == 0.1f && tree.PointIndices.SequenceEqual([1]), string.Join(", ", tree.PointIndices));

        foreach (int side in new[] { -1, 1 })
        {
            float bulge = PlanarPolylineGeometry.TangentArcBulge(Vector2.Zero, new Vector2(-1, side), Vector2.UnitX);
            check($"PLINE preserves the tangent for a {side * 270} degree arc",
                MathF.Abs(bulge - side * 2.41421356f) < 1e-4f, bulge.ToString());
        }

        using var selection = new SelectionController(() => { });
        selection.Labels.ApplyLabel([0], "Ground");
        selection.Reset();
        check("Reset prevents undo from restoring another cloud's labels",
            !selection.Labels.Undo() && selection.Labels.Count == 0, "");

        CheckPreviewRecovery(check);
        CheckStreamedLabels(check);
        CheckLasOutputCollision(check);
    }

    private static void CheckPreviewRecovery(Action<string, bool, string> check)
    {
        using var worker = new SelectionPreviewWorker();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        worker.Request(_ =>
        {
            entered.Set();
            release.Wait();
            throw new IOException("Test read failure");
        });
        bool started = entered.Wait(TimeSpan.FromSeconds(5));
        worker.Request(_ => new SelectionPreviewWorker.PreviewResult([new PointData { X = 7 }], [0]));
        release.Set();
        bool recovered = SpinWait.SpinUntil(() => worker.TryTakeLatest(out var result)
            && result?.Points[0].X == 7, TimeSpan.FromSeconds(3));
        check("A failed selection preview allows the pending preview to complete", started && recovered, "");
    }

    private static void CheckStreamedLabels(Action<string, bool, string> check)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("cloudscope-editing-");
        try
        {
            using var a = CreateStore(directory.CreateSubdirectory("A").FullName, 10);
            using var b = CreateStore(directory.CreateSubdirectory("B").FullName, 20);
            using var c = CreateStore(directory.CreateSubdirectory("C").FullName, 30);
            var layers = new List<PointTileLayer> { new("A", a), new("B", b) };
            using var selection = new SelectionController(() => { });
            selection.SetStreamedSource(layers);
            PointTileLabelFile.Save(a.Directory, [new PointRef(0, 0), new PointRef(1, 0)],
                new Dictionary<int, PointAnnotation> { [0] = new("A", null), [1] = new("B", null) });
            selection.LoadLabels();
            PointData[]? previousSnapshot = selection.SourcePoints;
            check("Multiple viewports share the streamed label highlight snapshot between edits",
                previousSnapshot?.Length == 2 && ReferenceEquals(previousSnapshot, selection.SourcePoints), "");
            layers.Add(new PointTileLayer("C", c));
            selection.SetStreamedSource(layers);
            selection.SaveLabels();
            var saved = PointTileLabelFile.Load(a.Directory);
            check("Adding a streamed layer preserves the labels and their saved point identities",
                saved.Count == 2 && saved[1] == (new PointRef(1, 0), new PointAnnotation("B", null)), "");

            string duplicatePath = Path.Combine(directory.FullName, "duplicate.json");
            PointTileLabelFile.Save(a.Directory, [new PointRef(0, 0), new PointRef(1, 0)],
                new Dictionary<int, PointAnnotation> { [0] = new("first", null), [1] = new("second", null) },
                [a.Directory, a.Directory], duplicatePath);
            using (var twice = new SelectionController(() => { }))
            {
                twice.SetStreamedSource([layers[0], new PointTileLayer("also A", a)]);
                check("Separate instances of the same store keep separate saved layer identities",
                    twice.LoadLabels(duplicatePath) && twice.Labels.GetLabel(0) == "first"
                    && twice.Labels.GetLabel(1) == "second", "");
            }

            string custom = Path.Combine(directory.FullName, "named-labels.json");
            check("SAVELABELS writes streamed labels to an explicit path", selection.SaveLabels(custom) && File.Exists(custom), "");
            using (var reopened = new SelectionController(() => { }))
            {
                reopened.SetStreamedSource([layers[0], layers[2], layers[1]]);
                bool loaded = reopened.LoadLabels();
                check("Reopening layers in a different order restores labels to the saved stores",
                    loaded && reopened.LabelRefs?.Contains(new PointRef(2, 0)) == true
                    && reopened.SourcePoints?.Last().X == 20, "");
                check("LOADLABELS honors a missing explicit path for streamed labels",
                    !reopened.LoadLabels(Path.Combine(directory.FullName, "missing.json")), "");
                reopened.SetStreamedSource([layers[0], layers[2]]);
                check("A missing labelled store cannot transfer its label to a different layer",
                    !reopened.LoadLabels() && reopened.Labels.Count == 1, "");
            }

            string binary = Path.Combine(a.Directory, PointTileStore.PointFileName);
            byte[] original = File.ReadAllBytes(binary);
            bool protectedFile = false;
            try { selection.SaveLabels(binary); }
            catch (IOException) { protectedFile = true; }
            check("SAVELABELS protects open store data from an explicit destination",
                protectedFile && File.ReadAllBytes(binary).SequenceEqual(original), "");

            if (File.Exists(custom))
            {
                File.Delete(Path.Combine(a.Directory, PointTileLabelFile.FileName));
                using var restored = new SelectionController(() => { });
                restored.SetStreamedSource(layers);
                check("LOADLABELS restores the named streamed sidecar",
                    restored.LoadLabels(custom) && restored.Labels.Count == 2, "");
                using var empty = new SelectionController(() => { });
                empty.SetStreamedSource(layers);
                empty.SaveLabels(custom);
                check("Loading an empty streamed label file replaces current annotations",
                    restored.LoadLabels(custom) && restored.Labels.Count == 0, "");
            }

            layers.RemoveAt(0);
            selection.SetStreamedSource(layers);
            selection.SaveLabels();
            saved = PointTileLabelFile.Load(b.Directory);
            check("Closing a streamed layer keeps the surviving label on its original point",
                saved.Count == 1 && saved[0] == (new PointRef(0, 0), new PointAnnotation("B", null))
                && selection.Labels.Count == 1
                && selection.SourcePoints?[selection.Labels.AllAnnotations.Keys.Single()].X == 20, "");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void CheckLasOutputCollision(Action<string, bool, string> check)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("cloudscope-las-collision-");
        try
        {
            string original = Path.Combine(directory.FullName, "survey.las");
            string colliding = LasClassificationWriter.DefaultDestinationPath(original);
            DataIntegrityChecks.WriteLegacyLas(original, 1, classification: 1);
            DataIntegrityChecks.WriteLegacyLas(colliding, 1, classification: 6);
            byte[] expected = File.ReadAllBytes(colliding);
            using var first = CreateStore(directory.CreateSubdirectory("first").FullName, 0, colliding);
            using var second = CreateStore(directory.CreateSubdirectory("second").FullName, 1, original);
            using var selection = new SelectionController(() => { });
            selection.SetStreamedSource([new("first", first), new("second", second)]);
            PointTileLabelFile.Save(first.Directory, [new PointRef(0, 0), new PointRef(1, 0)],
                new Dictionary<int, PointAnnotation> { [0] = new("Ground", null), [1] = new("Ground", null) });
            selection.LoadLabels();
            string result = selection.SaveLabelsToLas();
            check("LAS write-back checks every destination before replacing any open layer source",
                File.ReadAllBytes(colliding).SequenceEqual(expected)
                && !File.Exists(LasClassificationWriter.DefaultDestinationPath(colliding)), result);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static PointTileStore CreateStore(string directory, float x, string? source = null)
    {
        var header = new PointTileStoreHeader(1, 1, 0, false, source != null, 0, 0, 0, x, 0, 0, x, 0, 0);
        var index = new byte[PointTileStoreHeader.Stride + PointTileNode.Stride];
        header.Write(index);
        var node = new PointTileNode(x, 0, 0, x, 0, 0, 0, 1, -1, 0, 0);
        MemoryMarshal.Write(index.AsSpan(PointTileStoreHeader.Stride), in node);
        File.WriteAllBytes(Path.Combine(directory, PointTileStore.IndexFileName), index);
        var point = new GpuPointVertex(x, 0, 0, 1, 1, 1);
        var bytes = new byte[GpuPointVertex.Stride];
        MemoryMarshal.Write(bytes, in point);
        File.WriteAllBytes(Path.Combine(directory, PointTileStore.PointFileName), bytes);
        if (source != null)
        {
            File.WriteAllText(Path.Combine(directory, PointTileStore.SourcePathFileName), source);
            File.WriteAllBytes(Path.Combine(directory, PointTileStore.SourceIndexFileName), new byte[sizeof(long)]);
        }
        return PointTileStore.Open(directory);
    }
}
