using CloudScope.Commands;
using CloudScope.Loading.Stonex;
using CloudScope.Store;

namespace CloudScope.Ui.Commands;

public sealed partial class ViewerCommands
{
    private static PromptIntegerStep PointCountLimit(Editor editor) =>
        editor.GetInteger("Enter maximum point count <all>:")
            .WithRange(0, int.MaxValue).WithDefault(0);

    private static readonly Keyword[] IndexOptionKeywords =
    [
        new("SOURCE", "Source"),
        new("CHUNK", "CHunk"),
        new("GRID", "Grid"),
        new("MINPOINTS", "MinPoints", "MP"),
        new("SCRATCH", "SCratch"),
        new("BUILD", "Build")
    ];

    [CommandMethod("OPEN", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Viewer,
        Summary = "Loads a LAS or compressed LAZ point cloud into memory.",
        Syntax = "OPEN <path> [max points]")]
    public IEnumerable<PromptStep> Open(CommandContext context)
    {
        Editor ed = context.Editor;
        PromptFileStep path = ed.GetFileNameForOpen("Enter LAS/LAZ file path:").Filtering("las;laz").Requiring();
        yield return path;
        if (!path.IsOk) yield break;

        PromptIntegerStep limit = PointCountLimit(ed);
        yield return limit;

        var approval = new ProjectChangeApproval();
        foreach (var step in ProtectProject(context, approval)) yield return step;
        if (!approval.Approved) yield break;
        long maxPoints = limit.IsOk ? limit.Value : 0;
        ed.WriteMessage(context.GetTarget<ViewerController>().OpenPointCloud(path.Value, maxPoints));
    }

    [CommandMethod("OPENPLY", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Viewer,
        Summary = "Loads ASCII or little-endian binary PLY vertices into memory.",
        Syntax = "OPENPLY <path> [max points]")]
    public IEnumerable<PromptStep> OpenPly(CommandContext context)
    {
        Editor ed = context.Editor;
        PromptFileStep path = ed.GetFileNameForOpen("Enter PLY file path:").Filtering("ply").Requiring();
        yield return path;
        if (!path.IsOk) yield break;

        PromptIntegerStep limit = PointCountLimit(ed);
        yield return limit;
        var approval = new ProjectChangeApproval();
        foreach (var step in ProtectProject(context, approval)) yield return step;
        if (!approval.Approved) yield break;
        ed.WriteMessage(context.GetTarget<ViewerController>().OpenPlyPointCloud(path.Value, limit.IsOk ? limit.Value : 0));
    }

    [CommandMethod("OPENXYZ", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Viewer,
        Summary = "Loads an XYZ text point cloud into memory.",
        Syntax = "OPENXYZ <path> [max points]")]
    public IEnumerable<PromptStep> OpenXyz(CommandContext context)
    {
        Editor ed = context.Editor;
        PromptFileStep path = ed.GetFileNameForOpen("Enter XYZ file path:").Filtering("xyz").Requiring();
        yield return path;
        if (!path.IsOk) yield break;

        PromptIntegerStep limit = PointCountLimit(ed);
        yield return limit;
        var approval = new ProjectChangeApproval();
        foreach (var step in ProtectProject(context, approval)) yield return step;
        if (!approval.Approved) yield break;
        ed.WriteMessage(context.GetTarget<ViewerController>().OpenXyzPointCloud(path.Value, limit.IsOk ? limit.Value : 0));
    }

    [CommandMethod("OPENPTS", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Viewer,
        Summary = "Loads PTS text points with optional intensity and RGB.",
        Syntax = "OPENPTS <path> [max points]")]
    public IEnumerable<PromptStep> OpenPts(CommandContext context)
    {
        Editor ed = context.Editor;
        PromptFileStep path = ed.GetFileNameForOpen("Enter PTS file path:").Filtering("pts").Requiring();
        yield return path;
        if (!path.IsOk) yield break;
        PromptIntegerStep limit = PointCountLimit(ed);
        yield return limit;
        var approval = new ProjectChangeApproval();
        foreach (var step in ProtectProject(context, approval)) yield return step;
        if (!approval.Approved) yield break;
        ed.WriteMessage(context.GetTarget<ViewerController>().OpenPtsPointCloud(path.Value, limit.IsOk ? limit.Value : 0));
    }

