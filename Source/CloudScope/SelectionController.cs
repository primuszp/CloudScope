using CloudScope.Labeling;
using CloudScope.Library.Enums;
using CloudScope.Loading;
using CloudScope.Rendering;
using CloudScope.Selection;
using CloudScope.Store;
using CloudScope.Sections;
using CloudScope.Forestry;
using OpenTK.Mathematics;
using System.Linq;
using System.Threading;

namespace CloudScope
{
    public sealed class SelectionController : IDisposable
    {
        private const float PreviewInterval = 0.08f;

        private readonly IReadOnlyDictionary<SelectionToolType, ISelectionTool> _tools;
        private readonly SelectionPreviewWorker _previewWorker = new();
        private readonly LabelManager          _labelManager  = new();
        private readonly LabelRegistry         _registry      = new();
        private readonly Action<string>        _log;
        private readonly GripInteractionSession _gripSession = new();

        private SelectionToolType        _activeToolType = SelectionToolType.Box;
        private EditAction               _pendingAction    = EditAction.None;
        private SelectionInteractionState _interactionState = SelectionInteractionState.Navigate;
        private float  _previewTimer    = 999f;
        private bool   _previewWasActive;
        private string _currentLabel   = "Ground";
        private int?   _currentInstanceId;
        private PointData[]? _points;            // visible (ViewPoints) — selection geometry + preview
        private PointData[]? _sourcePoints;      // full source-order array — highlight + fitting
        private int[]? _viewToSource;            // visible index → source index
        private PointCloudAttributes? _attributes;
        private string _sourcePath = "";
        private bool _sourceIsLas;
        private SectionClip _sectionClip;

        /// <summary>
        /// Set while streamed clouds are on screen, in place of the in-memory arrays.
        /// </summary>
        /// <remarks>
        /// A store has no <c>PointData[]</c> behind it, so the volume is resolved against the
        /// cell tree instead. Everything past that point is the same: the label manager and
        /// the highlight renderer are keyed by a position in the small array of points a
        /// selection actually caught, and the durable 64-bit identity travels beside it.
        /// </remarks>
        private StreamedSelectionSource? _streamed;

        /// <summary>Points from the most recent streamed preview, which own no cloud.</summary>
        private PointData[]? _previewPoints;

        public SelectionController(Action labelsChanged, Action<string>? log = null)
        {
            ISelectionTool[] tools =
            [
                new BoxSelectionTool(),
                new SphereSelectionTool(),
                new CylinderSelectionTool()
            ];
            _tools = tools.ToDictionary(tool => tool.ToolType);
            _labelManager.LabelsChanged += labelsChanged;
            _log = log ?? Console.WriteLine;
        }

        public InteractionMode Mode { get; private set; } = InteractionMode.Navigate;
        public SelectionInteractionState InteractionState => _interactionState;
        public ISelectionTool ActiveTool => _tools[_activeToolType];
        public LabelManager Labels => _labelManager;
        public LabelRegistry Registry => _registry;
        public string CurrentLabel => _currentLabel;
        public int? CurrentInstanceId => _currentInstanceId;

        public TreeSegmentationResult SegmentTree(Vector3 seed, int instanceId, TreeSegmentationOptions? options = null)
        {
            if (_streamed != null)
                return new([], seed, 0, "Tree segmentation requires a resident point cloud.");
            if (_sourcePoints == null)
                return new([], seed, 0, "No point cloud is loaded.");

            var ground = new HashSet<int>();
            if (_attributes != null)
                for (int i = 0; i < Math.Min(_sourcePoints.Length, _attributes.Class.Length); i++)
                    if (_attributes.Class[i] == (byte)ClassificationType.Ground) ground.Add(i);
            foreach ((int index, PointAnnotation annotation) in _labelManager.AllAnnotations)
                if (string.Equals(annotation.LabelName, "Ground", StringComparison.OrdinalIgnoreCase)) ground.Add(index);

            TreeSegmentationResult result = TreeSegmentation.Segment(_sourcePoints, seed, options, ground);
            if (result.Succeeded)
                _labelManager.ApplyAnnotation(result.PointIndices, new PointAnnotation("Tree", instanceId));
            return result;
        }

