using Avalonia.Controls;
using Avalonia.Input;
using CloudScope.Commands;

namespace CloudScope.Avalonia;

/// <summary>Adapts the shared command model to native or Avalonia menus and accelerators.</summary>
internal sealed class WorkspaceMenu(Window owner, Menu menuControl, bool native, Action<string> activate)
{
    private readonly List<Action<bool>> _cloudActions = [];
    private readonly List<(string State, Action<bool> SetChecked)> _checkMarks = [];

    public void Build()
    {
        IReadOnlyList<CommandMenuEntry> model = CommandMenu.Build();

        if (native)
            NativeMenu.SetMenu(owner, BuildNativeMenu(model));
        else
        {
            foreach (CommandMenuEntry group in model)
                menuControl.Items.Add(BuildMenuItem(group));
        }

        UpdateState(ViewerStatusSnapshot.Empty);
    }

    public void UpdateState(ViewerStatusSnapshot status)
    {
        foreach (var setEnabled in _cloudActions)
            setEnabled(status.HasCloud);

        foreach (var (state, setChecked) in _checkMarks)
            setChecked(CommandMenu.IsChecked(state, status));
    }

    private MenuItem BuildMenuItem(CommandMenuEntry entry)
    {
        var item = new MenuItem { Header = entry.Header };

        if (entry.IsSubmenu)
        {
            foreach (CommandMenuEntry child in entry.Items)
            {
                if (child.IsSeparator)
                    item.Items.Add(new Separator());
                else
                    item.Items.Add(BuildMenuItem(child));
            }

            return item;
        }

        if (ParseGesture(entry.Shortcut) is { } gesture)
            MenuGestures.Register(owner, item, gesture, () => activate(entry.Command));

        if (entry.RequiresCloud)
            _cloudActions.Add(enabled => item.IsEnabled = enabled);
        if (entry.CheckState.Length > 0)
        {
            item.ToggleType = MenuItemToggleType.CheckBox;
            _checkMarks.Add((entry.CheckState, value => item.IsChecked = value));
        }

        item.Click += (_, _) => activate(entry.Command);
        return item;
    }

    private NativeMenu BuildNativeMenu(IReadOnlyList<CommandMenuEntry> model)
    {
        var menu = new NativeMenu();
        foreach (CommandMenuEntry entry in model)
            menu.Add(BuildNativeItem(entry));

        return menu;
    }

    private NativeMenuItemBase BuildNativeItem(CommandMenuEntry entry)
    {
        if (entry.IsSeparator)
            return new NativeMenuItemSeparator();

        var item = new NativeMenuItem(entry.Header);
        if (entry.IsSubmenu)
        {
            item.Menu = BuildNativeMenu(entry.Items);
            return item;
        }

        if (ParseGesture(entry.Shortcut) is { } gesture)
            item.Gesture = gesture;

        if (entry.RequiresCloud)
            _cloudActions.Add(enabled => item.IsEnabled = enabled);
        if (entry.CheckState.Length > 0)
        {
            item.ToggleType = MenuItemToggleType.CheckBox;
            _checkMarks.Add((entry.CheckState, value => item.IsChecked = value));
        }

        item.Click += (_, _) => activate(entry.Command);
        return item;
    }

    // "Mod" is Cmd on macOS and Ctrl elsewhere, so one menu model serves both platforms.
    private KeyGesture? ParseGesture(string shortcut)
    {
        if (shortcut.Length == 0) return null;
        string text = shortcut.Replace("Mod+", native ? "Meta+" : "Ctrl+");

        // Avalonia names the number-row keys D0..D9, so a shortcut written the way it is read
        // out loud ("Mod+9") would otherwise fail to parse and silently lose its accelerator.
        if (text.Length > 1 && text[^2] == '+' && char.IsAsciiDigit(text[^1]))
            text = text[..^1] + "D" + text[^1];

        try
        {
            return KeyGesture.Parse(text);
        }
        catch (Exception)
        {
            // A shortcut this platform cannot express is not worth failing startup over.
            return null;
        }
    }
}
