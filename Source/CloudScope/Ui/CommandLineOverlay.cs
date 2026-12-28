using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using CloudScope.Commands;
using CloudScope.Labeling;
using CloudScope.Loading;
using CloudScope.Platform.Windows;
using CloudScope.Selection;
using ImGuiNET;

namespace CloudScope.Ui
{
    /// <summary>
    /// The GameWindow shell's entire user interface, rendered as ImGui panels over the
    /// viewport: menu bar, tool strip, properties panel, label registry, status bar, and the
    /// AutoCAD-style command window that is the centre of the application.
    /// </summary>
    public sealed class CommandLineOverlay
    {
        private const int CommandInputCapacity = 512;
        private const float MinCommandLines = 1f;
        private const float MaxCommandLines = 12f;

        private readonly ViewerController _viewer;
        private readonly CommandLineSession _session;
        private readonly IReadOnlyList<CommandMenuEntry> _menu = CommandMenu.Build();
        private readonly float _scale;
        private readonly ShellSettings _settings = ShellSettings.Load();

        private string _commandText = "";
        private bool _focusCommandLine = true;
        private bool _editing;
        private bool _restoreCaret;
        private enum InputAction { None, Enter, Space, Browse }
        private InputAction _requested;
        private int _inputRevision;
        private float _commandLines = 5f;
        private bool _autoScrollHistory = true;

        // Completion state
        private IReadOnlyList<CommandCompletion> _completions = [];
        private int _completionIndex;
        private string _completionPrefix = "";
        private bool _selected;
        private bool _scrollToCompletion;
        private PromptOptions? _promptOptions;
        private IReadOnlyList<PromptSegment> _prompt = [];

        private string _labelNameInput = "";
        private int _labelCodeInput = 6;
        private int _instanceIdInput = 1;

        public CommandLineOverlay(ViewerController viewer, ViewerCommandDispatcher dispatcher, float uiScale = 1f)
        {
            _viewer = viewer;
            _session = dispatcher.Session;
            _scale = uiScale > 0f ? uiScale : 1f;
            _commandLines = (float)Math.Clamp(_settings.HeightInLines, MinCommandLines, MaxCommandLines);
            _session.SeedInputHistory(_settings.RecentInput);
        }

        public bool WantsKeyboard => ImGui.GetIO().WantCaptureKeyboard;
        public bool WantsMouse => ImGui.GetIO().WantCaptureMouse;

        public void FocusCommandLine() => _focusCommandLine = true;

        public void ShowHelp() => Activate("HELP");

        // The label registry and properties panel also have editors.
        public bool AcceptsCommandKeys => _viewer.CommandLineVisible && (_editing || !ImGui.IsAnyItemActive());

        public void BrowseCompletions() => _requested = InputAction.Browse;

        public void Submit(bool space = false)
        {
            if (!space || _session.CanSubmitWithSpace(_commandText))
                _requested = space ? InputAction.Space : InputAction.Enter;
        }

        public void Cancel()
        {
            if (_completions.Count == 0)
            {
                if (_session.ActiveOptions != null || _commandText.Length == 0)
                {
                    Run("CANCEL");
                    return;
                }
                _commandText = "";
            }

            DismissCompletions();
            ResetInput();
        }

        /// <summary>Persists the command window height and input history on shutdown.</summary>
        public void SaveSettings()
        {
            _settings.HeightInLines = _commandLines;
            _settings.RecentInput = _session.InputHistory.ToList();
            _settings.Save();
        }

        public void ToggleHistoryWindow() => Activate("HISTORY");

