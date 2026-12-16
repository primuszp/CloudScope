using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace CloudScope.Labeling
{
    /// <summary>
    /// Reads and writes label data as JSON.
    /// Version 2 keeps the old semantic labels map and adds optional instance groups:
    /// { "sourceFile": "...", "formatVersion": 2, "labels": { "Ground": [0,1] }, "instances": { "Tree": { "7": [2,3] } } }
    /// </summary>
    public static class LabelFileIO
    {
        /// <summary>
        /// Save all labels to a JSON file next to the source LAS.
        /// </summary>
        /// <param name="destinationPath">
        /// Explicit output path, or null to write "&lt;source&gt;.labels.json" beside the LAS.
        /// SAVELABELS takes an optional path, and this is where it lands.
        /// </param>
        public static void Save(string lasFilePath, LabelManager manager, string? destinationPath = null, LabelSourceIdentity? identity = null)
        {
            // Invert: point→annotation  →  label→points[] and label→instance→points[].
            var grouped = new Dictionary<string, List<int>>();
            var instances = new Dictionary<string, Dictionary<string, List<int>>>();
            foreach (var (idx, annotation) in manager.AllAnnotations)
            {
                string labelName = annotation.LabelName;
                if (!grouped.TryGetValue(labelName, out var list))
                {
                    list = new List<int>();
                    grouped[labelName] = list;
                }
                list.Add(idx);

                if (annotation.InstanceId is not int instanceId)
                    continue;

                if (!instances.TryGetValue(labelName, out var labelInstances))
                {
                    labelInstances = new Dictionary<string, List<int>>();
                    instances[labelName] = labelInstances;
                }

                string instanceKey = instanceId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!labelInstances.TryGetValue(instanceKey, out var instanceList))
                {
                    instanceList = new List<int>();
                    labelInstances[instanceKey] = instanceList;
                }
                instanceList.Add(idx);
            }

            // Sort indices for deterministic output
            foreach (var list in grouped.Values)
                list.Sort();
            foreach (var labelInstances in instances.Values)
                foreach (var list in labelInstances.Values)
                    list.Sort();

            var doc = new Dictionary<string, object>
            {
                ["sourceFile"] = Path.GetFileName(lasFilePath),
                ["formatVersion"] = identity is null ? 2 : 3,
                ["sourceIdentity"] = (object?)identity!,
                ["labels"] = grouped,
                ["instances"] = instances
            };

            string json = JsonSerializer.Serialize(doc, new JsonSerializerOptions
            {
                WriteIndented = true
            });

            string outPath = string.IsNullOrWhiteSpace(destinationPath)
                ? DefaultPath(lasFilePath)
                : destinationPath;
            if (CloudScope.Loading.FilePathIdentity.SamePath(lasFilePath, outPath))
                throw new ArgumentException("Choose a label destination different from the source point cloud.", nameof(destinationPath));
            CloudScope.IO.AtomicFile.WriteText(outPath, json);
            Console.WriteLine($"Labels saved: {outPath}  ({manager.Count} points)");
        }

        /// <summary>
        /// Load labels from a JSON file and apply them to the manager.
        /// </summary>
        public static bool Load(string lasFilePath, LabelManager manager, string? sourcePath = null, int pointCount = int.MaxValue, LabelSourceIdentity? expectedIdentity = null, bool allowSourceTransfer = false)
        {
            string inPath = string.IsNullOrWhiteSpace(sourcePath)
                ? DefaultPath(lasFilePath)
                : sourcePath;
            // Older versions replaced every extension. Only consider the ambiguous legacy
            // name when the full source identity will be checked below.
            if (string.IsNullOrWhiteSpace(sourcePath) && !allowSourceTransfer && expectedIdentity != null &&
                !File.Exists(inPath) && inPath == lasFilePath + ".labels.json")
            {
                string legacy = Path.ChangeExtension(lasFilePath, ".labels.json");
                if (File.Exists(legacy)) inPath = legacy;
            }
            if (!File.Exists(inPath))
            {
                Console.WriteLine($"No label file found: {inPath}");
                return false;
            }

            try
            {
                string json = File.ReadAllText(inPath);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                int version = root.TryGetProperty("formatVersion", out var versionElement) ? versionElement.GetInt32() : 1;
                if (version is < 1 or > 3) throw new InvalidDataException($"Unsupported label format version: {version}.");
                LabelSourceIdentity? savedIdentity = root.TryGetProperty("sourceIdentity", out var identityElement)
                    && identityElement.ValueKind == JsonValueKind.Object
                        ? identityElement.Deserialize<LabelSourceIdentity>() : null;
                bool supportedIdentity = savedIdentity != null && identityElement.TryGetProperty("Algorithm", out var algorithm)
                    && algorithm.GetString() == savedIdentity.Algorithm;
                if (!allowSourceTransfer && (!supportedIdentity || expectedIdentity is null || savedIdentity != expectedIdentity))
                    throw new InvalidDataException("Label source identity is missing or differs from this point cloud. Use LOADLABELS Transfer only for an intentional index-based transfer.");

                var annotations = new Dictionary<int, PointAnnotation>();
                if (!root.TryGetProperty("labels", out var labelsObj) || labelsObj.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Expected a resident label map.");
                foreach (var prop in labelsObj.EnumerateObject())
                {
                    string labelName = prop.Name;
                    foreach (var idx in prop.Value.EnumerateArray())
                    {
                        annotations[idx.GetInt32()] = new PointAnnotation(labelName, null);
                    }
                }

                if (root.TryGetProperty("instances", out var instancesObj))
                {
                    foreach (var labelProp in instancesObj.EnumerateObject())
                    {
                        string labelName = labelProp.Name;
                        foreach (var instanceProp in labelProp.Value.EnumerateObject())
                        {
                            if (!int.TryParse(instanceProp.Name, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int instanceId))
                                throw new InvalidDataException("Invalid label instance number.");

                            foreach (var idx in instanceProp.Value.EnumerateArray())
                                annotations[idx.GetInt32()] = new PointAnnotation(labelName, instanceId);
                        }
                    }
                }

                if (annotations.Any(pair => pair.Key < 0 || pair.Key >= pointCount ||
                    string.IsNullOrWhiteSpace(pair.Value.LabelName) || pair.Value.InstanceId < 0))
                    throw new InvalidDataException("Label indices, names or instance ids are invalid for this point cloud.");
                manager.ReplaceAnnotations(annotations);
                Console.WriteLine($"Labels loaded: {inPath}  ({annotations.Count} points)");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading labels: {ex.Message}");
                return false;
            }
        }

        private static string DefaultPath(string source) =>
            Path.GetExtension(source).Equals(".las", StringComparison.OrdinalIgnoreCase)
                ? Path.ChangeExtension(source, ".labels.json")
                : source + ".labels.json";
    }
}
