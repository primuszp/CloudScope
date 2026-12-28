using System.Runtime.Versioning;
using System.Runtime.CompilerServices;
using CloudScope.Rendering;
using CloudScope.Selection;
using CloudScope.Sections;
using OpenTK.Mathematics;
using SharpMetal.Metal;

namespace CloudScope.Platform.Metal.Rendering
{
    [SupportedOSPlatform("macos")]
    internal sealed class MetalOverlayRenderer : IOverlayRenderer
    {

        private readonly MetalRenderContext _context;

        public MetalOverlayRenderer(MetalRenderContext context)
        {
            _context = context;
            _renderer = new MetalPrimitiveRenderer(context);
        }
        private readonly MetalPrimitiveRenderer _renderer;
        private MTLBuffer[] _pivotBuffers = Array.Empty<MTLBuffer>();
        private PivotLineBatch[] _pivotBatches = Array.Empty<PivotLineBatch>();
        private readonly float[] _crosshairVertices = new float[12];
        private readonly float[] _modeVertices = new float[12];
        private readonly float[] _viewportBorderVertices = new float[15];
        private readonly float[] _snapVertices = new float[GripOverlayGeometry.FloatsPerGrip];
        private float[] _gripVertices = Array.Empty<float>();
        private MTLBuffer[] _pivotLoopSegmentBuffers = Array.Empty<MTLBuffer>();
        private MTLBuffer[] _pivotLoopJoinBuffers = Array.Empty<MTLBuffer>();
        private MTLRenderPipelineState _pivotPointPipeline;
        private MTLDepthStencilState _pivotPointDepthState;
        private MTLBuffer _pivotPointBuffer;

        public void Initialize()
        {
            _renderer.EnsureResources();
            _pivotBatches = PivotIndicatorGeometry.BuildBatches();
            _pivotBuffers = new MTLBuffer[_pivotBatches.Length];
            _pivotLoopSegmentBuffers = new MTLBuffer[_pivotBatches.Length];
            _pivotLoopJoinBuffers = new MTLBuffer[_pivotBatches.Length];
            for (int i = 0; i < _pivotBatches.Length; i++)
            {
                PivotLineBatch batch = _pivotBatches[i];
                if (batch.IsClosedLoop)
                {
                    // Rings go through the shared joined-line path; the straight axes stay
                    // on the capsule path, which needs no join instances.
                    _pivotLoopSegmentBuffers[i] = _renderer.CreateStaticBuffer(
                        PivotIndicatorGeometry.BuildLoopSegmentInstances(batch.Positions));
                    _pivotLoopJoinBuffers[i] = _renderer.CreateStaticBuffer(
                        PivotIndicatorGeometry.BuildLoopJoinInstances(batch.Positions));
                    continue;
                }
                _pivotBuffers[i] = _renderer.CreateStaticBuffer(batch.Positions);
            }
            var device = _context.Device;
            _pivotPointPipeline = MetalShaderLibrary.CreatePivotPointPipeline(
                device, MTLPixelFormat.BGRA8Unorm, MTLPixelFormat.Depth32Float, _context.SampleCount);
            _pivotPointDepthState = MetalShaderLibrary.CreateDepthState(device, depthWrite: false);
            _pivotPointBuffer = CreatePivotPointBuffer();
        }

        public void RenderPivotIndicator(
            IRenderFrameData frameData,
            ref Matrix4 view, ref Matrix4 proj,
            OrbitCamera camera, Vector3 pivot, float fade, float flash)
        {
            if (frameData is not MetalFrameState frame) return;
            _renderer.SetFrame(frame);
            float alpha = System.Math.Clamp(fade + flash, 0f, 1f);
            if (alpha <= 0.01f) return;

            float scale = camera.PivotIndicatorScaleAt(pivot);
            Matrix4 model = Matrix4.CreateScale(scale) * Matrix4.CreateTranslation(pivot);
            Matrix4 mvp = model * view * proj;
            for (int i = 0; i < _pivotBatches.Length; i++)
            {
                PivotLineBatch batch = _pivotBatches[i];
                Vector4 color = new(batch.Color, alpha);
                if (batch.IsClosedLoop)
                {
                    int segmentCount = PolylineRenderGeometry.SegmentCount(batch.PointCount, closed: true);
                    int joinCount = PolylineRenderGeometry.JoinCount(batch.PointCount, closed: true);
                    _renderer.DrawJoinedLine(
                        _pivotLoopSegmentBuffers[i], segmentCount, _pivotLoopJoinBuffers[i], joinCount,
                        mvp, color, depthTest: true, lineWidthPixels: 1f + alpha);
                    color.W = alpha * 0.20f;
                    _renderer.DrawJoinedLine(
                        _pivotLoopSegmentBuffers[i], segmentCount, _pivotLoopJoinBuffers[i], joinCount,
                        mvp, color, depthTest: true, lineWidthPixels: LineWidth.NativeMax,
                        occludedOnly: true);
                }
                else
                {
                    _renderer.Draw(_pivotBuffers[i], batch.PointCount, MTLPrimitiveType.Line, mvp, color,
                        depthTest: true, lineWidthPixels: 1f + alpha);
                    color.W = alpha * 0.20f;
                    _renderer.Draw(_pivotBuffers[i], batch.PointCount, MTLPrimitiveType.Line, mvp, color,
                        depthTest: false, lineWidthPixels: LineWidth.NativeMax);
                }
            }
            // MSL point_size is measured in drawable pixels. Scale the OpenGL-equivalent
            // logical diameter on Retina instead of letting it appear half-sized.
            float pointSize = (11f + 11f * fade + flash * 14f) * _context.DisplayScale;
            RenderPivotPoint(frame, ref view, ref proj, pivot, pointSize, alpha);
        }

