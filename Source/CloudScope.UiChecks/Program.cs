using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.Input;
using Avalonia.VisualTree;
using CloudScope;
using CloudScope.Commands;
using CloudScope.Labeling;
using CloudScope.Avalonia.Hosting;
using CloudScope.Avalonia;
using CloudScope.Avalonia.Controls;
using CloudScope.Ui;

AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
{ UseHeadlessDrawing = false }).SetupWithoutStarting();

string output = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(Path.GetTempPath(), "cloudscope-ui-checks");
Directory.CreateDirectory(output);
int failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "  ok  " : "FAIL  ")}{name}");
    if (!ok) failures++;
}

// Real shell, theme, ribbon, palettes and console. Replace only the native GPU viewport
// before attaching it; this deliberately checks UI layout without claiming GPU coverage.
var host = new HostController();
using var viewer = new ViewerController(1040, 680, HeadlessRenderBackend.Create());
var fake = new KeyboardHost(viewer);
host.SetEmbeddedHost(fake);
var viewport = new Border { Focusable = true, Background = App.Brush("CsViewportBackdrop") };
var window = new MainWindow(host, viewport);
window.Show();
foreach ((int width, int height) in new[] { (1480, 920), (1040, 680) })
{
    window.Width = width; window.Height = height;
    Dispatcher.UIThread.RunJobs();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    using var frame = window.CaptureRenderedFrame();
    Check($"Shell renders at {width}x{height}", frame != null && frame.PixelSize.Width == width && frame.PixelSize.Height == height);
    frame?.Save(Path.Combine(output, $"workspace-{width}.png"));
    foreach (string name in new[] { "ContentGrid", "CommandLineBorder", "ViewportHost", "StatusText" })
    {
        var control = window.FindControl<Control>(name)!;
        Check($"{name} has usable bounds at {width}px", control.Bounds.Width > 0 && control.Bounds.Height > 0);
    }
}

// Check all ribbon tabs at the minimum supported width, including horizontally scrolled
// panels. The captured output lets a reviewer inspect the actual Fluent templates.
var ribbon = window.FindControl<ContentControl>("RibbonHost")!.Content as RibbonControl;
foreach (string tab in new[] { "Home", "View", "Display", "Label", "Analyze", "Output" })
{
    ribbon!.SelectTab(tab);
    Dispatcher.UIThread.RunJobs();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    using var frame = window.CaptureRenderedFrame();
    Check($"Ribbon {tab} renders", frame != null && ribbon.SelectedTabTitle == tab);
    frame?.Save(Path.Combine(output, $"ribbon-{tab.ToLowerInvariant()}.png"));
}
var statusText = new TextBlock();
var statusProgress = new ProgressBar();
var statusPresenter = new ViewerStatusPresenter(statusText, new TextBlock(), statusProgress);
statusPresenter.Update(new ViewerStatusSnapshot { SurfaceProgress = 20, ProcessingProgress = 80, ProcessingName = "Indexing" });
Check("Progress text and bar describe the same active operation", statusProgress.Value == 20 && statusText.Text == "Reconstructing surface 20%");
statusPresenter.Update(new ViewerStatusSnapshot { SurfaceProgress = 35, SurfaceWorkName = "Building terrain TIN" });
Check("TIN progress identifies the terrain operation", statusProgress.Value == 35 && statusText.Text == "Building terrain TIN 35%");
statusPresenter.Update(ViewerStatusSnapshot.Empty);
Check("Completed background work returns the status to ready", !statusProgress.IsVisible && statusText.Text == "Ready");
viewport.Focus();
window.KeyPress(Key.W, RawInputModifiers.None, PhysicalKey.W, "w");
Check("Viewport key-down reaches the native keyboard", fake.Keyboard.IsKeyDown(ViewerKey.W));
var commandInput = window.FindControl<ContentControl>("CommandLineHost")!.GetVisualDescendants().OfType<TextBox>().First();
commandInput.Focus();
window.KeyRelease(Key.W, RawInputModifiers.None, PhysicalKey.W, "w");
Check("Releasing a key after focusing command input clears native key state", !fake.Keyboard.IsKeyDown(ViewerKey.W));

// Exercise the actual dock and dispatcher. Only the GPU surface is replaced.
var dock = (CommandLineControl)window.FindControl<ContentControl>("CommandLineHost")!.Content!;
Button? Option(string name) => dock.GetVisualDescendants().OfType<Button>()
    .FirstOrDefault(b => b.Tag is Keyword keyword && keyword.GlobalName == name);