        /// <param name="width">Framebuffer width in physical pixels.</param>
        /// <param name="height">Framebuffer height in physical pixels.</param>
        public void Render(int width, int height)
        {
            HandleCommandWindowToggle();
            ViewerStatusSnapshot status = _viewer.Status;

            float menuHeight = RenderMainMenu(status);
            float toolStripHeight = RenderToolStrip(menuHeight, width, status);
            float statusHeight = RenderStatusBar(width, height, status);
            float commandHeight = status.CommandLineVisible
                ? RenderCommandWindow(width, height - statusHeight, status.CommandLineFloating)
                : 0f;

            float contentTop = menuHeight + toolStripHeight;
            float contentBottom = height - statusHeight - commandHeight;
            float propertiesWidth = RenderPropertiesPanel(width, contentTop, contentBottom - contentTop, status);
            RenderLabelWindow();
            RenderHistoryWindow(width, height);

            // Hand the viewer the rectangle the panels leave free, so the crosshair, the
            // projection aspect and picking all refer to the view the user actually sees.
            _viewer.SetViewportInset(
                left: 0,
                top: (int)MathF.Ceiling(contentTop),
                right: (int)MathF.Ceiling(propertiesWidth),
                bottom: (int)MathF.Ceiling(statusHeight + commandHeight));
        }

        // ── Menu bar ────────────────────────────────────────────────────────────

        private float RenderMainMenu(ViewerStatusSnapshot status)
        {
            if (!ImGui.BeginMainMenuBar())
                return 0f;

            float height = ImGui.GetWindowSize().Y;

            foreach (CommandMenuEntry group in _menu)
            {
                if (!ImGui.BeginMenu(group.Header))
                    continue;

                RenderMenuItems(group.Items, status);
                ImGui.EndMenu();
            }

            ImGui.EndMainMenuBar();
            return height;
        }

        private void RenderMenuItems(IReadOnlyList<CommandMenuEntry> items, ViewerStatusSnapshot status)
        {
            foreach (CommandMenuEntry item in items)
            {
                if (item.IsSeparator)
                {
                    ImGui.Separator();
                    continue;
                }

                if (item.IsSubmenu)
                {
                    if (ImGui.BeginMenu(item.Header))
                    {
                        RenderMenuItems(item.Items, status);
                        ImGui.EndMenu();
                    }

                    continue;
                }

                bool selected = item.CheckState.Length > 0 && CommandMenu.IsChecked(item.CheckState, status);
                bool enabled = !item.RequiresCloud || status.HasCloud;
                if (ImGui.MenuItem(item.Header, CommandMenu.DisplayShortcut(item.Shortcut, OperatingSystem.IsMacOS()), selected, enabled))
                    Activate(item.Command);
            }
        }

        // The OPEN command needs a file dialog on platforms that have one; everything else is
        // just command text, so menus, the tool strip and typing stay the same code path.
        private void Activate(string command)
        {
            if (_session.HandleDuringPrompt(command))
            {
                _autoScrollHistory = true;
                DismissCompletions();
                ResetInput();
                return;
            }

            if (command.Equals("OPEN", StringComparison.OrdinalIgnoreCase))
                OpenLas();
            else
                Run(command);
        }

        // ── Tool strip ──────────────────────────────────────────────────────────

        private float RenderToolStrip(float top, int width, ViewerStatusSnapshot status)
        {
            float height = MathF.Round(40f * _scale);
            ImGui.SetNextWindowPos(new Vector2(0f, top), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f * _scale, 5f * _scale));
            ImGui.PushStyleColor(ImGuiCol.WindowBg, ImGuiTheme.Graphite);

            if (ImGui.Begin("##CloudScopeToolStrip", FixedPanelFlags))
            {
                ToolButton("Open", "OPEN", false, "Open a LAS or LAZ point cloud");
                ToolSeparator();
                ToolButton("Navigate", "NAVIGATE", status.Mode == InteractionMode.Navigate, "Orbit / pan / zoom");
                ImGui.BeginDisabled(!status.HasCloud);
                ToolButton("Label", "LABELMODE", status.Mode == InteractionMode.Label, "Place and edit selections");
                ToolSeparator();
                ToolButton("Box", "SELECT Box", status.ActiveTool == SelectionToolType.Box, "Box selection");
                ToolButton("Sphere", "SELECT Sphere", status.ActiveTool == SelectionToolType.Sphere, "Sphere selection");
                ToolButton("Cylinder", "SELECT Cylinder", status.ActiveTool == SelectionToolType.Cylinder, "Cylinder selection");
                ToolSeparator();
                ToolButton("Fit", "FIT Points", false, "Fit the selection to the points inside it");
                ToolButton("Confirm", "CONFIRM", false, "Apply the active selection");
                ImGui.EndDisabled();
                ToolButton("Cancel", "CANCEL", false, "Cancel the active command");
                ToolSeparator();
                ToolButton("Zoom extents", "ZOOM Extents", false, "Fit the whole cloud in the view");
            }

