using Avalonia.Controls;
using Avalonia.Media;
using CloudScope.Avalonia.Hosting.Platform;

namespace CloudScope.Avalonia.Hosting;

public sealed class ViewportInputHost : Border
{
    private readonly HostController _hostController;

    public ViewportInputHost(HostController hostController, Control? viewportOverride = null)
    {
        _hostController = hostController;
        Background = Brushes.Transparent;
        Focusable = true;
        Child = viewportOverride ?? EmbeddedViewerHostFactory.Create(hostController);

        // MainWindow routes keys once, including text intended for an active prompt.
        PointerPressed += (_, _) => Focus();
    }

    public void FocusViewer()
    {
        Focus();
        _hostController.FocusViewer();
    }
}
