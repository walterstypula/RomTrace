using System.Text.Json;

namespace SsmLogger.Core;

/// <summary>
/// Where SsmLogger finds logger.json and device plugins, and where it saves log files.
/// Kept in settings.json in <see cref="ConfigFolder"/>.
/// </summary>
/// <remarks>
/// A path in the settings can start with ~ (the home folder) or use environment variables like
/// %USERPROFILE%. <see cref="ExpandPath"/> turns it into a real path.
/// </remarks>
public sealed class AppSettings
{
    /// <summary>
    /// .ssmlogger in the user's home folder (C:\Users\name\.ssmlogger), where all of
    /// SsmLogger's configuration lives.
    /// </summary>
    public static readonly string ConfigFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssmlogger");

    public static readonly string SettingsPath = Path.Combine(ConfigFolder, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,               // easy to read and edit by hand
        RespectNullableAnnotations = true,  // "pluginFolders": null is a mistake, not an empty list
    };

    /// <summary>
    /// Where CSV log files go.
    /// </summary>
    public string LogFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SsmLogger");

    /// <summary>
    /// Folders to look in for logger.json, in order. The first one that has it is used.
    /// </summary>
    public List<string> DefinitionFolders { get; set; } = [ConfigFolder];

    /// <summary>
    /// Folders of device plugins. The plugins in all of them are loaded.
    /// </summary>
    public List<string> PluginFolders { get; set; } = [Path.Combine(ConfigFolder, "plugins")];

    /// <summary>
    /// Read the ECU with fast polling: one request, then the ECU keeps sending fresh values by
    /// itself, several times faster than asking each time. On by default, like RomRaider. Turn it
    /// off if an ECU doesn't cope with it.
    /// </summary>
    public bool FastPolling { get; set; } = true;

    /// <summary>
    /// Reads the settings from <paramref name="path"/>. With no file, you get the defaults, and
    /// a setting the file leaves out keeps its default. Throws <see cref="JsonException"/> if
    /// the file isn't valid.
    /// </summary>
    public static AppSettings Load(string path)
    {
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        using FileStream stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<AppSettings>(stream, JsonOptions)
            ?? throw new JsonException($"{path} has no settings in it.");
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    }

    /// <summary>
    /// The logger.json in the first of <see cref="DefinitionFolders"/> that has one, or null if
    /// none of them do.
    /// </summary>
    public string? FindDefinitionsFile() =>
        DefinitionFolders
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => Path.Combine(ExpandPath(folder), "logger.json"))
            .FirstOrDefault(File.Exists);

    /// <summary>
    /// Turns a path from the settings into a real one: ~ at the start means the home folder,
    /// and %NAME% is an environment variable.
    /// </summary>
    public static string ExpandPath(string path)
    {
        path = Environment.ExpandEnvironmentVariables(path.Trim());

        if (path == "~" || path.StartsWith(@"~\") || path.StartsWith("~/"))
        {
            path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
        }

        return path;
    }
}