    [CommandMethod("OPENSTONEX", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Viewer,
        Summary = "Opens a processed Stonex survey and streams its LAS/LAZ parts together.",
        Syntax = "OPENSTONEX <project directory> [cache directory]")]
    public IEnumerable<PromptStep> OpenStonex(CommandContext context)
    {
        Editor editor = context.Editor;
        var directory = editor.GetDirectory("Stonex project or LAS/LAZ export directory:").Requiring();
        yield return directory;
        if (!directory.IsOk) yield break;

        string? cacheDirectory = null;
        if (editor.HasArguments)
        {
            var cache = editor.GetDirectory("Local tile store cache directory:");
            yield return cache;
            if (!cache.IsOk) yield break;
            cacheDirectory = cache.Value;
        }

        var approval = new ProjectChangeApproval();
        foreach (var step in ProtectProject(context, approval)) yield return step;
        if (approval.Approved)
            editor.WriteMessage(context.GetTarget<ViewerController>().OpenStonexProject(directory.Value, cacheDirectory));
    }

    [CommandMethod("STONEXINFO", Flags = CommandFlags.NoUndoMarker | CommandFlags.NoHistory,
        Group = CommandGroup.Inquiry, Scope = CommandScope.Application,
        Summary = "Reports the raw files and calibration present in a Stonex survey folder.",
        Syntax = "STONEXINFO <project directory>")]
    public IEnumerable<PromptStep> StonexInfo(CommandContext context)
    {
        var directory = context.Editor.GetDirectory("Stonex raw project directory:").Requiring();
        yield return directory;
        if (directory.IsOk) context.Editor.WriteMessage(StonexPointCloudProject.DescribeRawFiles(directory.Value));
    }

    [CommandMethod("STONEXMODES", Flags = CommandFlags.NoUndoMarker | CommandFlags.NoHistory,
        Group = CommandGroup.Inquiry, Scope = CommandScope.Application,
        Summary = "Lists experimental Stonex presets by calibration and validation scope.",
        Syntax = "STONEXMODES")]
    public IEnumerable<PromptStep> StonexModes(CommandContext context)
    {
        context.Editor.WriteMessage(StonexSlamMode.Describe());
        yield break;
    }

    [CommandMethod("STONEXCALIBRATE", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Application,
        Summary = "Estimates local LiDAR rotor geometry from two stationary sweeps (experimental).",
        Syntax = "STONEXCALIBRATE <raw directory> <new.json> [stationary start seconds]")]
    public IEnumerable<PromptStep> StonexCalibrate(CommandContext context)
    {
        Editor editor = context.Editor;
        var source = editor.GetDirectory("Raw SLAM200 survey directory:").Requiring();
        yield return source;
        if (!source.IsOk) yield break;
        var output = editor.GetFileNameForSave("New rotor profile (cloudscope-rotor.json):").Filtering("json").Requiring();
        yield return output;
        if (!output.IsOk) yield break;
        double? start = null;
        if (editor.HasPendingArguments)
        {
            var from = editor.GetDouble("Start of a stationary 3.2 s interval:").WithRange(0, double.MaxValue);
            yield return from;
            if (!from.IsOk) yield break;
            start = from.Value;
        }
        editor.WriteMessage(context.GetTarget<ViewerController>().CalibrateStonex(source.Value, output.Value, start));
    }

    [CommandMethod("STONEXCOLOR", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Application,
        Summary = "Colors timed X200GO returns from masked camera video using a measured-mount trajectory (experimental).",
        Syntax = "STONEXCOLOR <raw directory> <trajectory.csv> <new.ply> [start seconds] [duration seconds]")]
    public IEnumerable<PromptStep> StonexColor(CommandContext context)
    {
        Editor editor = context.Editor;
        var source = editor.GetDirectory("Raw Stonex X200GO project directory:").Requiring();
        yield return source;
        if (!source.IsOk) yield break;
        var track = editor.GetFileNameForOpen("Measured-mount trajectory CSV for this survey:").Filtering("csv").Requiring();
        yield return track;
        if (!track.IsOk) yield break;
        var output = editor.GetFileNameForSave("New colored PLY file:").Filtering("ply").Requiring();
        yield return output;
        if (!output.IsOk) yield break;
        double start = 0, duration = 30;
        if (editor.HasPendingArguments)
        {
            var from = editor.GetDouble("Start seconds from the first LiDAR packet <0>:").WithRange(0, double.MaxValue);
            yield return from;
            if (!from.IsOk) yield break;
            start = from.Value;
        }
        if (editor.HasPendingArguments)
        {
            var length = editor.GetDouble("Duration in seconds <30>, 0 for remaining recording:").WithRange(0, double.MaxValue);
            yield return length;
            if (!length.IsOk) yield break;
            duration = length.Value;
        }
        editor.WriteMessage(context.GetTarget<ViewerController>().ColorStonexSurvey(source.Value, track.Value, output.Value, start, duration));
    }

