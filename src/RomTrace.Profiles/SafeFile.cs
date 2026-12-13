using System.Text;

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
    /// Writes <paramref name="text"/> to a new file at <paramref name="path"/> in UTF-8, as safely
    /// as <see cref="WriteNewBytes"/> does.
    /// </summary>
    /// <returns>true if the file was written; false if a file of that name was already there</returns>
    public static bool WriteNewText(string path, string text)
    {
        return WriteNewBytes(path, Encoding.UTF8.GetBytes(text), "file");
    }

    /// <summary>
    /// Writes <paramref name="bytes"/> to a new file at <paramref name="path"/>, and never over a
    /// file that's there. It's written to a temporary file in the same folder first, and only
    /// gets its real name once all of it is on the disk, so a power cut can't leave a short file
    /// under that name. Throws if it can't be written; the error names the real file, not the
    /// temporary one, which the user has never heard of.
    /// </summary>
    /// <param name="whatItIs">what to call the file if not all of it was written, like "ROM"</param>
    /// <returns>true if the file was written; false if a file of that name was already there</returns>
    public static bool WriteNewBytes(string path, byte[] bytes, string whatItIs)
    {
        path = Path.GetFullPath(path);
        if (File.Exists(path))
        {
            return false;
        }

        string temporary = TemporaryNameFor(path);
        try
        {
            long written;
            try
            {
                WriteToDisk(temporary, bytes);
                written = new FileInfo(temporary).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw AboutTheRealFile(ex, temporary, path);
            }

            // Check it's all there: a short file must never look like a good one.
            if (written != bytes.Length)
            {
                throw new IOException($"Only {written} of the {whatItIs}'s {bytes.Length} bytes were saved.");
            }

            try
            {
                return MoveToFreeName(temporary, path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw AboutTheRealFile(ex, temporary, path);
            }
        }
        finally
        {
            DeleteIfLeft(temporary);
        }
    }

    private static void WriteToDisk(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        stream.Write(bytes);
        // On the disk, not just in memory, before anyone is told it's saved.
        stream.Flush(flushToDisk: true);
    }

    // A name of its own, so two writes at once, or a temporary file left by a crash, can't get in
    // the way. It's in the same folder, as a file can only be renamed in one step on the same
    // disk. The real name isn't part of it: a long one would make this one too long to use.
    private static string TemporaryNameFor(string path)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        return Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
    }

    // Gives the temporary file its real name, or returns false if another file has it. On Windows
    // that's one step. On macOS and Linux, .NET looks whether the name is free and then renames,
    // so a file another program makes in that instant would be replaced. .NET has no better way
    // there, and the gap is far smaller than the risk of a power cut that the rename is for.
    private static bool MoveToFreeName(string temporary, string path)
    {
        try
        {
            File.Move(temporary, path, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another file got the name after it was last checked.
            return false;
        }
    }

    // After a move the temporary file is gone already; otherwise it isn't left behind. Failing to
    // tidy it up mustn't turn a file that was saved into an error, nor hide the error that's
    // already on its way out.
    private static void DeleteIfLeft(string temporary)
    {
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

    // The same error, with the real file's name in it. An error from writing names the temporary
    // file, and one from renaming names no file at all.
    private static Exception AboutTheRealFile(Exception error, string temporary, string path)
    {
        // A folder of that name is in the way. Renaming gives a puzzling message for it, so it
        // gets the one that opening a folder as a file gives.
        if (error is UnauthorizedAccessException || Directory.Exists(path))
        {
            return new UnauthorizedAccessException($"Access to the path '{path}' is denied.", error);
        }

        string message = error.Message.Replace(temporary, path);
        if (!message.Contains(path))
        {
            message = $"{message} : '{path}'.";
        }

        if (error is DirectoryNotFoundException)
        {
            return new DirectoryNotFoundException(message, error);
        }
        return new IOException(message, error);
    }
}
