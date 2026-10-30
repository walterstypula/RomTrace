using SsmLogger.RomEditor;

namespace SsmLogger.Web.Tests;

/// <summary>
/// Open and Save As windows that stay open until the test says the user cancelled, like a
/// user who leaves the window showing.
/// </summary>
public sealed class WaitingFileDialogs : IFileDialogs
{
    /// <summary>Set when a window is showing.</summary>
    public ManualResetEventSlim OpenWindowShowing { get; } = new();

    /// <summary>Set by the test when the user cancels the window.</summary>
    public ManualResetEventSlim UserCancels { get; } = new();

    public string? PickRomToOpen(string? startFolder) => WaitForTheUser();

    public string? PickWhereToSave(string startFolder, string suggestedName) => WaitForTheUser();

    private string? WaitForTheUser()
    {
        OpenWindowShowing.Set();
        UserCancels.Wait(TimeSpan.FromSeconds(10)); // a time limit, so a broken test can't hang
        return null;
    }
}
