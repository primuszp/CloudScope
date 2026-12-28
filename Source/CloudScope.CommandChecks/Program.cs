// Command-system checks. Run with:  dotnet run --project Source/CloudScope.CommandChecks
//
// These cover the two things that rot quietly: the command table (every command declared,
// described and reachable from the menu) and the runtime's conversation rules (prompts,
// keywords, defaults, cancellation, transparency, repeat). They need no display, so they
// run anywhere the solution builds.

using CloudScope.Commands;
using CloudScope.Loading.Stonex;
using CloudScope;
using CloudScope.Ui.Commands;
using CloudScope.Sections;
using CloudScope.Selection;
using CloudScope.Drawing;
using CloudScope.Rendering;
using CloudScope.Forestry;
using CloudScope.Loading;
using OpenTK.Mathematics;

if (args is ["--stonex-factory-gnss", ..])
{
    if (args.Length != 4 && args is not [_, _, _, _, "--no-gnss"])
    {
        Console.Error.WriteLine("--stonex-factory-gnss <survey> <FactoryYaml replay directory> <new.csv> [--no-gnss]");
        return 2;
    }
    try { StonexSlamChecks.FactoryGnss(args[1], args[2], args[3], args.Length == 4); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--survey-gpu", var gpuStore, var gpuOutput])
{
#if ENABLE_SHARPMETAL
    if (!OperatingSystem.IsMacOS()) { Console.Error.WriteLine("Survey GPU measurement requires macOS Metal."); return 2; }
    try { SurveyMetalBenchmark.Run(gpuStore, gpuOutput); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error); return 1; }
#else
    Console.Error.WriteLine("This build has no Metal backend."); return 2;
#endif
}

if (args is ["--survey-resident", var residentInput, var residentOutput])
{
    try { SurveyBenchmark.ResidentOnly(residentInput, residentOutput); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error); return 1; }
}

if (args is ["--survey-benchmark", var surveyInput, var surveyOutput])
{
    try { var report = SurveyBenchmark.Run(surveyInput, surveyOutput); Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report)); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error); return 1; }
}