        public void RenderCenterCrosshair(IRenderFrameData frameData, int width, int height, float alpha)
        {
            if (frameData is not MetalFrameState frame) return;
            _renderer.SetFrame(frame);
            Vector2 extent = OverlayLayout.CrosshairExtent(width, height);
            OverlayLayout.FillCrosshair(_crosshairVertices, Vector2.Zero, extent);
            MTLBuffer buffer = _renderer.CreateFrameBuffer(_crosshairVertices);
            Matrix4 shadow = Matrix4.CreateTranslation(1f / width, -1f / height, 0f);
            _renderer.Draw(buffer, 4, MTLPrimitiveType.Line,
                shadow, new Vector4(0f, 0f, 0f, alpha * 0.55f), depthTest: false);
            _renderer.Draw(buffer, 4, MTLPrimitiveType.Line,
                Matrix4.Identity, new Vector4(0.55f, 0.55f, 0.55f, alpha), depthTest: false);
        }

        public void RenderModeIndicator(IRenderFrameData frameData, int width, int height, SelectionToolType toolType)
        {
            if (frameData is not MetalFrameState frame) return;
            _renderer.SetFrame(frame);
            (Vector2 center, Vector2 extent) = OverlayLayout.ModeIndicator(width, height);
            OverlayLayout.FillCrosshair(_modeVertices, center, extent);
            MTLBuffer buffer = _renderer.CreateFrameBuffer(_modeVertices);
            Vector3 rgb = OverlayLayout.ModeColor(toolType);
            Vector4 color = new(rgb, 0.9f);
            _renderer.Draw(buffer, 4, MTLPrimitiveType.Line,
                Matrix4.Identity, color, depthTest: false, lineWidthPixels: OverlayLayout.ModeIndicatorWidth);
        }

        public void RenderViewportBorder(IRenderFrameData frameData, int width, int height, bool active)
        {
            if (frameData is not MetalFrameState frame) return;
            _renderer.SetFrame(frame);
            OverlayLayout.FillViewportBorder(_viewportBorderVertices, width, height);
            MTLBuffer border = _renderer.CreateFrameBuffer(_viewportBorderVertices);
            (float r, float g, float b, float a) = active
                ? RenderPalette.ViewportBorderActive
                : RenderPalette.ViewportBorderInactive;
            _renderer.Draw(border, 5, MTLPrimitiveType.LineStrip,
                Matrix4.Identity, new Vector4(r, g, b, a), depthTest: false);
        }

        public void RenderSectionGuide(
            IRenderFrameData frameData, ref Matrix4 view, ref Matrix4 proj, SectionDefinition section)
            => SectionGuideGeometry.Render(this, frameData, ref view, ref proj, section);

        public void RenderGrips(
            IRenderFrameData frameData, ref Matrix4 view, ref Matrix4 proj,
            OrbitCamera camera, IReadOnlyList<GripDescriptor> grips, int hovered, int active)
        {
            if (frameData is not MetalFrameState frame || grips.Count == 0) return;
            _renderer.SetFrame(frame);
            int required = grips.Count * GripOverlayGeometry.FloatsPerGrip;
            if (_gripVertices.Length < required) _gripVertices = new float[required];
            int count = GripOverlayGeometry.Fill(grips, camera, _gripVertices, _context.DisplayScale);
            MTLBuffer buffer = _renderer.CreateFrameBuffer(_gripVertices);
            Matrix4 mvp = view * proj;
            for (int i = 0; i < count; i++)
                _renderer.Draw(buffer, GripOverlayGeometry.VerticesPerGrip, MTLPrimitiveType.Line,
                    mvp, GripOverlayGeometry.Color(grips[i], hovered, active), depthTest: false,
                    firstVertex: i * GripOverlayGeometry.VerticesPerGrip,
                    lineWidthPixels: 2f * _context.DisplayScale);
        }