            ImGui.End();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();
            return height;
        }

        private void ToolButton(string label, string command, bool active, string tooltip)
        {
            if (active)
                ImGui.PushStyleColor(ImGuiCol.Button, ImGuiTheme.Accent with { W = 0.55f });

            if (ImGui.Button(label))
                Activate(command);

            if (active)
                ImGui.PopStyleColor();

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{tooltip}\n{command}");

            ImGui.SameLine();
        }

        private void ToolSeparator()
        {
            ImGui.TextDisabled("|");
            ImGui.SameLine();
        }

        // ── Properties panel ────────────────────────────────────────────────────

        /// <returns>Width of the panel, so the caller can keep the viewport clear of it.</returns>
        private float RenderPropertiesPanel(int width, float top, float height, ViewerStatusSnapshot status)
        {
            float panelWidth = MathF.Round(260f * _scale);
            ImGui.SetNextWindowPos(new Vector2(width - panelWidth, top), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(panelWidth, height), ImGuiCond.Always);

            if (!ImGui.Begin("Properties", FixedPanelFlags | ImGuiWindowFlags.NoFocusOnAppearing))
            {
                ImGui.End();
                return panelWidth;
            }

            ImGui.TextDisabled("PROPERTIES");
            ImGui.Separator();

            if (ImGui.CollapsingHeader("General", ImGuiTreeNodeFlags.DefaultOpen))
            {
                Property("File", status.SourceName.Length > 0 ? status.SourceName : "—");
                Property("Points", status.PointCountText);
                Property("Filter", status.Filter.Length > 0 ? status.Filter : "None");
                Property("Section", status.CrossSection.Length > 0 ? status.CrossSection : "None");
            }

            if (ImGui.CollapsingHeader("View", ImGuiTreeNodeFlags.DefaultOpen))
            {
                Property("Projection", status.ProjectionText);
                Property("View", status.ViewName);
                Property("Layout", status.ViewportLayout);
                Property("FPS", status.Fps.ToString("0"));
            }

            if (ImGui.CollapsingHeader("Display", ImGuiTreeNodeFlags.DefaultOpen))
            {
                Property("Color by", status.ColorSource.ToDisplayName());

                // Editing round-trips through the command line so the history stays a complete
                // record of what changed the document, exactly as typing POINTSIZE would.
                float pointSize = status.PointSize;
                ImGui.SetNextItemWidth(-1f);
                if (ImGui.SliderFloat("##pointsize", ref pointSize, 1f, 10f, "Point size %.0f px") &&
                    MathF.Abs(pointSize - status.PointSize) >= 0.5f)
                {
                    Activate($"POINTSIZE {MathF.Round(pointSize)}");
                }
            }

            if (ImGui.CollapsingHeader("Labeling", ImGuiTreeNodeFlags.DefaultOpen))
            {
                Property("Mode", status.Mode.ToString());
                Property("Tool", status.ActiveTool.ToString());
                Property("State", status.InteractionState.ToString());
                Property("Label", status.CurrentLabel.Length > 0 ? status.CurrentLabel : "—");
                Property("Instance", status.InstanceText);
                if (ImGui.Button("Label registry"))
                    Activate("LABELS");
            }

            ImGui.End();
            return panelWidth;
        }

        private void Property(string name, string value)
        {
            ImGui.TextDisabled(name);
            ImGui.SameLine(MathF.Round(96f * _scale));
            ImGui.TextUnformatted(value);
        }

        // ── Command window ──────────────────────────────────────────────────────

