using System;
using CloudScope.Loading;
using CloudScope.Store;
using OpenTK.Mathematics;

namespace CloudScope.Rendering;

/// <summary>
/// One cloud among several on screen: a store, whether it is drawn, and how it is tinted.
/// </summary>
/// <remarks>
/// A layer owns no GPU memory of its own. The whole point of layering the streamed path is
/// that the budget is one pool: a second cloud does not halve the first one's detail, it
/// competes for the same pages by how close it is to the camera, and a layer nobody is looking
/// at loses its pages to one that is being looked at.
/// </remarks>
public sealed class PointTileLayer
{
    private static readonly string[] StoreFiles = [PointTileStore.IndexFileName, PointTileStore.PointFileName,
        PointTileStore.AttributeFileName, PointTileStore.SourceIndexFileName, PointTileStore.SourcePathFileName];

    internal bool IsStoreSourcePath(string path) =>
        StoreFiles.Any(name => FilePathIdentity.SamePath(path, Path.Combine(Store.Directory, name)))
        || (Store.SourcePath is { } source && FilePathIdentity.SamePath(path, source));

    internal PointTileLayer(string name, PointTileStore store)
    {
        Name = name;
        Store = store;
        Roots = PointTileTraversal.FindRoots(store.Nodes);
    }

    public string Name { get; }
    internal Guid ProjectId { get; set; } = Guid.NewGuid();
    private string? _projectIdentity;
    internal string ProjectIdentity => _projectIdentity ??= CloudScope.Projects.ProjectStoreIdentity.Create(Store);

    public PointTileStore Store { get; }
    /// <summary>Store-local to the stable document frame. Used by rendering, queries and labels alike.</summary>
    internal Vector3 Offset { get; private set; }
    internal void SetDocumentFrame(CloudScope.Loading.CoordinateFrame frame) =>
        Offset = new CloudScope.Loading.CoordinateFrame(Store.Header.OriginX, Store.Header.OriginY, Store.Header.OriginZ).OffsetFrom(frame);
    internal PointRenderView LocalView(in PointRenderView document) => document with
    {
        View = Matrix4.CreateTranslation(Offset) * document.View,
        Section = document.Section with { Center = document.Section.Center - Offset }
    };
    internal CloudScope.Selection.IPointSelectionQuery LocalQuery(CloudScope.Selection.IPointSelectionQuery document) =>
        new CloudScope.Selection.TranslatedSelectionQuery(document, Offset);

    /// <summary>Where a traversal of this layer starts.</summary>
    internal int[] Roots { get; }

    public bool Visible { get; set; } = true;

    /// <summary>
    /// Multiplied into the cloud's own color, so white leaves it as it was stored.
    /// </summary>
    /// <remarks>
    /// A tint rather than a replacement: telling two overlapping surveys apart wants the
    /// colors pushed apart, not the intensity or classification thrown away.
    /// </remarks>
    public Vector3 Tint { get; set; } = Vector3.One;

    public long PointCount => Store.Header.PointCount;
}
