using RomTrace.Mcp.Protocol;
using RomTrace.Settings;

namespace RomTrace.Mcp.Tests;

public sealed class SettingsFileTests : IDisposable
{
    private readonly TestFolders _folders = new();

    public void Dispose() => _folders.Dispose();

    [Fact]
    public void WithNoFile_TheSettingsAreTheNormalDefaults()
    {
        File.Delete(_folders.SettingsPath);

        // Only compared, never opened: the defaults lead to the folder of whoever runs the tests.
        Assert.Equal(new AppSettings().LogFolder, new SettingsFile(_folders.SettingsPath).Read().LogFolder);
    }

    [Theory]
    [InlineData("{ not settings")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{ "logFolder": null }""")]
    public void AFileThatCantBeRead_IsAnError_NotTheDefaults(string text)
    {
        File.WriteAllText(_folders.SettingsPath, text);
        string rom = _folders.WriteRom("a.bin");
        var agent = new TestAgent(_folders, _folders.Roms);

        Assert.Contains("settings file", agent.AskAndFail("list_logs"));
        Assert.Contains("settings file", agent.AskAndFail("analyze_log", new { log = "pull.csv" }));
        Assert.Contains("settings file", agent.AskAndFail("open_rom", new { path = rom }));
    }

    [Fact]
    public void AFileInUse_IsAnError_NotTheDefaults()
    {
        using FileStream inUse = new(_folders.SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Throws<ToolException>(() => new SettingsFile(_folders.SettingsPath).Read());
    }

    [Theory]
    [InlineData("")]
    [InlineData("logs")]
    public void AFolderThatIsntAFullPath_IsAnError(string folder)
    {
        _folders.WriteSettings(folder);

        Assert.Contains("full path", new TestAgent(_folders).AskAndFail("list_logs"));
    }

    [Fact]
    public void AChange_CountsAtOnce_AndTheFileIsNeverWritten()
    {
        var settingsFile = new SettingsFile(_folders.SettingsPath);
        Assert.Equal(_folders.Logs, settingsFile.Read().LogFolder);
        _folders.WriteSettings(_folders.Outside);
        byte[] before = File.ReadAllBytes(_folders.SettingsPath);

        Assert.Equal(_folders.Outside, settingsFile.Read().LogFolder);

        Assert.Equal(before, File.ReadAllBytes(_folders.SettingsPath));
    }
}
