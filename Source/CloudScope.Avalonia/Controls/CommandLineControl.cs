using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using CloudScope.Commands;
using CloudScope.Ui;

namespace CloudScope.Avalonia.Controls;

/// <summary>One command control, shared by the dock and the floating window.</summary>
public sealed class CommandLineControl : UserControl
{
    private static IBrush Frozen(uint color) => new SolidColorBrush(Color.FromRgb(
        UiPalette.R(color), UiPalette.G(color), UiPalette.B(color))).ToImmutable();

    private static readonly IBrush WellBrush = Frozen(UiPalette.SurfaceDeep);
    private static readonly IBrush EdgeBrush = Frozen(UiPalette.BorderStrong);
    private static readonly IBrush AccentBrush = Frozen(UiPalette.Accent);
    private static readonly IBrush TextBrush = Frozen(UiPalette.Text);

    private readonly CommandLineSession _session;
    private readonly Func<string, Task> _submit;

    private readonly CommandTranscript _transcript;
    private readonly TextBox _input = new()
    {
        // The "commandInput" class and the app-wide TextControl* resources keep this dark,
        // borderless and stable across hover/focus; only the focus adorner is cleared here.
        BorderBrush = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        FocusAdorner = null,
        // This is a local value on purpose. It remains readable even if a host window
        // supplies an older commandInput style with a dark foreground.
        Foreground = TextBrush,
        CaretBrush = AccentBrush
    };
    private static readonly IBrush DimBrush = Frozen(UiPalette.TextDim);
    private static readonly FontFamily Mono = new(UiPalette.MonoFontStack);
    private readonly WrapPanel _prompt = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hint = new()
    {
        FontFamily = Mono, FontSize = 12, Foreground = DimBrush, IsHitTestVisible = false,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };
    private PromptOptions? _shownOptions;
    private string? _shownPrompt;
    private readonly Popup _completionPopup = new();
    private readonly StackPanel _completionRows = new();
    private readonly ScrollViewer _completionScroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        // A popup is hosted in its own native surface; do not let the platform's default
        // light ScrollViewer brush show through around its top edge.
        Background = WellBrush
    };

    private IReadOnlyList<CommandCompletion> _completions = [];
    private int _completionIndex = -1;
    private bool _settingInput, _selected;
    private const double CompletionRowHeight = 38;
    private const double CompletionMaxHeight = 7 * CompletionRowHeight;

    public CommandLineControl(CommandLineSession session, Func<string, Task> submit)
    {
        _session = session;
        _submit = submit;

        _transcript = new CommandTranscript(session, hideLivePrompt: true);
        _transcript.CommandRecalled += Stage;

        // Fluent styles the TextBox's inner PART_BorderElement directly, so a class alone
        // cannot flatten it. Kill the border and the focused-state fill at the control itself,
        // in every state, so the command line is a bare caret on the panel's own surface with
        // no box around it — this survives being reparented into the floating window too.
        foreach (string state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            _input.Resources["TextControlBackground" + state] = Brushes.Transparent;
            _input.Resources["TextControlBorderBrush" + state] = Brushes.Transparent;
        }
        _input.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        _input.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);

        _input.Classes.Add("commandInput");
        AutomationProperties.SetName(_input, "Command input");
        _input.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);
        // macOS may deliver a plain space as text without a KeyDown.
        _input.AddHandler(TextInputEvent, (_, e) =>
        {
            if (e.Text == " " && CanSubmitSpace)
            {
                e.Handled = true;
                SubmitText(SelectedAnswer ?? InputText);
            }
        }, RoutingStrategies.Tunnel);
        _input.TextChanging += (_, _) =>
        {
            if (!_settingInput) RefreshCompletions();
        };
        _input.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsFocusedProperty && _completions.Count > 0)
            {
                // Preserve the draft and its selected row across focus changes, but drop an empty browser.
                if (string.IsNullOrWhiteSpace(InputText)) DismissCompletions();
                else _completionPopup.IsOpen = _input.IsFocused;
            }
            if (e.Property == IsFocusedProperty || e.Property == TextBox.CaretIndexProperty ||
                e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty)
                _hint.IsVisible = _input.IsFocused && _input.CaretIndex == InputText.Length &&
                    _input.SelectionStart == _input.SelectionEnd;
        };
        _input.DetachedFromVisualTree += (_, _) => DismissCompletions();

        _completionScroll.Content = _completionRows;
        _completionPopup.Child = new Border
        {
            Background = WellBrush, BorderBrush = EdgeBrush,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
            Child = _completionScroll, ClipToBounds = true
        };
        _completionPopup.PlacementTarget = _input;
        _completionPopup.Placement = PlacementMode.AnchorAndGravity;
        _completionPopup.PlacementAnchor = global::Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.TopLeft;
        _completionPopup.PlacementGravity = global::Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.TopRight;
        _completionPopup.VerticalOffset = -5;

        Content = BuildLayout();
        ContextMenu = BuildContextMenu();
        Refresh();
    }

    public event Action<string>? CommandRequested;
    public event Action? FileRequested;

    // AutoCAD's command-line context menu: rerun something recent, or take the transcript.
    private ContextMenu BuildContextMenu()
    {
        var recentCommands = new MenuItem { Header = "Recent commands" };
        var recentInput = new MenuItem { Header = "Recent input" };

        var copy = new MenuItem { Header = "Copy" };
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(_transcript.SelectedOrAllText);
        };

        var clear = new MenuItem { Header = "Clear history" };
        clear.Click += (_, _) =>
        {
            _session.ClearHistory();
            Refresh();
        };

        var history = new MenuItem { Header = "Expanded history\tF2" };
        history.Click += (_, _) => CommandRequested?.Invoke("HISTORY");

        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                recentCommands, recentInput, new Separator(), copy, clear, new Separator(), history
            }
        };

        // The lists are rebuilt on open so they always show what was actually run.
        menu.Opening += (_, _) =>
        {
            FillCommandList(recentCommands, _session.RecentCommands.Take(12), CommandRequested ?? SubmitText);
            FillCommandList(recentInput, _session.RecentInput.Take(12), SubmitText);
        };

        return menu;
    }

    private static void FillCommandList(MenuItem parent, IEnumerable<string> commands, Action<string> select)
    {
        var items = new List<MenuItem>();
        foreach (string command in commands)
        {
            var item = new MenuItem { Header = command };
            item.Click += (_, _) => select(command);
            items.Add(item);
        }

        parent.ItemsSource = items;
        parent.IsEnabled = items.Count > 0;
    }

    public void FocusInput()
    {
        _input.Focus();
        _input.CaretIndex = (_input.Text ?? "").Length;
    }

    /// <summary>
    /// Takes a character typed while the command line did not have focus: the input takes
    /// focus and the character lands in it, so a command started from the viewport is not
    /// missing its first letter.
    /// </summary>
    public void BeginTyping(string text)
    {
        string current = InputText;
        int caret = IsKeyboardFocusWithin
            ? Math.Clamp(_input.CaretIndex, 0, current.Length)
            : current.Length;

        SetInput(current[..caret] + text + current[caret..], caret + text.Length);
        _input.Focus();
        RefreshCompletions();
    }

    /// <summary>Puts a recalled command in the input without submitting it.</summary>
    public void Stage(string command)
    {
        _session.Stage(command);
        SetInput(command);
        FocusInput();
    }

    /// <summary>Redraws the live prompt and history after the session state changed.</summary>
    public void Refresh()
    {
        if (_shownPrompt != _session.Prompt || _shownOptions != _session.ActiveOptions)
        {
            // A viewport pick may have answered a partially typed question.
            if (_shownOptions != null && _shownOptions != _session.ActiveOptions) Clear();
            else DismissCompletions();
            _shownPrompt = _session.Prompt;
            _shownOptions = _session.ActiveOptions;
            BuildPrompt(_shownPrompt, _shownOptions);
        }
        _transcript.Sync();
    }

    public void Clear() => SetInput("");

    private Control BuildLayout()
    {
        var history = new Button { Content = "≡" };
        history.Classes.Add("commandRailButton");
        ToolTip.SetTip(history, "Command history (F2)");
        history.Click += (_, _) => CommandRequested?.Invoke("HISTORY");

        var close = new Button { Content = "×" };
        close.Classes.Add("commandRailButton");
        ToolTip.SetTip(close, "Hide command line");
        close.Click += (_, _) => CommandRequested?.Invoke("COMMANDLINE Off");

        // The panel's two affordances sit quietly in the top-right corner over the transcript
        // rather than in a bordered rail column, so the command window reads as one dark well.
        var corner = new StackPanel
        {
            Orientation = global::Avalonia.Layout.Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 6, 0),
            Children = { history, close }
        };

        var transcriptLayer = new Grid();
        transcriptLayer.Children.Add(_transcript);
        transcriptLayer.Children.Add(corner);

        var browse = new Button
        {
            Content = Icons.Create(RibbonIcons.CommandLine, 16), Focusable = false,
            Classes = { "commandRailButton" }
        };
        AutomationProperties.SetName(browse, "Browse commands and options");
        ToolTip.SetTip(browse, "Browse commands and options  ·  Ctrl+Space");
        browse.Click += (_, _) => Browse();

        var promptScroll = new ScrollViewer
        {
            Content = _prompt, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalAlignment = VerticalAlignment.Center
        };
        // Leave an editable answer even for the longest arc prompt in a narrow floating window.
        SizeChanged += (_, _) =>
        {
            promptScroll.MaxWidth = Math.Max(90, Bounds.Width - 204);
            promptScroll.MaxHeight = Math.Clamp(Bounds.Height - 16, 24, 72);
        };
        var answer = new Grid { Children = { _input, _hint, _completionPopup } };
        var inputRow = new Grid { ColumnDefinitions = new("Auto,Auto,*"), ColumnSpacing = 7 };
        inputRow.Children.Add(browse);
        inputRow.Children.Add(promptScroll);
        inputRow.Children.Add(answer);
        Grid.SetColumn(promptScroll, 1);
        Grid.SetColumn(answer, 2);

        var inputBorder = new Border { Child = inputRow };
        inputBorder.Classes.Add("commandInputRow");
        _input.GotFocus += (_, _) => inputBorder.Classes.Add("focused");
        _input.LostFocus += (_, _) => inputBorder.Classes.Remove("focused");

        var content = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        content.Children.Add(transcriptLayer);
        content.Children.Add(inputBorder);
        Grid.SetRow(inputBorder, 1);

        return new Border { Background = WellBrush, Child = content };
    }

    private string InputText => _input.Text ?? "";

    private void BuildPrompt(string prompt, PromptOptions? options)
    {
        _prompt.Children.Clear();
        _input.PlaceholderText = options == null ? "Type a command  ·  Ctrl+Space to browse" : null;
        AutomationProperties.SetHelpText(_input, prompt);
        foreach (var part in PromptLayout.Split(prompt.TrimEnd(), options))
        {
            var label = new TextBlock
            {
                FontFamily = Mono, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Foreground = AccentBrush
            };
            if (part.Keyword is not { } keyword)
            {
                label.Text = part.Text;
                _prompt.Children.Add(label);
                continue;
            }

            label.Inlines = [];
            foreach (var run in keyword.DisplaySegments)
            {
                var text = new Run(run.Text) { Foreground = TextBrush };
                if (run.IsAbbreviation)
                {
                    text.FontWeight = FontWeight.Bold;
                    text.TextDecorations = TextDecorations.Underline;
                }
                label.Inlines.Add(text);
            }
            var choice = new Button
            {
                Classes = { "keywordLink" }, Content = label, Tag = keyword,
                Cursor = new Cursor(StandardCursorType.Hand), Focusable = false
            };
            choice.Classes.Set("defaultKeyword", part.IsDefault);
            AutomationProperties.SetName(choice, keyword.Display);
            string shortcut = keyword.Abbreviation.Length > 0 ? keyword.Abbreviation : keyword.GlobalName;
            ToolTip.SetTip(choice, $"{keyword.Display}  ·  {shortcut}" + (part.IsDefault ? " or Enter" : ""));
            choice.Click += (_, _) =>
            {
                if (ReferenceEquals(options, _session.ActiveOptions)) SubmitText(keyword.GlobalName);
            };
            _prompt.Children.Add(choice);
        }
        if (_session.AwaitsFile)
        {
            var browse = new Button { Content = "Browse…", Classes = { "keywordLink" }, Focusable = false };
            browse.Click += (_, _) => FileRequested?.Invoke();
            _prompt.Children.Add(browse);
        }
    }

    private void SetInput(string text, int caret)
    {
        _settingInput = true;
        try
        {
            int position = Math.Clamp(caret, 0, text.Length);
            _input.Text = text;
            _input.SelectionStart = position;
            _input.SelectionEnd = position;
            _input.CaretIndex = position;
        }
        finally { _settingInput = false; }
    }

    private bool CanSubmitSpace => !string.IsNullOrWhiteSpace(InputText) && _session.CanSubmitWithSpace(InputText);

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                Browse();
                break;
            case Key.Escape:
                if (_completionPopup.IsOpen) DismissCompletions();
                else if (_session.ActiveOptions != null || InputText.Length == 0) SubmitText("CANCEL");
                else Clear();
                break;
            case Key.Tab:
                if (!_completionPopup.IsOpen) RefreshCompletions(browse: true);
                if (!_completionPopup.IsOpen) return;
                CycleCompletion(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1, insert: true);
                break;
            case Key.Up:
            case Key.Down:
                int direction = e.Key == Key.Up ? -1 : 1;
                if (_completionPopup.IsOpen) CycleCompletion(direction, insert: false);
                else SetInput(_session.Recall(direction));
                break;
            case Key.F1:
                CommandRequested?.Invoke("HELP");
                break;
            case Key.F2:
                CommandRequested?.Invoke("HISTORY");
                break;
            case Key.Space:
                if (!CanSubmitSpace) return;
                goto case Key.Enter;
            case Key.Enter:
                if (_completionPopup.IsOpen && _completionIndex < 0)
                {
                    DismissCompletions();
                    break;
                }
                SubmitText(SelectedAnswer ?? InputText);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void SetInput(string text)
    {
        SetInput(text, text.Length);
        DismissCompletions();
    }

    private async void SubmitText(string command)
    {
        Clear();
        await _submit(command);
        Refresh();
        FocusInput();
    }

    public void Browse()
    {
        bool wasOpen = _completionPopup.IsOpen;
        FocusInput();
        if (wasOpen) DismissCompletions();
        else RefreshCompletions(browse: true);
    }

    private void RefreshCompletions(bool browse = false)
    {
        _completions = _session.Complete(InputText, browse);
        if (_completions.Count == 0)
        {
            DismissCompletions();
            return;
        }
        _selected = false;
        _completionIndex = InputText.Trim().Length == 0 ? -1 : 0;
        BuildCompletionRows();
        _completionScroll.Offset = default;
        _completionScroll.Height = Math.Min(CompletionMaxHeight, _completions.Count * CompletionRowHeight);
        _completionPopup.Width = Math.Clamp(Bounds.Width - 28, 250, 480);
        _completionPopup.IsOpen = true;
        UpdateHint();
    }

    private void CycleCompletion(int direction, bool insert)
    {
        int count = _completions.Count;
        if (_completionIndex >= 0)
            _completionRows.Children[_completionIndex].Classes.Remove("selected");
        int start = _completionIndex < 0 || (insert && !_selected) ? (direction > 0 ? -1 : 0) : _completionIndex;
        _completionIndex = (start + direction + count) % count;
        _selected = true;
        var row = _completionRows.Children[_completionIndex];
        row.Classes.Add("selected");
        row.BringIntoView();
        if (insert)
        {
            string value = _completions[_completionIndex].Insert;
            SetInput(value, value.Length);
        }
        UpdateHint();
    }

    private string? SelectedAnswer => _session.SuggestedAnswer(_completions, _completionIndex, _selected);

    // A non-interactive suffix leaves caret movement, selection and Backspace to the TextBox.
    private void UpdateHint()
    {
        _hint.Inlines = [];
        if (SelectedAnswer is not { } value) return;
        string typed = InputText;
        if (value.Length <= typed.Length || !value.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return;
        _hint.Inlines.Add(new Run(typed) { Foreground = Brushes.Transparent });
        _hint.Inlines.Add(new Run(value[typed.Length..]));
    }

    private void DismissCompletions()
    {
        _completionPopup.IsOpen = false;
        _completionIndex = -1;
        _completions = [];
        _hint.Inlines?.Clear();
    }

    private void BuildCompletionRows()
    {
        _completionRows.Children.Clear();
        for (int i = 0; i < _completions.Count; i++)
        {
            var item = _completions[i];
            var name = new TextBlock
            {
                Text = item.Display, Foreground = TextBrush, FontFamily = Mono,
                FontSize = 12, FontWeight = FontWeight.SemiBold
            };
            var group = new TextBlock
            {
                Text = item.Group, FontSize = 11, Foreground = DimBrush,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var detail = new TextBlock
            {
                Text = item.Detail, Foreground = DimBrush, FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var grid = new Grid { RowDefinitions = new("Auto,Auto"), Children = { name, group, detail } };
            Grid.SetRow(detail, 1);
            var row = new Button
            {
                Content = grid, Tag = item, Height = CompletionRowHeight, Focusable = false,
                Classes = { "commandSuggestion" }, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            row.Classes.Set("selected", i == _completionIndex);
            AutomationProperties.SetName(row, item.Display + " " + item.Detail);
            row.Click += (_, _) =>
            {
                if (ReferenceEquals(_shownOptions, _session.ActiveOptions) && _completions.Contains(item))
                    SubmitText(item.Insert);
            };
            _completionRows.Children.Add(row);
        }
    }
}
