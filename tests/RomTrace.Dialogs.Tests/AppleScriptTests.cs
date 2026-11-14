using RomTrace.Dialogs.Mac;

namespace RomTrace.Dialogs.Tests;

/// <summary>
/// The macOS windows' scripts, and reading what osascript answers. Nothing here needs a Mac.
/// </summary>
public sealed class AppleScriptTests
{
    [Fact]
    public void APickedFile_IsItsPath()
    {
        Assert.Equal("/Users/me/ROMs/my rom.bin", AppleScript.ReadAnswer(0, "/Users/me/ROMs/my rom.bin\n", "", isFolder: false));
    }

    [Fact]
    public void APickedFolder_LosesItsLastSlash()
    {
        Assert.Equal("/Users/me/logs", AppleScript.ReadAnswer(0, "/Users/me/logs/\n", "", isFolder: true));
    }

    [Fact]
    public void TheTopFolder_KeepsItsSlash()
    {
        Assert.Equal("/", AppleScript.ReadAnswer(0, "/\n", "", isFolder: true));
    }

    [Fact]
    public void Cancel_IsNull()
    {
        Assert.Null(AppleScript.ReadAnswer(1, "", "execution error: User canceled. (-128)\n", isFolder: false));
    }

    [Fact]
    public void AnyOtherError_SaysWhat()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            AppleScript.ReadAnswer(1, "", "syntax error: something went wrong (-2741)\n", isFolder: false));

        Assert.Contains("something went wrong", error.Message);
    }

    [Fact]
    public void TheScripts_TakeTheFolderAndNameAsArguments()
    {
        // So a folder or name with a quote in it can't break the script.
        foreach (IReadOnlyList<string> script in new[] { AppleScript.ForOpen(), AppleScript.ForSave(), AppleScript.ForFolder() })
        {
            Assert.Equal("on run argv", script[0]);
            Assert.Equal("end run", script[^1]);
            Assert.Contains(script, line => line.Contains("default location (POSIX file startFolder)"));
        }
        Assert.Contains(AppleScript.ForSave(), line => line.Contains("default name (item 2 of argv)"));
    }
}