        // Ctrl+9 is AutoCAD's command-window toggle, and it has to keep working while the
        // window is gone — it is the only way back to it in this shell.
        private void HandleCommandWindowToggle()
        {
            var io = ImGui.GetIO();
            if ((io.KeyCtrl || OperatingSystem.IsMacOS() && io.KeySuper) && ImGui.IsKeyPressed(ImGuiKey._9, repeat: false))
                Activate("COMMANDLINE Toggle");
        }

        /// <param name="floating">
        /// True when the command window floats over the drawing: it is then moved and sized by
        /// the user, and reserves no room, so the viewport keeps the space underneath it.
        /// </param>
        /// <returns>Height to keep the viewport clear of, which is none while floating.</returns>
        private float RenderCommandWindow(int width, float bottom, bool floating)
        {
            if (_prompt.Count == 0 || _promptOptions != _session.ActiveOptions)
            {
                _promptOptions = _session.ActiveOptions;
                _prompt = PromptLayout.Split(_session.Prompt.TrimEnd(), _promptOptions);
                DismissCompletions();
            }

            float lineHeight = ImGui.GetTextLineHeightWithSpacing();
            float chrome = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().WindowPadding.Y * 2f;
            Vector2 padding = new(10f * _scale, 6f * _scale);
            PushMono();
            int rows = LayoutPrompt(width - 2f * padding.X, draw: false, out _);
            float minHeight = rows * ImGui.GetTextLineHeightWithSpacing() + 2f * padding.Y;
            PopMono();

            float height = MathF.Max(minHeight, MathF.Round(_commandLines * lineHeight + chrome));
            float top = bottom - height;

            ImGui.SetNextWindowPos(new Vector2(0f, top), floating ? ImGuiCond.FirstUseEver : ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(width, height), floating ? ImGuiCond.FirstUseEver : ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, padding);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, ImGuiTheme.SurfaceDeep);
            ImGui.Begin(floating ? "Command" : "##CloudScopeCommandLine",
                floating ? ImGuiWindowFlags.NoSavedSettings : FixedPanelFlags);

            if (!floating)
                RenderResizeGrip(width, top, lineHeight);

            RenderContextMenu();
            PushMono();
            if (floating)
            {
                rows = LayoutPrompt(ImGui.GetContentRegionAvail().X, draw: false, out _);
                bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowSize().Y;
            }
            float historyHeight = ImGui.GetContentRegionAvail().Y - rows * ImGui.GetTextLineHeightWithSpacing();
            if (historyHeight > 0f)
                RenderHistoryLines(historyHeight);
            // The floating window can move in front of the popup. Keep them disjoint.
            float popupAnchor = floating ? ImGui.GetWindowPos().Y : ImGui.GetCursorScreenPos().Y;
            float inputLeft = RenderPromptLine();
            PopMono();

            ImGui.End();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();