        public GroundSegmentationResult SegmentGround(GroundSegmentationOptions? options = null)
        {
            if (_streamed != null)
                return new([], 0, 0, 0, "Ground segmentation requires a resident point cloud.");
            if (_sourcePoints == null)
                return new([], 0, 0, 0, "No point cloud is loaded.");

            GroundSegmentationResult result = GroundSegmentation.Segment(_sourcePoints, options);
            if (result.Succeeded)
                _labelManager.ApplyAnnotation(result.PointIndices, new PointAnnotation("Ground", null));
            return result;
        }

        /// <summary>Display color for a label: the registry's code color, or a hashed fallback.</summary>
        public Vector3 ResolveLabelColor(string name) => _registry.ColorFor(name) ?? LabelColorPalette.GetColor(name);

        public Vector3 ResolveAnnotationColor(PointAnnotation annotation)
        {
            if (annotation.InstanceId is not int instanceId)
                return ResolveLabelColor(annotation.LabelName);

            Vector3 semantic = ResolveLabelColor(annotation.LabelName);
            Vector3 instance = LabelColorPalette.GetColor($"{annotation.LabelName}#{instanceId}");
            return (semantic * 0.35f) + (instance * 0.65f);
        }

        public PointData[]? Points => _points ?? _previewPoints;
        /// <summary>Full source-order points; highlights are keyed by source index.</summary>
        /// <remarks>
        /// While streaming there is no such array, so it is the points selections have caught
        /// — which is exactly the set the highlight renderer has anything to draw for.
        /// </remarks>
        public PointData[]? SourcePoints => _streamed is null ? _sourcePoints : _streamed.LabelPoints;

        public void SetSectionClip(SectionClip sectionClip) => _sectionClip = sectionClip;

        private IPointSelectionQuery CreateActiveQuery()
        {
            IPointSelectionQuery query = ActiveTool.CreateQuery();
            return _sectionClip.Enabled ? new SectionSelectionQuery(query, _sectionClip) : query;
        }

        /// <summary>
        /// The store-file identity of each labelled point, or null for an in-memory cloud.
        /// </summary>
        /// <remarks>
        /// Labels are keyed by array position for the renderer's sake; this is what those keys
        /// mean in the file, and so what has to be written out for a label to outlive the
        /// session.
        /// </remarks>
        public IReadOnlyList<PointRef>? LabelRefs => _streamed?.LabelRefs;

        /// <summary>Switches selection over to the streamed clouds, or back off them.</summary>
        public void SetStreamedSource(IReadOnlyList<PointTileLayer>? layers)
        {
            ClearPreview(waitForCompletion: true);
            if (layers is not { Count: > 0 })
            {
                if (_streamed != null) _labelManager.LoadFromAnnotations([]);
                _streamed = null;
            }
            else if (_streamed == null)
                _streamed = new StreamedSelectionSource(layers);
            else if (_streamed.UpdateLayers(layers, _labelManager.AllAnnotations) is { } kept)
                _labelManager.LoadFromAnnotations(kept);
        }
        public PointCloudAttributes? Attributes => _attributes;
        public bool HasActiveSelection => ActiveTool.IsActive || ActiveTool.IsEditing;

        public void LoadPointCloud(PointData[] points)
            => LoadPointCloud(points, null, points, null);

        public void LoadPointCloud(
            PointData[] viewPoints,
            int[]? viewToSource,
            PointData[]? sourcePoints,
            PointCloudAttributes? attributes)
        {
            ClearPreview();
            _points = viewPoints;
            _viewToSource = viewToSource;
            _sourcePoints = sourcePoints ?? viewPoints;
            _attributes = attributes;
        }

