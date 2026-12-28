using CloudScope;
using CloudScope.Commands;
using CloudScope.Ui;

internal static class CompletionChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        using var viewer = new ViewerController(1024, 768, HeadlessRenderBackend.Create());
        var commands = new ViewerCommandDispatcher(viewer);
        var session = new CommandLineSession(new DelegatingCommandExecutor(() => commands, "Not ready"));
        var missed = commands.KnownCommandNames.Where(name =>
            session.Complete(name.ToLowerInvariant()).FirstOrDefault()?.Insert != name).ToArray();
        check("All command names and exact aliases win over longer prefixes and recency",
            missed.Length == 0, string.Join(", ", missed));
        check("SETVAR followed by a space offers variable names",
            session.Complete("setvar ").Any(c => c.Kind == CompletionKind.Variable), "");
        check("HELP can search for a command without losing the HELP prefix",
            session.Complete("help zo").FirstOrDefault()?.Insert == "HELP ZOOM", "");
        session.Submit("SETVAR");
        check("The active variable prompt inserts just the name",
            session.Complete("linet").FirstOrDefault()?.Insert == "LINETYPE", "");
        commands.CancelActive();

        var options = new PromptOptions("Answer [Cut/Other]:",
            new Keyword("CUT", "CUT"), new Keyword("RETURN", "ReTurn", "BACK"));
        var segments = PromptLayout.Split(options.Message, options);
        check("Layout adds omitted choices and preserves non-keyword notation",
            segments.Count(p => p.Keyword != null) == 2 && segments.Any(p => p.Text == "Other"), "");
        var names = commands.KnownCommandNames;
        var hits = CommandCompletionSource.Complete("rt", options, names);
        check("A prompt offers only its keywords, including noncontiguous capitals",
            hits is [{ Kind: CompletionKind.Keyword, Insert: "RETURN" }], "");
        check("Explicit keyword aliases are offered under the canonical answer",
            CommandCompletionSource.Complete("BaCk", options, names).FirstOrDefault()?.Insert == "RETURN", "");

        session.Submit("PLINE");
        check("Coordinates and free text are not completed as commands", session.Complete("open").Count == 0, "");
        check("A transparent command keeps its apostrophe at a point prompt",
            session.Complete("'hist").FirstOrDefault()?.Insert == "'HISTORY" && session.Complete("'pline").Count == 0, "");
        var point = session.ActiveOptions;
        check("Menu actions cannot replace an arbitrary answer", session.HandleDuringPrompt("OPEN") &&
            session.ActiveOptions == point && session.HandleDuringPrompt("HELP") && session.ActiveOptions == point, "");
        commands.CancelActive();
        var search = session.Complete("ine");
        check("Recent substring matches still need a selection", search.Count > 0 &&
            session.SuggestedAnswer(search, 0, false) == null &&
            session.SuggestedAnswer(search, 0, true) == "PLINE", "");
    }
}
