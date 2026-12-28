namespace CloudScope.Loading;

/// <summary>Conservative path comparison for protecting source files during atomic export.</summary>
public static class FilePathIdentity
{
    public static StringComparer Comparer { get; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static bool SamePath(string first, string second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)) return false;
        string a = Path.GetFullPath(first), b = Path.GetFullPath(second);
        if (Comparer.Equals(a, b)) return true;
        return File.Exists(a) && File.Exists(b) && Comparer.Equals(ResolveFile(a), ResolveFile(b));
    }

    private static string ResolveFile(string path)
    {
        // A linked parent can name the very same directory entry under a different absolute path.
        var file = new FileInfo(File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path);
        return Path.Combine(ResolveDirectory(file.Directory!), file.Name);
    }

    private static string ResolveDirectory(DirectoryInfo directory)
    {
        if (directory.Parent == null) return directory.FullName;
        if (directory.ResolveLinkTarget(returnFinalTarget: true) is DirectoryInfo target) directory = target;
        return directory.Parent is { } parent ? Path.Combine(ResolveDirectory(parent), directory.Name) : directory.FullName;
    }
}
