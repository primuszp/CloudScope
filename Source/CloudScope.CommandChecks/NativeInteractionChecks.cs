using CloudScope;
using CloudScope.Ui;

internal static class NativeInteractionChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        using var viewer = new ViewerController(1280, 720, new HeadlessBackend());
        viewer.Load();
        var commands = new ViewerCommandDispatcher(viewer);
        var keyboard = new ViewerKeyboardState();
        foreach (string name in new[] { "Top", "Bottom", "Front", "Back", "Left", "Right", "Isometric" })
        {
            commands.Execute("VIEW " + name);
            check($"On-demand view {name} requests animation frames", viewer.NeedsContinuousFrames, "");
            int frames = 0;
            while (viewer.NeedsContinuousFrames && frames++ < 120) viewer.UpdateFrame(1f / 60, keyboard);
            check($"On-demand view {name} reaches its real orientation and settles", frames < 120 && viewer.Status.ViewName == name && !viewer.NeedsContinuousFrames, viewer.Status.ViewName);
        }
        foreach (var layout in Enum.GetValues<ViewportLayoutKind>().Except([ViewportLayoutKind.Previous]))
        {
            var cells = new ViewportBounds[ViewportLayout.Count(layout)];
            ViewportLayout.Arrange(layout, new(5, 7, 23, 17), cells);
            bool exact = cells.All(c => c.Width > 0 && c.Height > 0) && cells.Sum(c => c.Width * c.Height) == 23 * 17;
            for (int y = 7; y < 24; y++)
                for (int x = 5; x < 28; x++)
                    exact &= cells.Count(c => c.Contains(x, y)) == 1;
            if (layout == ViewportLayoutKind.TwoHorizontal) exact &= cells[0] == new ViewportBounds(5, 7, 23, 8);
            if (layout == ViewportLayoutKind.TwoVertical) exact &= cells[0] == new ViewportBounds(5, 7, 11, 17);
            check($"Layout {layout} tiles an odd, inset drawing area without gaps or overlap", exact, "");
        }
        bool numericLayouts = true;
        for (int i = 3; i <= 9; i++)
        {
            commands.Execute($"VPORTS {i} Back");
            var saved = viewer.CaptureProject().Workspace;
            numericLayouts &= ViewportLayout.Count((ViewportLayoutKind)saved.Layout) == i && saved.AuxiliaryView == (int)ViewportViewKind.Back;
        }
        check("Numbered viewport commands and view aliases survive project capture", numericLayouts, "");
        commands.Execute("VPORTS Four Top");
        commands.Execute("VIEW Front");
        for (int frame = 0; frame < 120 && viewer.NeedsContinuousFrames; frame++) viewer.UpdateFrame(1f / 60, keyboard);
        check("Split-viewport view label follows the active camera", viewer.Status.ViewName == "Front", viewer.Status.ViewName);
        commands.Execute("VPORTS Single Top");
        keyboard.KeyDown(ViewerKey.W);
        viewer.UpdateFrame(1f / 60, keyboard);
        check("Held navigation keeps an on-demand viewport rendering", viewer.NeedsContinuousFrames, "");
        keyboard.KeyUp(ViewerKey.W);
        viewer.UpdateFrame(1f / 60, keyboard);
        check("Navigation release returns the viewport to idle", !viewer.NeedsContinuousFrames, "");

        var camera = new OrbitCamera();
        camera.SetViewportSize(1280, 720);
        camera.FitToCloud(10);
        var input = new CameraInputController();
        var keys = new ViewerKeyboardState();
        keys.KeyDown(ViewerKey.W);
        var before = camera.SaveState();
        input.UpdateFrame(3600, keys, camera, 10, false, 1280, 720, false);
        var after = camera.SaveState();
        check("First input after a long idle period cannot jump across the scene", (after.Translation - before.Translation).Length < 100, "");
        before = camera.SaveState();
        input.UpdateFrame(1f / 60, keys, camera, 10, false, 1280, 720, false, acceptsKeyboard: false);
        check("Inactive viewports do not consume keyboard navigation", camera.SaveState().Translation == before.Translation && !input.NeedsContinuousFrames, "");
        camera.SetTopView();
        camera.TickTransition(1);
        camera.OrbitBy(-720, 0);
        check("View names handle complete negative rotations", camera.ViewName == "Top", camera.ViewName);
        camera.SetFrontView();
        camera.OrbitBy(10, 0);
        check("Explicit orbit cancels an older view transition", !camera.IsTransitioning && camera.ViewName == "Custom", camera.ViewName);
    }
}
