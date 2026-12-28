namespace CloudScope.Commands;

public enum PromptSegmentKind { Text, Keyword }

/// <summary>One literal or clickable part of a live prompt.</summary>
public sealed record PromptSegment(PromptSegmentKind Kind, string Text, Keyword? Keyword = null, bool IsDefault = false);

public static class PromptLayout
{
    /// <summary>Follow the displayed order, preserving range notation and exposing omitted choices.</summary>
    public static IReadOnlyList<PromptSegment> Split(string message, PromptOptions? options)
    {
        if (options is not { Keywords.Count: > 0 })
            return [new(PromptSegmentKind.Text, message)];

        int open = message.IndexOf('[');
        int close = open < 0 ? -1 : message.IndexOf(']', open + 1);
        var parts = new List<PromptSegment>();
        var remaining = options.Keywords.ToList();
        void Text(string text) => parts.Add(new(PromptSegmentKind.Text, text));
        void Choice(Keyword keyword) => parts.Add(new(PromptSegmentKind.Keyword, keyword.Display, keyword,
            keyword.GlobalName.Equals(options.DefaultKeyword, StringComparison.OrdinalIgnoreCase)));

        Text(close < 0 ? message + " [" : message[..(open + 1)]);
        if (close >= 0)
        {
            foreach (string token in message[(open + 1)..close].Split('/',
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (parts.Count > 1) Text("/");
                var keyword = remaining.Find(k => k.Matches(token));
                if (keyword == null) Text(token);
                else
                {
                    Choice(keyword);
                    remaining.Remove(keyword);
                }
            }
        }
        foreach (var keyword in remaining)
        {
            if (parts.Count > 1) Text("/");
            Choice(keyword);
        }
        Text(close < 0 ? "]" : message[close..]);
        return parts;
    }
}
