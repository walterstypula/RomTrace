namespace RomTrace.RomEditor;

/// <summary>
/// Says, in a sentence for the user, why a definition file couldn't be read.
/// </summary>
public static class DefinitionFileProblem
{
    /// <summary>
    /// What's wrong, like "it isn't there any more.", to follow the file's name.
    /// </summary>
    /// <remarks>
    /// The messages .NET gives for a file that can't be opened hold its full path, and with it
    /// the user's name, so they're never passed on: a fixed sentence is given instead.
    /// </remarks>
    /// <param name="ex">why reading the file failed</param>
    public static string Describe(Exception ex)
    {
        if (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return "it isn't there any more.";
        }
        if (ex is UnauthorizedAccessException)
        {
            return "RomTrace isn't allowed to read it.";
        }
        if (ex is IOException)
        {
            return "it's in use by another program or can't be opened.";
        }

        // Anything else is what's wrong with the file's text, and where. It was read from an
        // open stream, so the message has no path in it.
        return ex.Message;
    }
}
