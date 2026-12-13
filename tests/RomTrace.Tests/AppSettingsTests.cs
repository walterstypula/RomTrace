using System.Text.Json;
using RomTrace.Settings;
using RomTrace.Trace;

namespace RomTrace.Tests;

public sealed class AppSettingsTests : IDisposable
{
    // Each test gets an empty folder of its own, standing in for .romtrace.
    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceSettings").FullName;

    private string SettingsPath => Path.Combine(_folder, "settings.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Load_NoFile_GivesTheDefaults()
    {
        AppSettings settings = AppSettings.Load(SettingsPath);

        Assert.Equal([AppSettings.ConfigFolder], settings.DefinitionFolders);
        Assert.Equal([Path.Combine(AppSettings.ConfigFolder, "plugins")], settings.PluginFolders);
        Assert.Equal(AppSettings.ConfigFolder, settings.LogFolder);
        Assert.Equal(Path.Combine(AppSettings.ConfigFolder, "ecu"), settings.RomDefinitionFolder);
        Assert.True(settings.FastPolling);
        Assert.Equal("amber", settings.Theme);
        Assert.False(settings.LogRawPackets);
        Assert.False(settings.IgnoreDefinitionLimits);
    }

    [Fact]
    public void ShowSimulator_IsOnInADebugBuild_AndOffInARelease()
    {
#if DEBUG
        Assert.True(new AppSettings().ShowSimulator);
#else
        Assert.False(new AppSettings().ShowSimulator);
#endif
    }

    [Fact]
    public void SaveThenLoad_GivesTheSameSettings()
    {
        var saved = new AppSettings
        {
            LogFolder = @"D:\Logs",
            DefinitionFolders = [@"D:\Mine", @"~\.romtrace"],
            PluginFolders = [@"D:\Plugins", @"E:\More plugins"],
            RomDefinitionFolder = @"~\.romtrace\ecu",
            FastPolling = false,
            Theme = "rally",
            ShowSimulator = false,
            LogRawPackets = true,
            IgnoreDefinitionLimits = true,
            Knock = new KnockSettings
            {
                FallingValues = ["Test Correction"],
                RisingValues = ["Test Count"],
                DetailValues = ["Test Speed", "Test Load"],
            },
        };

        saved.Save(SettingsPath);
        AppSettings loaded = AppSettings.Load(SettingsPath);

        Assert.Equal(saved.LogFolder, loaded.LogFolder);
        Assert.Equal(saved.DefinitionFolders, loaded.DefinitionFolders);
        Assert.Equal(saved.PluginFolders, loaded.PluginFolders);
        Assert.Equal(saved.RomDefinitionFolder, loaded.RomDefinitionFolder);
        Assert.False(loaded.FastPolling);
        Assert.Equal("rally", loaded.Theme);
        Assert.False(loaded.ShowSimulator);
        Assert.True(loaded.LogRawPackets);
        Assert.True(loaded.IgnoreDefinitionLimits);
        Assert.Equal(saved.Knock.FallingValues, loaded.Knock.FallingValues);
        Assert.Equal(saved.Knock.RisingValues, loaded.Knock.RisingValues);
        Assert.Equal(saved.Knock.DetailValues, loaded.Knock.DetailValues);
    }

    [Fact]
    public void Load_ASettingTheFileLeavesOut_KeepsItsDefault()
    {
        File.WriteAllText(SettingsPath, """{ "logFolder": "D:\\Logs" }""");

        AppSettings settings = AppSettings.Load(SettingsPath);

        Assert.Equal(@"D:\Logs", settings.LogFolder);
        Assert.Equal(new AppSettings().PluginFolders, settings.PluginFolders);
        Assert.True(settings.FastPolling); // like a settings.json from before fast polling existed
        Assert.Equal("amber", settings.Theme); // and from before themes
        Assert.Equal(new AppSettings().ShowSimulator, settings.ShowSimulator);
        Assert.False(settings.LogRawPackets);
        Assert.False(settings.IgnoreDefinitionLimits); // and from before limits could be ignored
    }

    [Fact]
    public void Save_WritesIgnoreDefinitionLimitsUnderItsName()
    {
        new AppSettings { IgnoreDefinitionLimits = true }.Save(SettingsPath);

        Assert.Contains("\"ignoreDefinitionLimits\": true", File.ReadAllText(SettingsPath));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{ "pluginFolders": null }""")]
    [InlineData("""{ "knock": null }""")]
    [InlineData("""{ "knock": { "fallingValues": null } }""")]
    public void Load_ABrokenFile_Throws(string json)
    {
        File.WriteAllText(SettingsPath, json);

        Assert.ThrowsAny<JsonException>(() => AppSettings.Load(SettingsPath));
    }

    [Fact]
    public void FindDefinitionsFile_TheFirstFolderThatHasOneWins()
    {
        string none = Directory.CreateDirectory(Path.Combine(_folder, "none")).FullName;
        string first = Directory.CreateDirectory(Path.Combine(_folder, "first")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(_folder, "second")).FullName;
        File.WriteAllText(Path.Combine(first, "logger.json"), "{}");
        File.WriteAllText(Path.Combine(second, "logger.json"), "{}");

        var settings = new AppSettings { DefinitionFolders = [none, "", first, second] };

        Assert.Equal(Path.Combine(first, "logger.json"), settings.FindDefinitionsFile());
    }

    [Fact]
    public void FindDefinitionsFile_NoFolderHasOne_ReturnsNull()
    {
        var settings = new AppSettings { DefinitionFolders = [_folder, Path.Combine(_folder, "missing")] };

        Assert.Null(settings.FindDefinitionsFile());
    }

    [Theory]
    [InlineData(@"~", "")]
    [InlineData(@"~\.romtrace", @"\.romtrace")]
    [InlineData(@"~/.romtrace", @"/.romtrace")]
    public void ExpandPath_TildeIsTheHomeFolder(string path, string afterHome)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.Equal(home + afterHome, AppSettings.ExpandPath(path));
    }

    [Fact]
    public void ExpandPath_EnvironmentVariablesAreFilledIn_AndOtherPathsStayAsTheyAre()
    {
        Environment.SetEnvironmentVariable("ROMTRACE_TEST_FOLDER", @"D:\Test");

        Assert.Equal(@"D:\Test\logs", AppSettings.ExpandPath(@"%ROMTRACE_TEST_FOLDER%\logs"));
        Assert.Equal(@"D:\~backup", AppSettings.ExpandPath(@" D:\~backup "));
        Assert.Equal(@"~backup", AppSettings.ExpandPath(@"~backup"));
    }
}
