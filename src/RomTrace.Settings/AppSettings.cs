using System.Text.Json;
using RomTrace.Profiles;
using RomTrace.Trace;

namespace RomTrace.Settings;

/// <summary>
/// Where RomTrace finds logger.json, device plugins and the ECU definitions, and where it
/// saves log files.
/// Kept in settings.json in <see cref="ConfigFolder"/>.
/// </summary>
/// <remarks>
/// A path in the settings can start with ~ (the home folder) or use environment variables like
/// %USERPROFILE%. <see cref="ExpandPath"/> turns it into a real path.
/// </remarks>
public sealed class AppSettings
{
    /// <summary>
    /// .romtrace in the user's home folder (C:\Users\name\.romtrace), where all of
    /// RomTrace's configuration lives.
    /// </summary>
    public static readonly string ConfigFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".romtrace");

    public static readonly string SettingsPath = Path.Combine(ConfigFolder, "settings.json");

    /// <summary>
    /// Where RomTrace writes its own log, for working out what went wrong. Called
    /// "applicationlogs" so it isn't mixed up with the CSV log files of live values.
    /// </summary>
    public static readonly string ApplicationLogsFolder = Path.Combine(ConfigFolder, "applicationlogs");

#if DEBUG
    // While developing, the simulator is the quickest way to try things.
    private const bool ShowSimulatorByDefault = true;
#else
    // A released RomTrace is for the car, so the simulator is hidden unless settings.json turns it on.
    private const bool ShowSimulatorByDefault = false;
#endif

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,               // easy to read and edit by hand
        RespectNullableAnnotations = true,  // "pluginFolders": null is a mistake, not an empty list
    };

    /// <summary>
    /// Where CSV log files go.
    /// </summary>
    public string LogFolder { get; set; } = ConfigFolder;

    /// <summary>
    /// Folders to look in for logger.json, in order. The first one that has it is used.
    /// </summary>
    public List<string> DefinitionFolders { get; set; } = [ConfigFolder];

    /// <summary>
    /// Folders of device plugins. The plugins in all of them are loaded.
    /// </summary>
    public List<string> PluginFolders { get; set; } = [Path.Combine(ConfigFolder, "plugins")];

    /// <summary>
    /// Where the ROM tab finds the ECU definitions (RomTrace JSON, RomRaider XML or EcuFlash XML
    /// files) that say where each table is in a ROM.
    /// </summary>
    public string RomDefinitionFolder { get; set; } = Path.Combine(ConfigFolder, "ecu");

    /// <summary>
    /// Which logged values say the ECU heard knock, and which values to show with each knock
    /// on the ROM tab. The Subaru ones to start with.
    /// </summary>
    public KnockSettings Knock { get; set; } = new();

    /// <summary>
    /// Read the ECU with fast polling: one request, then the ECU keeps sending fresh values by
    /// itself, several times faster than asking each time. On by default, like RomRaider. Turn it
    /// off if an ECU doesn't cope with it.
    /// </summary>
    public bool FastPolling { get; set; } = true;

    /// <summary>
    /// The page's colour theme, by name. The page holds the themes; a name it doesn't know shows
    /// the default.
    /// </summary>
    public string Theme { get; set; } = "amber";

    /// <summary>
    /// Let edits on the ROM tab go past the min and max a definition gives, for definitions whose
    /// limits are wrong. Values are still kept to what the ROM can store. Off by default, as a
    /// value past the limits may be one the ECU can't use. Kept across restarts.
    /// </summary>
    public bool IgnoreDefinitionLimits { get; set; }

    /// <summary>
    /// Offer the simulator's drives ("Simulator: 4th gear pulls" and so on) in the Cable list. On
    /// by default in a Debug build, off in a Release build. Read again on Refresh and Save. Only
    /// in settings.json, not in the Settings window.
    /// </summary>
    public bool ShowSimulator { get; set; } = ShowSimulatorByDefault;

    /// <summary>
    /// Write every packet sent to and received from the ECU to the application log, in hex.
    /// For tracking down cable or ECU problems: it writes a lot. Read again on Refresh and Save,
    /// and used from the next Connect after that.
    /// Only in settings.json, not in the Settings window.
    /// </summary>
    public bool LogRawPackets { get; set; }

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
        SafeFile.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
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
