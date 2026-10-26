namespace SsmLogger.Core;

/// <summary>
/// Something the user did in the UI, sent to <see cref="LoggerSession.RunAsync"/>.
/// <see cref="Type"/> says what; the other fields are filled in only for the commands that use them.
/// </summary>
/// <remarks>
/// The commands:
/// <list type="bullet">
/// <item>refreshCables: look for cables and COM ports again.</item>
/// <item>connect (Cable): connect to the ECU through a cable from the list.</item>
/// <item>disconnect: disconnect from the ECU.</item>
/// <item>connectDevice (Device, Port): connect an external device on a COM port.</item>
/// <item>disconnectDevices: disconnect every external device.</item>
/// <item>select (Key, On): tick or untick a parameter. SsmLogger reads whatever is ticked and
/// connected, so there's no start or stop.</item>
/// <item>loadProfile (Name): tick what a named profile has.</item>
/// <item>saveProfile (Name): save what's ticked as a named profile (replacing one with that name).</item>
/// <item>deleteProfile (Name): delete a named profile.</item>
/// <item>setLogging (On): start or stop saving rows to a CSV file.</item>
/// <item>saveSettings (Settings): change and save the settings.</item>
/// <item>openLogFolder: open the log folder in the file manager.</item>
/// <item>quit: stop SsmLogger.</item>
/// </list>
/// </remarks>
public sealed record Command(
    string Type,
    string? Cable = null,
    string? Device = null,
    string? Port = null,
    string? Key = null,
    bool On = false,
    AppSettings? Settings = null,
    string? Name = null);

/// <summary>
/// Something <see cref="LoggerSession"/> tells the UI. <see cref="Type"/> says which kind it is,
/// so the UI can tell them apart once they're JSON.
/// </summary>
public abstract record UiMessage(string Type);

/// <summary>
/// Everything the UI shows, sent whenever any of it changes. The UI just redraws from it.
/// </summary>
public sealed record StateMessage(
    IReadOnlyList<string> Cables,           // for the Cable list, e.g. "COM3", "Simulator (no car needed)"
    IReadOnlyList<string> Ports,            // COM ports, for the device Port list
    IReadOnlyList<string> DeviceTypes,      // from the plugins, for the Device list
    string? Ecu,                            // e.g. "ROM ID: 2F12785206", or null when not connected
    IReadOnlyList<string> Devices,          // the connected devices, e.g. "My Wideband on COM5"
    IReadOnlyList<ParameterInfo> Parameters,// everything that can be ticked
    IReadOnlyList<ParameterInfo> Shown,     // what is (or was last) being read, in the order of RowMessage.Values
    bool Busy,                              // connecting; wait before sending more
    bool Reading,                           // reading live values (something is connected and ticked)
    bool Logging,                           // "Log to CSV file" is ticked
    string Status,                          // a line of text about what's going on
    AppSettings Settings,
    string SettingsPath,
    IReadOnlyList<string> Notices,          // problems found at startup, like plugins that wouldn't load
    IReadOnlyList<string> Profiles,         // the named profiles, for the Profile list
    string? Profile)                        // the named profile last loaded or saved, or null
    : UiMessage("state");

/// <summary>
/// One parameter in the list. <see cref="Key"/> is how the UI refers to it in a "select" command.
/// </summary>
public sealed record ParameterInfo(string Key, string Name, string Units, string Source, bool Selected);

/// <summary>
/// One row of live values, already formatted, in the order of <see cref="StateMessage.Shown"/>.
/// An empty string means no value.
/// </summary>
public sealed record RowMessage(IReadOnlyList<string> Values, double RowsPerSecond) : UiMessage("row");

/// <summary>
/// Something went wrong that the user should see straight away.
/// </summary>
public sealed record ErrorMessage(string Title, string Text) : UiMessage("error");
