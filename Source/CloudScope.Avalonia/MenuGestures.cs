using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;

namespace CloudScope.Avalonia;

/// <summary>
/// Turns the menu model's shortcuts into working key bindings. Avalonia's own
/// <c>MenuItem.InputGesture</c> only draws the shortcut next to the item, so without this the
/// accelerators the menu advertises on Windows and Linux would do nothing. macOS needs none of
/// it: the native menu bar dispatches its own gestures.
/// </summary>
internal static class MenuGestures
{
    public static void Register(Window window, MenuItem item, KeyGesture gesture, Action activate)
    {
        item.InputGesture = gesture;
        window.KeyBindings.Add(new KeyBinding
        {
            Gesture = gesture,
            Command = new ActivateCommand(item, activate)
        });
    }

    private sealed class ActivateCommand(MenuItem item, Action activate) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => item.IsEnabled;

        public void Execute(object? parameter) => activate();
    }
}