        public void SetLasFilePath(string path) => SetSourcePath(path, isLas: true);

        public void SetSourcePath(string path, bool isLas)
        {
            _sourcePath = path;
            _sourceIsLas = isLas;
        }

        public void Reset()
        {
            foreach (ISelectionTool tool in _tools.Values)
                tool.Cancel();
            ClearPreview(waitForCompletion: true);
            _labelManager.LoadFromAnnotations([]);
            _streamed = null;
            _points = null;
            _sourcePoints = null;
            _viewToSource = null;
            _attributes = null;
            SetSourcePath("", isLas: false);
            _currentInstanceId = null;
            _pendingAction = EditAction.None;
            Mode = InteractionMode.Navigate;
            SetRestingInteractionState();
        }

        public void SetViewConstraint(GripViewConstraint constraint) => ActiveTool.ViewConstraint = constraint;

        /// <summary>
        /// Moves the active selection volume by a displacement. This is the typed counterpart of
        /// the grip drag: the same tool state, reached by a number instead of a gesture.
        /// </summary>
        public string MoveActiveSelection(Vector3 displacement)
        {
            if (!HasActiveSelection) return "No active selection.";
            ActiveTool.Center += displacement;
            RequestPreview();
            return $"Moved by {displacement.X:0.###},{displacement.Y:0.###},{displacement.Z:0.###}.";
        }

        /// <summary>Rotates the active selection volume around a world axis, in degrees.</summary>
        public string RotateActiveSelection(float degrees, int axis)
        {
            if (!HasActiveSelection) return "No active selection.";
            if (!ActiveTool.HasVolume) return "The active selection tool cannot be rotated.";

            Vector3 direction = axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
            var delta = Quaternion.FromAxisAngle(direction, MathHelper.DegreesToRadians(degrees));
            ActiveTool.Rotation = delta * ActiveTool.Rotation;
            RequestPreview();
            return $"Rotated {degrees:0.###}° about {(axis switch { 0 => "X", 1 => "Y", _ => "Z" })}.";
        }

        /// <summary>Scales the active selection volume by a factor.</summary>
        public string ScaleActiveSelection(float factor)
        {
            if (!HasActiveSelection) return "No active selection.";
            ActiveTool.ScaleBy(factor);
            RequestPreview();
            return $"Scaled by {factor:0.###}.";
        }

        /// <summary>
        /// Fit the active tool's primitive tightly to the points currently inside its volume.
        /// Height comes from the fitted OBB by default, or from the average surrounding ground
        /// (class 2) level up to the cluster top when <paramref name="useGround"/> is set.
        /// </summary>
        public string FitActiveToolToSelection(bool useGround)
        {
            if (!ActiveTool.IsEditing)
                return "No active selection to fit.";

            // Fitting reads the points back out of the store when there is no array, which is
            // the same query the selection itself runs.
            PointData[]? points = _points;
            IReadOnlyList<int> viewIdx;
            if (points != null)
            {
                viewIdx = CreateActiveQuery().Resolve(points);
            }
            else if (_streamed != null)
            {
                SelectionPreviewWorker.PreviewResult found =
                    _streamed.ResolvePreview(CreateActiveQuery(), CancellationToken.None);
                points = found.Points;
                viewIdx = found.Indices;
            }
            else
            {
                return "No active selection to fit.";
            }

            if (viewIdx.Count == 0)
                return "No points inside the selection volume.";

            var pts = new List<Vector3>(viewIdx.Count);
            float clusterMaxZ = float.MinValue;
            foreach (int v in viewIdx)
            {
                var p = new Vector3(points[v].X, points[v].Y, points[v].Z);
                pts.Add(p);
                if (p.Z > clusterMaxZ) clusterMaxZ = p.Z;
            }

            string note;
            switch (ActiveTool)
            {
                case BoxSelectionTool box:
                {
                    ShapeFitter.FitBox(pts, out Vector3 center, out Vector3 half, out Quaternion rot);
                    float footprint = MathF.Max(half.X, half.Y) * 1.1f;
                    (center.Z, half.Z, note) = ResolveHeight(useGround, center.X, center.Y, footprint, center.Z, half.Z, clusterMaxZ);
                    box.Center = center; box.HalfExtents = half; box.Rotation = rot;
                    break;
                }
                case CylinderSelectionTool cyl:
                {
                    ShapeFitter.FitCylinder(pts, out Vector3 center, out float radius, out float halfHeight);
                    float centerZ;
                    (centerZ, halfHeight, note) = ResolveHeight(useGround, center.X, center.Y, radius * 1.1f, center.Z, halfHeight, clusterMaxZ);
                    cyl.Center = new Vector3(center.X, center.Y, centerZ);
                    cyl.Radius = radius; cyl.HalfHeight = halfHeight; cyl.Rotation = Quaternion.Identity;
                    break;
                }
                case SphereSelectionTool sphere:
                {
                    ShapeFitter.FitSphere(pts, out Vector3 center, out float radius);
                    sphere.Center = center; sphere.Radius = radius;
                    note = useGround ? "OBB height (sphere ignores ground)" : "OBB height";
                    break;
                }
                default:
                    return "Active tool does not support fitting.";
            }

            _log($"Fitted {ActiveTool.ToolType} to {pts.Count} points ({note}).");
            return $"Fitted {ActiveTool.ToolType} to {pts.Count} points ({note}).";
        }

