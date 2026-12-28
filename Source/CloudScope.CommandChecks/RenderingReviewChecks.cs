using System.Runtime.InteropServices;
using CloudScope;
using CloudScope.Rendering;
using CloudScope.Store;
using OpenTK.Mathematics;

internal static class RenderingReviewChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        VerifyPatterns(check);
        using (var viewer = new ViewerController(200, 200, HeadlessRenderBackend.Create()))
        {
            viewer.SetView("FRONT");
            bool started = viewer.NeedsContinuousFrames;
            var keyboard = new ViewerKeyboardState();
            for (int i = 0; i < 60; i++) viewer.UpdateFrame(1f / 60, keyboard);
            check("On-demand rendering continues until the standard-view animation finishes",
                started && !viewer.NeedsContinuousFrames, $"started={started}");

            viewer.Resize(200, 200);
            viewer.LoadPointCloud([new PointData()]);
            viewer.SetTool(CloudScope.Selection.SelectionToolType.Box);
            viewer.MouseDown(ViewerMouseButton.Left, 30, 30);
            viewer.MouseUp(ViewerMouseButton.Left, 150, 150);
            viewer.UpdateFrame(1f / 60, keyboard);
            bool previewReady = SpinWait.SpinUntil(() => viewer.HasPendingFrameWork, TimeSpan.FromSeconds(2));
            viewer.RenderFrame(1.0 / 60);
            check("A completed selection preview wakes one idle frame",
                viewer.HasActiveSelection && previewReady && !viewer.HasPendingFrameWork, $"ready={previewReady}");
        }
#if ENABLE_SHARPMETAL
        foreach (var projection in new[]
        {
            Matrix4.CreateOrthographic(10, 10, 1, 100),
            Matrix4.CreatePerspectiveFieldOfView(1, 1, 1, 100)
        })
        {
            // Read the same matrix slots the MSL vertex functions consume.
            var packed = new CloudScope.Platform.Metal.MetalPointUniforms(Matrix4.Identity, projection, 1);
            var attributes = new CloudScope.Platform.Metal.MetalAttributePointUniforms(Matrix4.Identity, projection, 1, 0);
            var primitive = new CloudScope.Platform.Metal.MetalColorUniforms(projection, Vector4.One);
            Matrix4[] uploaded =
            [
                MemoryMarshal.Cast<CloudScope.Platform.Metal.MetalPointUniforms, Matrix4>(new[] { packed }.AsSpan())[1],
                MemoryMarshal.Cast<CloudScope.Platform.Metal.MetalAttributePointUniforms, Matrix4>(new[] { attributes }.AsSpan())[1],
                MemoryMarshal.Cast<CloudScope.Platform.Metal.MetalColorUniforms, Matrix4>(new[] { primitive }.AsSpan())[0]
            ];
            bool matchesWindowDepth = uploaded.All(matrix => new[] { -1f, -3f, -100f }.All(z =>
            {
                var vertex = new Vector4(0.1f, 0.1f, z, 1);
                var gl = vertex * projection;
                var metal = vertex * matrix;
                return metal.X == gl.X && metal.Y == gl.Y && metal.W == gl.W
                    && MathF.Abs(metal.Z / metal.W - (gl.Z / gl.W + 1f) / 2f) < 1e-5f;
            }));
            string kind = projection.M44 == 1 ? "orthographic" : "perspective";
            check($"Metal {kind} point and primitive matrices preserve window depth", matchesWindowDepth, "");
        }
