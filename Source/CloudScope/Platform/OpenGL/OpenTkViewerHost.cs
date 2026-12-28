using System;
using CloudScope.Commands;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using CloudScope.Rendering;
using CloudScope.Ui;
using CloudScope.Loading;

namespace CloudScope.Platform.OpenGL
{
    /// <summary>
    /// OpenTK/GameWindow host. It adapts OpenTK lifecycle and input events to
    /// <see cref="ViewerController"/>; viewer state stays outside the platform host.
    /// </summary>
    public class OpenTkViewerHost : GameWindow, IViewerHost
    {
        private readonly ViewerController _controller;
        private readonly bool _enableOverlay;
        private readonly ViewerCommandDispatcher _commandDispatcher;
#if ENABLE_IMGUI
        private ImGuiController? _imgui;
        private CommandLineOverlay? _commandLine;
#endif

        /// <summary>
        /// Scale factor from logical pixels (GLFW/OS) to physical pixels (framebuffer).
        /// On Retina/HiDPI displays this is 2.0; on standard displays it is 1.0.
        /// All mouse coordinates from OpenTK are in logical pixels and must be
        /// multiplied by this before being passed to the renderer.
        /// </summary>
        private float PixelScaleX =>
            ClientSize.X > 0 ? (float)EffectiveFramebufferWidth / ClientSize.X : 1f;

        private float PixelScaleY =>
            ClientSize.Y > 0 ? (float)EffectiveFramebufferHeight / ClientSize.Y : 1f;

        private int ToPhysicalX(float logical) => (int)(logical * PixelScaleX);

        private int ToPhysicalY(float logical) => (int)(logical * PixelScaleY);

        protected virtual float CurrentLogicalMouseX => MouseState.Position.X;

        protected virtual float CurrentLogicalMouseY => MouseState.Position.Y;

        protected virtual int EffectiveFramebufferWidth => FramebufferSize.X;

        protected virtual int EffectiveFramebufferHeight => FramebufferSize.Y;

        public OpenTkViewerHost(int width, int height)
            : this(width, height, RenderBackendFactory.CreateDefault())
        {
        }

        public OpenTkViewerHost(int width, int height, IRenderBackend renderBackend, bool enableOverlay = true,
            bool startVisible = true, bool decorated = true)
            : base(GameWindowSettings.Default, new NativeWindowSettings
            {
                ClientSize = new Vector2i(width, height),
                Title = "CloudScope - Point Cloud Viewer",
                APIVersion = new Version(3, 3),
                Profile = ContextProfile.Core,
                // Core OpenGL on macOS guarantees only a one-pixel native line. Request
                // framebuffer MSAA for all geometry; gizmo lines additionally use their
                // shader-based coverage path, so quality degrades gracefully if unavailable.
                NumberOfSamples = 4,
                StartVisible = startVisible,
                // An embedded host re-parents this window into an Avalonia control. A decorated
                // GLFW window keeps a one-pixel non-client frame that Windows paints in the
                // system accent colour even after the caption style is cleared; creating it
                // borderless means there is no frame to inherit. The viewport's visible edge is
                // then drawn by the shell theme (CsViewportBorder).
                WindowBorder = decorated ? WindowBorder.Resizable : WindowBorder.Hidden,
            })
        {
            _controller = new ViewerController(width, height, renderBackend);
            _commandDispatcher = new ViewerCommandDispatcher(_controller);
            _enableOverlay = enableOverlay;
        }

        public void LoadPointCloud(PointData[] points, float cloudRadius = 50f) =>
            _controller.LoadPointCloud(points, cloudRadius);

        public void LoadPointCloud(PointCloudDataset dataset) =>
            _controller.LoadPointCloud(dataset);

        public void Reset() => _controller.Reset();

        public void SetLasFilePath(string path) => _controller.SetLasFilePath(path);
        public string OpenPointCloud(string path, long maxPoints = 0) => _controller.OpenPointCloud(path, maxPoints);

        /// <summary>The viewer's command surface; shells drive it through this one member.</summary>
        public ICommandExecutor Commands => _commandDispatcher;
        public System.Collections.Generic.IReadOnlyCollection<CloudScope.Labeling.LabelDefinition> LabelDefinitions => _controller.LabelRegistry.Definitions;
        public string ActiveLabel => _controller.CurrentLabel;
        public int? ActiveInstanceId => _controller.CurrentInstanceId;
        public ViewerStatusSnapshot Status => _controller.Status;

        public void ForwardKeyDown(ViewerKey key, bool ctrl, int mouseX, int mouseY)
        {
            if (!_commandDispatcher.TryExecuteShortcut(key, ctrl))
                _controller.KeyDown(key, ctrl, mouseX, mouseY);
        }

        protected override void OnLoad()
        {
            base.OnLoad();
            _controller.Load();
#if ENABLE_IMGUI
            if (_enableOverlay)
            {
                _imgui = new ImGuiController(ClientSize.X, ClientSize.Y, PixelScaleY);
                _commandLine = new CommandLineOverlay(_controller, _commandDispatcher, PixelScaleY);
            }
#endif
        }

        protected override void OnUpdateFrame(FrameEventArgs args)
        {
            base.OnUpdateFrame(args);
            if (_controller.UpdateFrame((float)args.Time, CreateKeyboardAdapter()))
                Close();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_controller.CloseRequested)
            {
                e.Cancel = true;
                _commandDispatcher.Execute("QUIT");
            }
            base.OnClosing(e);
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
#if ENABLE_IMGUI
            if (_imgui?.WantsMouse == true)
                return;
#endif

