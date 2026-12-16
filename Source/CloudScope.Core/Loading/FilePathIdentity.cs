namespace CloudScope.Loading;

/// <summary>Conservative path comparison for protecting source files during atomic export.</summary>
public static class FilePathIdentity
{
    public static StringComparer Comparer { get; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static bool SamePath(string first, string second) =>
        !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second) &&
        Comparer.Equals(Path.GetFullPath(first), Path.GetFullPath(second));
}