    [CommandMethod("STONEXSLAM", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Application,
        Summary = "Estimates an experimental local LiDAR map and trajectory from raw X200GO files.",
        Syntax = "STONEXSLAM <raw project directory> <output directory> [start seconds] [duration seconds] [mode]")]
    public IEnumerable<PromptStep> StonexSlam(CommandContext context)
    {
        Editor editor = context.Editor;
        var source = editor.GetDirectory("Raw Stonex X200GO project directory:").Requiring();
        yield return source;
        if (!source.IsOk) yield break;
        var output = editor.GetDirectory("New or empty directory for the map and trajectory:");
        yield return output;
        if (!output.IsOk) yield break;

        var mode = StonexSlamMode.Find("Lidar");
        var options = mode.Options;
        if (editor.HasPendingArguments)
        {
            var start = editor.GetDouble("Start seconds from the first LiDAR packet <0>:").WithRange(0, double.MaxValue);
            yield return start;
            if (!start.IsOk) yield break;
            options = options with { StartSeconds = start.Value };
        }
        if (editor.HasPendingArguments)
        {
            var duration = editor.GetDouble("Duration in seconds <30>; 0 uses the remaining recording:").WithRange(0, double.MaxValue);
            yield return duration;
            if (!duration.IsOk) yield break;
            options = options with { DurationSeconds = duration.Value };
        }
        if (editor.HasPendingArguments)
        {
            var sensors = editor.GetKeywords("Local modes [Lidar/Gyro/Auto/FactoryYaml/FactoryGnss], research presets in STONEXMODES <Lidar>:",
                StonexSlamMode.All.Select(m => new Keyword(m.Name.ToUpperInvariant(), m.Name)).ToArray())
                .WithDefaultKeyword("LIDAR");
            yield return sensors;
            if (sensors.Status != PromptStatus.Keyword) yield break;
            mode = StonexSlamMode.Find(sensors.Keyword);
            options = mode.Options with { StartSeconds = options.StartSeconds, DurationSeconds = options.DurationSeconds };
        }
        editor.WriteMessage($"{mode.Name}: {StonexSlamMode.Label(mode.Group)}.");
        editor.WriteMessage(context.GetTarget<ViewerController>().ReconstructStonexSurvey(source.Value, output.Value, options));
    }

    [CommandMethod("OPENSTORE", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Viewer,
        Summary = "Streams an indexed point tile store straight off disk.",
        Syntax = "OPENSTORE <store directory>")]
    public IEnumerable<PromptStep> OpenStore(CommandContext context)
    {
        PromptFileStep directory = context.Editor
            .GetDirectory("Enter point tile store directory:")
            .Requiring();
        yield return directory;
        if (!directory.IsOk) yield break;

        var approval = new ProjectChangeApproval();
        foreach (var step in ProtectProject(context, approval)) yield return step;
        if (!approval.Approved) yield break;
        context.Editor.WriteMessage(context.GetTarget<ViewerController>().OpenPointTileStore(directory.Value));
    }

    [CommandMethod("ADDSTORE", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Viewer,
        Summary = "Adds another point tile store as a layer beside the open ones.",
        Syntax = "ADDSTORE <store directory>")]
    public IEnumerable<PromptStep> AddStore(CommandContext context)
    {
        PromptFileStep directory = context.Editor
            .GetDirectory("Enter point tile store directory to add as a layer:")
            .Requiring();
        yield return directory;
        if (!directory.IsOk) yield break;

        context.Editor.WriteMessage(
            context.GetTarget<ViewerController>().OpenPointTileStore(directory.Value, replace: false));
    }

    [CommandMethod("LAYER", "LA", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Viewer,
        Summary = "Lists the open point clouds and layers, or turns one on, off or closed.",
        Syntax = "LAYER [List/ON/OFf/Close] <name>")]
    public IEnumerable<PromptStep> Layer(CommandContext context)
    {
        var viewer = context.GetTarget<ViewerController>();
        Editor ed = context.Editor;

        PromptStep option = ed
            .GetKeywords("Layer [List/ON/OFf/Close] <List>:", LayerKeywords)
            .WithDefaultKeyword("LIST");
        yield return option;

        if (option.Is("LIST") || option.Status != PromptStatus.Keyword)
        {
            ed.WriteMessage(DescribeLayers(viewer));
            yield break;
        }

        PromptStringStep name = ed.GetLine($"Enter layer name to turn {option.Keyword.ToLowerInvariant()}:");
        yield return name;
        if (!name.IsOk) yield break;

        if (option.Is("CLOSE"))
        {
            var approval = new ProjectChangeApproval();
            foreach (var step in ProtectProject(context, approval)) yield return step;
            if (!approval.Approved) yield break;
        }
        ed.WriteMessage(option.Keyword switch
        {
            "ON" => viewer.SetLayerVisible(name.Value, visible: true),
            "OFF" => viewer.SetLayerVisible(name.Value, visible: false),
            _ => viewer.CloseLayer(name.Value)
        });
    }

