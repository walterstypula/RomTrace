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

    /// <summary>
    /// Writes <paramref name="text"/> to a new file at <paramref name="path"/>, and never over a
    /// file that's there. It's written to a temporary file in the same folder first, so the new
    /// file is never seen half-written, then moved to its name in one step that fails if the
    /// name is taken, even by a file made a moment ago.
    /// </summary>
    /// <returns>true if the file was written; false if a file of that name was already there</returns>
    public static bool WriteNewText(string path, string text)
    {
        if (File.Exists(path))
        {
            return false;
        }

        // A name of its own, so two writes at once, or a temporary file left by a crash, can't
        // get in the way.
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "",
            $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(text);
                writer.Flush();
                // On the disk before it gets its real name, as above.
                stream.Flush(flushToDisk: true);
            }

            try
            {
                File.Move(temporary, path, overwrite: false);
            }
            catch (IOException) when (File.Exists(path))
            {
                // Another file got the name between the check above and now.
                return false;
            }
            return true;
        }
        finally
        {
            // After a move the temporary file is gone already; otherwise it isn't left behind.
            // Failing to tidy it up mustn't turn a file that was saved into an error, nor hide
            // the error that's already on its way out.
            try
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left behind. Its name starts with a dot and ends in .tmp, so it's plainly not
                // a file anyone needs.
            }
        }
    }
}