        private (float centerZ, float halfZ, string note) ResolveHeight(
            bool useGround, float cx, float cy, float footprintRadius,
            float fittedCenterZ, float fittedHalfZ, float clusterMaxZ)
        {
            if (!useGround)
                return (fittedCenterZ, fittedHalfZ, "OBB height");

            if (GroundAverageZ(cx, cy, footprintRadius) is not float bottom)
                return (fittedCenterZ, fittedHalfZ, "OBB height (no ground points nearby)");

            if (clusterMaxZ <= bottom)
                return (fittedCenterZ, fittedHalfZ, "OBB height (ground above cluster)");

            return ((clusterMaxZ + bottom) * 0.5f, (clusterMaxZ - bottom) * 0.5f, "ground-referenced height");
        }

        // Average Z of ground (class 2) points within a radius of the footprint center.
        private float? GroundAverageZ(float cx, float cy, float radius)
        {
            if (_sourcePoints == null || _attributes == null)
                return null;

            byte[] cls = _attributes.Class;
            int count = System.Math.Min(_sourcePoints.Length, cls.Length);
            float r2 = radius * radius;
            double sum = 0;
            int n = 0;
            for (int i = 0; i < count; i++)
            {
                if (cls[i] != (byte)ClassificationType.Ground)
                    continue;

                float dx = _sourcePoints[i].X - cx;
                float dy = _sourcePoints[i].Y - cy;
                if (dx * dx + dy * dy > r2)
                    continue;

                sum += _sourcePoints[i].Z;
                n++;
            }

            return n > 0 ? (float)(sum / n) : null;
        }

        public void SetMode(InteractionMode mode)
        {
            if (Mode == mode)
                return;

            Mode = mode;
            ActiveTool.Cancel();
            _pendingAction = EditAction.None;
            SetRestingInteractionState();
            _log($"Mode: {Mode}  (tool: {ActiveTool.ToolType}, annotation: {DescribeCurrentAnnotation()})");
        }

        public void SetTool(SelectionToolType toolType)
        {
            if (ActiveTool.IsEditing || ActiveTool.IsActive)
                ActiveTool.Cancel();

            if (!_tools.ContainsKey(toolType))
                throw new ArgumentOutOfRangeException(nameof(toolType), toolType, "Unknown selection tool.");

            _activeToolType = toolType;

            Mode = InteractionMode.Label;
            _pendingAction = EditAction.None;
            SetRestingInteractionState();
            _log($"Tool: {ActiveTool.ToolType}");
        }