if (args is ["--stonex-continuous" or "--stonex-multiscale" or "--stonex-deform" or "--stonex-robust" or "--stonex-strain", ..])
{
    bool shifted = args.Length == 7 && args[6] == "--check-shifted";
    bool splits = shifted || args.Length == 7 && args[6] == "--check-splits";
    if (args.Length != 6 && !splits)
    {
        Console.Error.WriteLine($"{args[0]} <survey> <lateral.csv> <returns.bin> <stationary_imu.csv> <output.csv> [--check-splits|--check-shifted]");
        return 2;
    }
    try
    {
        StonexSlamChecks.Submap(args[2], args[3], args[4], args[5], true, splits, true, args[1],
            multiScale: args[0] != "--stonex-continuous", deform: args[0] == "--stonex-deform", shifted: shifted, robust: args[0] == "--stonex-robust", strain: args[0] == "--stonex-strain");
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-submap" or "--stonex-long-range" or "--stonex-plane-confidence", ..])
{
    bool planeConfidence = args[0] == "--stonex-plane-confidence";
    bool longRange = planeConfidence || args[0] == "--stonex-long-range";
    bool splits = longRange && args.Length == 6 && args[5] == "--check-splits";
    if (args.Length != 5 && !splits)
    {
        Console.Error.WriteLine($"{args[0]} <lateral.csv> <returns.bin> <stationary_imu.csv> <output.csv>" +
            (longRange ? " [--check-splits]" : ""));
        return 2;
    }
    try { StonexSlamChecks.Submap(args[1], args[2], args[3], args[4], longRange, splits, planeConfidence); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-lateral", ..])
{
    if (args.Length != 6)
    {
        Console.Error.WriteLine("--stonex-lateral <survey> <adaptive.csv> <dense.csv> <stationary_imu.csv> <output.csv>");
        return 2;
    }
    try
    {
        StonexSlamChecks.JointKeyframes(args[2], args[3], args[5], args[4], args[1], fusion: true,
            localMode: StonexLocalMode.Lateral);
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-pose-fusion", ..])
{
    if (args.Length != 6 && !(args.Length == 7 && args[6] == "--positions-only"))
    {
        Console.Error.WriteLine("--stonex-pose-fusion <survey> <adaptive.csv> <dense.csv> <stationary_imu.csv> <output.csv> [--positions-only]");
        return 2;
    }
    try
    {
        StonexSlamChecks.JointKeyframes(args[2], args[3], args[5], args[4], args[1], fusion: true,
            localMode: args.Length == 6 ? StonexLocalMode.Pose : StonexLocalMode.PosePositionsOnly);
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-local-fusion", ..])
{
    if (args.Length != 6 && !(args.Length == 7 && args[6] == "--horizontal-only"))
    {
        Console.Error.WriteLine("--stonex-local-fusion <survey> <adaptive.csv> <dense.csv> <stationary_imu.csv> <output.csv> [--horizontal-only]");
        return 2;
    }
    try
    {
        StonexSlamChecks.JointKeyframes(args[2], args[3], args[5], args[4], args[1], fusion: true,
            localMode: args.Length == 6 ? StonexLocalMode.Full : StonexLocalMode.HorizontalOnly);
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-horizontal-fusion", ..])
{
    if (args.Length != 6 && !(args.Length == 7 && args[6] == "--weight-only"))
    {
        Console.Error.WriteLine("--stonex-horizontal-fusion <survey> <adaptive.csv> <dense.csv> <stationary_imu.csv> <output.csv> [--weight-only]");
        return 2;
    }
    try { StonexSlamChecks.JointKeyframes(args[2], args[3], args[5], args[4], args[1], fusion: true, allowScale: args.Length == 6); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-motion-height", ..])
{
    if (args.Length != 6)
    {
        Console.Error.WriteLine("--stonex-motion-height <survey> <adaptive.csv> <dense.csv> <stationary_imu.csv> <output.csv>");
        return 2;
    }
    try { StonexSlamChecks.JointKeyframes(args[2], args[3], args[5], args[4], args[1]); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-joint-keyframes", ..])
{
    if (args.Length is not (4 or 5))
    {
        Console.Error.WriteLine("--stonex-joint-keyframes <weighted.csv> <dense.csv> [stationary_imu.csv] <output.csv> (omit IMU for equal weights)");
        return 2;
    }
    try { StonexSlamChecks.JointKeyframes(args[1], args[2], args[^1], args.Length == 5 ? args[3] : null); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-plane-support", var supportSurvey, var supportReplay, var supportOutput])
{
    try { StonexSlamChecks.RefineSavedCourse(supportSurvey, supportReplay, supportOutput, measureSupport: true); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-weighted-hybrid", var weightedFirst, var weightedAdaptive, var weightedPlane, var supportCsv, var weightedOutput])
{
    try { StonexSlamChecks.RefineSavedCourse(null, weightedFirst, weightedOutput, hybridInput: (weightedAdaptive, weightedPlane), supportCsv: supportCsv); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-hybrid", var hybridFirstPass, var hybridAdaptive, var hybridPlane, var hybridOutput])
{
    try { StonexSlamChecks.RefineSavedCourse(null, hybridFirstPass, hybridOutput, hybridInput: (hybridAdaptive, hybridPlane)); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-adaptive-course", var raw, var firstPass, var gravity, var anchored, var adaptiveOutput])
{
    try { StonexSlamChecks.RefineSavedCourse(raw, firstPass, adaptiveOutput, (gravity, anchored)); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-refine-course", var courseSurvey, var courseReplay, var courseOutput])
{
    try { StonexSlamChecks.RefineSavedCourse(courseSurvey, courseReplay, courseOutput); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-control", var controlTrajectory, var controlStationary, var controlTargets, var controlOutput, var controlExclude, var controlWalk])
{
    try { StonexSlamChecks.AdjustSavedControl(controlTrajectory, controlStationary, controlTargets, controlOutput, controlExclude, controlWalk); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-export-head", var headSurvey, var headOutput, var headStart, var headDuration])
{
    try { StonexScanExport.ExportHead(headSurvey, headOutput, headStart, headDuration); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-calibrate", ..])
{
    if (args.Length is not (3 or 4))
    {
        Console.Error.WriteLine("--stonex-calibrate <survey> <new.json> [stationary start seconds]");
        return 2;
    }
    try
    {
        Console.WriteLine(StonexRotorCalibration.Save(args[1], args[2], args.Length == 4 ?
            double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : null));
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-info", var infoDirectory])
{
    try { Console.WriteLine(StonexPointCloudProject.DescribeRawFiles(infoDirectory)); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-color", ..])
{
    bool baseline = args is [_, _, _, _, _, _, "--baseline"];
    bool previousFusion = args is [_, _, _, _, _, _, "--previous-fusion"];
    bool lensStudy = args is [_, _, _, _, _, _, "--lens-study", _];
    if (args.Length != 6 && !baseline && !previousFusion && !lensStudy)
    {
        Console.Error.WriteLine("--stonex-color <survey> <trajectory.csv> <new.ply> <start seconds> <duration seconds> [--baseline|--previous-fusion|--lens-study <lenses.json>]");
        return 2;
    }
    try
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        double start = double.Parse(args[4], culture), duration = double.Parse(args[5], culture);
        Console.WriteLine(lensStudy
            ? StonexVideoColorizer.Trial(args[1], args[2], args[3], start, duration,
                System.Text.Json.JsonSerializer.Deserialize<double[][]>(File.ReadAllText(args[7])) ?? [])
            : StonexVideoColorizer.Run(args[1], args[2], args[3], start, duration, baseline: baseline, previousFusion: previousFusion));
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-export-returns", ..])
{
    if (args.Length != 4 && args.Length != 6)
    {
        Console.Error.WriteLine("--stonex-export-returns <survey> <output> <duration seconds> [<start seconds> <Calibrated|FactoryYaml>]");
        return 2;
    }
    try
    {
        StonexScanExport.Run(args[1], args[2], args[3], "1", factoryReturns: true,
            start: args.Length == 6 ? args[4] : "0", mode: args.Length == 6 ? args[5] : "Calibrated");
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-export-scans" or "--stonex-export-imu" or "--stonex-export-raw-imu", ..])
{
    bool imu = args[0] != "--stonex-export-scans";
    if (args.Length != (imu ? 3 : 5))
    {
        Console.Error.WriteLine(imu ? $"{args[0]} <survey> <output.imu>" :
            "--stonex-export-scans <survey> <output.bin> <duration seconds, 0 = full> <packet stride>");
        return 2;
    }
    try
    {
        if (imu) StonexScanExport.ExportImu(args[1], args[2], rawAxes: args[0] == "--stonex-export-raw-imu");
        else StonexScanExport.Run(args[1], args[2], args[3], args[4]);
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-submap-study", ..])
{
    if (args.Length is < 5 or > 6 || args.Length == 6 && args[5] is not ("5" or "10"))
    {
        Console.Error.WriteLine("--stonex-submap-study <survey> <trajectory.csv> <start seconds> <duration seconds> [5|10]");
        return 2;
    }
    int stride = args.Length == 6 && args[5] == "5" ? 5 : 10;
    try { StonexSubmapStudy.Run(args[1], args[2], args[3], args[4], stride, Console.Out); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--stonex-replay" or "--stonex-attitude-diagnostic" or "--stonex-bias-diagnostic", ..])
{
    var (count, extra) = args[0] switch
    {
        "--stonex-attitude-diagnostic" => (7, " <orientation CSV>"),
        "--stonex-bias-diagnostic" => (8, " <earlier start seconds> <earlier duration seconds>"),
        _ => (6, "")
    };
    bool traceRotations = args is ["--stonex-replay", _, _, _, _, _, "--trace-rotations"];
    if (args.Length != count && !traceRotations)
    {
        string modes = args[0] == "--stonex-replay"
            ? string.Join("|", StonexSlamMode.All.Select(m => m.Name)) +
              "|GyroAttitude|GyroBiasFilter|GyroSmoothed|GyroSmoothedGnss|GOpost|GOpostSlow|GOpostFast|GOpostPlane|VehicleTurnPlane|VehicleTurnLevel|VehicleTurnDense|VehicleTurnDenseHalf|VehicleTurnGravity|DenseVehicle|DenseReverseVehicle|DenseVehicleFixedMotion"
            : "Calibrated|Timed";
        string traceOption = args[0] == "--stonex-replay" ? " [--trace-rotations (VehicleTurn modes)]" : "";
        Console.Error.WriteLine($"{args[0]} <survey> <output> <start seconds> <duration seconds> <{modes}>{extra}{traceOption}");
        return 2;
    }
    try
    {
        StonexSlamChecks.Replay(args[1], args[2], args[3], args[4], args[5],
            orientationFile: count == 7 ? args[6] : null, warmup: count == 8 ? (args[6], args[7]) : null,
            traceRotations: traceRotations);
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
}

if (args is ["--ground-reference", var referenceGround, var referenceOther, var referenceOutput])
{
    try { GroundReferenceBenchmark.Run(referenceGround, referenceOther, referenceOutput); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error); return 1; }
}

if (args is ["--write-native-fixture", var fixtureDirectory])
{
    NativeWorkflowFixture.Write(fixtureDirectory); return 0;
}

if (args is ["--benchmark"]) { PerformanceChecks.Benchmark(); return 0; }

if (args is ["--metal-gpu"])
{
#if ENABLE_SHARPMETAL
    if (!OperatingSystem.IsMacOS()) { Console.Error.WriteLine("Metal GPU checks require macOS."); return 2; }
    try { MetalGpuChecks.Run(); return 0; }
    catch (Exception error) { Console.Error.WriteLine(error); return 1; }
#else
    Console.Error.WriteLine("This build has no Metal backend."); return 2;
#endif
}

if (args.Length == 2 && args[0] == "--write-inventory")
{
    var inventoryRuntime = new CommandRuntime(new object(), new ViewerCommands());
    File.WriteAllText(args[1], CommandInventory.Markdown(inventoryRuntime.Commands));
    Console.WriteLine($"Wrote {inventoryRuntime.Commands.Count} commands to {args[1]}.");
    return 0;
}

int failures = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "  ok  " : "FAIL  ")}{name}{(ok || detail.Length == 0 ? "" : "  -> " + detail)}");
    if (!ok) failures++;
}

DataIntegrityChecks.Run(Check);

// ---------- PLY import: coordinates, attributes, format parity and truncation ----------
{
    string asciiPath = Path.Combine(Path.GetTempPath(), $"cloudscope-{Guid.NewGuid():N}.ply");
    string binaryPath = Path.Combine(Path.GetTempPath(), $"cloudscope-{Guid.NewGuid():N}.ply");
    const string header = "ply\nformat {0} 1.0\nelement vertex 2\nproperty double x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\nproperty uchar blue\nproperty uchar classification\nend_header\n";
    try
    {
        File.WriteAllText(asciiPath, string.Format(header, "ascii") +
            "1000 2 3 255 0 0 2\n1002 4 5 0 128 255 6\n");
        using (var stream = File.Create(binaryPath))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(System.Text.Encoding.ASCII.GetBytes(string.Format(header, "binary_little_endian")));
            writer.Write(1000d); writer.Write(2f); writer.Write(3f);
            writer.Write((byte)255); writer.Write((byte)0); writer.Write((byte)0); writer.Write((byte)2);
            writer.Write(1002d); writer.Write(4f); writer.Write(5f);
            writer.Write((byte)0); writer.Write((byte)128); writer.Write((byte)255); writer.Write((byte)6);
        }
        foreach (string path in new[] { asciiPath, binaryPath })
        {
            LoadedPointCloud cloud = PlyPointCloudLoader.Load(path);
            Check($"PLY {Path.GetFileName(path)} coordinates and attributes",
                cloud.LoadedCount == 2 && cloud.HasColor &&
                cloud.Points[0].X == -1f && cloud.Points[1].X == 1f &&
                cloud.Points[0].R == 1f && cloud.Points[1].B == 1f &&
                cloud.Attributes.Class.SequenceEqual(new byte[] { 2, 6 }));
            Check($"PLY {Path.GetFileName(path)} point limit", PlyPointCloudLoader.Load(path, 1).LoadedCount == 1);
        }
    }
    catch (Exception ex) { Check("PLY import", false, ex.ToString()); }
    finally { File.Delete(asciiPath); File.Delete(binaryPath); }
}

// ---------- XYZ import: delimiters, optional attributes and strict malformed-row handling ----------
{
    string path = Path.Combine(Path.GetTempPath(), $"cloudscope-{Guid.NewGuid():N}.xyz");
    try
    {
        File.WriteAllText(path, "# scan\nX,Y,Z,I,R,G,B\n1000,2,3,128,255,0,0\n1002,4,5,255,0,128,255\n");
        LoadedPointCloud cloud = XyzPointCloudLoader.Load(path);
        Check("XYZ coordinates, RGB and intensity",
            cloud.LoadedCount == 2 && cloud.HasColor &&
            cloud.Points[0].X == -1f && cloud.Points[1].X == 1f &&
            cloud.Points[0].R == 1f && cloud.Points[1].B == 1f &&
            cloud.Attributes.Intensity[0] == 32896 && cloud.Attributes.Intensity[1] == 65535);
        Check("XYZ point limit", XyzPointCloudLoader.Load(path, 1).LoadedCount == 1);
        File.WriteAllText(path, "0 0 0\n1 bad 1\n");
        bool rejected = false;
        try { XyzPointCloudLoader.Load(path); }
        catch (InvalidDataException) { rejected = true; }
        Check("XYZ rejects malformed numeric rows", rejected);
    }
    catch (Exception ex) { Check("XYZ import", false, ex.ToString()); }
    finally { File.Delete(path); }
}

// ---------- PTS import: count header and signed scanner intensity ----------
{
    string path = Path.Combine(Path.GetTempPath(), $"cloudscope-{Guid.NewGuid():N}.pts");
    try
    {
        File.WriteAllText(path, "2\n1000 2 3 -2048 255 0 0\n1002 4 5 2047 0 0 255\n");
        LoadedPointCloud cloud = PtsPointCloudLoader.Load(path);
        Check("PTS count, coordinates, RGB and signed intensity",
            cloud.LoadedCount == 2 && cloud.HasColor && cloud.Points[0].X == -1 &&
            cloud.Points[1].Z == 1 && cloud.Points[0].R == 1 && cloud.Points[1].B == 1 &&
            cloud.Attributes.Intensity.SequenceEqual(new ushort[] { 0, 65535 }));
        Check("PTS point limit", PtsPointCloudLoader.Load(path, 1).LoadedCount == 1);
        File.WriteAllText(path, "0 0 0\n1 1 1\n");
        Check("PTS without count or attributes", !PtsPointCloudLoader.Load(path).HasColor);
        File.WriteAllText(path, "3\n0 0 0\n1 1 1\n");
        bool rejected = false;
        try { PtsPointCloudLoader.Load(path); }
        catch (InvalidDataException) { rejected = true; }
        Check("PTS rejects truncated declared point count", rejected);
    }
    catch (Exception ex) { Check("PTS import", false, ex.ToString()); }
    finally { File.Delete(path); }
}

EditingReviewChecks.Run(Check);

// ---------- Thinning preserves source identity and composes with attribute filters ----------
{
    var points = Enumerable.Range(0, 100).Select(i => new PointData { X = i, R = i / 100f }).ToArray();
    var attributes = new PointCloudAttributes(
        Enumerable.Range(0, 100).Select(i => (byte)(i % 2)).ToArray(),
        new ushort[100], new byte[100], new double[100], 0, 0);
    var dataset = new PointCloudDataset(points, 100, 50, true, 1, attributes);
    dataset.SetThinning(25);
    int[] sample = dataset.ViewToSource!.ToArray();
    Check("THIN keeps exact sample count and source identity", sample.Length == 25 &&
        sample.Distinct().Count() == 25 && dataset.SourcePoints.Length == 100 &&
        dataset.ViewPoints.Select(p => (int)p.X).SequenceEqual(sample));
    dataset.SetThinning(25);
    Check("THIN is repeatable", dataset.ViewToSource!.SequenceEqual(sample));
    dataset.ApplyFilter(new ClassFilter([1]));
    Check("THIN composes with class filter", dataset.VisibleCount == 12 &&
        dataset.ViewToSource!.All(i => attributes.Class[i] == 1));
    int[] filteredSample = dataset.ViewToSource!.ToArray();
    dataset.SetColorSource(ColorSource.Class);
    Check("THIN color changes preserve point mapping", dataset.ViewToSource!.SequenceEqual(filteredSample));
    dataset.SetThinning(100);
    Check("THIN 100 restores filtered density", dataset.VisibleCount == 50);
    dataset.ApplyFilter(null);
    Check("THIN and FILTER clear restore full source", dataset.VisibleCount == 100 && dataset.ViewToSource == null);
}

RenderingReviewChecks.Run(Check);

// ---------- 1. Registration of the real command set ----------
await ExchangeChecks.Run(Check);
StonexChecks.Run(Check);
StonexDeviceChecks.Run(Check);
StonexSlamChecks.Run(Check);
Action<Action<string, bool, string>>[] suites =
[
    PerformanceChecks.Run, SurveyChecks.Run, OwnershipChecks.Run, ConsolidationChecks.Run,
    ProjectChecks.Run, EngineeringChecks.Run, AlgorithmQualityChecks.Run, ProcessingChecks.Run,
    FrameResourceChecks.Run, StreamingChecks.Run, PersistenceChecks.Run, LasChecks.Run, LazChecks.Run,
    ImportCancellationChecks.Run, ReviewChecks.Run, NativeInteractionChecks.Run, ViewerWorkflowChecks.Run
];
foreach (var run in suites)
{
    try { run(Check); }
    catch (Exception ex) { Check(run.Method.DeclaringType!.Name, false, ex.ToString()); }
}
try { await BackgroundOperationChecks.Run(Check); }
catch (Exception ex) { Check(nameof(BackgroundOperationChecks), false, ex.ToString()); }
try
{
    var runtime = new CommandRuntime(new object(), new ViewerCommands());
    var commands = runtime.Commands;
    Check("ViewerCommands registers", commands.Count > 0, "");
    Console.WriteLine($"       {commands.Count} commands, {runtime.KnownCommandNames.Count} names incl. aliases");

    Check("every command has a summary", commands.All(c => c.Summary.Length > 0));
    Check("every command has a syntax", commands.All(c => c.Syntax.Length > 0),
        string.Join(",", commands.Where(c => c.Syntax.Length == 0).Select(c => c.GlobalName)));
    Check("command names use the English command alphabet",
        commands.All(c => c.GlobalName.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_') &&
                          c.Aliases.All(a => a == "?" || a.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_'))));
    Check("command metadata is ASCII English-facing text",
        commands.All(c => c.Summary.All(char.IsAscii) && c.Syntax.All(char.IsAscii)));
    string inventory = CommandInventory.Describe(commands);
    Check("COMMANDS inventory contains every registered command",
        commands.All(c => inventory.Contains(c.GlobalName, StringComparison.Ordinal) &&
                          inventory.Contains(c.UsageLine, StringComparison.Ordinal)));

    // A command has one canonical name and may expose short, intentional aliases. Do not let
    // aliases turn into a second command surface: the runtime rejects collisions at startup,
    // while these checks make the catalogue's invariant explicit in the CI report.
    var allNames = commands
        .SelectMany(command => new[] { command.GlobalName }.Concat(command.Aliases)
            .Select(name => (Name: name, Command: command.GlobalName)))
        .ToArray();
    var duplicateNames = allNames
        .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
        .Where(group => group.Count() > 1)
        .Select(group => group.Key)
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToArray();
    Check("command names and aliases are unique", duplicateNames.Length == 0,
        string.Join(", ", duplicateNames));

    var duplicateHandlers = commands
        .Where(command => command.Implementation != null)
        .GroupBy(command => command.Implementation)
        .Where(group => group.Count() > 1)
        .Select(group => string.Join("/", group.Select(command => command.GlobalName)))
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToArray();
    Check("each command has one implementation", duplicateHandlers.Length == 0,
        string.Join(", ", duplicateHandlers));

    var redundantAliases = commands
        .Where(command => command.Aliases.Any(alias =>
            alias.Equals(command.GlobalName, StringComparison.OrdinalIgnoreCase)))
        .Select(command => command.GlobalName)
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToArray();
    Check("aliases do not repeat their command name", redundantAliases.Length == 0,
        string.Join(", ", redundantAliases));

    foreach (var group in commands.GroupBy(c => c.Group).OrderBy(g => g.Key))
        Console.WriteLine($"       {group.Key,-9} {string.Join(" ", group.Select(c => c.GlobalName).OrderBy(n => n))}");

    // Menu coverage: every menu command must resolve in the table, with valid keywords.
    int menuChecked = 0, menuBad = 0;
    void WalkMenu(IReadOnlyList<CommandMenuEntry> items)
    {
        foreach (CommandMenuEntry entry in items)
        {
            if (entry.IsSubmenu) { WalkMenu(entry.Items); continue; }
            if (entry.IsSeparator || entry.Command.Length == 0) continue;

            menuChecked++;
            string name = CommandText.FirstWord(entry.Command);
            if (!runtime.IsKnownCommand(name))
            {
                Console.WriteLine($"       menu '{entry.Header}' -> unknown command {name}");
                menuBad++;
            }
        }
    }
    WalkMenu(CommandMenu.Build());
    Check($"menu commands resolve ({menuChecked} entries)", menuBad == 0);

    // Ribbon coverage: every button is a command string the runtime knows.
    var ribbonButtons = CommandRibbon.Build()
        .SelectMany(tab => tab.Panels)
        .SelectMany(panel => panel.Buttons)
        .ToArray();
    string[] badRibbon = ribbonButtons
        .Where(button => !runtime.IsKnownCommand(CommandText.FirstWord(button.Command)))
        .Select(button => $"{button.Caption} -> {button.Command}")
        .ToArray();
    Check($"ribbon commands resolve ({ribbonButtons.Length} buttons)", badRibbon.Length == 0,
        string.Join(", ", badRibbon));
    Check("ribbon buttons name an icon", ribbonButtons.All(button => button.Icon.Length > 0));

    // Every command is reachable from the UI as well as the command line: the menu or the
    // ribbon names it. A command only a typist can find is a finding, not a feature.
    var uiCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    void CollectMenu(IReadOnlyList<CommandMenuEntry> items)
    {
        foreach (CommandMenuEntry entry in items)
        {
            if (entry.IsSubmenu) CollectMenu(entry.Items);
            else if (entry.Command.Length > 0) uiCommands.Add(CommandText.FirstWord(entry.Command));
        }
    }
    CollectMenu(CommandMenu.Build());
    foreach (RibbonButton button in ribbonButtons)
        uiCommands.Add(CommandText.FirstWord(button.Command));

    string[] unreachable = commands
        .Select(command => command.GlobalName)
        .Where(name => !uiCommands.Contains(name))
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToArray();
    Check($"every command is reachable from the menu or ribbon ({commands.Count} commands)",
        unreachable.Length == 0, string.Join(", ", unreachable));
}
catch (Exception ex)
{
    Check("ViewerCommands registers", false, ex.Message);
}

// ---------- 1b. Coverage of the viewer API ----------
{
    var runtime = new CommandRuntime(new object(), new ViewerCommands());
    var report = CommandCoverage.Analyse(runtime.Commands, typeof(CloudScope.ViewerController));
    Console.WriteLine();
    Console.WriteLine(report.Describe());
    Check("every viewer capability has a command", report.Unreached.Count == 0, string.Join(", ", report.Unreached));
    Console.WriteLine();
}

ViewerDocumentChecks.Run(Check);

// ---------- 2. Runtime mechanics, against a command class built for it ----------
var log = new List<string>();
var probeRuntime = new CommandRuntime(log, new ProbeCommands());

CommandResult Run(string input) => probeRuntime.Execute(input);

// one-shot
log.Clear();
var r = Run("PING");
Check("one-shot command ends", r.Status == CommandStatus.Ended && r.Message == "pong", r.Message);

// prompt then answer
log.Clear();
r = Run("GREET");
Check("prompts when no argument", r.Status == CommandStatus.Prompting && r.Prompt.StartsWith("Enter name"), r.Prompt);
r = Run("Anna");
Check("answer completes command", r.Status == CommandStatus.Ended && r.Message == "Hello Anna", r.Message);

// argument on the command line skips the prompt
r = Run("GREET Bela");
Check("inline argument skips prompt", r.Status == CommandStatus.Ended && r.Message == "Hello Bela", r.Message);

// multiple tokens satisfy successive prompts (script-style)
r = Run("ADD 2 3");
Check("two tokens answer two prompts", r.Status == CommandStatus.Ended && r.Message == "5", r.Message);

// keyword resolution and abbreviation
r = Run("SHAPE B");
Check("keyword abbreviation resolves", r.Message == "BOX", r.Message);
r = Run("SHAPE Sphere");
Check("full keyword resolves", r.Message == "SPHERE", r.Message);
r = Run("SHAPE");
Check("keyword prompt appears", r.Status == CommandStatus.Prompting);
r = Run("");
Check("Enter takes the default keyword", r.Message == "BOX", r.Message);

// invalid keyword re-asks instead of failing
r = Run("SHAPE zzz");
Check("invalid keyword re-asks", r.Status == CommandStatus.Prompting && r.Message.Contains("Invalid option"), r.Message);
probeRuntime.CancelActive();

// cancellation runs the command's finally block
log.Clear();
r = Run("HOLD");
Check("HOLD suspends", r.Status == CommandStatus.Prompting);
r = Run("ESC");
Check("Escape cancels", r.Status == CommandStatus.Cancelled);
Check("cancel unwinds the command body", log.Contains("cleanup"), string.Join(",", log));

// a keyword at an active prompt beats a command name (the "Z at a filter prompt" case)
log.Clear();
Run("SHAPE");
r = Run("PING");
Check("command name at keyword prompt switches command", r.Message == "pong", r.Message);

// free-form prompts keep text as data, not as a command
Run("GREET");
r = Run("PING");
Check("value prompt keeps text as data", r.Message == "Hello PING", r.Message);

// numbers and ranges
r = Run("LIMIT 500");
Check("range rejects out-of-range", r.Status == CommandStatus.Prompting && r.Message.Contains("between"), r.Message);
r = Run("42");
Check("range accepts valid value", r.Message == "42", r.Message);

// point prompts, answered by a pick
r = Run("PICK");
Check("point prompt waits", r.Status == CommandStatus.Prompting && probeRuntime.AwaitsPoint);
r = probeRuntime.SupplyPoint(new Vector3(1, 2, 3), 10, 20);
Check("viewport pick answers point prompt", r.Message == "1,2,3", r.Message);
r = Run("PICK 4,5,6");
Check("typed point answers point prompt", r.Message == "4,5,6", r.Message);
foreach (string invalid in new[] { "1,,3", "NaN,0", "@1e300<30" })
    Check($"Rejects invalid coordinates {invalid}",
        !PromptPointStep.TryParsePoint(invalid, Vector3.Zero, 0, out _));
r = Run("DIRECTIONPOINT 1e300");
Check("Rejects an overflowing directional point", r.Status == CommandStatus.Prompting, r.Message);
probeRuntime.CancelActive();

Check("relative Cartesian point uses its base point",
    PromptPointStep.TryParsePoint("@2,-3,4", new Vector3(10, 20, 30), 30, out Vector3 relativePoint)
    && relativePoint == new Vector3(12, 17, 34), relativePoint.ToString());
Check("relative two-coordinate point preserves base elevation",
    PromptPointStep.TryParsePoint("@2,-3", new Vector3(10, 20, 30), 30, out Vector3 relative2d)
    && relative2d == new Vector3(12, 17, 30), relative2d.ToString());
Check("absolute two-coordinate point uses prompt plane elevation",
    PromptPointStep.TryParsePoint("2,3", new Vector3(10, 20, 30), 7, out Vector3 planarPoint)
    && planarPoint == new Vector3(2, 3, 7), planarPoint.ToString());
Check("relative polar point resolves distance and angle",
    PromptPointStep.TryParsePoint("@10<90", Vector3.Zero, 0, out Vector3 polarPoint)
    && MathF.Abs(polarPoint.X) < 1e-4f && MathF.Abs(polarPoint.Y - 10f) < 1e-4f,
    polarPoint.ToString());

// distances may be typed or measured by the same viewport-pick path
r = Run("DIST");
Check("distance-or-point prompt waits", r.Status == CommandStatus.Prompting && probeRuntime.AwaitsPoint);
r = probeRuntime.SupplyPoint(new Vector3(3, 4, 0), 30, 40);
Check("viewport pick measures distance", r.Message == "5", r.Message);
r = Run("DIST 7.5");
Check("visual distance still accepts typing", r.Message == "7.5", r.Message);

r = Run("DIRECTIONPOINT");
Check("directional point prompt waits", r.Status == CommandStatus.Prompting && probeRuntime.AwaitsPoint);
r = Run("12.5");
Check("typed distance resolves along inferred direction",
    r.Status == CommandStatus.Ended && r.Message == "12.5,0,0", r.Message);

// transparent command inside a suspended one
log.Clear();
Run("GREET");
r = Run("PEEK");
Check("bare name at a value prompt stays data", r.Message == "Hello PEEK", r.Message);
Run("GREET");
r = Run("'PEEK");
Check("apostrophe runs a transparent command mid-command", r.Message == "peeked", r.Message);
r = Run("'GREET");
Check("apostrophe refuses a non-transparent command", r.Message.Contains("cannot be used transparently"), r.Message);
r = Run("Cili");
Check("interrupted command resumes", r.Message == "Hello Cili", r.Message);

// repeat with Enter
Run("PING");
r = Run("");
Check("Enter repeats the last command", r.Message == "pong", r.Message);

// deferred lines (what SCRIPT is built on)
r = Run("BATCH");
Check("deferred lines run after the command", r.Message.Contains("pong"), r.Message);

// unknown command
r = Run("NOSUCHCOMMAND");
Check("unknown command reports", r.Message.Contains("Unknown command"), r.Message);

// Scope is not merely documentation: a host policy rejects a Document command before its
// coroutine starts, and the same command becomes available when a document opens.
var documentClosed = new CommandRuntime(
    log,
    [new ProbeCommands()],
    command => CommandScopePolicy.ExplainUnavailable(command, viewerAvailable: true, documentAvailable: false));
r = documentClosed.Execute("DOCONLY");
Check("document scope blocks commands without a cloud",
    r.Status == CommandStatus.Failed && r.Message.Contains("requires an open point cloud"), r.Message);
var documentOpen = new CommandRuntime(
    log,
    [new ProbeCommands()],
    command => CommandScopePolicy.ExplainUnavailable(command, viewerAvailable: true, documentAvailable: true));
r = documentOpen.Execute("DOCONLY");
Check("document scope permits commands with a cloud", r.Message == "document command", r.Message);

// The camera contract is shared by command-line ZOOM/PAN and the mouse.  Preserve an exact
// world-space anchor through both operations in parallel and perspective projection; this is
// the regression boundary that prevents pixel drift between the two code paths.
foreach (bool perspective in new[] { false, true })
{
    var camera = new OrbitCamera();
    camera.SetViewportSize(1280, 720);
    camera.SetDepthPicker(new ConstantDepthPicker(0.5f));
    camera.FitToCloud(100f);
    if (!perspective)
        camera.SetOrthographicStandardView("TOP", 100f);

    const int fromX = 317, fromY = 241, toX = 861, toY = 509;
    Vector3 zoomAnchor = camera.ScreenToWorldPoint(fromX, fromY).point;
    camera.PickDepthWindow(fromX, fromY, 21);
    camera.Zoom(fromX, fromY, 1.75f);
    var (zoomX, zoomY, zoomBehind) = camera.WorldToScreen(zoomAnchor);
    Check($"{(perspective ? "perspective" : "parallel")} zoom keeps cursor anchor",
        !zoomBehind && MathF.Abs(zoomX - fromX) < 0.02f && MathF.Abs(zoomY - fromY) < 0.02f,
        $"projected {zoomX:0.###},{zoomY:0.###}");

    Vector3 panAnchor = camera.ScreenToWorldPoint(fromX, fromY).point;
    camera.PickDepthWindow(fromX, fromY, 21);
    camera.Pan(fromX, fromY, toX, toY);
    var (panX, panY, panBehind) = camera.WorldToScreen(panAnchor);
    Check($"{(perspective ? "perspective" : "parallel")} pan keeps drag anchor",
        !panBehind && MathF.Abs(panX - toX) < 0.02f && MathF.Abs(panY - toY) < 0.02f,
        $"projected {panX:0.###},{panY:0.###}");

    Vector3 centerAnchor = camera.ScreenToWorldPoint(fromX, fromY).point;
    Check($"{(perspective ? "perspective" : "parallel")} zoom center accepts positive height",
        camera.ZoomCenter(fromX, fromY, 50f));
    var (centerX, centerY, centerBehind) = camera.WorldToScreen(centerAnchor);
    Check($"{(perspective ? "perspective" : "parallel")} zoom center recentres anchor",
        !centerBehind && MathF.Abs(centerX - 640f) < 0.02f && MathF.Abs(centerY - 360f) < 0.02f,
        $"projected {centerX:0.###},{centerY:0.###}");
}

// ---------- 2b. Prompt layout the shells draw ----------
{
    var options = new PromptOptions("Select shape [Box/CYlinder/Sphere] <Box>:",
        new Keyword("BOX", "Box"), new Keyword("CYLINDER", "CYlinder"), new Keyword("SPHERE", "Sphere"))
    { DefaultKeyword = "BOX" };

    IReadOnlyList<PromptSegment> laid = PromptLayout.Split(options.Message, options);
    Check("prompt layout keeps its text", string.Concat(laid.Select(x => x.Text)) == options.Message,
        string.Concat(laid.Select(x => x.Text)));
    Check("prompt layout finds every keyword",
        laid.Count(x => x.Kind == PromptSegmentKind.Keyword) == 3);
    Check("prompt layout marks the default",
        laid.Single(x => x.IsDefault).Keyword?.GlobalName == "BOX");
    Check("prompt layout leaves a keywordless prompt alone",
        PromptLayout.Split("Specify point:", null) is [{ Kind: PromptSegmentKind.Text, Text: "Specify point:" }]);
    Check("prompt layout appends keywords a message did not list",
        PromptLayout.Split("Answer:", options).Count(x => x.Kind == PromptSegmentKind.Keyword) == 3);

    // Notation that is not a keyword must stay text, or clicking "<0-9>" would submit it.
    var ranged = new PromptOptions("Set level [All/1-9]:", new Keyword("ALL", "All"));
    Check("prompt layout leaves unknown bracket words as text",
        PromptLayout.Split(ranged.Message, ranged).Count(x => x.Kind == PromptSegmentKind.Keyword) == 1);
}

// ---------- 2c. Autocomplete ----------
{
    var vars = new SystemVariableTable();
    double pdsize = 2;
    vars.RegisterReal("PTMAX", "per-frame point budget", () => pdsize, v => pdsize = v, 0.5, 20);
    string[] names = ["ZOOM", "SETVAR", "PAN", "POINTSIZE"];

    var hits = CommandCompletionSource.Complete("z", null, names, null, variables: vars.All);
    Check("completion prefers a prefix match", hits[0].Insert == "ZOOM", hits[0].Insert);

    hits = CommandCompletionSource.Complete("ptmax", null, names, null, variables: vars.All);
    Check("completion offers a variable as SETVAR",
        hits.Any(h => h.Kind == CompletionKind.Variable && h.Insert == "SETVAR PTMAX"),
        string.Join(",", hits.Select(h => h.Insert)));

    hits = CommandCompletionSource.Complete("SETVAR pt", null, names, null, variables: vars.All);
    Check("completion completes a variable name as an argument",
        hits.Count == 1 && hits[0].Insert == "SETVAR PTMAX",
        string.Join(",", hits.Select(h => h.Insert)));

    // Two commands match "p" equally well; the one just run comes first.
    hits = CommandCompletionSource.Complete("p", null, names, null, recentCommands: ["POINTSIZE"]);
    Check("completion puts a recently run command first", hits[0].Insert == "POINTSIZE", hits[0].Insert);
    hits = CommandCompletionSource.Complete("p", null, names, null, recentCommands: ["PAN"]);
    Check("completion recency does not outrank a better match", hits[0].Insert == "PAN", hits[0].Insert);
}

// ---------- 3. System variables ----------
var table = new SystemVariableTable();
double size = 2;
table.RegisterReal("PDSIZE", "point size", () => size, v => size = v, 0.5, 20);
table.RegisterInt("READONLY", "read only", () => 7);
Check("variable writes through", table.Write("PDSIZE", "5").Contains("5") && Math.Abs(size - 5) < 1e-9);
Check("variable rejects out-of-range", table.Write("PDSIZE", "999").Contains("between"));
Check("read-only variable refuses", table.Write("READONLY", "1").Contains("read-only"));
Check("unknown variable reports", table.Read("NOPE").Contains("Unknown"));

// ---------- 4. Undo ----------
var history = new UndoManager();
int value = 0;
history.BeginMark("A"); history.Record(new DelegateUndoAction("inc", () => value--, () => value++)); value++; history.Commit();
history.BeginMark("B"); history.Record(new DelegateUndoAction("inc", () => value--, () => value++)); value++; history.Commit();
Check("undo depth counts commands", history.Depth == 2, history.Depth.ToString());
history.Undo();
Check("undo reverses one command", value == 1, value.ToString());
history.Redo();
Check("redo reapplies", value == 2, value.ToString());
history.Undo(2);
Check("undo takes a count", value == 0, value.ToString());
history.BeginMark("C"); history.Record(new DelegateUndoAction("inc", () => value--, () => value++)); value++;
history.Rollback();
Check("rollback reverses a cancelled command", value == 0, value.ToString());

// ---------- 5. Cross-section geometry and orthographic camera ----------
var section = new SectionDefinition(1, "XS1", new Vector3(0f, 0f, 2f), new Vector3(10f, 0f, 4f), 2f);
SectionClip clip = section.ToClip();
Check("section keeps a point in the slab", clip.Contains(new Vector3(5f, 0.9f, 100f)));
Check("section rejects width overflow", !clip.Contains(new Vector3(5f, 1.1f, 3f)));
Check("section rejects length overflow", !clip.Contains(new Vector3(10.1f, 0f, 3f)));
Check("section intersects a crossing cell", clip.IntersectsAabb(new Vector3(4f, 0.5f, -10f), new Vector3(6f, 2f, 10f)));
Check("section rejects a remote cell", !clip.IntersectsAabb(new Vector3(20f, 20f, -10f), new Vector3(21f, 21f, 10f)));

var sectionCamera = new CloudScope.OrbitCamera();
sectionCamera.SetOrthographicSectionView(section.Start, section.End, flipped: false, cloudRadius: 50f);
Check("section camera is orthographic", !sectionCamera.IsPerspective);
Check("section camera keeps Z vertical", Vector3.Dot(sectionCamera.CameraUp, Vector3.UnitZ) > 0.999f);
Check("section camera follows baseline", Vector3.Dot(sectionCamera.CameraRight, Vector3.UnitX) > 0.999f);

var sectionGrips = new CrossSectionGripTarget(section);
Check("section exposes six standard grips", sectionGrips.Grips.Count == 6);
Check("section endpoint grips follow baseline",
    sectionGrips.GetGrip(CrossSectionGripTarget.StartGrip).Position == section.Start
    && sectionGrips.GetGrip(CrossSectionGripTarget.EndGrip).Position == section.End);
Check("section width grips are symmetric",
    Vector3.Distance(
        sectionGrips.GetGrip(CrossSectionGripTarget.PositiveWidthGrip).Position,
        sectionGrips.GetGrip(CrossSectionGripTarget.NegativeWidthGrip).Position) is > 1.999f and < 2.001f);
Check("section grip kinds describe their behavior",
    sectionGrips.GetGrip(CrossSectionGripTarget.CenterGrip).Kind == GripKind.Center
    && sectionGrips.GetGrip(CrossSectionGripTarget.DirectionGrip).Kind == GripKind.Direction);
Check("section contributes endpoint and midpoint snaps",
    sectionGrips.SnapPoints.Count == 3
    && sectionGrips.SnapPoints.Count(point => point.Kind == ObjectSnapKind.Endpoint) == 2
    && sectionGrips.SnapPoints.Any(point => point.Kind == ObjectSnapKind.Midpoint));

var polyline = new Polyline3D(1, "PL1",
    [new Vector3(0f, 0f, 0f), new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 5f)]);
var polylineGrips = new PolylineGripTarget(polyline);
Check("open polyline exposes vertex and midpoint grips", polylineGrips.Grips.Count == 5);
Check("polyline contributes endpoint and midpoint snaps",
    polylineGrips.SnapPoints.Count == 5
    && polylineGrips.SnapPoints.Count(point => point.Kind == ObjectSnapKind.Midpoint) == 2);
var selfSnapSource = new FilteredObjectSnapSource(polylineGrips, excludedSourceIndex: 0);
Check("active endpoint exclusion keeps the other grips snappable",
    selfSnapSource.SnapPoints.All(point => point.SourceIndex != 0)
    && selfSnapSource.SnapPoints.Any(point => point.SourceIndex == 1));

var dragCamera = new CloudScope.OrbitCamera();
dragCamera.SetViewportSize(800, 600);
dragCamera.SetOrthographicSectionView(Vector3.Zero, Vector3.UnitX, flipped: false, cloudRadius: 50f);
var (vertexX, vertexY, _) = dragCamera.WorldToScreen(polyline.Vertices[0]);
polylineGrips.BeginHandleDrag(0, (int)vertexX, (int)vertexY, dragCamera);
polylineGrips.UpdateHandleDragTo(new Vector3(2f, 3f, 4f));
polylineGrips.EndHandleDrag();
Check("polyline vertex grip accepts an exact snapped point",
    polylineGrips.Polyline.Vertices[0] == new Vector3(2f, 3f, 4f));

var snapEngine = new ObjectSnapEngine();
var endpoint = polylineGrips.Polyline.Vertices[0];
var (endpointX, endpointY, endpointBehind) = dragCamera.WorldToScreen(endpoint);
ObjectSnapResult endpointSnap = snapEngine.Resolve(Vector3.Zero,
    (int)endpointX, (int)endpointY, dragCamera, [polylineGrips], null);
Check("object snap resolves a polyline grip", !endpointBehind
    && endpointSnap.Kind == ObjectSnapKind.Endpoint
    && endpointSnap.Position == endpoint);
var otherEndpoint = polylineGrips.Polyline.Vertices[1];
var (otherX, otherY, otherBehind) = dragCamera.WorldToScreen(otherEndpoint);
ObjectSnapResult selfEndpointSnap = snapEngine.Resolve(Vector3.Zero,
    (int)otherX, (int)otherY, dragCamera,
    [new FilteredObjectSnapSource(polylineGrips, excludedSourceIndex: 0)], endpoint);
Check("dragged endpoint snaps to another endpoint on its own polyline", !otherBehind
    && selfEndpointSnap.Kind == ObjectSnapKind.Endpoint
    && selfEndpointSnap.Position == otherEndpoint);

Vector3 axisTarget = new(4f, 0f, 0f);
var (axisX, axisY, _) = dragCamera.WorldToScreen(axisTarget);
ObjectSnapResult axisSnap = snapEngine.Resolve(axisTarget,
    (int)axisX, (int)axisY, dragCamera, Array.Empty<IObjectSnapSource>(), Vector3.Zero,
    orthoMode: true);
Check("ortho locks point input onto the world X direction",
    axisSnap.Kind == ObjectSnapKind.AxisX && MathF.Abs(axisSnap.Position.X - 4f) < 0.1f);
ObjectSnapResult freeSnap = snapEngine.Resolve(axisTarget,
    (int)axisX + 40, (int)axisY + 40, dragCamera, Array.Empty<IObjectSnapSource>(), Vector3.Zero);
Check("without ortho the cursor is never pulled onto an axis",
    freeSnap.Kind == ObjectSnapKind.None && freeSnap.Position == axisTarget);
var (offAxisX, offAxisY, _) = dragCamera.WorldToScreen(new Vector3(4f, 0f, 1.5f));
ObjectSnapResult orthoFarSnap = snapEngine.Resolve(Vector3.Zero,
    (int)offAxisX, (int)offAxisY, dragCamera, Array.Empty<IObjectSnapSource>(), Vector3.Zero,
    orthoMode: true);
Check("ortho locks onto the nearest axis even far from it",
    orthoFarSnap.IsAxis && MathF.Abs(orthoFarSnap.Position.X - 4f) < 0.2f);

var orbitCamera = new CloudScope.OrbitCamera();
orbitCamera.SetViewportSize(800, 600);
orbitCamera.SetOrthographicStandardView("ISOMETRIC", 50f);

Vector3 verticalTarget = new(0f, 0f, 6f);
var (verticalX, verticalY, verticalBehind) = orbitCamera.WorldToScreen(verticalTarget);
ObjectSnapResult verticalSnap = snapEngine.Resolve(Vector3.Zero,
    (int)verticalX, (int)verticalY, orbitCamera, Array.Empty<IObjectSnapSource>(), Vector3.Zero,
    orthoMode: true);
Check("ortho locks the world Z direction in a rotated view", !verticalBehind
    && verticalSnap.Kind == ObjectSnapKind.AxisZ
    && MathF.Abs(verticalSnap.Position.Z - 6f) < 0.25f
    && verticalSnap.Position.Xy.Length < 0.05f);

Vector3[] verticalArm = CursorCrosshairGeometry.Arm(verticalTarget, 2, orbitCamera);
Vector3[] pickBox = CursorCrosshairGeometry.PickBox(verticalTarget, orbitCamera);
float armLength = (verticalArm[1] - verticalArm[0]).Length
    / orbitCamera.WorldUnitsPerPixel(verticalTarget);
Check("cursor crosshair sizes the Z arm in pixels and keeps it vertical",
    verticalArm.Length == 2
    && (verticalArm[1] - verticalArm[0]).Xy.Length < 1e-4f
    && MathF.Abs(armLength - 2f * CursorCrosshairGeometry.ArmPixels) < 0.5f);
var (boxLeftX, boxLeftY, _) = orbitCamera.WorldToScreen(pickBox[0]);
var (boxRightX, boxRightY, _) = orbitCamera.WorldToScreen(pickBox[1]);
var (boxTopX, boxTopY, _) = orbitCamera.WorldToScreen(pickBox[2]);
float boxWidth = MathF.Sqrt((boxRightX - boxLeftX) * (boxRightX - boxLeftX)
    + (boxRightY - boxLeftY) * (boxRightY - boxLeftY));
float boxHeight = MathF.Sqrt((boxTopX - boxRightX) * (boxTopX - boxRightX)
    + (boxTopY - boxRightY) * (boxTopY - boxRightY));
Check("cursor pick box stays a screen-aligned square in a rotated view",
    pickBox.Length == 4
    && MathF.Abs(boxWidth - boxHeight) < 0.01f
    && MathF.Abs(boxWidth - 2f * CursorCrosshairGeometry.PickBoxPixels) < 0.5f
    && MathF.Abs(boxRightY - boxLeftY) < 0.01f
    && MathF.Abs(boxTopX - boxRightX) < 0.01f);
Check("crosshair and axis snapping read their colour from the shared axis palette",
    Enumerable.Range(0, 3).All(axis =>
        CursorCrosshairGeometry.ArmColor(axis, CursorCrosshairGeometry.KindOf(axis)).Xyz
            == AxisPalette.Of(axis)
        && GripOverlayGeometry.SnapColor(CursorCrosshairGeometry.KindOf(axis)).Xyz
            == AxisPalette.Of(axis)));
Check("the locked axis is the only lit crosshair arm",
    CursorCrosshairGeometry.ArmColor(2, ObjectSnapKind.AxisZ).W
    > CursorCrosshairGeometry.ArmColor(0, ObjectSnapKind.AxisZ).W);

int openSegments = PolylineRenderGeometry.SegmentCount(polyline.Vertices.Length, closed: false);
int openJoins = PolylineRenderGeometry.JoinCount(polyline.Vertices.Length, closed: false);
float[] segmentInstances = PolylineRenderGeometry.BuildSegmentInstances(polyline.Vertices, closed: false);
float[] joinInstances = PolylineRenderGeometry.BuildJoinInstances(polyline.Vertices, closed: false);
Check("polyline expands into one segment instance per edge and one join per bend",
    openSegments == 2 && openJoins == 1
    && segmentInstances.Length == openSegments * PolylineRenderGeometry.SegmentFloats
    && joinInstances.Length == openJoins * PolylineRenderGeometry.JoinFloats);
Check("open polyline marks exact start and end caps",
    segmentInstances.AsSpan(0, 3).SequenceEqual(segmentInstances.AsSpan(3, 3))
    && segmentInstances.AsSpan(segmentInstances.Length - 6, 3)
        .SequenceEqual(segmentInstances.AsSpan(segmentInstances.Length - 3, 3)));
float[] closedInstances = PolylineRenderGeometry.BuildSegmentInstances(polyline.Vertices, closed: true);
Check("closed polyline adds its closing render segment",
    PolylineRenderGeometry.SegmentCount(polyline.Vertices.Length, closed: true) == 3
    && PolylineRenderGeometry.JoinCount(polyline.Vertices.Length, closed: true) == 3
    && closedInstances.AsSpan(closedInstances.Length - 6, 3)
        .SequenceEqual(closedInstances.AsSpan(3, 3)));
float[] packedPolyline = polyline.Vertices.SelectMany(point => new[] { point.X, point.Y, point.Z }).ToArray();
float[] commonClosedGeometry = PolylineRenderGeometry.BuildSegmentInstances(
    packedPolyline, polyline.Vertices.Length, closed: true);
Check("pivot and object paths share the closed line builder",
    commonClosedGeometry.AsSpan().SequenceEqual(closedInstances));

var planarArc = new PlanarPolyline(2, "PL2", Vector3.Zero, Vector3.UnitX, Vector3.UnitY,
[
    new PlanarPolylineVertex(Vector2.Zero,
        PlanarPolylineGeometry.TangentArcBulge(Vector2.Zero, new Vector2(10, 10), Vector2.UnitX)),
    new PlanarPolylineVertex(new Vector2(10, 10))
]);
Vector3[] arcPoints = PlanarPolylineGeometry.Tessellate(planarArc);
Check("planar polyline arc tessellates from exact start to exact end",
    arcPoints.Length > 2 && arcPoints[0] == Vector3.Zero
    && Vector3.DistanceSquared(arcPoints[^1], new Vector3(10, 10, 0)) < 1e-6f);
Check("tangent arc initially follows the requested direction",
    arcPoints.Length > 2 && arcPoints[1].X > 0f && MathF.Abs(arcPoints[1].Y) < arcPoints[1].X);
Check("PLINE angle option encodes a quarter circle",
    MathF.Abs(PlanarPolylineGeometry.IncludedAngleBulge(90f) - 0.41421356f) < 1e-5f);
Check("PLINE three-point option preserves the requested side",
    PlanarPolylineGeometry.ThreePointArcBulge(
        Vector2.Zero, new Vector2(5, -2), new Vector2(10, 0)) > 0f);
Check("PLINE radius rejects an impossible chord",
    PlanarPolylineGeometry.RadiusArcBulge(
        Vector2.Zero, new Vector2(10, 0), 4f, Vector2.UnitX) == 0f);
var tapered = planarArc with
{
    Vertices =
    [
        planarArc.Vertices[0] with { StartWidth = 2f, EndWidth = 4f },
        planarArc.Vertices[1]
    ]
};
(Vector3[] leftEdge, Vector3[] rightEdge) = PlanarPolylineGeometry.TessellateWidthEdges(tapered);
Check("wide arc produces matching tapered edge paths",
    leftEdge.Length == arcPoints.Length && rightEdge.Length == arcPoints.Length
    && Vector3.Distance(leftEdge[0], rightEdge[0]) is > 1.999f and < 2.001f
    && Vector3.Distance(leftEdge[^1], rightEdge[^1]) is > 3.999f and < 4.001f);
var planarGrips = new PlanarPolylineGripTarget(tapered);
planarGrips.SetUniformWidth(3f);
Check("PEDIT width updates every planar segment",
    planarGrips.Polyline.Vertices[0].StartWidth == 3f
    && planarGrips.Polyline.Vertices[0].EndWidth == 3f);
Vector3 oldStart = planarGrips.Polyline.ToWorld(planarGrips.Polyline.Vertices[0].Position);
Vector3 oldEnd = planarGrips.Polyline.ToWorld(planarGrips.Polyline.Vertices[^1].Position);
planarGrips.Reverse();
Check("PEDIT reverse swaps endpoints",
    planarGrips.Polyline.Endpoint == oldStart
    && planarGrips.Polyline.ToWorld(planarGrips.Polyline.Vertices[0].Position) == oldEnd);
var gripCamera = new CloudScope.OrbitCamera();
gripCamera.SetViewportSize(800, 600);
GripDescriptor[] endpointMarker =
[
    new GripDescriptor(0, GripKind.Endpoint, Vector3.Zero, Vector3.Zero, GripConstraint.ViewPlane)
];
float[] normalGrip = new float[GripOverlayGeometry.FloatsPerGrip];
float[] retinaGrip = new float[GripOverlayGeometry.FloatsPerGrip];
GripOverlayGeometry.Fill(endpointMarker, gripCamera, normalGrip, displayScale: 1f);
GripOverlayGeometry.Fill(endpointMarker, gripCamera, retinaGrip, displayScale: 2f);
Check("Retina CAD grip keeps its logical size",
    retinaGrip.Max(value => MathF.Abs(value)) > normalGrip.Max(value => MathF.Abs(value)) * 1.99f);
float[] midpointMarker = new float[GripOverlayGeometry.FloatsPerGrip];
GripOverlayGeometry.Fill(
    [new GripDescriptor(0, GripKind.Midpoint, Vector3.Zero, Vector3.Zero, GripConstraint.ViewPlane)],
    gripCamera, midpointMarker);
Check("endpoint and midpoint use the shared CAD point grip style",
    normalGrip.AsSpan().SequenceEqual(midpointMarker));
string planarJson = PlanarPolylineFile.Serialize([tapered]);
PlanarPolyline planarRoundTrip = PlanarPolylineFile.Deserialize(planarJson).Single();
Check("planar polyline JSON preserves plane, arc and tapered widths",
    planarRoundTrip.Origin == tapered.Origin
    && planarRoundTrip.AxisX == tapered.AxisX
    && planarRoundTrip.AxisY == tapered.AxisY
    && planarRoundTrip.Vertices.AsSpan().SequenceEqual(tapered.Vertices));

// ---------- 6. Seeded individual-tree segmentation ----------
var forest = new List<PointData>();
for (int z = 0; z <= 30; z++)
{
    forest.Add(new PointData { X = 0f, Y = 0f, Z = z * 0.1f });
    forest.Add(new PointData { X = 2f, Y = 0f, Z = z * 0.1f });
}
for (int x = 0; x <= 10; x++)
{
    forest.Add(new PointData { X = x * 0.2f, Y = 0f, Z = 3f });
    forest.Add(new PointData { X = 2f - x * 0.2f, Y = 0.1f, Z = 3.1f });
}
TreeSegmentationResult tree = TreeSegmentation.Segment(forest, new Vector3(0f, 0f, 1.3f),
    new TreeSegmentationOptions { ConnectionRadius = 0.23f, MinimumTrunkPoints = 8 });
Check("tree segmentation grows from a trunk seed", tree.Succeeded && tree.PointIndices.Count > 20,
    tree.FailureReason ?? tree.PointIndices.Count.ToString());
Check("tree segmentation detects the neighbouring trunk as a competitor", tree.CompetitorCount > 0,
    tree.CompetitorCount.ToString());
Check("tree segmentation does not absorb the competing trunk",
    tree.PointIndices.All(i => forest[i].X < 1.5f),
    tree.PointIndices.Count.ToString());

var terrainCloud = new List<PointData>();
var expectedGround = new HashSet<int>();
for (int x = 0; x < 9; x++) for (int y = 0; y < 9; y++)
{
    expectedGround.Add(terrainCloud.Count);
    terrainCloud.Add(new PointData { X = x * 0.25f, Y = y * 0.25f, Z = x * 0.025f });
    if ((x + y) % 3 == 0)
        terrainCloud.Add(new PointData { X = x * 0.25f, Y = y * 0.25f, Z = 1.2f + x * 0.025f });
}
GroundSegmentationResult terrain = GroundSegmentation.Segment(terrainCloud, new GroundSegmentationOptions
{
    ClothResolution = 0.25f,
    Rigidness = 3,
    TimeStep = 0.65,
    ClassThreshold = 0.5f,
    Iterations = 500,
    SlopeSmoothing = true
});
Check("CSF ground segmentation follows a sloping terrain surface", terrain.Succeeded
    && expectedGround.All(terrain.PointIndices.Contains), terrain.PointIndices.Count.ToString());
Check("CSF ground segmentation excludes vegetation above the surface",
    terrain.PointIndices.All(expectedGround.Contains), terrain.PointIndices.Count.ToString());
GroundSegmentationResult relaxedCsf = GroundSegmentation.Segment(terrainCloud, new GroundSegmentationOptions
{
    ClothResolution = 0.25f,
    ClassThreshold = 2f
});
Check("CSF classification threshold controls the terrain split",
    relaxedCsf.Succeeded && relaxedCsf.PointIndices.Count > terrain.PointIndices.Count,
    relaxedCsf.PointIndices.Count.ToString());
GroundSegmentationResult invalidCsf = GroundSegmentation.Segment(terrainCloud,
    new GroundSegmentationOptions { ClothResolution = 0.01f });
Check("CSF rejects an unsafe cloth resolution", !invalidCsf.Succeeded && invalidCsf.FailureReason?.Contains("ClothResolution") == true,
    invalidCsf.FailureReason ?? "");

Console.WriteLine();
Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
return failures == 0 ? 0 : 1;

sealed class ProbeCommands
{
    [CommandMethod("PING", Summary = "Replies pong.", Syntax = "PING")]
    public IEnumerable<PromptStep> Ping(CommandContext c) { c.Editor.WriteMessage("pong"); yield break; }

    [CommandMethod("DOCONLY", Scope = CommandScope.Document, Flags = CommandFlags.Transparent,
        Summary = "Verifies document scope enforcement.", Syntax = "DOCONLY")]
    public IEnumerable<PromptStep> DocumentOnly(CommandContext c)
    {
        c.Editor.WriteMessage("document command");
        yield break;
    }

    [CommandMethod("DIRECTIONPOINT", Summary = "Directional point probe.", Syntax = "DIRECTIONPOINT")]
    public IEnumerable<PromptStep> DirectionPoint(CommandContext c)
    {
        PromptPointStep point = c.Editor.GetPoint("Specify distance:")
            .WithDirectionalDistance(distance => new Vector3((float)distance, 0f, 0f));
        yield return point;
        if (point.IsOk)
            c.Editor.WriteMessage(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{point.Value.X:0.###},{point.Value.Y:0.###},{point.Value.Z:0.###}"));
    }

    [CommandMethod("PEEK", Flags = CommandFlags.Transparent | CommandFlags.NoHistory,
        Summary = "Transparent probe.", Syntax = "PEEK")]
    public IEnumerable<PromptStep> Peek(CommandContext c) { c.Editor.WriteMessage("peeked"); yield break; }

    [CommandMethod("GREET", Summary = "Greets by name.", Syntax = "GREET <name>")]
    public IEnumerable<PromptStep> Greet(CommandContext c)
    {
        var name = c.Editor.GetString("Enter name:");
        yield return name;
        if (!name.IsOk) yield break;
        c.Editor.WriteMessage($"Hello {name.Value}");
    }

    [CommandMethod("ADD", Summary = "Adds two numbers.", Syntax = "ADD <a> <b>")]
    public IEnumerable<PromptStep> Add(CommandContext c)
    {
        var a = c.Editor.GetInteger("Enter first:");
        yield return a;
        if (!a.IsOk) yield break;
        var b = c.Editor.GetInteger("Enter second:");
        yield return b;
        if (!b.IsOk) yield break;
        c.Editor.WriteMessage((a.Value + b.Value).ToString());
    }

    [CommandMethod("SHAPE", Summary = "Picks a shape.", Syntax = "SHAPE [Box/Sphere]")]
    public IEnumerable<PromptStep> Shape(CommandContext c)
    {
        var s = c.Editor
            .GetKeywords("Specify shape [Box/Sphere] <Box>:", new Keyword("BOX", "Box"), new Keyword("SPHERE", "Sphere"))
            .WithDefaultKeyword("BOX");
        yield return s;
        c.Editor.WriteMessage(s.Keyword);
    }

    [CommandMethod("LIMIT", Summary = "Takes a bounded number.", Syntax = "LIMIT <0-100>")]
    public IEnumerable<PromptStep> Limit(CommandContext c)
    {
        var v = c.Editor.GetInteger("Enter value 0-100:").WithRange(0, 100);
        yield return v;
        if (!v.IsOk) yield break;
        c.Editor.WriteMessage(v.Value.ToString());
    }

    [CommandMethod("PICK", Summary = "Takes a point.", Syntax = "PICK <x,y,z>")]
    public IEnumerable<PromptStep> Pick(CommandContext c)
    {
        var p = c.Editor.GetPoint("Specify point:");
        yield return p;
        if (!p.IsOk) yield break;
        c.Editor.WriteMessage($"{p.Value.X:0.#},{p.Value.Y:0.#},{p.Value.Z:0.#}");
    }

    [CommandMethod("DIST", Summary = "Measures a typed or picked distance.", Syntax = "DIST <distance>")]
    public IEnumerable<PromptStep> Distance(CommandContext c)
    {
        var distance = c.Editor.GetDistanceOrPoint("Specify distance:", point => point.Length);
        yield return distance;
        if (!distance.IsOk) yield break;
        c.Editor.WriteMessage(distance.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
    }

    [CommandMethod("HOLD", Summary = "Suspends to test cancellation.", Syntax = "HOLD")]
    public IEnumerable<PromptStep> Hold(CommandContext c)
    {
        var log = (List<string>)c.Target;
        bool finished = false;
        try
        {
            var s = c.Editor.GetString("Waiting:");
            yield return s;
            finished = true;
            c.Editor.WriteMessage("done");
        }
        finally
        {
            if (!finished) log.Add("cleanup");
        }
    }

    [CommandMethod("BATCH", Summary = "Queues deferred lines.", Syntax = "BATCH")]
    public IEnumerable<PromptStep> Batch(CommandContext c)
    {
        c.Editor.WriteMessage("queued");
        c.Editor.RunAfter("PING");
        yield break;
    }
}

sealed class ConstantDepthPicker(float depth) : IDepthPicker
{
    public float ReadDepth(int x, int y) => depth;

    public int ReadDepthWindow(int x, int y, int width, int height, float[] destination)
    {
        int count = Math.Min(width * height, destination.Length);
        Array.Fill(destination, depth, 0, count);
        return count;
    }
}
