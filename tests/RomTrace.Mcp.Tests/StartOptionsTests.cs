namespace RomTrace.Mcp.Tests;

public sealed class StartOptionsTests
{
    [Fact]
    public void WithNoOptions_NoFolderIsAllowed_AndNothingCanBeSaved()
    {
        StartOptions options = StartOptions.Read([]);

        Assert.Empty(options.RomFolders);
        Assert.False(options.AllowSave);
        Assert.Null(options.SettingsPath);
    }

    [Fact]
    public void FoldersAndAllowSave_AreRead_AndTheFoldersTidiedUp()
    {
        string folder = Path.GetFullPath(AppContext.BaseDirectory);
        string first = Path.Combine(folder, "first");

        StartOptions options = StartOptions.Read(
            ["--rom-folder", Path.Combine(folder, "other", "..", "first") + Path.DirectorySeparatorChar, "--allow-save", "--rom-folder", Path.Combine(folder, "second")]);

        Assert.Equal([first, Path.Combine(folder, "second")], options.RomFolders);
        Assert.True(options.AllowSave);
    }

    [Theory]
    [InlineData("--rom-folder")]
    [InlineData("--rom-folder", "")]
    [InlineData("--rom-folder", "roms")]
    [InlineData("--rom-folder", "./roms")]
    [InlineData("--rom-folder", "../roms")]
    [InlineData("--rom-folder", "--allow-save")]
    [InlineData("--settings", "settings.json")]
    [InlineData("--allow-everything")]
    public void AWrongOption_StopsTheProgram_WithAnExplanation(params string[] args)
    {
        using var output = new MemoryStream();
        using var log = new StringWriter();

        int exitCode = Program.Run(args, new MemoryStream(), output, log);

        Assert.Equal(2, exitCode);
        Assert.Contains("--rom-folder <full path>", log.ToString());
        Assert.Empty(output.ToArray());
    }

    [WindowsFact]
    public void OnWindows_AFolderWithoutItsDrive_OrWrittenAsADevice_IsRefused()
    {
        foreach (string folder in new[] { @"\roms", @"C:roms", "/roms", @"\\?\C:\roms", @"\\.\C:\roms", "//?/C:/roms", @"\??\C:\roms" })
        {
            Assert.Throws<ArgumentException>(() => StartOptions.Read(["--rom-folder", folder]));
        }
    }
}
