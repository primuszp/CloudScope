namespace CloudScope;

public static class AtomicFile
{
    /// <summary>Replaces a text file after its complete contents have been written alongside it.</summary>
    public static void WriteAllText(string path, string contents)
    {
        string destination = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".cloudscope-{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream))
                writer.Write(contents);
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
