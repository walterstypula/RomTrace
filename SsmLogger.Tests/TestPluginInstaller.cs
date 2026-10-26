namespace SsmLogger.Tests;

/// <summary>
/// Installs SsmLogger.TestPlugin (a pretend device, "Fake Device") for the tests that need a plugin.
/// </summary>
internal static class TestPluginInstaller
{
    /// <summary>
    /// Puts the test plugin where SsmLogger looks for it: pluginsFolder\name\name.dll.
    /// Returns the plugin's folder.
    /// </summary>
    public static string Install(string pluginsFolder, string name = "SsmLogger.TestPlugin")
    {
        string folder = Path.Combine(pluginsFolder, name);
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "SsmLogger.TestPlugin.dll"), Path.Combine(folder, name + ".dll"));
        return folder;
    }
}
