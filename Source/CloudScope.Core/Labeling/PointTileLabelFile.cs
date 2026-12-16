using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CloudScope.Loading;
using CloudScope.Store;

namespace CloudScope.Labeling;

/// <summary>
/// Reads and writes labels for a streamed cloud, keyed by where each point sits in its store.
/// </summary>
/// <remarks>
/// Deliberately not <see cref="LabelFileIO"/>. That file's indices are positions in the source
/// LAS, which a store does not record; these are positions in the store's own point file, and
/// the two would be silently mixed up if they shared a format. A label written here means the
/// same point every time the store is opened, however large the cloud is.
/// </remarks>
public static class PointTileLabelFile
{
    public const string FileName = "labels.json";

    /// <summary>
    /// Writes the labels beside the store they belong to.
    /// </summary>
    /// <param name="refs">
    /// The store identity of each labelled point, indexed the way the annotations are.
    /// </param>
    public static void Save(
        string directory,
        IReadOnlyList<PointRef> refs,
        IReadOnlyDictionary<int, PointAnnotation> annotations,
        IReadOnlyList<string>? layerDirectories = null, string? destinationPath = null)
    {
        var entries = new List<LabelEntry>(annotations.Count);
        foreach ((int index, PointAnnotation annotation) in annotations.OrderBy(pair => pair.Key))
        {
            if ((uint)index >= (uint)refs.Count)
                continue;

            PointRef reference = refs[index];
            entries.Add(new LabelEntry(
                reference.LayerIndex, reference.PointIndex, annotation.LabelName, annotation.InstanceId));
        }

        string path = LabelPath(directory, destinationPath);
        string parent = Path.GetDirectoryName(path)!;
        // Version 1 callers only know the order. The viewer can name each store relative
        // to the sidecar, so reopening the same stores in a different order is safe.
        string[]? stores = layerDirectories?.Select(store =>
            Path.GetRelativePath(parent, store).Replace(Path.DirectorySeparatorChar, '/')).ToArray();
        var document = new LabelDocument(stores == null ? 1 : 2, entries, stores);
        CloudScope.IO.AtomicFile.WriteText(path, JsonSerializer.Serialize(document,
            new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Reads labels back, returning the points and what they were labelled as.
    /// </summary>
    /// <remarks>
    /// The positions are not stored — a reference is enough to read the point back out of the
    /// store, and storing them again would let the file disagree with the cloud it describes.
    /// </remarks>
    public static List<(PointRef Reference, PointAnnotation Annotation)> Load(string directory)
    {
        TryLoad(directory, null, null, out var loaded);
        return loaded;
    }

    public static bool TryLoad(string directory, IReadOnlyList<string>? layerDirectories, string? sourcePath,
        out List<(PointRef Reference, PointAnnotation Annotation)> loaded)
    {
        loaded = [];
        string path = LabelPath(directory, sourcePath);
        if (!File.Exists(path)) return false;

        LabelDocument? document = JsonSerializer.Deserialize<LabelDocument>(File.ReadAllText(path));
        if (document?.Labels == null || document.FormatVersion is not (1 or 2)) return false;

        int[]? layerMap = null;
        if (document.FormatVersion == 2)
        {
            if (document.Stores == null || document.Stores.Any(string.IsNullOrWhiteSpace)) return false;
            if (layerDirectories != null)
            {
                string parent = Path.GetDirectoryName(path)!;
                var matched = new bool[layerDirectories.Count];
                layerMap = Array.ConvertAll(document.Stores, store =>
                {
                    string savedDirectory = Path.GetFullPath(store, parent);
                    for (int i = 0; i < layerDirectories.Count; i++)
                    {
                        if (matched[i] || !FilePathIdentity.SamePath(savedDirectory, layerDirectories[i])) continue;
                        matched[i] = true;
                        return i;
                    }
                    return -1;
                });
            }
        }

        var entries = new List<(PointRef, PointAnnotation)>(document.Labels.Count);
        foreach (LabelEntry entry in document.Labels)
        {
            int layer = entry.Layer;
            if (layerMap != null)
            {
                if ((uint)layer >= (uint)layerMap.Length || layerMap[layer] < 0) return false;
                layer = layerMap[layer];
            }
            if (layer < 0 || entry.Point < 0 || string.IsNullOrWhiteSpace(entry.Name)
                || (layerDirectories != null && layer >= layerDirectories.Count)) return false;
            entries.Add((
                new PointRef(layer, entry.Point),
                new PointAnnotation(entry.Name, entry.Instance)));
        }

        loaded = entries;
        return true;
    }

    private static string LabelPath(string directory, string? explicitPath) =>
        Path.GetFullPath(string.IsNullOrWhiteSpace(explicitPath) ? Path.Combine(directory, FileName) : explicitPath);

    private sealed record LabelDocument(int FormatVersion, List<LabelEntry> Labels, string[]? Stores);

    private sealed record LabelEntry(int Layer, long Point, string Name, int? Instance);
}
