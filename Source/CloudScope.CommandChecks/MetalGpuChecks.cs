using System.Runtime.Versioning;
using CloudScope.Platform.MacOS.ObjC;
using CloudScope.Platform.Metal;
using CloudScope.Platform.Metal.ObjC;
using CloudScope.Platform.Metal.Rendering;
using OpenTK.Mathematics;
using SharpMetal.Metal;
using SharpMetal.ObjectiveCCore;
using CloudScope;
using CloudScope.Loading;
using CloudScope.IO;
using CloudScope.Rendering;
using CloudScope.Sections;
using CloudScope.Store;
using System.Runtime.InteropServices;

[SupportedOSPlatform("macos")]
internal static class MetalGpuChecks
{
    public static unsafe void Run()
    {
        ObjectiveC.LinkMetal();
        const int columns = 25, rows = 24, size = 4, width = columns * size, height = rows * size;
        var device = MTLDevice.CreateSystemDefaultDevice();
        if (device.NativePtr == IntPtr.Zero) throw new InvalidOperationException("No Metal device.");
        var queue = device.NewCommandQueue();
        var colorDescriptor = MTLTextureDescriptor.Texture2DDescriptor(MTLPixelFormat.BGRA8Unorm, width, height, false);
        colorDescriptor.StorageMode = MTLStorageMode.Shared;
        colorDescriptor.Usage = MTLTextureUsage.RenderTarget;
        var color = device.NewTexture(colorDescriptor);
        var depthDescriptor = MTLTextureDescriptor.Texture2DDescriptor(MTLPixelFormat.Depth32Float, width, height, false);
        depthDescriptor.StorageMode = MTLStorageMode.Private;
        depthDescriptor.Usage = MTLTextureUsage.RenderTarget;
        var depth = device.NewTexture(depthDescriptor);
        var context = new MetalRenderContext(device, queue, 1);
        using var renderer = new MetalPrimitiveRenderer(context);
        try
        {
            renderer.EnsureResources();
            context.SetViewportSize(width, height);
            using var overlay = new MetalOverlayRenderer(context);
            overlay.Initialize();
            const int gridFrames = 4;
            for (int pass = 0; pass <= gridFrames; pass++)
            {
                var descriptor = new MTLRenderPassDescriptor();
                var attachment = descriptor.ColorAttachments.Object(0);
                attachment.Texture = color;
                attachment.LoadAction = MTLLoadAction.Clear;
                attachment.StoreAction = MTLStoreAction.Store;
                var depthAttachment = descriptor.DepthAttachment;
                depthAttachment.Texture = depth;
                depthAttachment.LoadAction = MTLLoadAction.Clear;
                depthAttachment.StoreAction = MTLStoreAction.Store;
                depthAttachment.ClearDepth = 1;
                context.SetDepthTexture(depth);
                var command = queue.CommandBuffer();
                context.BeginFrame(descriptor, default, command);
                var encoder = command.RenderCommandEncoder(descriptor);
                context.SetRenderCommandEncoder(encoder);
                renderer.SetFrame(context.CurrentFrame!);
                encoder.SetViewport(new MTLViewport { width = width, height = height, zfar = 1 });
                bool strokes = pass == gridFrames;
                if (strokes)
                    DrawPatterns(overlay, context.CurrentFrame!, width, height);
                for (int i = 0; !strokes && i < columns * rows; i++)
                {
                    float x0 = -1f + 2f * (i % columns) / columns, x1 = x0 + 2f / columns;
                    float y1 = 1f - 2f * (i / columns) / rows, y0 = y1 - 2f / rows;
                    var buffer = renderer.CreateFrameBuffer([x0, y0, 0.5f, x1, y0, 0.5f, x1, y1, 0.5f, x0, y0, 0.5f, x1, y1, 0.5f, x0, y1, 0.5f]);
                    Vector4 tint = ((i + pass) % 3) switch { 0 => new(1, 0, 0, 1), 1 => new(0, 1, 0, 1), _ => new(0, 0, 1, 1) };
                    renderer.Draw(buffer, 6, MTLPrimitiveType.Triangle, Matrix4.Identity, tint, depthTest: true, writeDepth: true);
                }
                encoder.EndEncoding();
                command.Commit();
                context.EndFrame(submitted: true);
                command.WaitUntilCompleted();
                if (command.Status == MTLCommandBufferStatus.Error) throw new InvalidOperationException("GPU submission failed.");
                var bytes = new byte[width * height * 4];
                fixed (byte* output = bytes)
                    color.GetBytes((IntPtr)output, width * 4, new MTLRegion { size = new MTLSize { width = width, height = height, depth = 1 } }, 0);
                MetalResources.Release(descriptor.NativePtr);
                if (strokes)
                {
                    VerifyPatterns(bytes, width);
                    continue;
                }
                for (int i = 0; i < columns * rows; i++)
                {
                    int offset = (((i / columns) * size + size / 2) * width + (i % columns) * size + size / 2) * 4;
                    int channel = ((i + pass) % 3) switch { 0 => 2, 1 => 1, _ => 0 };
                    if (bytes[offset + channel] < 250 || bytes[offset + (channel + 1) % 3] > 5 || bytes[offset + (channel + 2) % 3] > 5)
                        throw new InvalidOperationException($"Draw {i} in frame {pass} lost its geometry or uniforms.");
                }
                float picked = new MetalDepthPicker(context).ReadDepth(width / 2, height / 2);
                // IDepthPicker returns OpenGL window depth: (NDC z + 1) / 2.
                const float expectedWindowDepth = (0.5f + 1f) / 2f;
                if (Math.Abs(picked - expectedWindowDepth) > 1e-5f) throw new InvalidOperationException($"Depth readback differs: {picked}.");
                Console.WriteLine($"  ok  Metal frame {pass + 1}: all 600 independent draws verified by color and depth readback");
            }
            VerifyLayerFrames(context, queue, color, depth, width, height);
        }
        finally
        {
            context.Dispose();
            MetalResources.Release(color.NativePtr);
            MetalResources.Release(depth.NativePtr);
            MetalResources.Release(queue.NativePtr);
        }
    }