        public void SetLabel(string label)
        {
            if (string.IsNullOrWhiteSpace(label))
                return;

            _currentLabel = label.Trim();
            _log($"Label: '{_currentLabel}'");
        }

        public void SetInstanceId(int? instanceId)
        {
            if (instanceId is < 0)
                return;

            _currentInstanceId = instanceId;
            _log(instanceId is int id ? $"Instance: {id}" : "Instance: none");
        }

        public bool MouseDownLeft(int x, int y, OrbitCamera camera)
        {
            if (Mode != InteractionMode.Label)
                return false;

            var tool = ActiveTool;
            switch (_interactionState)
            {
                case SelectionInteractionState.ReadyToPlace:
                    tool.OnMouseDown(x, y, camera);
                    SetInteractionState(SelectionInteractionState.Placing);
                    return true;

                case SelectionInteractionState.Placing:
                    return true;

                case SelectionInteractionState.Editing:
                    return BeginEditingGesture(tool, x, y, camera);

                case SelectionInteractionState.DraggingGrip:
                case SelectionInteractionState.KeyboardEdit:
                    return true;

                default:
                    return false;
            }
        }

        public void MouseUpLeft(int x, int y, OrbitCamera camera)
        {
            if (Mode != InteractionMode.Label)
                return;

            var tool = ActiveTool;
            switch (_interactionState)
            {
                case SelectionInteractionState.DraggingGrip:
                    _gripSession.Commit();
                    SetInteractionState(SelectionInteractionState.Editing);
                    return;

                case SelectionInteractionState.KeyboardEdit:
                    tool.EndEdit();
                    _pendingAction = EditAction.None;
                    SetInteractionState(SelectionInteractionState.Editing);
                    return;

                case SelectionInteractionState.Placing:
                    tool.OnMouseUp(x, y, camera);
                    if (tool.IsEditing)
                        _log($"{tool.ToolType} placed — use grips or G/S/R, then Enter to label.");
                    SetRestingInteractionState();
                    return;

                default:
                    return;
            }
        }

        public void MouseMove(int x, int y, OrbitCamera camera)
        {
            if (Mode != InteractionMode.Label)
                return;

            var tool = ActiveTool;
            switch (_interactionState)
            {
                case SelectionInteractionState.Placing:
                    tool.OnMouseMove(x, y, camera);
                    break;
                case SelectionInteractionState.DraggingGrip:
                    _gripSession.Update(x, y, camera);
                    break;
                case SelectionInteractionState.KeyboardEdit:
                    tool.UpdateEdit(x, y, camera);
                    break;
                case SelectionInteractionState.Editing:
                    _gripSession.SetTarget(tool);
                    _gripSession.UpdateHover(x, y, camera);
                    break;
            }
        }

        public bool MouseWheel(float delta)
        {
            return false;
        }

        /// <summary>
        /// Makes the next frame recompute the preview instead of waiting out the poll interval,
        /// so a typed MOVE or SCALE shows its result as promptly as a dragged one.
        /// </summary>
        private void RequestPreview() => _previewTimer = PreviewInterval;

        private void ClearPreview(bool waitForCompletion = false)
        {
            _previewWorker.Clear(waitForCompletion);
            _previewPoints = null;
            _previewWasActive = false;
            _previewTimer = PreviewInterval;
        }

        public void UpdatePreview(float dt)
        {
            bool active = Mode == InteractionMode.Label && ActiveTool.HasVolume
                && (_points != null || _streamed != null);
            if (active)
            {
                _previewWasActive = true;
                _previewTimer += dt;
                // A scan of a large selection can take longer than the poll interval.
                if (_previewTimer >= PreviewInterval && !_previewWorker.IsRunning)
                {
                    _previewTimer = 0f;
                    if (_points != null)
                    {
                        _previewWorker.Request(CreateActiveQuery(), _points);
                    }
                    else
                    {
                        // The volume is captured now, so a gizmo moved while the query is
                        // running does not change the answer underneath it.
                        IPointSelectionQuery query = CreateActiveQuery();
                        StreamedSelectionSource streamed = _streamed!;
                        _previewWorker.Request(token => streamed.ResolvePreview(query, token));
                    }
                }
            }
            else if (_previewWasActive)
            {
                ClearPreview();
            }
        }

