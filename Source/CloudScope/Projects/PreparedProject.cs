using CloudScope.Loading;
using CloudScope.Labeling;
using CloudScope.Projects;
using CloudScope.Rendering;
using CloudScope.Store;
using OpenTK.Mathematics;

namespace CloudScope;

/// <summary>Staged, fully validated sources. Disposing an abandoned load closes every mapped store.</summary>
internal sealed class PreparedProject(ProjectState state, PointCloudDataset? dataset, SurfaceMesh? surface) : IDisposable
{
    public ProjectState State { get; } = state;
    public PointCloudDataset? Dataset { get; } = dataset;
    public SurfaceMesh? Surface { get; } = surface;
    public List<PointTileLayer> Layers { get; } = [];
    public StreamedSelectionSource? Streamed { get; private set; }
    public Dictionary<int, PointAnnotation> Annotations { get; private set; } = [];
    public bool Adopted { get; set; }
    public void Dispose() { if (!Adopted) { foreach (var layer in Layers) layer.Store.Dispose(); Layers.Clear(); } }

    public static PreparedProject OpenStonex(string directory, string cacheDirectory, ProjectState template,
        CancellationToken cancellation, IProgress<int> progress)
    {
        string[] files = StonexPointCloudProject.FindExports(directory);
        var layers = new List<PointTileLayer>(files.Length);
        try
        {
            foreach (string path in files)
            {
                cancellation.ThrowIfCancellationRequested();
                var partProgress = new StonexProgress(progress, layers.Count, files.Length);
                PointTileStore store = StonexPointCloudProject.OpenOrBuildStore(path, cacheDirectory, partProgress, cancellation);
                try { layers.Add(new PointTileLayer(Path.GetFileNameWithoutExtension(path), store)); }
                catch { store.Dispose(); throw; }
                partProgress.Complete();
            }

            var headers = layers.Select(layer => layer.Store.Header).ToArray();
            var frame = new CoordinateFrame(
                headers.Min(h => h.MinX) / 2 + headers.Max(h => h.MaxX) / 2,
                headers.Min(h => h.MinY) / 2 + headers.Max(h => h.MaxY) / 2,
                headers.Min(h => h.MinZ) / 2 + headers.Max(h => h.MaxZ) / 2);
            foreach (var layer in layers)
            {
                cancellation.ThrowIfCancellationRequested();
                layer.SetDocumentFrame(frame);
                // Compute the project fingerprint off the viewer thread before publishing.
                _ = layer.ProjectIdentity;
            }

            var prepared = new PreparedProject(template with { Frame = frame }, null, null)
            {
                Streamed = new StreamedSelectionSource(layers)
            };
            prepared.Layers.AddRange(layers);
            return prepared;
        }
        catch
        {
            foreach (var layer in layers) layer.Store.Dispose();
            throw;
        }
    }

    private sealed class StonexProgress(IProgress<int> progress, int completed, int parts) : IProgress<PointTileBuildProgress>
    {
        public void Report(PointTileBuildProgress value)
        {
            double fraction = (int)value.Stage / 4.0 + 0.25 * value.Done / Math.Max(1, value.Total);
            progress.Report((int)(100 * (completed + fraction) / parts));
        }

        public void Complete() => progress.Report(100 * (completed + 1) / parts);
    }

    public static PreparedProject Read(string path, CancellationToken cancellation, IProgress<int> progress)
    {
        var archive = ProjectFile.Read(path, cancellation);
        var state = archive.State;
        PointCloudDataset? dataset = archive.Embedded;
        if (state.Source is { } source)
        {
            dataset ??= ResidentPointCloudReader.Load(source.Path, source.Format, source.PointCount, progress, cancellation).ToDataset();
            if (dataset.SourceIdentity != source.Identity) throw new InvalidDataException("The project's point cloud identity differs from its saved source. The current document was preserved.");
            if (dataset.SourcePayloadSha256 != source.PayloadSha256) throw new InvalidDataException("The project source RGB/attribute payload has changed. The current document was preserved.");
            dataset.ApplyFilter(state.Filter?.Restore(), recolor: false);
            if (state.KeepPercentage != 100) dataset.SetThinning(state.KeepPercentage);
            dataset.SetColorSource(state.ColorSource, recolor: false);
        }
        if (archive.Surface is { } mesh && dataset is { } cloud)
        {
            // Derived terrain surfaces can select and reorder source sites. Point identity
            // is already checked against the complete source payload; mesh topology and
            // finite coordinates are validated by ProjectFile, and this verifies its frame.
            if (mesh.OriginX != cloud.OriginX || mesh.OriginY != cloud.OriginY || mesh.OriginZ != cloud.OriginZ)
                throw new InvalidDataException("Project surface differs from its coordinate frame.");
        }
        var prepared = new PreparedProject(state, dataset, archive.Surface);
        try
        {
            foreach (var spec in state.Layers)
            {
                cancellation.ThrowIfCancellationRequested();
                var store = PointTileStore.Open(spec.Path);
                var layer = new PointTileLayer(spec.Name, store) { Visible = spec.Visible, Tint = spec.Tint, ProjectId = spec.Id };
                prepared.Layers.Add(layer);
                layer.SetDocumentFrame(state.Frame);
                if (layer.ProjectIdentity != spec.Identity) throw new InvalidDataException($"The layout of project layer '{spec.Name}' has changed.");
            }
            var point = new GpuPointVertex[1];
            foreach (var a in state.Annotations)
            {
                cancellation.ThrowIfCancellationRequested();
                if (a.Layer < 0) continue;
                var store = prepared.Layers[a.Layer].Store;
                if (a.Point >= store.Header.PointCount) throw new InvalidDataException("A project annotation lies outside its store.");
                store.ReadPoints(a.Point, point);
                if (new Vector3(point[0].X, point[0].Y, point[0].Z) + prepared.Layers[a.Layer].Offset != a.Position)
                    throw new InvalidDataException("A project annotation's point has changed. The current document was preserved.");
            }
            if (prepared.Layers.Count > 0)
            {
                prepared.Streamed = new StreamedSelectionSource(prepared.Layers);
                prepared.Annotations = prepared.Streamed.Restore(state.Annotations.Select(a =>
                    (new PointRef(a.Layer, a.Point), new PointAnnotation(a.Name, a.Instance))).ToArray());
            }
            else prepared.Annotations = state.Annotations.ToDictionary(a => checked((int)a.Point), a => new PointAnnotation(a.Name, a.Instance));
            cancellation.ThrowIfCancellationRequested();
            return prepared;
        }
        catch { prepared.Dispose(); throw; }
    }
}
