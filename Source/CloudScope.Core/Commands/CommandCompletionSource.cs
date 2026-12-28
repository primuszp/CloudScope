namespace CloudScope.Commands;

public enum CompletionKind { Keyword, Command, Alias, Variable }

/// <summary>Insert is the entire answer, including any command prefix the user has typed.</summary>
public sealed record CommandCompletion(CompletionKind Kind, string Insert, string Display, string Detail = "")
{
    public string Group { get; init; } = "";
    public bool RequiresSelection { get; init; }
}

/// <summary>Only suggest answers that belong to the current input context.</summary>
public static class CommandCompletionSource
{
    private const int SubstringMatch = 1000;

    public static IReadOnlyList<CommandCompletion> Complete(
        string prefix,
        PromptOptions? activeOptions,
        IReadOnlyCollection<string>? knownCommandNames,
        Func<string, string>? resolveGlobalName = null,
        int limit = 12,
        IReadOnlyCollection<SystemVariable>? variables = null,
        IReadOnlyCollection<string>? recentCommands = null,
        ICommandExecutor? executor = null,
        bool browse = false)
    {
        string typed = prefix.TrimStart();
        if (typed.Length == 0 && !browse) return [];
        bool transparent = typed.StartsWith('\'');
        string lead = transparent ? "'" : "";
        if (transparent) typed = typed[1..].TrimStart();

        bool commands = activeOptions == null || transparent || activeOptions.Completion == PromptCompletion.Command;
        bool variableNames = !transparent && activeOptions?.Completion == PromptCompletion.Variable;
        bool topLevel = activeOptions == null && !transparent;
        int split = typed.IndexOfAny([' ', '\t']);
        if (commands && split >= 0)
        {
            string name = typed[..split].ToUpperInvariant();
            if (name is not ("GETVAR" or "SETVAR" or "HELP" or "?")) return [];
            if (transparent && executor?.IsTransparentCommand(name) != true) return [];
            lead += name + " ";
            typed = typed[(split + 1)..].TrimStart();
            variableNames = name is "GETVAR" or "SETVAR";
            commands = !variableNames;
            topLevel = false;
        }

        var results = new List<(int Rank, CommandCompletion Item)>();
        if (activeOptions != null && !transparent)
        {
            foreach (var keyword in activeOptions.Keywords)
            {
                int rank = keyword.Matches(typed) ? 0 : Math.Min(Match(keyword.GlobalName), Match(keyword.Display));
                rank = Math.Min(rank, Match(keyword.Abbreviation));
                foreach (string alias in keyword.Aliases) rank = Math.Min(rank, Match(alias));
                if (rank == int.MaxValue) continue;
                string detail = keyword.Abbreviation.Length > 0 ? $"Type {keyword.Abbreviation}" : keyword.GlobalName;
                results.Add((rank, new(CompletionKind.Keyword, keyword.GlobalName, keyword.Display, detail)
                { Group = keyword.GlobalName == activeOptions.DefaultKeyword ? "Default" : "Option",
                  RequiresSelection = RequiresSelection(rank) }));
            }
        }

        if (commands)
        {
            foreach (string name in knownCommandNames ?? [])
            {
                int rank = Match(name);
                if (rank == int.MaxValue || (transparent && lead == "'" && executor?.IsTransparentCommand(name) != true))
                    continue;

                string global = resolveGlobalName?.Invoke(name) ?? "";
                bool alias = global.Length > 0 && !global.Equals(name, StringComparison.OrdinalIgnoreCase);
                if (browse && typed.Length == 0 && alias) continue;
                CommandDescriptor? info = null;
                executor?.TryGetCommand(name, out info);
                string detail = alias ? global : info?.Summary ?? "Command";
                if (alias && info != null) detail += " · " + info.Summary;
                if (!alias && info?.Aliases.Count > 0) detail = info.AliasText + " · " + detail;
                results.Add((rank + (alias ? 50 : 0) + RecentBonus(name, recentCommands),
                    new(alias ? CompletionKind.Alias : CompletionKind.Command, lead + name, name, detail)
                    { Group = alias ? "Alias" : info?.Group.ToString() ?? "Command",
                      RequiresSelection = RequiresSelection(rank) }));
            }
        }

        if (variableNames || topLevel)
        {
            foreach (var variable in variables ?? [])
            {
                int rank = Match(variable.Name);
                if (rank == int.MaxValue) continue;
                string insert = (topLevel ? "SETVAR " : lead) + variable.Name;
                results.Add((rank + 25, new(CompletionKind.Variable, insert, variable.Name,
                    $"{variable.Value} · {variable.Description}")
                    { Group = variable.IsReadOnly ? "Read-only" : "Variable", RequiresSelection = RequiresSelection(rank) }));
            }
        }

        var ordered = browse && typed.Length == 0 && commands
            ? results.OrderBy(x => x.Item.Group, StringComparer.OrdinalIgnoreCase)
            : results.OrderBy(x => x.Rank).ThenBy(x => x.Item.Display.Length);
        return ordered.ThenBy(x => x.Item.Display, StringComparer.OrdinalIgnoreCase)
            .Take(limit).Select(x => x.Item).ToArray();

        bool RequiresSelection(int rank) => rank == SubstringMatch || typed.Length == 0;

        int Match(string value)
        {
            if (value.Equals(typed, StringComparison.OrdinalIgnoreCase)) return 0;
            if (value.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return 100;
            return value.Contains(typed, StringComparison.OrdinalIgnoreCase) ? SubstringMatch : int.MaxValue;
        }
    }

    private static int RecentBonus(string name, IReadOnlyCollection<string>? recent)
    {
        if (recent == null) return 0;
        int index = 0;
        foreach (string entry in recent)
        {
            if (entry.Equals(name, StringComparison.OrdinalIgnoreCase)) return index - 20;
            if (++index == 20) break;
        }
        return 0;
    }
}
