using CloudScope;
using CloudScope.Commands;
using CloudScope.Ui.Commands;

internal static class CommandAccessChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        using var viewer = new ViewerController(200, 200, new HeadlessBackend());
        viewer.Load();
        viewer.LoadPointCloud([new PointData()]);
        var runtime = new CommandRuntime(viewer, new ViewerCommands());
        var menu = Actions(CommandMenu.Build()).ToArray();
        var panels = CommandRibbon.Build().SelectMany(tab => tab.Panels).ToArray();
        var buttons = panels.SelectMany(panel => panel.Buttons).ToArray();
        bool NeedsCloud(string text) => runtime.TryGetCommand(CommandText.FirstWord(text), out var command)
            && command.Scope == CommandScope.Document;

        bool Known(string action) => runtime.IsKnownCommand(CommandText.FirstWord(action));
        check($"menu commands resolve ({menu.Length} entries)", menu.All(a => Known(a.Command)),
            string.Join(", ", menu.Where(a => !Known(a.Command)).Select(a => a.Command)));
        check($"ribbon commands resolve ({buttons.Length} buttons)", buttons.All(b => Known(b.Command)),
            string.Join(", ", buttons.Where(b => !Known(b.Command)).Select(b => b.Command)));
        check("ribbon buttons name an icon", buttons.All(b => b.Icon.Length > 0), "");

        // Validate preset answers against the real prompts. Stop before executing the action
        // itself, including writes, exports and changes to the local API.
        var presets = menu.Select(a => a.Command).Concat(buttons.Select(b => b.Command))
            .Where(s => s.Contains(' ')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var invalid = new List<string>();
        foreach (string preset in presets)
        {
            string[] words = preset.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            runtime.Execute(words[0] == "ATTRIBUTES" ? "ATTRIBUTES ?" : words[0]);
            for (int i = 1; i < words.Length; i++)
            {
                if (runtime.ActiveStep is not { } step || (step.Options.Resolve(words[i]) == null &&
                    !((step is PromptIntegerStep or PromptDoubleStep || preset == "SETVAR ? *") && step.Accept(words[i]))))
                {
                    invalid.Add(preset);
                    break;
                }
                if (i < words.Length - 1) runtime.Execute(words[i]);
            }
            runtime.CancelActive();
        }
        check($"Preset arguments match their prompts ({presets.Length} actions)", invalid.Count == 0,
            string.Join(", ", invalid));

        var names = menu.Select(item => runtime.ResolveGlobalName(CommandText.FirstWord(item.Command)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = runtime.Commands.Select(c => c.GlobalName).Where(name => !names.Contains(name)).ToArray();
        check("All registered commands have a menu entry", missing.Length == 0, string.Join(", ", missing));
        var repeated = menu.Select(a => a.Shortcut).Where(key => key.Length > 0)
            .GroupBy(key => key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
        check("Menu shortcuts are unique", repeated.Length == 0, string.Join(", ", repeated));

        string[] menuErrors = menu.Where(item => item.RequiresCloud != NeedsCloud(item.Command))
            .Select(item => item.Command).ToArray();
        string[] ribbonErrors = buttons.Where(button => button.RequiresCloud != NeedsCloud(button.Command))
            .Select(button => button.Command).ToArray();
        check("Menu availability matches document scope", menuErrors.Length == 0, string.Join(", ", menuErrors));
        check("Ribbon availability matches document scope", ribbonErrors.Length == 0, string.Join(", ", ribbonErrors));

        var zoom = menu.Single(item => item.Header == "Zoom to object");
        check("Zoom to object uses the object branch",
            zoom.Command.Equals("ZOOM Object", StringComparison.OrdinalIgnoreCase), zoom.Command);
        string previousMenu = menu.Single(item => item.Header == "Previous").Command;
        string previousButton = panels.Single(panel => panel.Title == "Viewports").Buttons
            .Single(button => button.Caption == "Previous").Command;
        check("Previous viewport layout takes no view argument",
            previousMenu.Equals("VPORTS Previous", StringComparison.OrdinalIgnoreCase) &&
            previousButton.Equals(previousMenu, StringComparison.OrdinalIgnoreCase),
            $"{previousMenu}, {previousButton}");

        foreach (string command in new[] { "HISTORY", "LABELS" })
        {
            var shown = ViewerStatusSnapshot.Empty with
            {
                CommandHistoryVisible = command == "HISTORY",
                LabelWindowVisible = command == "LABELS"
            };
            string state = menu.Single(item => item.Command == command).CheckState;
            string button = buttons.Single(item => item.Command == command).CheckState;
            check($"{command} menu and ribbon follow window visibility", button == state &&
                CommandMenu.IsChecked(state, shown) && !CommandMenu.IsChecked(state, ViewerStatusSnapshot.Empty), state);
        }

        string dock = menu.Single(item => item.Command == "COMMANDLINE Dock").CheckState;
        string floating = menu.Single(item => item.Command == "COMMANDLINE Float").CheckState;
        foreach (bool detached in new[] { false, true })
        {
            var status = ViewerStatusSnapshot.Empty with { CommandLineFloating = detached };
            check($"Command line menu marks only the current position (floating = {detached})",
                CommandMenu.IsChecked(dock, status) != detached && CommandMenu.IsChecked(floating, status) == detached, "");
        }
    }

    private static IEnumerable<CommandMenuEntry> Actions(IEnumerable<CommandMenuEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.IsSubmenu)
            {
                foreach (var action in Actions(entry.Items)) yield return action;
            }
            else if (!entry.IsSeparator)
                yield return entry;
        }
    }
}
