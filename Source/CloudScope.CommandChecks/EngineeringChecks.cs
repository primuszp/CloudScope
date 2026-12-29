using System.IO.Compression;
using System.Text.Json.Nodes;
using CloudScope;
using CloudScope.Commands;
using CloudScope.Measurements;
using CloudScope.Projects;
using CloudScope.Sections;
using CloudScope.Selection;
using CloudScope.Spatial;
using CloudScope.Ui;
using OpenTK.Mathematics;

internal static class EngineeringChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        CheckGeometry(check);
        var slab = new SectionPointQuery(new(1, "Offset", new(10, 5, 0), new(14, 5, 0), 2));
        PointData[] points = [new() { X = 10, Y = 4, Z = -5 }, new() { X = 12, Y = 5, Z = 7 }, new() { X = 15, Y = 5 }];
        var unclipped = new SectionSelectionQuery(slab, SectionClip.None);
        check("Disabled section clipping preserves the original volume away from the origin",
            unclipped.Resolve(points).SequenceEqual(new[] { 0, 1 }), "");
        var clip = new SectionDefinition(2, "Side", new(12, 4, 0), new(12, 6, 0), 1).ToClip();
        check("Intersecting two section volumes preserves the vertical extent",
            new SectionSelectionQuery(slab, clip).Resolve(points).SequenceEqual(new[] { 1 }), "");
        var diagonal = new SectionDefinition(3, "Diagonal", new(-4, 0, 0), new(-1, 4, 0), 0.1f);
        var region = new SectionPointQuery(new(4, "Wide", new(-6, 0, 0), new(6, 0, 0), 12));
        var corner = new SectionSelectionQuery(region, diagonal.ToClip());
        check("Diagonal bounds retain a corner rounded onto the section boundary",
            corner.Contains(-0.96f, 3.97f, 0) && corner.Resolve([new() { X = -0.96f, Y = 3.97f }]).Count == 1, "");
        var distance = new Measurement(1, "D", MeasurementKind.Distance, [Vector3.Zero, new(3, 4, 12)]).Evaluate();
        check("Engineering distance uses 3D, horizontal, signed height and percent slope", distance.Spatial == 13 && distance.Horizontal == 5 && distance.DeltaZ == 12 && distance.SlopePercent == 240, "");
        var vertical = new Measurement(1, "V", MeasurementKind.Distance, [new(1, 2, 3), new(1, 2, -2)]).Evaluate();
        check("Vertical downward measurement has no finite percent slope", vertical.Spatial == 5 && vertical.DeltaZ == -5 && vertical.SlopePercent == null && vertical.AngleDegrees == -90, "");
        Vector3[] boundary = [new(1000000, 2000000, 0), new(1000004, 2000000, 2), new(1000004, 2000003, 3), new(1000000, 2000003, 1)];
        var area = new Measurement(1, "A", MeasurementKind.Area, boundary).Evaluate();
        check("Translated rectangle has 12 square units and 14 plan perimeter", area.Area == 12 && area.Horizontal == 14, "");
        check("Area is independent of boundary winding", new Measurement(1, "A", MeasurementKind.Area, boundary.Reverse().ToArray()).Evaluate().Area == 12, "");
        Vector3[] concave = [new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(2, 2, 0), new(0, 4, 0)];
        check("Concave boundary retains its cutout", new Measurement(1, "A", MeasurementKind.Area, concave).Evaluate().Area == 12, "");
        bool Invalid(Vector3[] points)
        { try { new Measurement(1, "A", MeasurementKind.Area, points).Evaluate(); return false; } catch (InvalidDataException) { return true; } }
        check("Self-intersecting and self-touching area boundaries are rejected", Invalid([new(0, 0, 0), new(2, 2, 0), new(0, 2, 0), new(2, 0, 0)])
            && Invalid([new(0, 0, 0), new(2, 0, 0), new(1, 0, 0), new(0, 2, 0)]), "");
        check("Degenerate and nonfinite measurements are rejected", Invalid([Vector3.Zero, Vector3.UnitX, new(2, 0, 0)]) && Invalid([Vector3.Zero, Vector3.One, new(float.NaN, 0, 0)]), "");

        string directory = Path.Combine(Path.GetTempPath(), "cloudscope-engineering-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string projected = Path.Combine(directory, "diagonal.csv");
            EngineeringExport.Section(projected, EngineeringExportFormat.Csv, diagonal,
                [new(0, 0, diagonal.End, -1, 4, 0)]);
            check("Section end exports at its baseline length with zero lateral offset",
                File.ReadAllLines(projected)[1].Contains(",5,0,0,-1,4,0"), "");

            using var viewer = new ViewerController(1280, 720, new HeadlessBackend()); viewer.Load();
            viewer.LoadPointCloud([new() { X = 0, Z = 1 }, new() { X = 1, Z = 2 }, new() { X = 2, Z = 4 }, new() { X = 1, Y = 2, Z = 9 }], 10);
            var commands = new ViewerCommandDispatcher(viewer);
            var result = commands.Execute("MEASURE Distance \"Survey D\" 0,0,0 3,4,12");
            check("MEASURE completes from scripted points and quoted names", result.Status == CommandStatus.Ended && viewer.Measurements.Count == 1 && result.Message.Contains("13"), result.Message);
            commands.Execute("MEASURE Area A 0,0,0 4,0,0 4,3,0 0,3,0 Close");
            check("MEASURE Area commits one closed boundary", viewer.Measurements.Count == 2 && viewer.Measurements[1].Evaluate().Area == 12, "");
            commands.Execute("UNDO 1"); check("Measurement is a single undo transaction", viewer.Measurements.Count == 1, "");
            commands.Execute("REDO 1");
            viewer.CreateCrossSection(new(0, 0, 0), new(2, 0, 0), 1); viewer.RenameCrossSection("Longitudinal");
            viewer.CreateCrossSection(new(0, 0, 0), new(0, 3, 0), 2); viewer.RenameCrossSection("Transverse");
            check("Creating a second section preserves the named first section", viewer.Sections.Count == 2 && viewer.Sections[0].Name == "Longitudinal", "");
            commands.Execute("XSECTION Activate Longitudinal");
            check("Named section activation restores its stable identity", viewer.CaptureProject().ActiveSectionId == viewer.Sections[0].Id, "");
            viewer.ClearCrossSection(); commands.Execute("UNDO 1");
            check("Section removal undo restores the collection and active section", viewer.Sections.Count == 2 && viewer.CaptureProject().ActiveSectionId == viewer.Sections[0].Id, "");
            string path = Path.Combine(directory, "work.cloudscope"); viewer.SaveProject(path);
            var saved = viewer.CaptureProject();
            using var reopened = new ViewerController(1280, 720, new HeadlessBackend()); reopened.Load();
            reopened.OpenProject(path); Pump(reopened, () => reopened.LoadProgress < 0);
            check("Project v2 restores measurements, every section and active identity", ProjectFile.Serialize(reopened.CaptureProject()) == ProjectFile.Serialize(saved), "");
            viewer.AddMeasurement("Unsaved", MeasurementKind.Distance, [Vector3.Zero, Vector3.One]);
            check("Measurement content participates in project save protection", viewer.HasUnsavedProject, "");
            commands.Execute("UNDO 1"); check("Measurement undo returns to the saved checkpoint", !viewer.HasUnsavedProject, "");
            string csv = Path.Combine(directory, "measurements.csv"), dxf = Path.Combine(directory, "measurements.dxf");
            commands.Execute($"MEASURE Export Csv \"{csv}\""); commands.Execute($"MEASURE Export Dxf \"{dxf}\"");
            check("Measurement CSV contains the independent 3-4-12 result", File.ReadAllLines(csv).Any(l => l.Contains(",13,5,12,240,")), "");
            string[] groups = File.ReadAllLines(dxf);
            check("Measurement DXF contains complete R12 3D polyline entities", groups.Contains("AC1009") && groups.Count(l => l == "POLYLINE") == 2 && groups.Count(l => l == "VERTEX") == 6 && groups[^1] == "EOF", "");
            string sectionCsv = Path.Combine(directory, "section.csv");
            commands.Execute("THIN 10"); commands.Execute($"XSECTION Export Csv \"{sectionCsv}\"");
            Pump(viewer, () => viewer.ProcessingProgress < 0);
            var rows = File.ReadAllLines(sectionCsv);
            check("Section CSV exports all three slab points independent of display thinning", rows.Length == 4 && rows.Any(l => l.Contains(",-1,2,2,4,0,2,0,4")), string.Join("|", rows));
            string profileDxf = Path.Combine(directory, "section.dxf");
            commands.Execute($"XSECTION Export Dxf \"{profileDxf}\""); Pump(viewer, () => viewer.ProcessingProgress < 0);
            check("Section DXF exports station/elevation points", File.ReadAllLines(profileDxf).Count(l => l == "POINT") == 3, "");
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            bool stopped = false; File.WriteAllText(csv, "original");
            try { EngineeringExport.Section(csv, EngineeringExportFormat.Csv, viewer.Sections[0], [], cancelled.Token); }
            catch (OperationCanceledException) { stopped = true; }
            check("Cancelled engineering export preserves the prior file", stopped && File.ReadAllText(csv) == "original", "");

            string legacy = Path.Combine(directory, "v1.cloudscope");
            using (var source = ZipFile.OpenRead(path))
            using (var target = ZipFile.Open(legacy, ZipArchiveMode.Create))
            {
                foreach (var entry in source.Entries)
                {
                    using var output = target.CreateEntry(entry.FullName).Open();
                    using var input = entry.Open();
                    if (entry.FullName != "project.json") { input.CopyTo(output); continue; }
                    var node = JsonNode.Parse(input)!; node["Version"] = 1;
                    node["Section"] = node["Sections"]![0]!.DeepClone();
                    foreach (string key in new[] { "Sections", "ActiveSectionId", "Measurements" }) node.AsObject().Remove(key);
                    using var writer = new StreamWriter(output); writer.Write(node.ToJsonString());
                }
            }
            var upgraded = ProjectFile.Read(legacy).State;
            check("Legacy v1 project migrates its single section without losing source data", upgraded.Version == 3 && upgraded.Sections.Length == 1 && upgraded.Measurements.Length == 0 && upgraded.Source == saved.Source, "");

            string xyz = Path.Combine(directory, "heights.xyz");
            File.WriteAllText(xyz, "0 0 0.1\n2 0 1000\n");
            viewer.LoadPointCloud(CloudScope.Loading.XyzPointCloudLoader.Load(xyz).ToDataset());
            viewer.CreateCrossSection(new(-1, 0, 0), new(1, 0, 0), 1);
            viewer.ExportCrossSection(sectionCsv, EngineeringExportFormat.Csv);
            Pump(viewer, () => viewer.ProcessingProgress < 0);
            var first = File.ReadAllLines(sectionCsv)[1];
            check("Section elevation and world Z preserve the source double", first.EndsWith(",0.1,0,0,0,0.1"), first);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void CheckGeometry(Action<string, bool, string> check)
    {
        var index = new PointSpatialIndex([new(1, 0, 0), new(1, .0001f, 0)]);
        check("Radius search distinguishes squared distances that round to the same float",
            index.NearestIndex(Vector3.Zero, 2) == 0, "");

        Vector3[] corners = [new(-3, -5, 1), new(-5, -3, 1), new(3, 5, 3), new(5, 3, 3)];
        var points = corners.Select(p => new PointData { X = p.X, Y = p.Y, Z = p.Z }).ToArray();
        ShapeFitter.FitBox(corners, out var center, out var half, out var rotation);
        var box = new BoxSelectionTool { Center = center, HalfExtents = half, Rotation = rotation };
        check("Rotated box encloses its four defining corners", box.CreateQuery().Resolve(points).Count == 4, "");
        Vector3[] rotated = [new(-7, -17, 0), new(13, 13, 0), new(-13, -13, 0), new(7, 17, 0)];
        ShapeFitter.FitBox(rotated, out center, out box.HalfExtents, out rotation);
        box.Center = center; box.Rotation = rotation;
        check("Rotated world bounds retain all fitted corners",
            box.CreateQuery().Resolve(rotated.Select(p => new PointData { X = p.X, Y = p.Y }).ToArray()).Count == 4, "");
        var origin = new Vector3(1_000_000, 2_000_000, 0);
        var survey = Enumerable.Range(0, 10_000).Select(i => origin + corners[i % 4]).ToArray();
        ShapeFitter.FitBox(survey, out center, out half, out _);
        ShapeFitter.FitSphere(survey, out var sphereCenter, out var radius);
        check("Survey translation preserves the principal axes and fitted centroid",
            center == origin + 2 * Vector3.UnitZ && center == sphereCenter
            && Math.Abs(half.X - Math.Sqrt(32)) < 1e-5 && Math.Abs(half.Y - Math.Sqrt(2)) < 1e-5
            && Math.Abs(radius - Math.Sqrt(35)) < 1e-5, "");
        ShapeFitter.FitSphere([new(1, 1, 0), new(-1, -1, 0)], out center, out radius);
        var sphere = new SphereSelectionTool { Center = center, Radius = radius };
        check("Fitted sphere retains its boundary when the square root rounds down",
            sphere.CreateQuery().Contains(1, 1, 0), "");
        var translated = new TranslatedSelectionQuery(
            new SphereSelectionTool { Center = origin, Radius = 1 }.CreateQuery(), origin);
        check("Layer bounds preserve points rounded onto the document boundary",
            translated.Contains(1.01f, 0, 0) && translated.Resolve([new() { X = 1.01f }]).Count == 1, "");
        ShapeFitter.FitCylinder(corners, out center, out radius, out float height);
        var cylinder = new CylinderSelectionTool { Center = center, Radius = radius, HalfHeight = height };
        check("Fitted cylinder retains its boundary points", cylinder.CreateQuery().Resolve(points).Count == 4, "");
        float top = MathF.BitIncrement(1.5f);
        ShapeFitter.FitCylinder([new(0, 0, -1.5f), new(0, 0, top)], out center, out radius, out height);
        var caps = new CylinderSelectionTool { Center = center, Radius = radius, HalfHeight = height };
        check("Rounding at the cylinder midpoint preserves both caps",
            caps.CreateQuery().Resolve([new() { Z = -1.5f }, new() { Z = top }]).Count == 2, "");
        var narrow = new CylinderSelectionTool { Radius = .1f, HalfHeight = 1000 }.CreateQuery();
        check("Slender cylinder rejects points outside the rim at the far cap",
            !narrow.Contains(.09f, .09f, 1000) && narrow.Contains(.09f, 0, 1000), "");

        var diagonal = new SectionDefinition(1, "Diagonal", Vector3.Zero, new(1, 4, 0), 1);
        check("Oblique section includes both baseline endpoints",
            new SectionPointQuery(diagonal).Resolve([new(), new() { X = 1, Y = 4 }]).Count == 2, "");
        var thin = new SectionDefinition(3, "Thin", new(53.023136f, 66.89566f, 0), new(28.562714f, 66.88629f, 0), .001f);
        check("Thin section bounds retain both endpoints after projection",
            thin.ToClip().IntersectsAabb(thin.Start, thin.Start) && thin.ToClip().IntersectsAabb(thin.End, thin.End), "");
        var slab = new SectionDefinition(2, "Slab", Vector3.Zero, new(4, 4, 0), .1f).ToClip();
        check("A cell separated from a diagonal slab along world X is culled",
            !slab.IntersectsAabb(new(4.5f, 0, 0), new(5, 5, 1)), "");
    }

    private static void Pump(ViewerController viewer, Func<bool> done)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        do { viewer.UpdateFrame(1f / 60, new ViewerKeyboardState()); if (done()) return; Thread.Sleep(2); }
        while (watch.Elapsed < TimeSpan.FromSeconds(10));
        throw new TimeoutException("Engineering operation timed out.");
    }
}
