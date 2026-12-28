using CloudScope;
using CloudScope.Commands;
using CloudScope.Ui.Commands;

internal static class KeywordAuditChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        using var viewer = new ViewerController(200, 200, new HeadlessBackend());
        viewer.Load();
        viewer.LoadPointCloud([new PointData()]);
        var commands = new CommandRuntime(viewer, new ViewerCommands());
        var session = new CommandLineSession(commands);
        string file = $"\"{typeof(KeywordAuditChecks).Assembly.Location}\"";

        // Stop at each choice, including the second and later questions of real commands.
        void Audit(string line)
        {
            var result = commands.Execute(line);
            var prompt = result.Options;
            var links = PromptLayout.Split(result.Prompt, prompt).Where(s => s.Keyword != null).ToArray();
            // A path or label name can start with a keyword and contain spaces.
            bool literal = commands.ActiveStep is PromptFileStep || line == "LABELDEF";
            bool CompletesAsExpected(string input, Keyword k)
            {
                var choices = session.Complete(input);
                return session.SuggestedAnswer(choices, 0, selected: true) == k.GlobalName
                    && session.SuggestedAnswer(choices, 0, selected: false) == (literal ? null : k.GlobalName)
                    && session.CanSubmitWithSpace(input) == !literal;
            }
            bool valid = !result.Message.Contains("Invalid option") &&
                prompt is { Keywords.Count: > 0 } && links.Length == prompt.Keywords.Count
                && prompt.Keywords.All(k =>
                    links.Count(s => s.Keyword == k && s.Text == k.Display) == 1
                    && prompt.Resolve(k.GlobalName) == k.GlobalName
                    && prompt.Resolve(k.Display) == k.GlobalName
                    && CompletesAsExpected(k.Display, k)
                    && (k.Abbreviation.Length == 0 || prompt.Resolve(k.Abbreviation.ToLowerInvariant()) == k.GlobalName
                        && CompletesAsExpected(k.Abbreviation, k))
                    && k.Aliases.All(a => prompt.Resolve(a) == k.GlobalName && CompletesAsExpected(a, k)))
                && (prompt.DefaultKeyword == null || links.Count(s => s.IsDefault) == 1);
            check($"{line} has clickable choices, unambiguous shortcuts and correct Space handling", valid, result.Prompt + " " + result.Message);
            commands.CancelActive();
        }

        string[] lines =
        [
            "VIEW", "VPORTS", "VP 2", "VP 2 H", "ZOOM", "PAN", "ORBIT", "PIVOT", "PROJECTION",
            "COLORBY", "ATTRIBUTES ?", "FILTER", "FILTER C", "FILTER I", "FILTER R", "FILTER Z", "XSECTION", "XSECTION E",
            "MEASURE", "MEASURE E", "MEASURE A test 0,0", "SURFACE", "TIN", "LAYER", "EXPORT",
            "COMMANDLINE", "EXPLORER", "PROPERTIES", "RIBBON", "UNDO", "POINTCLOUDCONFIG", "API",
            "SETVAR", "SETVAR LINETYPE", "SETVAR COLORSOURCE", "SETVAR PERSPECTIVE", "SETVAR CINSTANCE",
            "INSTANCE", "LABELDEF", "LABELDEF Tree 5", "LOADLABELS", "SAVELABELS", "SAVELABELS J",
            "GROUNDSEG 0.5 3 0.65 0.5 500", "STONEXSLAM . . 0 0 ?", $"INDEX {file}", $"INDEX {file} D",
            "ORTHO", "PLINE 0,0", "PLINE 0,0 A", "3DPOLY 0,0", "FIT", "SELECT", "SELECT B"
        ];
        foreach (string line in lines) Audit(line);
        session.Submit("SELECT Box");
        foreach (string action in new[] { "FIT Points", "FIT Ground", "SELECT Sphere", "UNDO 1" })
            check($"{action} keeps selection adjustment active", session.HandleDuringPrompt(action) &&
                session.ActiveOptions?.Resolve("CONF") == "CONFIRM", commands.CurrentPrompt);
        commands.CancelActive();
        check("Plain ATTRIBUTES still reports all attributes, and HEIGHT aliases Z",
            commands.Execute("ATTRIBUTES").Message == viewer.DescribeAttributes("ALL")
            && commands.Execute("ATTRIBUTES HEIGHT").Message == viewer.DescribeAttributes("Z"), "");

        foreach (var (line, expected) in new[] { ("ORTHO", "TOGGLE"), ("PROJECTION", "TOGGLE"), ("ZOOM", "REALTIME") })
        {
            var prompt = commands.Execute(line);
            check($"{line} accepts its displayed default on Enter", prompt.Options?.Resolve("") == expected, prompt.Prompt);
            commands.CancelActive();
        }

        commands.Execute("PLINE 0,0 1,0 1,1 A CL");
        Audit("PEDIT");
        Audit("QUIT");
        viewer.SetTool(CloudScope.Selection.SelectionToolType.Box);
        viewer.MouseDown(ViewerMouseButton.Left, 30, 30);
        viewer.MouseUp(ViewerMouseButton.Left, 150, 150);
        Audit("MOVE");
        Audit("ROTATE");
        Audit("SCALE");

        commands.Execute("SETVAR LINETYPE do");
        commands.Execute("SETVAR LINETYPE");
        commands.Execute("");
        check("SETVAR applies the selected line pattern and Enter keeps it", viewer.Variables.Read("LINETYPE") == "LINETYPE = Dotted", "");
        commands.Execute("SETVAR CLABEL Blue spruce");
        check("SETVAR preserves free text including spaces", viewer.CurrentLabel == "Blue spruce", viewer.CurrentLabel);
        check("GETVAR completes variable names", commands.Execute("GETVAR").Options?.Completion == PromptCompletion.Variable, "");
        commands.CancelActive();
        check("LABELDEF accepts the documented Color option after the class code",
            commands.Execute("LABELDEF Birch 5 C 1,0,0").Message.Contains("colour 1,0,0"), "");
        var hide = commands.Execute("COMMANDLINE of");
        var hidden = !viewer.CommandLineVisible;
        commands.Execute("COMMANDLINE o");
        check("COMMANDLINE OF hides and the existing O shortcut shows the command line",
            hidden && viewer.CommandLineVisible && hide.Message.Contains(OperatingSystem.IsMacOS() ? "⌘9" : "Ctrl+9"), hide.Message);
    }
}