void Flush()
{
    Dispatcher.UIThread.RunJobs();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
}
void Type(string text)
{
    commandInput.Focus();
    window.KeyTextInput(text);
    Flush();
}
void ResetCommand()
{
    fake.Commands.CancelActive();
    dock.Clear();
    dock.Refresh();
}
void RefocusInput()
{
    viewport.Focus();
    commandInput.Focus();
    Flush();
}
void Press(Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
{
    window.KeyPress(key, modifiers, physical, "");
    window.KeyRelease(key, modifiers, physical, "");
    Flush();
}
void Enter() => Press(Key.Enter, PhysicalKey.Enter);
void Click(Button button)
{
    var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
    window.MouseMove(point);
    window.MouseDown(point, MouseButton.Left);
    window.MouseUp(point, MouseButton.Left);
    Flush();
}
void Capture(string file)
{
    Flush();
    using var frame = window.CaptureRenderedFrame();
    frame?.Save(Path.Combine(output, file + ".png"));
}

ribbon!.SelectTab("Home");
var suggestions = dock.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.Popup>().Single();
// Keep the real popup in the headless window so it is included in captures and hit tests.
suggestions.ShouldUseOverlayLayer = true;
IEnumerable<Button> Choices() => suggestions.Child!.GetVisualDescendants().OfType<Button>()
    .Where(button => button.Tag is CommandCompletion);
Type("v");
Type("i");
viewport.Focus();
Flush();
Check("Leaving the command line hides suggestions without losing vi", !suggestions.IsOpen && commandInput.Text == "vi");
commandInput.Focus();
Flush();
Check("Returning to the first vi restores VIEW", suggestions.IsOpen &&
    Choices().FirstOrDefault()?.Tag is CommandCompletion { Insert: "VIEW" });
Type(" ");
Check("TextInput Space after refocusing runs VIEW", Option("RESTORE") != null && string.IsNullOrEmpty(commandInput.Text));
ResetCommand();
viewport.Focus();
Press(Key.Space, PhysicalKey.Space, RawInputModifiers.Control);
Check("Ctrl+Space from the viewport lists every command once", suggestions.IsOpen && commandInput.IsFocused &&
    Choices().Count(b => b.Tag is CommandCompletion { Kind: CompletionKind.Command }) == fake.Commands.Commands.Count);
Enter();
Check("Enter without choosing a browser row dismisses the list", !suggestions.IsOpen && string.IsNullOrEmpty(commandInput.Text));
Press(Key.Space, PhysicalKey.Space, RawInputModifiers.Control);
Press(Key.Down, PhysicalKey.ArrowDown);
RefocusInput();
Check("An empty browser selection does not return on focus", !suggestions.IsOpen && string.IsNullOrEmpty(commandInput.Text));
Type("vie");
Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
Check("Shift+Tab selects the last result", commandInput.Text == "SETVAR VIEWNAME");
Press(Key.Tab, PhysicalKey.Tab);
Check("Tab cycles back to the first result", commandInput.Text == "VIEW");
dock.Clear();
Type("lab");
Capture("command-completion");
Check("Mid-word search finds a matching label command", Choices().Any(b => b.Tag is CommandCompletion { Insert: "UNLABEL" }));
dock.Clear();
Type("vie");
Press(Key.Down, PhysicalKey.ArrowDown);
Check("Arrows move the selection without changing the query", commandInput.Text == "vie");
RefocusInput();
Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
Check("After refocusing, Shift+Tab steps back from VIEWNAME to VIEW", commandInput.Text == "VIEW");
dock.Clear();
Type("vie");
Press(Key.Escape, PhysicalKey.Escape);
Check("Escape dismisses suggestions before clearing text", !suggestions.IsOpen && commandInput.Text == "vie");
RefocusInput();
Check("Returning after Escape keeps suggestions dismissed", !suggestions.IsOpen && commandInput.Text == "vie");
Press(Key.Back, PhysicalKey.Backspace);
Check("Editing after dismissal brings suggestions back", suggestions.IsOpen && commandInput.Text == "vi");
viewport.Focus();
Press(Key.Space, PhysicalKey.Space, RawInputModifiers.Control);
Check("Ctrl+Space from the viewport opens suggestions for the draft", suggestions.IsOpen && commandInput.Text == "vi");
if (Choices().FirstOrDefault(b => b.Tag is CommandCompletion { Insert: "VIEW" }) is { } view)
    Click(view);
Check("Clicking a suggestion runs VIEW", Option("RESTORE") != null && !suggestions.IsOpen);
ResetCommand();
Type("INE");
Enter();
Check("An interior match needs an explicit choice", !fake.Commands.HasActiveCommand);
if (fake.Commands.HasActiveCommand)
{
    fake.Commands.CancelActive();
    dock.Refresh();
}
// macOS can send a plain space as TextInput without a preceding KeyDown.
Type("PLINE 0,0 A");
Enter();
Type("CE");
Type(" ");
Check("TextInput Space accepts a complete arc keyword", fake.Commands.CurrentPrompt.Contains("center point")
    && string.IsNullOrEmpty(commandInput.Text));
ResetCommand();
Type("vi");
Type(" ");
Check("TextInput Space accepts the command completion", Option("RESTORE") != null && string.IsNullOrEmpty(commandInput.Text));
ResetCommand();
Type("ZOOM");
Enter();
Type("wi");
Enter();
Check("A mixed point and option prompt completes Window on Enter", fake.Commands.ActiveStep is PromptScreenPointStep);
ResetCommand();
Type("pl");
Enter();
Check("An exact command alias starts PLINE instead of a longer prefix",
    fake.Commands.AwaitsPoint && fake.Commands.CurrentPrompt.Contains("start point"));
if (fake.Commands.AwaitsPoint)
{
    Type("0,0");
    Enter();
    Check("PLINE exposes clickable Arc and Width answers", Option("ARC") != null && Option("WIDTH") != null);
    if (Option("ARC") is { } arc)
    {
        Click(arc);
        Check("A keyword click advances once and restores input focus",
            Option("CENTER") != null && commandInput.IsFocused && commandInput.Text == "");
        Capture("command-options");
        viewport.Focus();
        window.KeyPress(Key.W, RawInputModifiers.Shift, PhysicalKey.W, "W");
        window.KeyTextInput("W");
        Check("Width takes priority over viewport navigation at a point prompt",
            commandInput.Text == "W" && !fake.Keyboard.IsKeyDown(ViewerKey.W));
        window.KeyRelease(Key.W, RawInputModifiers.Shift, PhysicalKey.W, "W");
        dock.Clear();
        Type("CE");
        Press(Key.Space, PhysicalKey.Space);
        Check("Uppercase CE chooses the same Center option as a click", fake.Commands.CurrentPrompt.Contains("center point"));
    }
}
ResetCommand();
Type("PLINE");
Enter();
Type("1,2");
fake.Commands.SupplyPoint(default, 0, 0);
Flush();
Check("A viewport pick drops the stale coordinate draft", commandInput.Text == "" && Option("ARC") != null);
ResetCommand();
Type("setvar linet");
Press(Key.Tab, PhysicalKey.Tab);
Check("First Tab accepts the first matching variable", commandInput.Text == "SETVAR LINETYPE");
Enter();
Check("Enum choices are clickable in the active input row", Option("DASHDOT") != null);
if (Option("DASHDOT") is { } dashDot) Click(dashDot);
Check("Clicking an enum option executes it", viewer.Variables.Read("LINETYPE") == "LINETYPE = DashDot");
ResetCommand();
Type("vi");
Press(Key.Tab, PhysicalKey.Tab);
Check("First Tab accepts the best command", commandInput.Text == "VIEW");
Enter();
Check("The VIEW options fit beside an editable answer", Option("RESTORE") != null && commandInput.Bounds.Width >= 100);
Press(Key.Space, PhysicalKey.Space, RawInputModifiers.Control);
Check("The prompt browser only lists active options", suggestions.IsOpen &&
    Choices().Count() == fake.Commands.ActiveOptions?.Keywords.Count &&
    Choices().All(b => b.Tag is CommandCompletion { Kind: CompletionKind.Keyword }));
Enter();
Check("An unselected browser never supplies a default answer", Option("RESTORE") != null);
Type("RE");
Enter();
Check("VIEW RE requests a saved view name", fake.Commands.ActiveStep is PromptStringStep);
Type("Open");
Type(" ");
Type("Space");
Check("An arbitrary name keeps spaces and is not replaced by a command", commandInput.Text == "Open Space");
Press(Key.F2, PhysicalKey.F2);
Check("History preserves the pending name and command", viewer.CommandHistoryVisible &&
    commandInput.Text == "Open Space" && fake.Commands.ActiveStep is PromptStringStep);
if (viewer.CommandHistoryVisible)
{
    window.OwnedWindows.OfType<CommandHistoryWindow>().Single().KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, "");
    Flush();
}
Check("F2 in the history window returns to the pending answer",
    !viewer.CommandHistoryVisible && commandInput.IsFocused && commandInput.Text == "Open Space");