    private const int StrokeEnd = 89;

    private static void DrawPatterns(IOverlayRenderer overlay, IRenderFrameData frame, int width, int height)
    {
        Matrix4 identity = Matrix4.Identity;
        foreach (LinePattern pattern in Enum.GetValues<LinePattern>())
        {
            for (int row = 0; row < 2; row++)
            {
                float y = 1f - 2f * (4.5f + 16 * (int)pattern + 8 * row) / height;
                Vector3 Vertex(int x) => new(2f * x / width - 1f, y, 0);
                // Stop one pixel before a new 15 px dash period. Its round cap must stay outside.
                Vector3[] path = row == 0 ? [Vertex(0), Vertex(StrokeEnd)] :
                    Enumerable.Range(0, StrokeEnd + 1).Select(Vertex).ToArray();
                overlay.RenderPolyline(frame, ref identity, ref identity, path, false, Vector4.One, 5,
                    depthTest: false, pattern: pattern);
            }
        }
    }

    private static void VerifyPatterns(byte[] pixels, int width)
    {
        foreach (LinePattern pattern in Enum.GetValues<LinePattern>())
        {
            int lit = 0;
            for (int x = 0; x < width; x++)
            {
                int offset = ((4 + 16 * (int)pattern) * width + x) * 4;
                if (x < StrokeEnd && pixels[offset] > 127) lit++;
                if (Math.Abs(pixels[offset] - pixels[offset + 8 * width * 4]) > 3)
                    throw new InvalidOperationException($"{pattern} changed at pixel {x} after subdivision.");
            }
            if (lit == 0 || (lit == StrokeEnd) != (pattern == LinePattern.Solid))
                throw new InvalidOperationException($"{pattern} has incorrect gaps.");
        }
        Console.WriteLine("  ok  Metal stroke patterns survive one-pixel subdivision");
    }

