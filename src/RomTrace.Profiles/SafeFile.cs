namespace RomTrace.Profiles;

/// <summary>
/// Saving a file so that it's never left half-written.
/// </summary>
public static class SafeFile
{
    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="path"/>: first to a temporary file,
    /// which then replaces the real one in one step. A laptop in a car can lose power at any
    /// moment; then the old file is still there, whole.
    /// </summary>
    public static void WriteAllText(string path, string text)
    {
        string temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(text);
            writer.Flush();
            // Windows and Linux can keep written data in memory for a while, and do the rename
            // below first. Losing power then would leave an empty file. So make sure the text
            // is on the disk before the temporary file replaces the real one.
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