commandInput.Focus();
Press(Key.Escape, PhysicalKey.Escape);
Check("Escape cancels the command and clears its option buttons", !fake.Commands.HasActiveCommand && Option("RESTORE") == null);

void Panel(string option)
{
    fake.Commands.Execute("COMMANDLINE " + option);
    host.PublishViewerState();
    Flush();
}
Panel("Float");
Check("Floating reuses the same command input", TopLevel.GetTopLevel(dock) is CommandLineWindow);
if (TopLevel.GetTopLevel(dock) is CommandLineWindow floating)
{
    floating.Width = 420;
    floating.Height = 90;
    fake.Commands.Execute("PLINE 0,0 A");
    dock.Refresh();
    Flush();
    Check("A narrow floating arc prompt reserves room for typing", commandInput.Bounds.Width >= 100 &&
        commandInput.Bounds.Height > 0 && Option("CENTER") != null);
    fake.Commands.CancelActive();
    dock.Refresh();
}
Panel("Off");
Check("Hiding a floating command line preserves its placement", viewer.CommandLineFloating &&
    !viewer.CommandLineVisible && !dock.IsEffectivelyVisible);
Panel("On");
Check("Showing a floating command line restores its window", TopLevel.GetTopLevel(dock) is CommandLineWindow);
Panel("Dock");
Check("Docking restores the command line to the workspace", TopLevel.GetTopLevel(dock) == window && dock.IsEffectivelyVisible);