    private static unsafe void VerifyLayerFrames(MetalRenderContext context, MTLCommandQueue queue,
        MTLTexture color, MTLTexture depth, int width, int height)
    {
        string directory = Path.Combine(Path.GetTempPath(), "cloudscope-metal-layers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        PointTileStore Make(string name, double origin)
        {
            string path = Path.Combine(directory, name); Directory.CreateDirectory(path);
            var header = new PointTileStoreHeader(1, 1, 0, false, false, origin, 0, 0, origin, 0, 0, origin, 0, 0);
            var index = new byte[PointTileStoreHeader.Stride + PointTileNode.Stride]; header.Write(index);
            var node = new PointTileNode(0, 0, 0, 0, 0, 0, 0, 1, -1, 0, 0);
            MemoryMarshal.Write(index.AsSpan(PointTileStoreHeader.Stride), in node);
            File.WriteAllBytes(Path.Combine(path, PointTileStore.IndexFileName), index);
            File.WriteAllBytes(Path.Combine(path, PointTileStore.PointFileName), MemoryMarshal.AsBytes(new GpuPointVertex[] { new(0, 0, 0, 1, 1, 1) }.AsSpan()).ToArray());
            return PointTileStore.Open(path);
        }
        var oldResident = PointRenderBudget.MaxResidentPoints;
        try
        {
            using var a = Make("left", -.5); using var b = Make("right", .5);
            var left = new PointTileLayer("Left", a) { Tint = Vector3.UnitX }; left.SetDocumentFrame(default);
            var right = new PointTileLayer("Right", b) { Tint = Vector3.UnitZ }; right.SetDocumentFrame(default);
            PointRenderBudget.MaxResidentPoints = 2 * 65536;
            using var renderer = new MetalStreamingPointCloudRenderer(context); renderer.Initialize(); renderer.Open([left, right]);
            foreach (bool section in new[] { false, true })
            {
                var view = new PointRenderView(Matrix4.Identity, Matrix4.Identity, width, height, 8,
                    section ? new SectionClip(new(.5f, 0, 0), Vector3.UnitY, Vector3.UnitX, 1, .1f, true) : default);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                do
                {
                    using var pool = new MetalTestAutoreleasePool();
                    var descriptor = new MTLRenderPassDescriptor();
                    var attachment = descriptor.ColorAttachments.Object(0); attachment.Texture = color;
                    attachment.LoadAction = MTLLoadAction.Clear; attachment.StoreAction = MTLStoreAction.Store;
                    attachment.ClearColor = new MTLClearColor { alpha = 1 };
                    var da = descriptor.DepthAttachment; da.Texture = depth; da.LoadAction = MTLLoadAction.Clear; da.StoreAction = MTLStoreAction.Store; da.ClearDepth = 1;
                    context.SetDepthTexture(depth);
                    var command = queue.CommandBuffer(); context.BeginFrame(descriptor, default, command);
                    var encoder = command.RenderCommandEncoder(descriptor); context.SetRenderCommandEncoder(encoder);
                    encoder.SetViewport(new MTLViewport { width = (ulong)width, height = (ulong)height, zfar = 1 });
                    renderer.BeginFrame(context.CurrentFrame!); renderer.Render(context.CurrentFrame!, view);
                    encoder.EndEncoding(); command.Commit(); context.EndFrame(submitted: true); command.WaitUntilCompleted();
                    if (command.Status == MTLCommandBufferStatus.Error || renderer.LoadError != null) throw new InvalidOperationException("Layer GPU rendering failed.");
                    MetalResources.Release(descriptor.NativePtr);
                    if (timer.Elapsed > TimeSpan.FromSeconds(5)) throw new TimeoutException("Layer GPU residency did not settle.");
                    Thread.Sleep(1);
                } while (renderer.DrawnPointCount != (section ? 1 : 2) || renderer.PendingCellCount > 0);
                var bytes = new byte[width * height * 4];
                fixed (byte* p = bytes) color.GetBytes((IntPtr)p, (ulong)width * 4, new MTLRegion { size = new MTLSize { width = (ulong)width, height = (ulong)height, depth = 1 } }, 0);
                int redLeft = 0, redRight = 0, blueLeft = 0, blueRight = 0;
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                {
                    int offset = (y * width + x) * 4;
                    if (bytes[offset + 2] > 200) { if (x < width / 2) redLeft++; else redRight++; }
                    if (bytes[offset] > 200) { if (x < width / 2) blueLeft++; else blueRight++; }
                }
                if (redRight != 0 || blueLeft != 0 || blueRight == 0 || (section ? redLeft != 0 : redLeft == 0))
                    throw new InvalidOperationException($"Layer origin/section mismatch: red {redLeft}/{redRight}, blue {blueLeft}/{blueRight}.");
                Console.WriteLine($"  ok  Metal translated layers {(section ? "with section clipping" : "with separate pages")}: independent pixel readback verified");
            }
        }
        finally { PointRenderBudget.MaxResidentPoints = oldResident; Directory.Delete(directory, true); }
    }
}