        public bool HasUnreadPreview => _previewWorker.HasUnreadResult;

        public bool TryTakePreview(out IReadOnlyList<int>? indices)
        {
            if (!_previewWorker.TryTakeLatest(out SelectionPreviewWorker.PreviewResult? result))
            {
                indices = result?.Indices;
                return false;
            }

            // A streamed preview brings its own points along, since there is no cloud to index.
            _previewPoints = _points == null ? result?.Points : null;
            indices = result?.Indices;
            return true;
        }

        public bool KeyDown(ViewerKey key, bool ctrl)
        {
            if (key == ViewerKey.Escape && Mode == InteractionMode.Label)
            {
                CancelOrExitLabelMode();
                return true;
            }

            if (Mode != InteractionMode.Label)
                return false;

            return true;
        }

        public void Dispose() => _previewWorker.Dispose();

        public void CancelOrExitLabelMode()
        {
            if (_interactionState == SelectionInteractionState.KeyboardEdit)
            {
                ActiveTool.EndEdit();
                _pendingAction = EditAction.None;
                SetInteractionState(SelectionInteractionState.Editing);
            }
            else if (ActiveTool.IsEditing || ActiveTool.IsActive)
            {
                _gripSession.Cancel();
                ActiveTool.Cancel();
                _pendingAction = EditAction.None;
                SetRestingInteractionState();
                _log("Selection cancelled");
            }
            else
            {
                Mode = InteractionMode.Navigate;
                SetRestingInteractionState();
                _log("Mode: Navigate");
            }
        }

        public void ConfirmActiveSelection()
        {
            if (!ActiveTool.IsEditing || !ActiveTool.HasVolume)
            {
                _log("No active selection to confirm");
                return;
            }

            if (_points != null || _streamed != null)
            {
                IReadOnlyCollection<int> selected = _points != null
                    ? MapToSource(CreateActiveQuery().Resolve(_points))
                    : (IReadOnlyCollection<int>)_streamed!.ResolveAndRemember(CreateActiveQuery());
                if (selected.Count > 0)
                {
                    var annotation = new PointAnnotation(_currentLabel, _currentInstanceId);
                    _labelManager.ApplyAnnotation(selected, annotation);
                    _log($"Annotated {selected.Count} points as {annotation.DisplayName}  (total: {_labelManager.Count})");
                }
                else
                {
                    _log("No points in selection volume");
                }
            }

            ActiveTool.Confirm();
            _pendingAction = EditAction.None;
            Mode = InteractionMode.Navigate;
            SetRestingInteractionState();
        }

        public bool UndoSelectionCommand()
        {
            if (ActiveTool.IsActive || ActiveTool.IsEditing)
            {
                ActiveTool.Cancel();
                _pendingAction = EditAction.None;
                SetRestingInteractionState();
                _log("Current selection undone");
                return true;
            }

            if (_labelManager.Undo())
            {
                _log($"Undo — labels: {_labelManager.Count}");
                return true;
            }

            _log("Nothing to undo");
            return false;
        }

        // Map visible (ViewPoints) indices returned by a selection query to stable source indices.
        private IReadOnlyCollection<int> MapToSource(IReadOnlyList<int> viewIndices)
        {
            if (_viewToSource == null)
                return viewIndices is IReadOnlyCollection<int> c ? c : viewIndices.ToArray();

            var result = new List<int>(viewIndices.Count);
            foreach (int v in viewIndices)
                if (v >= 0 && v < _viewToSource.Length)
                    result.Add(_viewToSource[v]);
            return result;
        }