            _controller.MouseDown(ToViewerButton(e.Button),
                ToPhysicalX(CurrentLogicalMouseX), ToPhysicalY(CurrentLogicalMouseY));
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
#if ENABLE_IMGUI
            if (_imgui?.WantsMouse == true)
                return;
#endif

            _controller.MouseUp(ToViewerButton(e.Button),
                ToPhysicalX(CurrentLogicalMouseX), ToPhysicalY(CurrentLogicalMouseY));
        }

        protected override void OnMouseMove(MouseMoveEventArgs e)
        {
            base.OnMouseMove(e);
#if ENABLE_IMGUI
            if (_imgui?.WantsMouse == true)
                return;
#endif

            _controller.MouseMove(
                ToPhysicalX(CurrentLogicalMouseX), ToPhysicalY(CurrentLogicalMouseY));
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
#if ENABLE_IMGUI
            if (_imgui?.WantsMouse == true)
                return;
#endif

            _controller.MouseWheel(
                ToPhysicalX(CurrentLogicalMouseX), ToPhysicalY(CurrentLogicalMouseY), e.OffsetY);
        }

        protected override void OnKeyDown(KeyboardKeyEventArgs e)
        {
            base.OnKeyDown(e);
#if ENABLE_IMGUI
            if (_commandLine != null && e.Key == Keys.F2)
            {
                _commandLine.ToggleHistoryWindow();
                return;
            }
            if (_commandLine != null && e.Key == Keys.F1)
            {
                _commandLine.ShowHelp();
                return;
            }
            if (_commandLine?.AcceptsCommandKeys == true && e.Key is Keys.Enter or Keys.Space)
            {
                if (e.Key == Keys.Space && e.Control)
                    _commandLine.BrowseCompletions();
                else
                    _commandLine.Submit(space: e.Key == Keys.Space);
                return;
            }
            if (_commandLine?.AcceptsCommandKeys == true && e.Key == Keys.Escape && _imgui?.WantsKeyboard == true)
            {
                _commandLine.Cancel();
                return;
            }
            if (_imgui?.WantsKeyboard == true)
                return;
#endif

            bool ctrl = KeyboardState.IsKeyDown(Keys.LeftControl) || KeyboardState.IsKeyDown(Keys.RightControl);
            ForwardKeyDown(ToViewerKey(e.Key), ctrl,
                ToPhysicalX(CurrentLogicalMouseX), ToPhysicalY(CurrentLogicalMouseY));
        }

        protected override void OnTextInput(TextInputEventArgs e)
        {
            base.OnTextInput(e);
#if ENABLE_IMGUI
            _imgui?.PressChar((uint)e.Unicode);
#endif
        }

        protected override void OnRenderFrame(FrameEventArgs args)
        {
            base.OnRenderFrame(args);
            _controller.RenderFrame(args.Time);
#if ENABLE_IMGUI
            if (_imgui != null && _commandLine != null)
            {
                _imgui.Update(this, (float)args.Time);
                _commandLine.Render(EffectiveFramebufferWidth, EffectiveFramebufferHeight);
                _imgui.Render();
            }
#endif
            SwapBuffers();
        }

        protected override void OnResize(ResizeEventArgs e)
        {
            base.OnResize(e);
            // Use FramebufferSize for the GL viewport — on HiDPI/Retina displays
            // the framebuffer resolution differs from the logical window size.
            ResizeFramebuffer(FramebufferSize.X, FramebufferSize.Y);
        }

        protected override void OnFramebufferResize(FramebufferResizeEventArgs e)
        {
            base.OnFramebufferResize(e);
            ResizeFramebuffer(e.Width, e.Height);
        }

        protected void ResizeFramebuffer(int width, int height) => _controller.Resize(width, height);

        protected override void OnUnload()
        {
#if ENABLE_IMGUI
            _commandLine?.SaveSettings();
            _imgui?.Dispose();
#endif
            _controller.Dispose();
            base.OnUnload();
        }

        protected virtual IViewerKeyboard CreateKeyboardAdapter() => new OpenTkKeyboardAdapter(KeyboardState);

        private static ViewerMouseButton ToViewerButton(MouseButton button) => button switch
        {
            MouseButton.Left => ViewerMouseButton.Left,
            MouseButton.Right => ViewerMouseButton.Right,
            MouseButton.Middle => ViewerMouseButton.Middle,
            _ => ViewerMouseButton.Left
        };

        private static readonly Dictionary<Keys, ViewerKey> KeyLookup = BuildKeyLookup();

        private static Dictionary<Keys, ViewerKey> BuildKeyLookup()
        {
            var map = new Dictionary<Keys, ViewerKey>();
            foreach (ViewerKey vk in Enum.GetValues<ViewerKey>())
            {
                Keys k = OpenTkKeyboardAdapter.ToOpenTkKey(vk);
                if (k != Keys.Unknown)
                    map.TryAdd(k, vk);
            }
            return map;
        }

        protected static ViewerKey ToViewerKey(Keys key) =>
            KeyLookup.TryGetValue(key, out ViewerKey vk) ? vk : ViewerKey.Unknown;

    }
}