    private static string DescribeLayers(ViewerController viewer)
    {
        if (viewer.Layers.Count == 0)
        {
            // The in-memory cloud answers to LAYER by its file name, so it is listed like one.
            ViewerStatusSnapshot status = viewer.Status;
            return status.HasCloud
                ? $"  {(viewer.ResidentCloudVisible ? "on " : "off")}  {status.SourceName}  {status.LoadedCount:N0} points (in memory)"
                : "No point cloud or layer is open. OPEN loads a cloud, OPENSTORE a tile store.";
        }

        return string.Join(
            Environment.NewLine,
            viewer.Layers.Select(layer =>
                $"  {(layer.Visible ? "on " : "off")}  {layer.Name}  {layer.PointCount:N0} points"));
    }

    [CommandMethod("INDEX", Flags = CommandFlags.NoUndoMarker,
        Group = CommandGroup.File, Scope = CommandScope.Application,
        Summary = "Indexes a LAS or LAZ file into a point tile store.",
        Syntax = "INDEX <las> [directory] [Source] [CHunk n] [Grid n] [MinPoints n] [SCratch dir]")]
    public IEnumerable<PromptStep> Index(CommandContext context)
    {
        Editor ed = context.Editor;

        PromptFileStep source = ed.GetFileNameForOpen("Enter LAS/LAZ file to index:").Filtering("las;laz").Requiring();
        yield return source;
        if (!source.IsOk) yield break;

        // Defaulting the store to sit beside the file it came from is what makes INDEX a
        // one-argument command in practice.
        string defaultDirectory = Path.ChangeExtension(source.Value, null) + ".cctiles";
        PromptFileStep target = ed
            .GetDirectory($"Enter store directory <{Path.GetFileName(defaultDirectory)}>:")
            .WithKeywords(new Keyword("DEFAULT", "Default"))
            .WithDefaultKeyword("DEFAULT");
        yield return target;

        string directory = target.IsOk ? target.Value : defaultDirectory;
        PointTileBuildOptions options = PointTileBuildOptions.Default;
        bool withSource = false;

        // Build options are read as repeated keyword/value pairs so a script can set as many
        // as it needs and a person can set none.
        while (true)
        {
            PromptStep option = ed
                .GetKeywords("Index option [Source/CHunk/Grid/MinPoints/SCratch/Build] <Build>:", IndexOptionKeywords)
                .WithDefaultKeyword("BUILD");
            yield return option;

            if (option.Status != PromptStatus.Keyword || option.Is("BUILD"))
                break;

            if (option.Is("SOURCE"))
            {
                withSource = true;
                ed.WriteMessage("Source record numbers will be written.");
                continue;
            }

            if (option.Is("SCRATCH"))
            {
                PromptFileStep scratch = ed.GetDirectory("Enter scratch directory:");
                yield return scratch;
                if (scratch.IsOk) options = options with { ScratchDirectory = scratch.Value };
                continue;
            }

            PromptIntegerStep value = ed
                .GetInteger($"Enter value for {option.Keyword}:")
                .WithRange(1, int.MaxValue);
            yield return value;
            if (!value.IsOk) continue;

            options = option.Keyword switch
            {
                "CHUNK" => options with { ChunkTargetPoints = value.Value },
                "GRID" => options with { CellGridResolution = value.Value },
                _ => options with { MinimumCellPoints = value.Value }
            };
        }

        ed.WriteMessage(context.GetTarget<ViewerController>().IndexPointCloud(
            source.Value, directory, options with { WriteSourceIndices = withSource }));
    }

    [CommandMethod("STOREINFO", Flags = CommandFlags.NoUndoMarker | CommandFlags.NoHistory,
        Group = CommandGroup.Inquiry, Scope = CommandScope.Viewer,
        Summary = "Reports the structure of the open point tile stores.",
        Syntax = "STOREINFO")]
    public IEnumerable<PromptStep> StoreInfo(CommandContext context)
    {
        context.Editor.WriteMessage(context.GetTarget<ViewerController>().DescribeStores());
        yield break;
    }
}