Type($"INDEX \"{typeof(KeyboardHost).Assembly.Location}\"");
Enter();
Check("An optional file prompt offers a picker alongside the default keyword",
    Option("DEFAULT") != null && dock.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Browse…"));
Type("D");
Type(" ");
Type("tiles");
Check("An index directory may start with the Default shortcut", commandInput.Text == "D tiles");
Press(Key.Escape, PhysicalKey.Escape);

viewer.LoadPointCloud([new PointData()]);
Type("FILTER I");
Enter();
Type("B");
Type(" ");
Check("TextInput Space accepts Back at a numeric filter prompt", Option("CLASS") != null && commandInput.Text == "");
ResetCommand();
Type("FILTER Z");
Enter();
Type("1");
Type(" ");
Type("2");
Check("A filter range keeps its space", commandInput.Text == "1 2" && Option("BACK") != null);
dock.Clear();
Type("ba");
Enter();
Check("Enter completes a filter keyword prefix", Option("CLASS") != null);
ResetCommand();
Type("LABELDEF");
Enter();
Type("DE");
Type(" ");
Type("trees");
Check("A label name may start with the Delete shortcut", commandInput.Text == "DE trees");
Press(Key.Escape, PhysicalKey.Escape);

Check("Native application has its own name", Application.Current?.Name == "CloudScope");
Check("Known native timer failure is classified without hiding other startup failures",
    NativeStartupDiagnostics.IsRenderTimerFailure(new InvalidOperationException("Avalonia.Native was not able to start the RenderTimer. Native error code is: -6661")) &&
    !NativeStartupDiagnostics.IsRenderTimerFailure(new InvalidOperationException("Other failure")));
Check("Secondary text has 4.5:1 contrast on ribbon and hover surfaces",
    Contrast(UiPalette.TextDim, UiPalette.Graphite) >= 4.5 && Contrast(UiPalette.TextDim, UiPalette.SurfaceHover) >= 4.5);
Console.WriteLine($"UI captures: {output}");
Console.WriteLine(failures == 0 ? "ALL UI CHECKS PASSED" : $"{failures} UI CHECK(S) FAILED");
// Do not close the window: production Closing persists personal shell preferences.
return failures == 0 ? 0 : 1;

static double Contrast(uint a, uint b)
{
    static double Luminance(uint c)
    {
        static double Linear(byte value) { double v = value / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
        return .2126 * Linear(UiPalette.R(c)) + .7152 * Linear(UiPalette.G(c)) + .0722 * Linear(UiPalette.B(c));
    }
    double x = Luminance(a), y = Luminance(b);
    return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
}

internal sealed class KeyboardHost(ViewerController viewer) : IEmbeddedViewerHost
{
    public ViewerKeyboardState Keyboard { get; } = new();
    public string RendererName => "Test";
    public ViewerStatusSnapshot Status => viewer.Status;
    public ICommandExecutor Commands { get; } = new ViewerCommandDispatcher(viewer);
    public IReadOnlyCollection<LabelDefinition> LabelDefinitions => [];
    public string ActiveLabel => "Ground";
    public int? ActiveInstanceId => null;
    public void ForwardKeyDown(ViewerKey key) => Keyboard.KeyDown(key);
    public void ForwardKeyUp(ViewerKey key) => Keyboard.KeyUp(key);
    public void FocusViewer() { }
}
