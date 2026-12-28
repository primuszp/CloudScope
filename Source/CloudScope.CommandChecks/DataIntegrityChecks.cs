using System.Buffers.Binary;
using CloudScope;
using CloudScope.Labeling;
using CloudScope.Library;
using CloudScope.Store;

internal static class DataIntegrityChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        var registry = new LabelRegistry(seedDefaults: false);
        registry.Define("Tree", 5);
        registry.Define("Road", 11);
        registry.LoadFrom(registry.Definitions.Where(d => d.Code == 5));
        check("Label definitions can be reloaded from a filtered view of the same registry",
            registry.Definitions.Count == 1 && registry.CodeFor("Tree") == 5, "");

        DirectoryInfo temp = Directory.CreateTempSubdirectory("cloudscope-integrity-");
        try
        {
            string source = Path.Combine(temp.FullName, "sample.las");
            string store = Path.Combine(temp.FullName, "store");
            string scratch = Directory.CreateDirectory(Path.Combine(temp.FullName, "scratch")).FullName;
            string existing = Path.Combine(scratch, "chunk00000.bin");
            File.WriteAllText(existing, "another job");
            WriteLegacyLas(source, 8);
            PointTileStoreBuilder.Build(source, store, PointTileBuildOptions.Default with
                { ScratchDirectory = scratch, WriteSourceIndices = true });
            check("INDEX keeps files in the chosen scratch directory",
                File.Exists(existing) && File.ReadAllText(existing) == "another job" &&
                Directory.EnumerateFileSystemEntries(scratch).Count() == 1, "");

            const long largeRecord = (long)int.MaxValue + 17;
            using (var indices = new BinaryWriter(File.OpenWrite(Path.Combine(store, PointTileStore.SourceIndexFileName))))
                indices.Write(largeRecord);
            using (var tiles = PointTileStore.Open(store))
            {
                var selection = new StreamedSelectionSource([new("sample", tiles)]);
                var selected = selection.Restore([(new PointRef(0, 0), new PointAnnotation("Tree", null)),
                    (new PointRef(0, 1), new PointAnnotation("Rock", null))]);
                var codes = selection.MapToSourceRecords(selected, name => name == "Tree" ? (byte)5 : (byte)2);
                var mapped = codes[source];
                check("Streamed label write-back keeps 64-bit LAS record numbers",
                    mapped.Any(entry => Convert.ToInt64(entry.Key) == largeRecord && entry.Value == 5), "");
                string classified = Path.Combine(temp.FullName, "mapped.las");
                check("Streamed label maps write the referenced record in a LAS copy",
                    LasClassificationWriter.Write(source, classified, mapped) == 1 &&
                    File.ReadAllBytes(classified)[227 + 20 + 15] == 2, "");
            }

            string indexPath = Path.Combine(store, PointTileStore.IndexFileName);
            byte[] validIndex = File.ReadAllBytes(indexPath);
            using (var index = new BinaryWriter(File.OpenWrite(indexPath)))
            {
                index.BaseStream.Position = PointTileStoreHeader.Stride + 24; // First node's point offset
                index.Write(8L); // Eight points in the store, all in this node
            }
            bool rejected = false;
            try { using var unused = PointTileStore.Open(store); }
            catch (InvalidDataException) { rejected = true; }
            check("OPENSTORE rejects a cell outside its point data", rejected, "");
            File.WriteAllBytes(indexPath, validIndex);
            using (var points = File.OpenWrite(Path.Combine(store, PointTileStore.PointFileName)))
                points.SetLength(points.Length - 1);
            rejected = false;
            try { using var unused = PointTileStore.Open(store); }
            catch (InvalidDataException) { rejected = true; }
            check("OPENSTORE rejects an incomplete points file before reading any cells", rejected, "");

            using (var file = File.OpenWrite(source)) file.SetLength(file.Length - 1);
            rejected = false;
            try { using var unused = new LasReader(source); }
            catch (InvalidDataException) { rejected = true; }
            check("LAS rejects a partial last point record", rejected, "");

            WriteLegacyLas(source, 1);
            try
            {
                using var reader = new LasReader(source);
                var point = reader.GetPoints().Single();
                check("A one-point LAS 1.2 reads its short header and point",
                    point.X == 17 && reader.Header.StartOfWaveformDataPacketRecord == 0, "");
            }
            catch (Exception ex) { check("A one-point LAS 1.2 reads its short header and point", false, ex.Message); }

            var labels = new LabelManager();
            labels.ApplyLabel([1], "Tree");
            labels.Undo();
            labels.LoadFromAnnotations(new() { [1] = new("Ground", 7) });
            check("Replacing annotations discards previous redo history",
                !labels.Redo() && labels.GetAnnotation(1) == new PointAnnotation("Ground", 7), "");
            labels.ApplyLabel([1], "Tree");
            labels.Undo();
            labels.LoadFrom(new() { [1] = "Rock" });
            check("Replacing labels discards previous redo history", !labels.Redo() && labels.GetLabel(1) == "Rock", "");

            string copy = Path.Combine(temp.FullName, "labeled.las");
            File.WriteAllText(copy, "previous output");
            rejected = false;
            try { LasClassificationWriter.Write(source, copy, new Dictionary<int, byte> { [0] = 45 }); }
            catch (InvalidDataException) { rejected = true; }
            check("LAS 1.2 refuses unrepresentable class codes before overwriting an existing copy",
                rejected && File.ReadAllText(copy) == "previous output", "");

            WriteLegacyLas(source, 1, minor: 0, classification: 222);
            using (var original = new LasReader(source))
            {
                LasPoint read = original.GetPoints().Single();
                check("LAS 1.0 reads all eight class bits without inventing flags",
                    (byte)read.Classification == 222 && !read.ClassificationWithheld &&
                    !read.ClassificationKeyPoint && !read.ClassificationSynthetic, "");
            }
            int written = LasClassificationWriter.Write(source, copy, new Dictionary<int, byte> { [0] = 39 });
            check("LAS 1.0 writes all eight classification bits", written == 1 && File.ReadAllBytes(copy)[229 + 15] == 39, "");

            string samePath = Path.Combine(temp.FullName, ".", OperatingSystem.IsWindows() ? "SAMPLE.LAS" : "sample.las");
            byte[] originalBytes = File.ReadAllBytes(source);
            rejected = false;
            try { LabelFileIO.Save(source, labels, samePath); }
            catch (ArgumentException) { rejected = true; }
            check("SAVELABELS preserves the source when it is also the destination",
                rejected && File.ReadAllBytes(source).SequenceEqual(originalBytes), "");

            CheckResidentSidecars(temp.FullName, check);
        }
        finally { temp.Delete(true); }
    }

    private static void CheckResidentSidecars(string directory, Action<string, bool, string> check)
    {
        string las = Path.Combine(directory, "survey.las");
        string xyz = Path.Combine(directory, "survey.xyz");
        string custom = Path.Combine(directory, "custom.json");
        var manager = new LabelManager();
        foreach (var (name, json) in new[]
        {
            ("unrelated JSON", """{"layers":[]}"""),
            ("streamed labels", """{"FormatVersion":1,"Labels":[]}"""),
            ("unsupported versions", """{"formatVersion":4,"labels":{}}"""),
            ("another source", """{"sourceFile":"other.las","labels":{"Tree":[0]}}"""),
            ("invalid instance groups", """{"labels":{},"instances":{"Tree":{"invalid":[0]}}}"""),
            ("negative point indices", """{"labels":{"Tree":[-1]}}""")
        })
        {
            manager.LoadFrom(new() { [4] = "existing" });
            File.WriteAllText(custom, json);
            check($"LOADLABELS rejects {name} and keeps existing resident edits",
                !LabelFileIO.Load(las, manager, custom, allowSourceTransfer: name != "another source") && manager.Count == 1 && manager.GetLabel(4) == "existing", "");
        }

        File.WriteAllText(custom, """{"sourceFile":"survey.las","labels":{"Ground":[1]}}""");
        check("LOADLABELS reads unversioned resident sidecars",
            LabelFileIO.Load(las, manager, custom, allowSourceTransfer: true) && manager.Count == 1 && manager.GetLabel(1) == "Ground", "");
        LabelFileIO.Save(las, manager);
        string lasSidecar = Path.ChangeExtension(las, ".labels.json");
        string previous = File.ReadAllText(lasSidecar);
        manager.LoadFromAnnotations(new() { [2] = new("Tree", 7) });
        LabelFileIO.Save(xyz, manager);
        manager.ClearAll();
        check("LAS and XYZ with the same base name round-trip independent sidecars",
            File.ReadAllText(lasSidecar) == previous && File.Exists(xyz + ".labels.json") &&
            LabelFileIO.Load(xyz, manager, allowSourceTransfer: true) && manager.GetAnnotation(2) == new PointAnnotation("Tree", 7) &&
            LabelFileIO.Load(las, manager, allowSourceTransfer: true) && manager.GetLabel(1) == "Ground", "");

        string legacySource = Path.Combine(directory, "legacy.xyz");
        string legacyPath = Path.ChangeExtension(legacySource, ".labels.json");
        var points = new[] { new PointData(), new PointData { X = 1 } };
        var identity = LabelSourceIdentity.Create(points, points.Length, 0, 0, 0);
        LabelFileIO.Save(legacySource, manager, legacyPath, identity);
        manager.ClearAll();
        check("Legacy XYZ sidecar discovery requires an exact source identity",
            !LabelFileIO.Load(legacySource, manager, allowSourceTransfer: true)
            && !LabelFileIO.Load(legacySource, manager, expectedIdentity: LabelSourceIdentity.Create(points, points.Length, 0, 0, 1))
            && LabelFileIO.Load(legacySource, manager, expectedIdentity: identity)
            && manager.GetLabel(1) == "Ground", "");

        File.WriteAllText(custom, """{"sourceFile":"survey.las","formatVersion":2,"labels":{},"instances":{}}""");
        check("LOADLABELS honors a valid empty resident sidecar", LabelFileIO.Load(las, manager, custom, allowSourceTransfer: true) && manager.Count == 0, "");
        File.WriteAllText(custom, "previous complete file");
        bool priorIntact;
        using (var prior = new StreamReader(new FileStream(custom, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
        {
            // Some filesystems disallow replacing an open file. Either outcome must preserve this reader's contents.
            try { LabelFileIO.Save(las, manager, custom); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            priorIntact = prior.ReadToEnd() == "previous complete file";
        }
        LabelFileIO.Save(las, manager, custom);
        check("A resident label save atomically replaces the previous file",
            priorIntact && LabelFileIO.Load(las, manager, custom, allowSourceTransfer: true) && !Directory.EnumerateFiles(directory, "*.tmp").Any(), "");
    }

    internal static void WriteLegacyLas(string path, int count, byte minor = 2, byte classification = 0)
    {
        const int headerSize = 227, recordSize = 20;
        int pointStart = minor == 0 ? headerSize + 2 : headerSize;
        var bytes = new byte[pointStart + count * recordSize];
        "LASF"u8.CopyTo(bytes);
        bytes[24] = 1;
        bytes[25] = minor;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(94), headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(96), pointStart);
        if (minor == 0) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(headerSize), 0xCCDD);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(105), recordSize);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(107), count);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(111), count);
        foreach (int offset in new[] { 131, 139, 147 }) BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(offset), 1);
        foreach (int offset in new[] { 179, 187 }) BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(offset), 17);
        for (int i = 0; i < count; i++)
        {
            int offset = pointStart + i * recordSize;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), 17);
            bytes[offset + 14] = 9; // first of one return
            bytes[offset + 15] = classification;
        }
        File.WriteAllBytes(path, bytes);
    }
}
