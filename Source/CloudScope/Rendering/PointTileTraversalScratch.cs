using System;

namespace CloudScope.Rendering;

/// <summary>
/// Reused working set for <see cref="PointTileTraversal"/>, so a frame allocates nothing.
/// </summary>
/// <remarks>
/// Sized from the cell table, but the traversal only ever holds the frontier — the cells seen
/// but not yet visited — so this stays a few thousand entries even for a cloud with millions
/// of cells. It grows on demand rather than being sized for the worst case.
/// </remarks>
internal sealed class PointTileTraversalScratch
{
    private PointTileHeapEntry[] _entries = new PointTileHeapEntry[1024];
    private int _count;
    private Matrix4AndSection[] _layerViews = [];

    internal Matrix4AndSection[] Reset(int count)
    {
        _count = 0;
        if (_layerViews.Length < count) Array.Resize(ref _layerViews, count);
        return _layerViews;
    }

    internal struct Matrix4AndSection
    {
        public OpenTK.Mathematics.Matrix4 Projection;
        public CloudScope.Sections.SectionClip Section;
    }

    internal void Push(int layer, int index, float depth, float screenArea)
    {
        if (_count == _entries.Length)
            Array.Resize(ref _entries, _entries.Length * 2);

        _entries[_count] = new PointTileHeapEntry(layer, index, depth, screenArea);
        // Sift up: the nearest cell rises to the root.
        int child = _count++;
        while (child > 0)
        {
            int parent = (child - 1) / 2;
            if (_entries[parent].Depth <= _entries[child].Depth)
                break;
            (_entries[parent], _entries[child]) = (_entries[child], _entries[parent]);
            child = parent;
        }
    }

    internal bool TryPop(out PointTileHeapEntry root)
    {
        if (_count == 0)
        {
            root = default;
            return false;
        }

        root = _entries[0];
        _entries[0] = _entries[--_count];
        int parent = 0;
        while (true)
        {
            int left = parent * 2 + 1;
            if (left >= _count)
                break;

            int smallest = left + 1 < _count && _entries[left + 1].Depth < _entries[left].Depth
                ? left + 1
                : left;
            if (_entries[parent].Depth <= _entries[smallest].Depth)
                break;

            (_entries[parent], _entries[smallest]) = (_entries[smallest], _entries[parent]);
            parent = smallest;
        }

        return true;
    }

    internal readonly record struct PointTileHeapEntry(int Layer, int Index, float Depth, float ScreenArea);
}
