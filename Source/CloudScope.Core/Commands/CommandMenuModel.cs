namespace CloudScope.Commands;

/// <summary>
/// One entry of the application menu. Every entry is either a separator, a submenu, or a
/// command string — menus never call viewer APIs directly, so what a menu does is exactly
/// what the user could type.
/// </summary>
public sealed record CommandMenuEntry
{
    public static readonly CommandMenuEntry Separator = new() { IsSeparator = true };

    private CommandMenuEntry() { }

    public string Header { get; private init; } = "";

    /// <summary>Command text to submit, empty for submenus and separators.</summary>
    public string Command { get; private init; } = "";

    /// <summary>
    /// Portable shortcut, written with "Mod" for the platform's primary modifier
    /// (Cmd on macOS, Ctrl elsewhere). Empty when the entry has no shortcut.
    /// </summary>
    public string Shortcut { get; private init; } = "";

    public IReadOnlyList<CommandMenuEntry> Items { get; private init; } = [];

    public bool IsSeparator { get; private init; }
    public bool IsSubmenu => Items.Count > 0;

    /// <summary>
    /// Name of the snapshot state this entry reflects, used to draw a check mark
    /// (see <see cref="CommandMenu.IsChecked"/>). Empty for plain actions.
    /// </summary>
    public string CheckState { get; private init; } = "";

    /// <summary>Disable this action until the viewer has a point cloud.</summary>
    public bool RequiresCloud { get; private init; }

    public static CommandMenuEntry Action(string header, string command, string shortcut = "",
        string checkState = "", bool requiresCloud = false) =>
        new() { Header = header, Command = command, Shortcut = shortcut, CheckState = checkState, RequiresCloud = requiresCloud };

    public static CommandMenuEntry Submenu(string header, params CommandMenuEntry[] items) =>
        new() { Header = header, Items = items };
}

