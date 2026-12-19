namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// Deletes a test's temporary folder.
/// </summary>
internal static class TestFolder
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The open ROM is looked at in the background after each change, so the data file may still
    /// be being read when a test ends. Windows doesn't delete a file that's open, so it's tried
    /// again until that's done.
    /// </summary>
    public static void Delete(string folder)
    {
        DateTime giveUpAt = DateTime.UtcNow + LongestWait;
        while (true)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (IOException) when (DateTime.UtcNow < giveUpAt)
            {
                Thread.Sleep(10);
            }
        }
    }
}
