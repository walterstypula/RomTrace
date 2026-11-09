namespace SsmLogger.RomEditor.Tests;

/// <summary>
/// Stands in for the computer's Open, Save As and folder windows: "picks" whatever the test says, and
/// remembers what it was asked.
/// </summary>
public sealed class FakeFileDialogs : IFileDialogs
{
    /// <summary>
    /// What the Open window gives back: a path, or null as if the user cancelled.
    /// </summary>
    public string? RomToOpen { get; set; }

    /// <summary>
    /// What the Save As window gives back: a path, or null as if the user cancelled.
    /// </summary>
    public string? WhereToSave { get; set; }

    /// <summary>
    /// What the folder window gives back: a path, or null as if the user cancelled.
    /// </summary>
    public string? FolderToPick { get; set; }

    public string? FolderStartFolder { get; private set; }

    public string? PickFolder(string? startFolder)
    {
        FolderStartFolder = startFolder;
        if (Failure is not null)
        {
            throw Failure;
        }
        return FolderToPick;
    }

    /// <summary>
    /// Thrown by every window instead, if set, as if the window couldn't be shown.
    /// </summary>
    public Exception? Failure { get; set; }

    /// <summary>
    /// If set, the Open window waits until this is set, as a real one waits for the user.
    /// </summary>
    public ManualResetEventSlim? UserPicks { get; set; }

    /// <summary>
    /// Set once the Open window is "showing", so a test knows when to look.
    /// </summary>
    public ManualResetEventSlim OpenWindowShowing { get; } = new();

    public string? OpenStartFolder { get; private set; }

    public string? SaveStartFolder { get; private set; }

    public string? SaveSuggestedName { get; private set; }

    public string? PickRomToOpen(string? startFolder)
    {
        OpenStartFolder = startFolder;
        OpenWindowShowing.Set();
        UserPicks?.Wait(TimeSpan.FromSeconds(10)); // a limit, so a broken test can't hang for ever
        if (Failure is not null)
        {
            throw Failure;
        }
        return RomToOpen;
    }

    public string? PickWhereToSave(string startFolder, string suggestedName)
    {
        SaveStartFolder = startFolder;
        SaveSuggestedName = suggestedName;
        if (Failure is not null)
        {
            throw Failure;
        }
        return WhereToSave;
    }
}