/// <summary>
/// The single definition of CloudScope's menu tree. The Avalonia shell projects it into a
/// macOS <c>NativeMenu</c> or a Windows/Linux <c>Menu</c>, and the GameWindow shell renders it
/// as an ImGui main menu bar, so the two can no longer drift apart.
/// </summary>
public static class CommandMenu
{
    public static IReadOnlyList<CommandMenuEntry> Build() =>
    [
        CommandMenuEntry.Submenu("File",
            CommandMenuEntry.Action("Open project...", "OPENPROJECT", "Mod+Shift+O"),
            CommandMenuEntry.Action("Save project", "SAVEPROJECT", "Mod+S"),
            CommandMenuEntry.Action("Save project as...", "SAVEAS", "Mod+Shift+S"),
            CommandMenuEntry.Action("Recover project", "RECOVER"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Open LAS/LAZ...", "OPEN", "Mod+O"),
            CommandMenuEntry.Submenu("Import",
                CommandMenuEntry.Action("PLY point cloud...", "OPENPLY"),
                CommandMenuEntry.Action("XYZ point cloud...", "OPENXYZ"),
                CommandMenuEntry.Action("PTS point cloud...", "OPENPTS"),
                CommandMenuEntry.Action("PTX scans...", "OPENPTX"),
                CommandMenuEntry.Action("E57 scans...", "OPENE57"),
                CommandMenuEntry.Action("Stonex survey folder...", "OPENSTONEX"),
                CommandMenuEntry.Action("Calibrate Stonex rotor (experimental)...", "STONEXCALIBRATE"),
                CommandMenuEntry.Action("Stonex SLAM (experimental)...", "STONEXSLAM"),
                CommandMenuEntry.Action("Stonex video color (experimental)...", "STONEXCOLOR")),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Open tile store...", "OPENSTORE"),
            CommandMenuEntry.Action("Add tile store as layer...", "ADDSTORE"),
            CommandMenuEntry.Action("Index a LAS/LAZ file...", "INDEX"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Submenu("Export points",
                CommandMenuEntry.Action("PLY binary...", "EXPORT PlyBinary", requiresCloud: true),
                CommandMenuEntry.Action("PLY ASCII...", "EXPORT PlyAscii", requiresCloud: true),
                CommandMenuEntry.Action("XYZ...", "EXPORT Xyz", requiresCloud: true),
                CommandMenuEntry.Action("PTS...", "EXPORT Pts", requiresCloud: true),
                CommandMenuEntry.Action("CSV...", "EXPORT Csv", requiresCloud: true)),
            CommandMenuEntry.Action("Export surface OBJ...", "EXPORTOBJ", requiresCloud: true),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Save labels (JSON)", "SAVELABELS Json Default", requiresCloud: true),
            CommandMenuEntry.Action("Save labels to LAS", "SAVELABELS Las", requiresCloud: true),
            CommandMenuEntry.Action("Load labels", "LOADLABELS Default", requiresCloud: true),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Load polylines...", "LOADPOLYLINES"),
            CommandMenuEntry.Action("Save polylines...", "SAVEPOLYLINES"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Run script...", "SCRIPT"),
            CommandMenuEntry.Action("Quit", "QUIT", "Mod+Q")),

        CommandMenuEntry.Submenu("Edit",
            CommandMenuEntry.Action("Undo", "UNDO 1", "Mod+Z"),
            CommandMenuEntry.Action("Redo", "REDO 1", "Mod+Shift+Z"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Confirm", "CONFIRM", "Mod+Return", requiresCloud: true),
            CommandMenuEntry.Action("Cancel", "CANCEL", "Escape"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Move selection...", "MOVE", requiresCloud: true),
            CommandMenuEntry.Action("Rotate selection...", "ROTATE", requiresCloud: true),
            CommandMenuEntry.Action("Scale selection...", "SCALE", requiresCloud: true),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Fit to points", "FIT Points", requiresCloud: true),
            CommandMenuEntry.Action("Fit to ground", "FIT Ground", requiresCloud: true)),

        CommandMenuEntry.Submenu("Select",
            CommandMenuEntry.Action("Navigate mode", "NAVIGATE", "", CheckStates.ModeNavigate),
            CommandMenuEntry.Action("Label mode", "LABELMODE", "", CheckStates.ModeLabel, requiresCloud: true),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Box", "SELECT Box", "", CheckStates.ToolBox, requiresCloud: true),
            CommandMenuEntry.Action("Sphere", "SELECT Sphere", "", CheckStates.ToolSphere, requiresCloud: true),
            CommandMenuEntry.Action("Cylinder", "SELECT Cylinder", "", CheckStates.ToolCylinder, requiresCloud: true),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Erase labels in selection", "UNLABEL", requiresCloud: true)),

        CommandMenuEntry.Submenu("Measure",
            CommandMenuEntry.Action("Distance / height / slope...", "MEASURE Distance", requiresCloud: true),
            CommandMenuEntry.Action("Horizontal area...", "MEASURE Area", requiresCloud: true),
            CommandMenuEntry.Action("List measurements", "MEASURE List", requiresCloud: true),
            CommandMenuEntry.Action("Export measurements...", "MEASURE Export", requiresCloud: true),
            CommandMenuEntry.Action("Activate section...", "XSECTION Activate", requiresCloud: true),
            CommandMenuEntry.Action("Rename section...", "XSECTION Rename", requiresCloud: true),
            CommandMenuEntry.Action("Export section...", "XSECTION Export", requiresCloud: true)),

        CommandMenuEntry.Submenu("View",
            CommandMenuEntry.Action("Zoom extents", "ZOOM Extents", "Mod+0"),
            CommandMenuEntry.Action("Zoom to object", "ZOOM Object"),
            CommandMenuEntry.Action("Zoom window", "ZOOM Window"),
            CommandMenuEntry.Action("Zoom previous", "ZOOM PRevious"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Pan...", "PAN"),
            CommandMenuEntry.Action("Orbit...", "ORBIT"),
            CommandMenuEntry.Action("Set pivot...", "PIVOT"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Submenu("Standard views",
                CommandMenuEntry.Action("Top", "VIEW Top", "Mod+1"),
                CommandMenuEntry.Action("Bottom", "VIEW Bottom"),
                CommandMenuEntry.Action("Front", "VIEW Front", "Mod+2"),
                CommandMenuEntry.Action("Back", "VIEW BAck"),
                CommandMenuEntry.Action("Left", "VIEW Left", "Mod+3"),
                CommandMenuEntry.Action("Right", "VIEW Right"),
                CommandMenuEntry.Action("Isometric", "VIEW Isometric", "Mod+4")),
            CommandMenuEntry.Submenu("Named views",
                CommandMenuEntry.Action("Save current view...", "VIEW Save"),
                CommandMenuEntry.Action("Restore view...", "VIEW Restore"),
                CommandMenuEntry.Action("List views", "VIEW LIst"),
                CommandMenuEntry.Action("Delete view...", "VIEW DElete")),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Perspective", "PROJECTION Perspective", "", CheckStates.Perspective),
            CommandMenuEntry.Action("Parallel", "PROJECTION PArallel", "", CheckStates.Parallel),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Submenu("Viewports",
                CommandMenuEntry.Action("Single", "VPORTS Single Top"),
                CommandMenuEntry.Action("Two vertical", "VPORTS Two Vertical Top"),
                CommandMenuEntry.Action("Two horizontal", "VPORTS Two Horizontal Top"),
                CommandMenuEntry.Action("Four tiled", "VPORTS 4 Top"),
                CommandMenuEntry.Action("Nine tiled", "VPORTS 9 Top"),
                CommandMenuEntry.Action("Previous", "VPORTS PRevious")),
            CommandMenuEntry.Submenu("Color by",
                CommandMenuEntry.Action("RGB", "COLORBY Rgb", requiresCloud: true),
                CommandMenuEntry.Action("Height", "COLORBY Height", requiresCloud: true),
                CommandMenuEntry.Action("Classification", "COLORBY Class", requiresCloud: true),
                CommandMenuEntry.Action("Intensity", "COLORBY Intensity", requiresCloud: true),
                CommandMenuEntry.Action("Return", "COLORBY ReTurn", requiresCloud: true),
                CommandMenuEntry.Separator,
                CommandMenuEntry.Action("Reset", "COLORBY CLear", requiresCloud: true)),
            CommandMenuEntry.Submenu("Point size",
                CommandMenuEntry.Action("1 px", "POINTSIZE 1"),
                CommandMenuEntry.Action("2 px", "POINTSIZE 2"),
                CommandMenuEntry.Action("3 px", "POINTSIZE 3"),
                CommandMenuEntry.Action("5 px", "POINTSIZE 5"),
                CommandMenuEntry.Separator,
                CommandMenuEntry.Action("Larger", "POINTSIZE +"),
                CommandMenuEntry.Action("Smaller", "POINTSIZE -"))),

        CommandMenuEntry.Submenu("Cloud",
            CommandMenuEntry.Action("Layers", "LAYER List"),
            CommandMenuEntry.Action("Layer on...", "LAYER ON"),
            CommandMenuEntry.Action("Layer off...", "LAYER OFf"),
            CommandMenuEntry.Action("Close layer...", "LAYER Close"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Filter...", "FILTER", requiresCloud: true),
            CommandMenuEntry.Action("Clear filter", "FILTER CLear", requiresCloud: true),
            CommandMenuEntry.Action("Thin points...", "THIN", requiresCloud: true),
            CommandMenuEntry.Action("Restore full point density", "THIN 100", requiresCloud: true),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Submenu("Cross-section",
                CommandMenuEntry.Action("New...", "XSECTION", requiresCloud: true),
                CommandMenuEntry.Action("Width...", "XSECTION Width", requiresCloud: true),
                CommandMenuEntry.Action("Show in active viewport", "XSECTION View", requiresCloud: true),
                CommandMenuEntry.Action("Flip direction", "XSECTION Flip", requiresCloud: true),
                CommandMenuEntry.Action("List", "XSECTION List", requiresCloud: true),
                CommandMenuEntry.Action("Clear", "XSECTION CLear", requiresCloud: true)),
            CommandMenuEntry.Submenu("Surface",
                CommandMenuEntry.Action("Terrain TIN...", "TIN", requiresCloud: true),
                CommandMenuEntry.Action("Reconstruct...", "RECONSTRUCT", requiresCloud: true),
                CommandMenuEntry.Action("Show", "SURFACE ON", "", CheckStates.Surface),
                CommandMenuEntry.Action("Hide", "SURFACE OFf"),
                CommandMenuEntry.Action("Clear / cancel", "SURFACE CLear")),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Ground segmentation...", "GROUNDSEG", requiresCloud: true),
            CommandMenuEntry.Action("Tree segmentation...", "TREESEG", requiresCloud: true)),

        CommandMenuEntry.Submenu("Draw",
            CommandMenuEntry.Action("Polyline", "PLINE"),
            CommandMenuEntry.Action("3D polyline", "3DPOLY"),
            CommandMenuEntry.Action("Edit polyline", "PEDIT"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Ortho", "ORTHO Toggle", "F8", CheckStates.Ortho)),

        CommandMenuEntry.Submenu("Label",
            CommandMenuEntry.Action("Set active label...", "LABEL", requiresCloud: true),
            CommandMenuEntry.Action("Set instance...", "INSTANCE", requiresCloud: true),
            CommandMenuEntry.Action("Clear instance", "INSTANCE CLear", requiresCloud: true),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Define label...", "LABELDEF"),
            CommandMenuEntry.Action("List label definitions", "LABELDEF List"),
            CommandMenuEntry.Action("Delete label definition...", "LABELDEF DElete"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Label statistics", "LABELSTAT", requiresCloud: true),
            CommandMenuEntry.Action("Clear labels", "CLEARLABELS", requiresCloud: true)),

        CommandMenuEntry.Submenu("Inquire",
            CommandMenuEntry.Action("Status", "STATUS"),
            CommandMenuEntry.Action("Attributes", "ATTRIBUTES All", requiresCloud: true),
            CommandMenuEntry.Action("Store info", "STOREINFO"),
            CommandMenuEntry.Action("Stonex raw files...", "STONEXINFO"),
            CommandMenuEntry.Action("Stonex SLAM modes", "STONEXMODES"),
            CommandMenuEntry.Action("Frame timing", "TIME"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("System variables", "SETVAR ? *"),
            CommandMenuEntry.Action("Get variable...", "GETVAR"),
            CommandMenuEntry.Action("Graphics configuration", "GRAPHICSCONFIG"),
            CommandMenuEntry.Action("Point cloud budget", "POINTCLOUDCONFIG Show"),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Start local API...", "API ON"),
            CommandMenuEntry.Action("Stop local API", "API OFf")),

        CommandMenuEntry.Submenu("Window",
            CommandMenuEntry.Action("Explorer", "EXPLORER Toggle", "Mod+E", CheckStates.Explorer),
            CommandMenuEntry.Action("Properties", "PROPERTIES Toggle", "Mod+Shift+P", CheckStates.Properties),
            CommandMenuEntry.Action("Ribbon", "RIBBON Toggle", "", CheckStates.Ribbon),
            CommandMenuEntry.Action("Command line", "COMMANDLINE Toggle", "Mod+9", CheckStates.CommandLine),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Dock palettes left", "EXPLORER Left", "", CheckStates.PalettesLeft),
            CommandMenuEntry.Action("Dock palettes right", "EXPLORER Right", "", CheckStates.PalettesRight),
            CommandMenuEntry.Action("Float command line", "COMMANDLINE Float", checkState: CheckStates.CommandLineFloating),
            CommandMenuEntry.Action("Dock command line", "COMMANDLINE Dock", checkState: CheckStates.CommandLineDocked),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Label registry", "LABELS", "Mod+L", CheckStates.Labels),
            CommandMenuEntry.Action("Command history", "HISTORY", "F2", CheckStates.History),
            CommandMenuEntry.Separator,
            CommandMenuEntry.Action("Reset viewer", "RESET")),

        CommandMenuEntry.Submenu("Help",
            CommandMenuEntry.Action("Command help", "HELP", "F1"),
            CommandMenuEntry.Action("Command inventory", "COMMANDS"),
            CommandMenuEntry.Action("Command coverage", "COVERAGE"))
    ];

    /// <summary>Snapshot-state names referenced by <see cref="CommandMenuEntry.CheckState"/>.</summary>
    public static class CheckStates
    {
        public const string ModeNavigate = "mode.navigate";
        public const string ModeLabel = "mode.label";
        public const string ToolBox = "tool.box";
        public const string ToolSphere = "tool.sphere";
        public const string ToolCylinder = "tool.cylinder";
        public const string Perspective = "projection.perspective";
        public const string Parallel = "projection.parallel";
        public const string CommandLine = "window.commandline";
        public const string CommandLineFloating = "window.commandline.floating";
        public const string CommandLineDocked = "window.commandline.docked";
        public const string History = "window.history";
        public const string Labels = "window.labels";
        public const string Explorer = "window.explorer";
        public const string Properties = "window.properties";
        public const string Ribbon = "window.ribbon";
        public const string PalettesLeft = "window.palettes.left";
        public const string PalettesRight = "window.palettes.right";
        public const string Ortho = "draw.ortho";
        public const string Surface = "scene.surface";
    }

    /// <summary>Resolves an entry's check mark from the current viewer state.</summary>
    public static bool IsChecked(string checkState, ViewerStatusSnapshot status) => checkState switch
    {
        CheckStates.ModeNavigate => status.Mode == Selection.InteractionMode.Navigate,
        CheckStates.ModeLabel => status.Mode == Selection.InteractionMode.Label,
        CheckStates.ToolBox => status.ActiveTool == Selection.SelectionToolType.Box,
        CheckStates.ToolSphere => status.ActiveTool == Selection.SelectionToolType.Sphere,
        CheckStates.ToolCylinder => status.ActiveTool == Selection.SelectionToolType.Cylinder,
        CheckStates.Perspective => status.IsPerspective,
        CheckStates.Parallel => !status.IsPerspective,
        CheckStates.CommandLine => status.CommandLineVisible,
        CheckStates.CommandLineFloating => status.CommandLineFloating,
        CheckStates.CommandLineDocked => !status.CommandLineFloating,
        CheckStates.History => status.CommandHistoryVisible,
        CheckStates.Labels => status.LabelWindowVisible,
        CheckStates.Explorer => status.ExplorerVisible,
        CheckStates.Properties => status.PropertiesVisible,
        CheckStates.Ribbon => status.RibbonVisible,
        CheckStates.PalettesLeft => !status.PalettesOnRight,
        CheckStates.PalettesRight => status.PalettesOnRight,
        CheckStates.Ortho => status.OrthoMode,
        CheckStates.Surface => status.SurfaceVisible && status.SurfaceTriangles > 0,
        _ => false
    };

    /// <summary>Renders a portable shortcut for display, e.g. "Mod+O" → "⌘O" or "Ctrl+O".</summary>
    public static string DisplayShortcut(string shortcut, bool macOs) =>
        shortcut.Length == 0
            ? ""
            : macOs
                ? shortcut.Replace("Mod+", "⌘").Replace("Shift+", "⇧").Replace("Return", "⏎").Replace("Escape", "⎋")
                : shortcut.Replace("Mod+", "Ctrl+");
}