        private void SetInteractionState(SelectionInteractionState state)
            => _interactionState = state;

        private void SetRestingInteractionState()
        {
            _interactionState = Mode switch
            {
                InteractionMode.Navigate => SelectionInteractionState.Navigate,
                _ when ActiveTool.IsEditing => SelectionInteractionState.Editing,
                _ when ActiveTool.IsActive  => SelectionInteractionState.Placing,
                _                           => SelectionInteractionState.ReadyToPlace
            };
        }

        private bool BeginEditingGesture(ISelectionTool tool, int x, int y, OrbitCamera camera)
        {
            _gripSession.SetTarget(tool);
            bool allowBodyDrag = tool.ViewConstraint.IsConstrained;
            if (_gripSession.TryBegin(x, y, camera, allowBodyDrag))
            {
                SetInteractionState(SelectionInteractionState.DraggingGrip);
                return true;
            }

            if (_pendingAction == EditAction.None)
                return false;

            switch (_pendingAction)
            {
                case EditAction.Grab:   tool.BeginGrab(x, y, camera);   break;
                case EditAction.Scale:  tool.BeginScale(x, y, camera);  break;
                case EditAction.Rotate: tool.BeginRotate(x, y, camera); break;
            }

            SetInteractionState(SelectionInteractionState.KeyboardEdit);
            return true;
        }

        public bool SaveLabels(string? destinationPath = null)
        {
            if (_streamed is { } streamed && streamed.LabelDirectory.Length > 0)
            {
                // Labels for a streamed cloud are keyed by the store's own point indices, so
                // they go beside the store rather than beside a LAS that may not be there.
                streamed.SaveLabels(_labelManager.AllAnnotations, destinationPath);
                return true;
            }

            return !string.IsNullOrEmpty(_sourcePath) && SaveLabelsCore(destinationPath);
        }

        public string SaveLabelsToLas()
        {
            if (_streamed is { } streamed)
                return SaveStreamedLabelsToLas(streamed);

            if (string.IsNullOrEmpty(_sourcePath))
                return "No source file is associated with the viewer.";
            if (!_sourceIsLas)
                return "Writing class codes requires a LAS source file.";

            var map = new Dictionary<int, byte>();
            foreach (var (idx, annotation) in _labelManager.AllAnnotations)
                if (_registry.CodeFor(annotation.LabelName) is byte code)
                    map[idx] = code;

            if (map.Count == 0)
                return "No labeled points have a class code. Define labels with LABELDEF or the registry window.";

            string dest = LasClassificationWriter.DefaultDestinationPath(_sourcePath);
            int written = LasClassificationWriter.Write(_sourcePath, dest, map);
            return $"Wrote class codes for {written:N0} points to {System.IO.Path.GetFileName(dest)}.";
        }

        /// <summary>
        /// Writes class codes for a streamed cloud into copies of the LAS files it was built
        /// from.
        /// </summary>
        /// <remarks>
        /// Only possible when the store was indexed with the source column: the builder
        /// reorders points into cells, so without it nothing connects a stored point back to
        /// the record it came from.
        /// </remarks>
        private string SaveStreamedLabelsToLas(StreamedSelectionSource streamed)
        {
            Dictionary<string, Dictionary<long, byte>> byFile =
                streamed.MapToSourceRecords(_labelManager.AllAnnotations, _registry.CodeFor);
            if (byFile.Count == 0)
            {
                return "Nothing to write back. The store needs the source column "
                    + "(INDEX ... Source) and the labels need class codes.";
            }

            foreach (string source in byFile.Keys)
            {
                string destination = LasClassificationWriter.DefaultDestinationPath(source);
                if (streamed.IsStoreSourcePath(destination))
                    return $"Cannot write class codes: {destination} is an open layer's source file.";
            }

            var written = new List<string>();
            foreach ((string sourcePath, Dictionary<long, byte> map) in byFile)
            {
                if (!System.IO.File.Exists(sourcePath))
                {
                    written.Add($"{System.IO.Path.GetFileName(sourcePath)}: source file is missing");
                    continue;
                }

                string dest = LasClassificationWriter.DefaultDestinationPath(sourcePath);
                int count = LasClassificationWriter.Write(sourcePath, dest, map);
                written.Add($"{count:N0} points to {System.IO.Path.GetFileName(dest)}");
            }

            return "Wrote class codes for " + string.Join("; ", written) + ".";
        }