        public void RenderPolyline(
            IRenderFrameData frameData, ref Matrix4 view, ref Matrix4 proj,
            IReadOnlyList<Vector3> points, bool closed, Vector4 color, float widthPixels, bool depthTest = true,
            float dashPixels = 0f, LinePattern pattern = LinePattern.Solid)
        {
            if (frameData is not MetalFrameState frame) return;
            int segmentCount = PolylineRenderGeometry.SegmentCount(points.Count, closed);
            if (segmentCount == 0) return;
            int joinCount = PolylineRenderGeometry.JoinCount(points.Count, closed);
            _renderer.SetFrame(frame);
            MTLBuffer segments = _renderer.CreateFrameBuffer(PolylineRenderGeometry.BuildSegmentInstances(points, closed));
            MTLBuffer joins = joinCount > 0
                ? _renderer.CreateFrameBuffer(PolylineRenderGeometry.BuildJoinInstances(points, closed))
                : default;
            Matrix4 mvp = view * proj;
            var (width, height) = _context.ViewportSize;
            float[] strokes = LinePatternGeometry.Build(points, closed, mvp, width, height, pattern, widthPixels, dashPixels);
            _renderer.DrawJoinedLine(segments, segmentCount, joins, joinCount,
                mvp, color, depthTest, widthPixels, strokes: strokes, depthBias: depthTest);
        }

        public void RenderSnapIndicator(
            IRenderFrameData frameData, ref Matrix4 view, ref Matrix4 proj,
            OrbitCamera camera, ObjectSnapResult snap)
        {
            if (frameData is not MetalFrameState frame || !snap.IsSnapped) return;
            if (snap.GuideStart is { } start && snap.GuideEnd is { } end)
                RenderPolyline(frameData, ref view, ref proj, [start, end], false,
                    GripOverlayGeometry.SnapColor(snap.Kind, 0.72f), 1.25f, depthTest: false);

            _renderer.SetFrame(frame);
            GripOverlayGeometry.FillSnapMarker(snap, camera, _snapVertices, _context.DisplayScale);
            MTLBuffer buffer = _renderer.CreateFrameBuffer(_snapVertices);
            _renderer.Draw(buffer, GripOverlayGeometry.VerticesPerGrip, MTLPrimitiveType.Line,
                view * proj, GripOverlayGeometry.SnapColor(snap.Kind), depthTest: false,
                lineWidthPixels: 2f * _context.DisplayScale);
        }

        public void Dispose()
        {
            MetalResources.Release(ref _pivotLoopSegmentBuffers);
            MetalResources.Release(ref _pivotLoopJoinBuffers);
            MetalResources.Release(ref _pivotBuffers);
            _pivotBatches = Array.Empty<PivotLineBatch>();
            MetalResources.Release(ref _pivotPointBuffer);
            MetalResources.Release(_pivotPointPipeline.NativePtr);
            MetalResources.Release(_pivotPointDepthState.NativePtr);
            _pivotPointPipeline = default;
            _pivotPointDepthState = default;
            _renderer.Dispose();
        }

        private unsafe MTLBuffer CreatePivotPointBuffer()
        {
            var point = new PointData { R = 1f, G = 0.92f, B = 0.2f };
            ulong byteSize = (ulong)Unsafe.SizeOf<PointData>();
            MTLBuffer buffer = MetalResources.AllocateBuffer(_context.Device, byteSize, MTLResourceOptions.ResourceStorageModeManaged);
            Buffer.MemoryCopy(&point, buffer.Contents.ToPointer(), byteSize, byteSize);
            buffer.DidModifyRange(new SharpMetal.Foundation.NSRange { location = 0, length = byteSize });
            return buffer;
        }

        private void RenderPivotPoint(
            MetalFrameState frame,
            ref Matrix4 view,
            ref Matrix4 projection,
            Vector3 pivot,
            float pointSize,
            float alpha)
        {
            var encoder = frame.RenderCommandEncoder;
            if (encoder.NativePtr == IntPtr.Zero || _pivotPointPipeline.NativePtr == IntPtr.Zero)
                return;

            Matrix4 pointView = Matrix4.CreateTranslation(pivot) * view;
            MetalDrawUniforms.Vertex(encoder, new MetalPointUniforms(pointView, projection, pointSize, alpha));
            encoder.SetRenderPipelineState(_pivotPointPipeline);
            encoder.SetDepthStencilState(_pivotPointDepthState);
            encoder.SetVertexBuffer(_pivotPointBuffer, 0, 0);
            encoder.DrawPrimitives(MTLPrimitiveType.Point, 0, 1);
        }
    }
}
