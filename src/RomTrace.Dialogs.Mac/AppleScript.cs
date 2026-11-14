namespace RomTrace.Dialogs.Mac;

/// <summary>
/// The scripts that show each window, and what osascript's answer means. None of it needs a Mac,
/// so the tests can check it anywhere.
/// </summary>
internal static class AppleScript
{
    // What macOS says when the user clicks Cancel: its "user canceled" error number.
    private const string UserCancelled = "(-128)";

    public static IReadOnlyList<string> ForOpen() => ShowAndAnswer("choose file with prompt \"Open a ROM\"");

    public static IReadOnlyList<string> ForSave() =>
        ShowAndAnswer("choose file name with prompt \"Save the ROM as\" default name (item 2 of argv)");

    public static IReadOnlyList<string> ForFolder() => ShowAndAnswer("choose folder with prompt \"Pick a folder\"");

    // A script that shows a window and writes out the path picked. Its arguments are the folder
    // to start in ("" for the usual one) and the name to suggest. "activate" brings the window
    // to the front: without it, it opens behind the browser.
    private static IReadOnlyList<string> ShowAndAnswer(string choose) =>
    [
        "on run argv",
        "activate",
        "set startFolder to item 1 of argv",
        "if startFolder is \"\" then",
        $"return POSIX path of ({choose})",
        "end if",
        $"return POSIX path of ({choose} default location (POSIX file startFolder))",
        "end run",
    ];

    /// <summary>
    /// The path osascript wrote out, or null if the user cancelled. Throws if the window couldn't
    /// be shown.
    /// </summary>
    public static string? ReadAnswer(int exitCode, string output, string error, bool isFolder)
    {
        if (exitCode != 0)
        {
            if (error.Contains(UserCancelled, StringComparison.Ordinal))
            {
                return null;
            }
            throw new InvalidOperationException($"macOS couldn't show the window: {error.Trim()}");
        }

        string path = output.TrimEnd('\n', '\r');
        // macOS ends a folder's path with a /, which a folder in the settings doesn't have. The
        // top folder of all is only a /, so that one stays.
        if (isFolder && path.Length > 1)
        {
            path = path.TrimEnd('/');
        }
        return path;
    }
}