        public bool LoadLabels(string? sourcePath = null)
        {
            if (_streamed is not { } streamed || streamed.LabelDirectory.Length == 0)
                return !string.IsNullOrEmpty(_sourcePath) && LabelFileIO.Load(_sourcePath, _labelManager, sourcePath);

            if (!streamed.TryLoadLabels(sourcePath, out var annotations)) return false;
            _labelManager.LoadFromAnnotations(annotations);
            return true;
        }

        public void ClearLabels() => _labelManager.ClearAll();

        /// <summary>
        /// Removes the labels of every point inside the active selection volume. This is the
        /// counterpart of <see cref="ConfirmActiveSelection"/> and resolves the volume the
        /// same way, so an erase covers exactly what a label would have covered.
        /// </summary>
        public string RemoveActiveSelectionLabels()
        {
            if (!ActiveTool.IsEditing || !ActiveTool.HasVolume)
                return "No active selection to erase.";

            if (_points == null && _streamed == null)
                return "No point cloud is loaded.";

            IReadOnlyCollection<int> selected = _points != null
                ? MapToSource(CreateActiveQuery().Resolve(_points))
                : (IReadOnlyCollection<int>)_streamed!.ResolveAndRemember(CreateActiveQuery());

            if (selected.Count == 0)
                return "No points in selection volume.";

            int labelled = selected.Count(index => _labelManager.GetAnnotation(index) != null);
            _labelManager.RemoveLabels(selected);
            ActiveTool.Confirm();
            _pendingAction = EditAction.None;
            Mode = InteractionMode.Navigate;
            SetRestingInteractionState();
            return $"Erased labels from {labelled:N0} of {selected.Count:N0} points  (total: {_labelManager.Count}).";
        }

        /// <summary>Points and instances per label, for LABELSTAT.</summary>
        public string DescribeLabelStatistics()
        {
            if (_labelManager.Count == 0)
                return "No points are labelled.";

            var byLabel = new Dictionary<string, (int Points, HashSet<int> Instances)>(StringComparer.Ordinal);
            foreach ((_, PointAnnotation annotation) in _labelManager.AllAnnotations)
            {
                if (!byLabel.TryGetValue(annotation.LabelName, out var entry))
                    entry = (0, []);

                entry.Points++;
                if (annotation.InstanceId is int id) entry.Instances.Add(id);
                byLabel[annotation.LabelName] = entry;
            }

            IEnumerable<string> lines = byLabel
                .OrderByDescending(pair => pair.Value.Points)
                .Select(pair =>
                {
                    string instances = pair.Value.Instances.Count > 0
                        ? $", {pair.Value.Instances.Count:N0} instance(s)"
                        : "";
                    return $"  {pair.Key}: {pair.Value.Points:N0} points{instances}";
                });

            return $"{_labelManager.Count:N0} labelled points in {byLabel.Count} label(s):"
                 + Environment.NewLine + string.Join(Environment.NewLine, lines);
        }

        private bool SaveLabelsCore(string? destinationPath)
        {
            LabelFileIO.Save(_sourcePath, _labelManager, destinationPath);
            return true;
        }

        private string DescribeCurrentAnnotation() => _currentInstanceId is int id
            ? $"'{_currentLabel}' instance {id}"
            : $"'{_currentLabel}'";
    }
}
