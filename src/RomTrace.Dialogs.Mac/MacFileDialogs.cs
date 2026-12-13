using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using RomTrace.RomEditor;
using RomTrace.Settings;

namespace RomTrace.Dialogs.Mac;

/// <summary>
/// The usual macOS Open, Save and folder windows. Only works on a Mac.
/// </summary>
/// <remarks>
/// RomTrace has no windows of its own (it's a web server), so it asks macOS's own script runner,
/// osascript, to show them. Every Mac has it, so nothing has to be installed. osascript waits
/// until the user picks, then writes the path out, which RomTrace reads.
/// </remarks>
public sealed class MacFileDialogs : IFileDialogs
{
    private MacFileDialogs()
    {
    }

    /// <summary>
    /// The windows, unless RomTrace was started over SSH: then null, with the reason logged.
    /// </summary>
    public static MacFileDialogs? IfAvailable(ILogger logger)
    {
        // Over SSH, macOS won't show a window ("no user interaction allowed"), so every Open
        // and Save would fail. Typing the path works instead.
        if (Environment.GetEnvironmentVariable("SSH_CONNECTION") is not null)
        {
            logger.LogInformation("No file windows, so paths are typed instead: RomTrace was started over SSH.");
            return null;
        }
        return new MacFileDialogs();
    }

    public string? PickRomToOpen(string? startFolder) =>
        Show(AppleScript.ForOpen(), startFolder, suggestedName: "", isFolder: false);

    public string? PickWhereToSave(string startFolder, string suggestedName) =>
        Show(AppleScript.ForSave(), startFolder, suggestedName, isFolder: false);

    public string? PickFolder(string? startFolder) =>
        Show(AppleScript.ForFolder(), startFolder, suggestedName: "", isFolder: true);

    private static string? Show(IReadOnlyList<string> script, string? startFolder, string suggestedName, bool isFolder)
    {
        var start = new ProcessStartInfo("osascript")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // Each line of the script is given with -e. The folder and name come after it, as the
        // script's arguments, so they're never mixed into the script's own text.
        foreach (string line in script)
        {
            start.ArgumentList.Add("-e");
            start.ArgumentList.Add(line);
        }
        start.ArgumentList.Add(StartFolderOrEmpty(startFolder));
        start.ArgumentList.Add(suggestedName);

        using Process process = Process.Start(start)
            ?? throw new InvalidOperationException("macOS couldn't start osascript to show the window.");
        // Both are read at once, so neither can fill up and leave osascript waiting.
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        return AppleScript.ReadAnswer(process.ExitCode, output, error.Result, isFolder);
    }

    // A folder that has gone, or was typed wrongly, gives "": the window starts in the usual place.
    private static string StartFolderOrEmpty(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return "";
        }
        string path = AppSettings.ExpandPath(folder);
        return Directory.Exists(path) ? path : "";
    }
}
