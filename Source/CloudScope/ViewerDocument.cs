using CloudScope.IO;
using CloudScope.Loading;
using CloudScope.Rendering;

namespace CloudScope;

/// <summary>Owns source identity and resident/streamed document data, independently of any window.</summary>
internal sealed class ViewerDocument
{
    public CloudScope.Drawing.SceneEditor Editor { get; } = new();
    public CloudScope.Sections.SectionCatalog Sections => Editor.Sections;
    public CloudScope.Measurements.MeasurementCatalog Measurements => Editor.Measurements;
    public PointCloudDataset? Dataset { get; private set; }
    public SurfaceMesh? Surface { get; private set; }
    public List<PointTileLayer> Layers { get; } = [];
    public string ProjectPath { get; set; } = "";
    public string SourceName { get; private set; } = "";
    public string SourcePath { get; private set; } = "";
    public string SourceFormat { get; private set; } = "Embedded";
    public CoordinateFrame Frame { get; private set; }
    public void SetFrame(CoordinateFrame frame) { frame.Validate(); Frame = frame; }

    public void ReplaceResident(PointCloudDataset? dataset)
    {
        Dataset = dataset;
        Frame = dataset == null ? default : new(dataset.OriginX, dataset.OriginY, dataset.OriginZ);
        Surface = null;
        SourceName = SourcePath = "";
        SourceFormat = "Embedded";
    }
    public void SetSource(string path, string format = "LAS")
    {
        SourceFormat = format;
        SourceName = Path.GetFileName(path);
        SourcePath = path.Length == 0 ? "" : Path.GetFullPath(path);
    }
    public void SetDisplayName(string name) => SourceName = name;
    public void UpdateLayerName() => SourceName = Layers.Count switch
    {
        0 => "",
        1 => Layers[0].Name,
        _ => $"{Layers.Count} layers"
    };
    public void SetSurface(SurfaceMesh? surface) => Surface = surface;

    public bool IsSourcePath(string path) => FilePathIdentity.SamePath(path, SourcePath)
        || Layers.Any(layer => layer.IsStoreSourcePath(path));

    public bool IsProtectedExport(string path) => FilePathIdentity.SamePath(path, ProjectPath) || IsSourcePath(path);

    public void ValidateExport(string path)
    {
        if (IsProtectedExport(path))
            throw new InvalidOperationException("Choose a path different from the project, open store files and source clouds.");
    }

    public string Export(string path, PointCloudExportFormat format, Func<int, byte?> annotationCode)
    {
        if (Dataset is not { } data) return "Export requires a resident point cloud.";
        if (IsProtectedExport(path)) return "Choose an export path different from the project and source files.";
        AtomicFile.Write(path, stream => PointCloudExporter.Write(stream, data, format,
            index => annotationCode(index) ?? data.Attributes.Class[index]));
        return $"Exported {data.VisibleCount:N0} points to {path}.";
    }
}