            RenderCompletionPopup(inputLeft, popupAnchor, bottom);
            return floating ? 0f : height;
        }

        // A thin drag strip along the top edge resizes the command window, the way the
        // AutoCAD command line is resized by dragging its border.
        private void RenderResizeGrip(int width, float top, float lineHeight)
        {
            Vector2 cursor = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(new Vector2(0f, top));
            ImGui.InvisibleButton("##CommandResize", new Vector2(width, MathF.Max(4f, 4f * _scale)));

            if (ImGui.IsItemHovered() || ImGui.IsItemActive())
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNS);

            if (ImGui.IsItemActive())
            {
                float delta = ImGui.GetIO().MouseDelta.Y;
                _commandLines = Math.Clamp(_commandLines - delta / lineHeight, MinCommandLines, MaxCommandLines);
            }

            ImGui.SetCursorScreenPos(cursor);
        }

        private void RenderHistoryLines(float height)
        {
            if (ImGui.BeginChild("##CommandHistory", new Vector2(0f, height), ImGuiChildFlags.None,
                    ImGuiWindowFlags.NoBackground))
            {
                RenderEntries(_session.History);

                if (_autoScrollHistory)
                {
                    ImGui.SetScrollHereY(1f);
                    _autoScrollHistory = false;
                }
            }

            ImGui.EndChild();
        }

        // Only the handful of lines actually on screen are submitted; the transcript holds
        // hundreds and this runs every frame.
        private static unsafe void RenderEntries(IReadOnlyList<CommandLineEntry> entries)
        {
            var clipper = new ImGuiListClipperPtr(ImGuiNative.ImGuiListClipper_ImGuiListClipper());
            clipper.Begin(entries.Count);

            while (clipper.Step())
            {
                for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                {
                    CommandLineEntry entry = entries[i];
                    ImGui.TextColored(ImGuiTheme.EntryColor(entry.Kind), entry.Text);
                }
            }

            clipper.End();
            clipper.Destroy();
        }

        // Measure with the same line breaks used to draw. Long option lists wrap before
        // consuming the space reserved for the editable answer.
        private int LayoutPrompt(float width, bool draw, out string? clicked)
        {
            clicked = null;
            float used = 0f;
            int rows = 1;
            foreach (PromptSegment part in _prompt)
            {
                float size = ImGui.CalcTextSize(part.Text).X;
                if (used > 0f && used + size > width)
                {
                    rows++;
                    used = 0f;
                }
                if (draw)
                {
                    if (used > 0f) ImGui.SameLine(0f, 0f);
                    if (part.Keyword == null)
                        ImGui.TextUnformatted(part.Text);
                    else if (RenderKeyword(part.Keyword))
                        clicked = part.Keyword.GlobalName;
                }
                used += size;
            }

            float gap = ImGui.CalcTextSize(" ").X;
            if (used + gap + 100f * _scale > width)
                rows++;
            else if (draw)
                ImGui.SameLine(0f, gap);
            return rows;
        }

        private static bool RenderKeyword(Keyword keyword)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.AccentBright);
            bool clicked = ImGui.Button(keyword.Display);
            ImGui.PopStyleColor();

            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (keyword.Abbreviation.Length > 0)
                    ImGui.SetTooltip($"Type {keyword.Abbreviation}");
            }

            Vector2 start = ImGui.GetItemRectMin() with { Y = ImGui.GetItemRectMax().Y - 1f };
            foreach (KeywordSegment run in keyword.DisplaySegments)
            {
                Vector2 end = start + new Vector2(ImGui.CalcTextSize(run.Text).X, 0f);
                if (run.IsAbbreviation)
                    ImGui.GetWindowDrawList().AddLine(start, end, ImGui.GetColorU32(ImGuiTheme.AccentBright));
                start = end;
            }
            return clicked;
        }

        private unsafe float RenderPromptLine()
        {
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
            ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.Accent);
            LayoutPrompt(ImGui.GetContentRegionAvail().X, draw: true, out string? clicked);
            ImGui.PopStyleColor(2);

            ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.Border, Vector4.Zero);
            ImGui.SetNextItemWidth(-1f);
            if (_focusCommandLine)
            {
                ImGui.SetKeyboardFocusHere();
                _focusCommandLine = false;
            }

            ImGui.PushID(_inputRevision);
            bool submitted = ImGui.InputText("##CommandInput", ref _commandText, CommandInputCapacity,
                ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CallbackCompletion |
                ImGuiInputTextFlags.CallbackHistory | ImGuiInputTextFlags.CallbackAlways |
                ImGuiInputTextFlags.CallbackCharFilter, HandleCommandKeys);
            _editing = ImGui.IsItemActive();
            ImGui.PopID();
            Vector2 position = ImGui.GetItemRectMin();
            ImGui.PopStyleColor(2);
            ImGui.PopStyleVar();

            InputAction requested = _requested;
            _requested = InputAction.None;
            if (clicked != null)
                Run(clicked);
            else if (requested == InputAction.Browse)
            {
                if (_completions.Count > 0) DismissCompletions();
                else RefreshCompletions(browse: true);
                _focusCommandLine = !_editing;
            }
            else if (submitted || requested == InputAction.Enter ||
                     requested == InputAction.Space && !string.IsNullOrWhiteSpace(_commandText))
            {
                RefreshCompletions();
                if (_completionIndex < 0)
                    Cancel(); // No answer was chosen from an empty-prefix Ctrl+Space list.
                else
                    Run(SelectedAnswer ?? _commandText);
            }
            else if (_editing)
            {
                RefreshCompletions();
                // Draw the suffix without altering the editable buffer or the selection.
                if (SelectedAnswer is { } answer && answer.Length > _commandText.Length &&
                    answer.StartsWith(_commandText, StringComparison.OrdinalIgnoreCase) &&
                    ImGui.CalcTextSize(answer).X < ImGui.GetItemRectSize().X)
                {
                    Vector2 suffix = position + new Vector2(ImGui.CalcTextSize(_commandText).X, 0f);
                    ImGui.GetWindowDrawList().AddText(suffix, ImGui.GetColorU32(ImGuiTheme.TextDim), answer[_commandText.Length..]);
                }
            }
            return position.X;
        }

        private string? SelectedAnswer => _session.SuggestedAnswer(_completions, _completionIndex, _selected);

        // ImGui owns its own edit buffer while focused. Updating the managed string
        // alone would lose the completion or recalled history on the next frame.
        private unsafe int HandleCommandKeys(ImGuiInputTextCallbackData* native)
        {
            var data = new ImGuiInputTextCallbackDataPtr(native);
            if (data.EventFlag == ImGuiInputTextFlags.CallbackCharFilter)
                return data.EventChar == ' ' && _requested is InputAction.Space or InputAction.Browse ? 1 : 0;

            if (_restoreCaret)
            {
                data.SelectionStart = data.SelectionEnd = data.CursorPos = data.BufTextLen;
                _restoreCaret = false;
            }

            // ImGui invokes CallbackCompletion for Tab only without modifiers.
            bool reverseTab = ImGui.GetIO().KeyShift && ImGui.IsKeyPressed(ImGuiKey.Tab);
            if (data.EventFlag == ImGuiInputTextFlags.CallbackAlways && !reverseTab)
                return 0;
            bool tab = data.EventKey == ImGuiKey.Tab || reverseTab;
            int direction = data.EventKey == ImGuiKey.UpArrow || reverseTab ? -1 : 1;
            if (tab && _completions.Count == 0)
                RefreshCompletions(browse: true);

            string text;
            if (_completions.Count > 0)
            {
                int start = _completionIndex < 0 || tab && !_selected
                    ? direction > 0 ? -1 : 0 : _completionIndex;
                _completionIndex = (start + direction + _completions.Count) % _completions.Count;
                _selected = _scrollToCompletion = true;
                if (!tab) return 0;
                text = _completions[_completionIndex].Insert;
            }
            else if (!tab)
                text = _session.Recall(direction);
            else
                return 0;

            data.DeleteChars(0, data.BufTextLen);
            data.InsertChars(0, text);
            _completionPrefix = text;
            return 0;
        }

        private void RefreshCompletions(bool browse = false)
        {
            if (!browse && _commandText == _completionPrefix)
                return;

            _completionPrefix = _commandText;
            _completions = _session.Complete(_commandText, browse);
            _completionIndex = browse && _completions.Count > 0 && string.IsNullOrWhiteSpace(_commandText) ? -1 : 0;
            _selected = false;
            _scrollToCompletion = true;
        }

        private void DismissCompletions()
        {
            _completions = [];
            _completionIndex = 0;
            _selected = false;
            _completionPrefix = _commandText;
        }

        private void ResetInput()
        {
            // Space and Escape can leave the old native edit buffer active.
            _inputRevision++;
            _restoreCaret = _commandText.Length > 0;
            _requested = InputAction.None;
            _focusCommandLine = true;
        }

        private void RenderCompletionPopup(float inputLeft, float anchorTop, float anchorBottom)
        {
            if (_completions.Count == 0)
                return;

            float rowHeight = ImGui.GetTextLineHeightWithSpacing();
            float height = Math.Min(9, _completions.Count) * rowHeight + ImGui.GetStyle().WindowPadding.Y * 2f;
            Vector2 screen = ImGui.GetIO().DisplaySize;
            float width = MathF.Min(screen.X, MathF.Round(560f * _scale));
            float left = MathF.Min(inputLeft, screen.X - width);
            bool below = anchorTop < height && screen.Y - anchorBottom > anchorTop;
            height = MathF.Min(below ? screen.Y - anchorBottom : anchorTop, height);
            ImGui.SetNextWindowPos(new Vector2(left, below ? anchorBottom : anchorTop - height), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, ImGuiTheme.SurfaceDeep with { W = 0.97f });

            // Keep the list in front of the history while the editor retains the keyboard.
            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize |
                ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing;
            if (ImGui.Begin("##CommandCompletions", flags))
            {
                if (_scrollToCompletion && _completionIndex <= 0)
                    ImGui.SetScrollY(0f);

                if (!_editing && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !ImGui.IsWindowHovered())
                    DismissCompletions();

                for (int i = 0; i < _completions.Count; i++)
                {
                    CommandCompletion completion = _completions[i];
                    if (ImGui.Selectable($"{completion.Display}##completion{i}", i == _completionIndex))
                    {
                        Run(completion.Insert);
                        break;
                    }
                    if (_scrollToCompletion && i == _completionIndex && !ImGui.IsItemVisible())
                        ImGui.SetScrollHereY();
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{completion.Group} · {completion.Detail}");

                    ImGui.SameLine(MathF.Round(175f * _scale));
                    ImGui.TextDisabled(completion.Detail);
                }
                _scrollToCompletion = false;
            }

            ImGui.End();
            ImGui.PopStyleColor();
        }

        private void RenderContextMenu()
        {
            if (!ImGui.BeginPopupContextWindow("##CommandContext"))
                return;

            if (ImGui.BeginMenu("Recent commands"))
            {
                RenderRecentItems(_session.RecentCommands, Activate);
                ImGui.EndMenu();
            }

            if (ImGui.BeginMenu("Recent input"))
            {
                RenderRecentItems(_session.RecentInput, Run);
                ImGui.EndMenu();
            }

            ImGui.Separator();
            if (ImGui.MenuItem("Copy history"))
                ImGui.SetClipboardText(_session.HistoryText);

            if (ImGui.MenuItem("Clear history"))
                _session.ClearHistory();

            ImGui.Separator();
            if (ImGui.MenuItem("Expanded history", "F2"))
                ToggleHistoryWindow();

            ImGui.EndPopup();
        }

        private static void RenderRecentItems(IEnumerable<string> commands, Action<string> select)
        {
            bool any = false;
            foreach (string command in commands.Take(12))
            {
                any = true;
                if (ImGui.MenuItem(command))
                    select(command);
            }

            if (!any)
                ImGui.TextDisabled("Nothing yet");
        }

        // ── Status bar ──────────────────────────────────────────────────────────

        private float RenderStatusBar(int width, int height, ViewerStatusSnapshot status)
        {
            float barHeight = ImGui.GetFrameHeight();
            ImGui.SetNextWindowPos(new Vector2(0f, height - barHeight), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(width, barHeight), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f * _scale, 2f * _scale));
            // A graphite strip, like the Avalonia status bar — not a solid accent band.
            ImGui.PushStyleColor(ImGuiCol.WindowBg, ImGuiTheme.SurfaceAlt);

            if (ImGui.Begin("##CloudScopeStatusBar", FixedPanelFlags))
            {
                StatusItem(status.HasCloud ? $"{status.PointCountText} pts" : "No point cloud");
                StatusItem(status.Mode.ToString());
                StatusItem(status.ActiveTool.ToString());
                StatusItem(status.CurrentLabel.Length > 0 ? $"Label: {status.CurrentLabel}" : "Label: —");
                StatusItem($"Instance: {status.InstanceText}");
                StatusItem(status.ProjectionText);
                StatusItem($"{status.Fps:0} fps");
            }

            ImGui.End();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();
            return barHeight;
        }

        private static void StatusItem(string text)
        {
            ImGui.TextUnformatted(text);
            ImGui.SameLine();
            ImGui.TextDisabled("·");
            ImGui.SameLine();
        }

        // ── Expanded history (F2) ───────────────────────────────────────────────

        private void RenderHistoryWindow(int width, int height)
        {
            if (!_viewer.CommandHistoryVisible)
                return;

            bool open = true;
            ImGui.SetNextWindowSize(new Vector2(width * 0.6f, height * 0.5f), ImGuiCond.FirstUseEver);
            if (ImGui.Begin("Command history", ref open))
            {
                if (ImGui.Button("Copy all"))
                    ImGui.SetClipboardText(_session.HistoryText);

                ImGui.SameLine();
                if (ImGui.Button("Close"))
                    open = false;

                ImGui.Separator();
                PushMono();
                RenderEntries(_session.History);
                PopMono();
            }

            ImGui.End();
            _viewer.CommandHistoryVisible = open;
        }

        // ── Label registry ──────────────────────────────────────────────────────

        private void RenderLabelWindow()
        {
            if (!_viewer.LabelWindowVisible)
                return;

            bool open = true;
            ImGui.SetNextWindowSize(new Vector2(360f * _scale, 420f * _scale), ImGuiCond.FirstUseEver);
            if (ImGui.Begin("Label registry", ref open))
            {
                ImGui.TextDisabled("Map label names to LAS classification codes.");
                ImGui.Separator();

                foreach (LabelDefinition def in _viewer.LabelRegistry.Definitions)
                {
                    ImGui.PushID(def.Name);
                    ImGui.ColorButton("##swatch", new Vector4(def.Color.X, def.Color.Y, def.Color.Z, 1f),
                        ImGuiColorEditFlags.NoTooltip, new Vector2(16f * _scale, 16f * _scale));
                    ImGui.SameLine();
                    bool active = string.Equals(def.Name, _viewer.CurrentLabel, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable($"{def.Name}  (class {def.Code})", active))
                        Activate($"LABEL {def.Name}");
                    ImGui.PopID();
                }

                ImGui.Separator();
                ImGui.TextDisabled($"Active instance: {_viewer.CurrentInstanceId?.ToString() ?? "none"}");
                ImGui.SetNextItemWidth(120f * _scale);
                ImGui.InputInt("Instance id", ref _instanceIdInput);
                _instanceIdInput = Math.Max(0, _instanceIdInput);
                if (ImGui.Button("Clear instance"))
                    Activate("INSTANCE CLEAR");
                ImGui.SameLine();
                if (ImGui.Button("Set instance"))
                    Activate($"INSTANCE {_instanceIdInput}");

                ImGui.Separator();
                ImGui.TextUnformatted("Add / update");
                ImGui.SetNextItemWidth(180f * _scale);
                ImGui.InputText("Name", ref _labelNameInput, 64);
                ImGui.SetNextItemWidth(120f * _scale);
                ImGui.InputInt("Class code", ref _labelCodeInput);
                _labelCodeInput = Math.Clamp(_labelCodeInput, 0, 255);
                if (ImGui.Button("Define") && _labelNameInput.Trim().Length > 0)
                    Activate($"LABELDEF {_labelNameInput.Trim()} {_labelCodeInput}");
            }

            ImGui.End();
            _viewer.LabelWindowVisible = open;
        }

        // ── Plumbing ────────────────────────────────────────────────────────────

        private const ImGuiWindowFlags FixedPanelFlags =
            ImGuiWindowFlags.NoDecoration |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoBringToFrontOnFocus;

        private static void PushMono()
        {
            if (ImGuiTheme.HasMonoFont)
                ImGui.PushFont(ImGuiTheme.MonoFont);
        }

        private static void PopMono()
        {
            if (ImGuiTheme.HasMonoFont)
                ImGui.PopFont();
        }

        private void Run(string command)
        {
            _session.Submit(command);
            _autoScrollHistory = true;
            _commandText = "";
            DismissCompletions();
            ResetInput();
        }

        private void OpenLas()
        {
            Run("OPEN");
            if (!WindowsOpenFileDialog.IsAvailable)
                return;

            string? path = WindowsOpenFileDialog.PickLasFile();
            Run(path != null ? $"\"{path}\"" : "CANCEL");
        }
    }
}
