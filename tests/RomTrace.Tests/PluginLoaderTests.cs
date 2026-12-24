using RomTrace.Core;
using RomTrace.PluginApi;
using RomTrace.RomEditor.Tests;

namespace RomTrace.Tests;

public sealed class PluginLoaderTests : IDisposable
{
    // Each test gets an empty plugins folder of its own.
    private readonly string _pluginsFolder = Directory.CreateTempSubdirectory("RomTracePlugins").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_pluginsFolder, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // A loaded plugin DLL stays locked until the test run ends. Windows clears out temp folders eventually.
        }
    }

    [Fact]
    public void Load_FindsTheDevice_AndItWorks()
    {
        InstallTestPlugin();

        PluginScan scan = PluginLoader.Load(_pluginsFolder);

        DeviceType deviceType = Assert.Single(scan.DeviceTypes);
        Assert.Equal("Fake Device", deviceType.Name);

        // The plugin was loaded on its own, but its device is still an IExternalDataSource the app can use.
        using IExternalDataSource device = deviceType.Create();
        device.Connect("COM9");
        Assert.Equal(new ExternalParameter("level", "Fake Level", "%", "0.0"), Assert.Single(device.Parameters));
        Assert.Equal(42.5, device.GetLatestValue("level"));
    }

    [Fact]
    public void Load_ClassWithoutAParameterlessConstructor_IsSkipped_AndSaysWhy()
    {
        InstallTestPlugin();

        PluginScan scan = PluginLoader.Load(_pluginsFolder);

        string problem = Assert.Single(scan.Problems);
        Assert.Contains("FakeDeviceWithoutDefaultConstructor", problem);
        Assert.Contains("needs a public constructor with no parameters", problem);
    }

    [Fact]
    public void Load_PluginWithItsOwnCopyOfThePluginApi_StillUsesTheAppsCopy()
    {
        // A plugin built without Private=false brings its own RomTrace.PluginApi.dll.
        string folder = InstallTestPlugin();
        File.Copy(Path.Combine(AppContext.BaseDirectory, "RomTrace.PluginApi.dll"), Path.Combine(folder, "RomTrace.PluginApi.dll"));

        PluginScan scan = PluginLoader.Load(_pluginsFolder);

        Assert.Equal("Fake Device", Assert.Single(scan.DeviceTypes).Name);
    }

    [Fact]
    public void Load_NoPluginsFolder_FindsNothing()
    {
        PluginScan scan = PluginLoader.Load(Path.Combine(_pluginsFolder, "missing"));

        Assert.Empty(scan.DeviceTypes);
        Assert.Empty(scan.Problems);
    }

    [Fact]
    public void Load_FolderWithoutItsDll_SaysSo()
    {
        Directory.CreateDirectory(Path.Combine(_pluginsFolder, "MyDevice"));

        PluginScan scan = PluginLoader.Load(_pluginsFolder);

        Assert.Empty(scan.DeviceTypes);
        Assert.Contains("has no MyDevice.dll", Assert.Single(scan.Problems));
    }

    [Fact]
    public void Load_DllThatIsNotDotNet_IsSkipped_AndTheOthersStillLoad()
    {
        InstallTestPlugin();
        string broken = Path.Combine(_pluginsFolder, "Broken");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "Broken.dll"), "not a DLL");

        PluginScan scan = PluginLoader.Load(_pluginsFolder);

        Assert.Equal("Fake Device", Assert.Single(scan.DeviceTypes).Name);
        Assert.Contains(scan.Problems, problem => problem.StartsWith("Couldn't load") && problem.Contains("Broken.dll"));
    }

    [NotAsRootFact]
    public void Load_AFolderThatCantBeRead_IsSaid_AndTheNextOneStillLoads()
    {
        string locked = Path.Combine(_pluginsFolder, "locked");
        string good = Path.Combine(_pluginsFolder, "good");
        Directory.CreateDirectory(locked);
        InstallTestPlugin(good);

        PluginScan scan;
        using (LockedFolder.Lock(locked))
        {
            scan = PluginLoader.Load(locked, good);
        }

        Assert.Equal("Fake Device", Assert.Single(scan.DeviceTypes).Name);
        Assert.Contains(scan.Problems, problem => problem.StartsWith($"Couldn't look in {locked}"));
    }

    [Fact]
    public void Load_SeveralFolders_LoadsThePluginsInAllOfThem()
    {
        string first = Path.Combine(_pluginsFolder, "first");
        string second = Path.Combine(_pluginsFolder, "second");
        InstallTestPlugin(first);
        InstallTestPlugin(second, "AnotherPlugin"); // the same DLL under another name, standing in for a second plugin

        PluginScan scan = PluginLoader.Load(first, Path.Combine(_pluginsFolder, "missing"), second);

        Assert.Equal(2, scan.DeviceTypes.Count);
    }

    [Fact]
    public void Load_SamePluginInTwoFolders_UsesTheOneInTheEarlierFolder()
    {
        string first = Path.Combine(_pluginsFolder, "first");
        string second = Path.Combine(_pluginsFolder, "second");
        InstallTestPlugin(first);
        string skipped = InstallTestPlugin(second);

        PluginScan scan = PluginLoader.Load(first, second);

        Assert.Single(scan.DeviceTypes);
        Assert.Contains(scan.Problems, problem => problem.StartsWith($"Skipped {skipped}"));
    }

    // Into this test's plugins folder, unless the test names another.
    private string InstallTestPlugin(string? pluginsFolder = null, string name = "RomTrace.TestPlugin") =>
        TestPluginInstaller.Install(pluginsFolder ?? _pluginsFolder, name);
}