#endif
        var view = new PointRenderView(
            Matrix4.Identity, Matrix4.CreateOrthographic(10, 10, 1, 100), 200, 200, 1);
        PointOctreeNode[] nodes =
        [
            new(0, 4, new Vector3(-1, -1, -80), new Vector3(1, 1, -79)),
            new(4, 4, new Vector3(-1, -1, -4), new Vector3(1, 1, -3))
        ];
        var ranges = new PointDrawRange[2];
        int count = PointLodPlanner.Plan(nodes, view, 1, ranges, new PointLodScratch(2), out int drawn);
        check("Resident orthographic LOD spends the budget on the front cell",
            count == 1 && drawn == 1 && ranges[0].First == 4, $"range={ranges[0]}");

        string directory = Directory.CreateTempSubdirectory("cloudscope-render-").FullName;
        try
        {
            var header = new PointTileStoreHeader(8, 2, 0, false, false, 0, 0, 0, -1, -1, -80, 1, 1, -3);
            PointTileNode[] cells = nodes.Select(n => new PointTileNode(
                n.Min.X, n.Min.Y, n.Min.Z, n.Max.X, n.Max.Y, n.Max.Z, n.Offset, n.Count, -1, 0, 0)).ToArray();
            var index = new byte[PointTileStoreHeader.Stride + cells.Length * PointTileNode.Stride];
            header.Write(index);
            MemoryMarshal.AsBytes(cells.AsSpan()).CopyTo(index.AsSpan(PointTileStoreHeader.Stride));
            File.WriteAllBytes(Path.Combine(directory, PointTileStore.IndexFileName), index);
            File.WriteAllBytes(Path.Combine(directory, PointTileStore.PointFileName), new byte[8 * GpuPointVertex.Stride]);
            using var store = PointTileStore.Open(directory);
            PointTileLayer[] layers = [new("cloud", store)];
            var visits = new PointTileVisit[2];
            var scratch = new PointTileTraversalScratch();
            count = PointTileTraversal.Collect(layers, view, 4, visits, scratch, out long planned);
            check("Streamed orthographic LOD loads the front cell first",
                count == 1 && planned == 4 && visits[0].NodeIndex == 1, $"count={count}, visit={visits[0]}");

            count = PointTileTraversal.Collect(layers, view, 3, visits, scratch, out planned);
            var pages = new PointTilePageTable(2, 4);
            using var residency = new PointTileResidency(layers, new TestPageBuffer(), pages);
            var batches = new PointTileLayerBatch[1];
            long rendered = 0;
            if (count > 0)
                SpinWait.SpinUntil(() =>
                {
                    residency.PrepareFrame(1, 0);
                    return residency.BeginFrame(visits.AsSpan(0, count), ranges, batches, out rendered) > 0;
                }, TimeSpan.FromSeconds(5));
            check("A streamed cell larger than the frame budget draws its allowed points",
                planned == 3 && rendered == 3 && ranges[0].Count == 2 && ranges[1].Count == 1,
                $"planned={planned}, rendered={rendered}");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class TestPageBuffer : IPointTilePageBuffer
    {
        public void WritePage(int firstPoint, ReadOnlySpan<GpuPointVertex> points, ReadOnlySpan<GpuPointAttribute> attributes) { }
    }

    private static void VerifyPatterns(Action<string, bool, string> report)
    {
        void Check(string name, bool pass) => report(name, pass, "");
        Vector3[] screenPath = [new(-1, 0, 0), new(-0.75f, 0, 0), new(-0.75f, 0.5f, 0), new(1, 0.5f, 0)];
        float[] Pattern(LinePattern style, bool closed = false, float dashPixels = 0) =>
            LinePatternGeometry.Build(screenPath, closed, Matrix4.Identity, 200, 80, style, 2, dashPixels);
        Check("Solid polylines need no pattern buffer", Pattern(LinePattern.Solid).Length == 0);
        Check("Rubber band keeps its projected phase through a bend in a non-square viewport",
            Pattern(LinePattern.Solid, dashPixels: 12).AsSpan().SequenceEqual([0f, 12, 0, 220, 1, 12, 0, 195, 9, 12, 0, 175]));
        Check("Rougier dash and dot periods scale with stroke width",
            Pattern(LinePattern.Dashed).AsSpan(0, 4).SequenceEqual([0f, 6, 3, 220])
            && Pattern(LinePattern.Dotted).AsSpan(0, 4).SequenceEqual([-1f, 4, 2, 220])
            && Pattern(LinePattern.DashDot).AsSpan(0, 4).SequenceEqual([0f, 10, 5, 220])
            && Pattern(LinePattern.DashDotDot).AsSpan(0, 4).SequenceEqual([0f, 14, 7, 220]));
        float cycles = (220f + MathF.Sqrt(40400f)) / Pattern(LinePattern.DashDotDot, closed: true)[1];
        Check("Closed polylines meet at a whole pattern period", MathF.Abs(cycles - MathF.Round(cycles)) < 1e-4);
        Matrix4 perspectiveLine = Matrix4.Identity;
        perspectiveLine.M34 = 1;
        float[] perspectivePattern = LinePatternGeometry.Build(
            [new(0, 0, 0), new(1, 0, 1), new(1, 1, -1), new(0, 1, 0)], false,
            perspectiveLine, 200, 80, LinePattern.Dashed, 2);
        Check("Pattern uses perspective division and skips the eye plane",
            perspectivePattern[4] == 2 && perspectivePattern.All(float.IsFinite));
    }
}
