using RomTrace.Settings;
using RomTrace.Trace;

namespace RomTrace.Session;

/// <summary>
/// Something the user did in the UI, for RomTrace to do.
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
/// <item>select (Key, On): tick or untick a parameter. RomTrace reads whatever is ticked and
/// connected, so there's no start or stop. A value is read in one units at a time: ticking it
/// in F unticks it in C, and unticking it in either unticks both.</item>
/// <item>loadProfile (Name): tick what a named profile has.</item>
/// <item>saveProfile (Name): save what's ticked as a named profile (replacing one with that name).</item>
/// <item>deleteProfile (Name): delete a named profile.</item>
/// <item>setLogging (On): start or stop saving rows to a CSV file.</item>
/// <item>saveSettings (Settings): change and save the settings.</item>
/// <item>openLogFolder: open the log folder in the file manager.</item>
/// <item>tickForTable (Table, Values): the ROM table that was just opened follows these values on
/// its axes. Each is ticked once, in the units the table uses, so the table can show where the
/// car is: now, or when an ECU is next connected. Several tables can be open: each one's values
/// are ticked once, and the same table sent again (the page reloaded, another page, or the user
/// went back to its tab) is ignored. An empty list forgets the table, so it's ticked for again if
/// it's opened again; without a Table, it forgets every table. Values still waiting are dropped
/// with it. When the ECU has no parameter for a value (by its ID, or by its
/// name when the ID is empty), the status says so and why.</item>
/// <item>quit: stop RomTrace.</item>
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
    string? Name = null,
    string? Table = null,
    List<TableValue>? Values = null);

/// <summary>
/// A logged value a ROM table's axis follows: the logger parameter's ID (e.g. "P8"), the
/// axis's name, and the units the table uses for it. The ID is "" when the table's definition
/// doesn't say which logger parameter the axis is; then the parameter with the axis's name
/// (ignoring capitals and spaces at the ends) is used. A name or units the page leaves out is
/// taken as "".
/// </summary>
public sealed record TableValue(string Id, string Name, string Units);

/// <summary>
/// Something RomTrace tells the UI. <see cref="Type"/> says which kind it is,
/// so the UI can tell them apart once they're JSON.
/// </summary>
public abstract record UiMessage(string Type);

/// <summary>
/// Everything the UI shows, sent whenever any of it changes. The UI just redraws from it.
/// </summary>
public sealed record StateMessage(
    IReadOnlyList<string> Cables,           // for the Cable list, e.g. "COM3", "Simulator: 4th gear pulls"
    IReadOnlyList<string> Ports,            // COM ports, for the device Port list
    IReadOnlyList<string> DeviceTypes,      // from the plugins, for the Device list
    string? Ecu,                            // e.g. "ROM ID: 2F12785206", or null when not connected
    string? CarRomId,                       // only the ID, e.g. "2F12785206"; null when not connected, and for a simulator, which is no car
    IReadOnlyList<string> Devices,          // the connected devices, e.g. "My Wideband on COM5"
    IReadOnlyList<ParameterInfo> Parameters,// everything that can be ticked
    IReadOnlyList<ParameterInfo> Shown,     // what is (or was last) being read, in the order of RowMessage.Values
    bool Busy,                              // connecting; wait before sending more
    bool Reading,                           // reading live values (something is connected and ticked)
    bool Logging,                           // "Log to CSV file" is ticked
    string Status,                          // a line of text about what's going on
    AppSettings Settings,
    string SettingsPath,
    IReadOnlyList<KnockPreset> KnockPresets,// ready-made knock settings, for the Settings window
    IReadOnlyList<string> Notices,          // problems found at startup, like plugins that wouldn't load
    IReadOnlyList<string> Profiles,         // the named profiles, for the Profile list
    string? Profile)                        // the named profile last loaded or saved, or null
    : UiMessage("state");

/// <summary>
/// One parameter in the list. <see cref="Key"/> is how the UI refers to it in a "select" command.
/// </summary>
/// <remarks>
/// <see cref="ValueKey"/> is the same for each of the units one value comes in (like a
/// temperature in C and in F), so the UI can show them as one row with a choice of units.
/// <see cref="GaugeMin"/> and <see cref="GaugeMax"/> are where a gauge for the value starts and
/// ends, when the definitions say. Null otherwise; the UI then works out its own.
/// </remarks>
public sealed record ParameterInfo(
    string Key,
    string ValueKey,
    string Name,
    string Units,
    string Source,
    bool Selected,
    double? GaugeMin = null,
    double? GaugeMax = null);

/// <summary>
/// One row of live values, in the order of <see cref="StateMessage.Shown"/>: formatted to show
/// (an empty string means no value), and as plain numbers for gauges and min/max (null means no
/// value).
/// </summary>
public sealed record RowMessage(IReadOnlyList<string> Values, IReadOnlyList<double?> Numbers, double RowsPerSecond)
    : UiMessage("row");

/// <summary>
/// Something went wrong that the user should see straight away.
/// </summary>
public sealed record ErrorMessage(string Title, string Text) : UiMessage("error");
