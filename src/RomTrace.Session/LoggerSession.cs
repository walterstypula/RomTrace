using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RomTrace.Core;
using RomTrace.PluginApi;
using RomTrace.Profiles;
using RomTrace.Settings;
using RomTrace.Trace;

namespace RomTrace.Session;

/// <summary>
/// Everything RomTrace does, without the UI: connect to the ECU and external devices, tick
/// parameters, read live values, and log them to CSV.
/// </summary>
/// <remarks>
/// The UI sends a <see cref="Command"/> for each thing the user does, and RomTrace answers
/// through <see cref="Send"/>: a <see cref="StateMessage"/> with everything the UI shows after
/// each change, a <see cref="RowMessage"/> for each row of live values, and an
/// <see cref="ErrorMessage"/> when something goes wrong.
///
/// Threading: commands run one at a time (_gate), so the fields they use need no other lock.
/// The exception is the log file: the reader's thread writes rows to it while commands switch
/// logging on and off, so _csvLogging has a lock of its own inside it.
///
/// Only one thread ever uses the ECU connection. While ECU values are read, that's the reader's,
/// which gives any other work its turns between rows. While none are, a thread of its own gives
/// them (_turns). That one is stopped, and waited for, before ECU values start being read and
/// before the connection is closed.
/// </remarks>
public sealed class LoggerSession : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _settingsPath;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IReadOnlyList<ICableFinder> _cableFinders;
    private readonly ILogger _logger;
    private readonly List<DeviceType> _deviceTypes;
    private readonly List<string> _notices = [];
    private AppSettings _settings = new();

    private List<Cable> _cables = [];
    private string[] _ports = [];
    private bool _busy;
    private volatile bool _closing;                 // Dispose has begun, so nothing new may start reading
    private string _status = "Pick your cable (or the simulator) and click Connect.";

    private IEcuConnection? _ecu;                   // null until connected
    private readonly Dictionary<string, TimeLimitedEcuConnection> _lastConnections = []; // the last one through each real cable, by its name
    private string? _ecuDescription;
    private List<Parameter> _ecuParameters = [];    // what the connected ECU can log
    private readonly List<ConnectedDevice> _devices = [];
    private readonly Dictionary<string, Task> _stuckPorts = []; // closing a device that didn't connect or close in time, by its port
    private readonly ProfileManager _profiles;      // which parameters are ticked, and the profiles they're saved in
    private readonly List<OpenRomTable> _romTables = []; // the open ROM tables that asked for values to be ticked, in that order

    private CancellationTokenSource? _stopReading;  // null unless reading live values
    private Task _reader = Task.CompletedTask;     // LiveDataReader.RunAsync, while reading
    private bool _readingWithFastPolling;           // the Fast polling setting the reader is using
    private readonly IEcuWork? _ecuWork;            // other work that needs the ECU, or null
    private CancellationTokenSource? _stopTurns;    // null unless the work gets its turns from a thread of its own
    private Task _turns = Task.CompletedTask;       // that thread
    private List<ILogParameter> _shownParameters = [];
    private int _rowCount;

    private bool _logWanted;                        // "Log to CSV file" is ticked
    private readonly CsvLogging _csvLogging;        // the open log file, if any; the reader's thread writes rows, commands start and stop it

    /// <summary>
    /// Loads the settings from <paramref name="settingsPath"/>, and the device plugins from the
    /// plugin folders they name. Problems with either end up in <see cref="StateMessage.Notices"/>.
    /// </summary>
    /// <param name="loggerFactory">
    /// Where RomTrace's own log goes (what it did, and what went wrong). Without one, nothing is logged.
    /// </param>
    /// <param name="cableFinders">
    /// The kinds of cable to offer besides serial ports and the simulator. Without any, there are only those.
    /// </param>
    /// <param name="ecuWork">
    /// Other work that needs the ECU, given short turns on the connection whenever one is open.
    /// Without it, the connection is only used for live values.
    /// </param>
    public LoggerSession(
        string settingsPath,
        ILoggerFactory? loggerFactory = null,
        IReadOnlyList<ICableFinder>? cableFinders = null,
        IEcuWork? ecuWork = null)
    {
        _settingsPath = settingsPath;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<LoggerSession>();
        _cableFinders = cableFinders ?? [];
        _csvLogging = new CsvLogging(_logger);
        _ecuWork = ecuWork;

        try
        {
            _settings = AppSettings.Load(settingsPath);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            string copyNote = KeepACopyOf(settingsPath);
            _notices.Add($"Couldn't read {settingsPath}, so RomTrace is using the default settings. {ex.Message}{copyNote}");
        }

        // A settings file edited by hand can have an empty entry (null) in the list.
        PluginScan scan = PluginLoader.Load(_settings.PluginFolders
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(AppSettings.ExpandPath));
        _deviceTypes = scan.DeviceTypes;
        _notices.AddRange(scan.Problems.Select(problem => $"A device plugin couldn't be loaded. {problem}"));

        // Profiles live next to settings.json. Start with the ticks of the profile used last.
        _profiles = new ProfileManager(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "profiles"));
        try
        {
            _profiles.LoadLastUsed();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _notices.Add($"Couldn't read the profile used last time, so nothing is ticked. {ex.Message}");
        }

        foreach (string notice in _notices)
        {
            _logger.LogWarning("{Notice}", notice);
        }

        if (!_settings.ShowSimulator)
        {
            _status = "Pick your cable and click Connect.";
        }

        RefreshCables();
    }

    /// <summary>
    /// Every message for the UI goes through here. It's called on whatever thread made the
    /// message, including the reader's thread for rows, so handlers must be quick and thread-safe.
    /// If a handler throws, RomTrace itself carries on (see Post), but the handlers after it
    /// don't get that message.
    /// </summary>
    public event Action<UiMessage>? Send;

    /// <summary>
    /// Every row of live values as it's shown, on the reader's thread. Handlers must be quick:
    /// the next row waits for them. If one throws, it's logged and reading carries on.
    /// </summary>
    public event Action<IReadOnlyList<LiveValue>>? RowShown;

    /// <summary>
    /// Raised when the user clicks Quit. The host should then stop, and dispose this session.
    /// </summary>
    public event Action? QuitRequested;

    /// <summary>
    /// Raised after the user saves new settings, which <see cref="Settings"/> then has.
    /// </summary>
    public event Action? SettingsSaved;

    /// <summary>
    /// Raised each time the simulator has been connected, before any value is read from it or any
    /// other work gets a turn on it. Never for a real cable. Handlers must be quick: connecting
    /// waits for them. If one throws, it's logged and connecting carries on.
    /// </summary>
    public event Action<SimulatedEcuConnection>? SimulatorConnected;

    /// <summary>
    /// The settings in use now, for other parts of RomTrace to read, from any thread. Saving
    /// settings swaps in a whole new object, so the folders read from it are all old or all new,
    /// never a mix. (The one exception: refreshing the cable list reads showSimulator and
    /// logRawPackets from the file into this same object. Only commands read those two.)
    /// </summary>
    public AppSettings Settings => _settings;

    /// <summary>
    /// Sends everything the UI shows right now through <see cref="Send"/>, for a UI that has
    /// just connected. (Every UI gets it, which does no harm: it's the same as what they show.)
    /// </summary>
    /// <remarks>
    /// It's sent while holding the gate, like the state after a command, so states always
    /// arrive in the order they were made. Handing back a state to send separately could let
    /// a newer one from a command overtake it.
    /// </remarks>
    public async Task SendStateAsync()
    {
        await _gate.WaitAsync();
        try
        {
            SendState();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Does what the user asked for, then sends the new state.
    /// </summary>
    public async Task RunAsync(Command command)
    {
        // Quitting doesn't wait its turn, as the command before it may be the one that's stuck.
        // Dispose waits for that one, for a while.
        if (command.Type == "quit")
        {
            QuitRequested?.Invoke();
            return;
        }

        await _gate.WaitAsync();
        try
        {
            await RunCommandAsync(command);
        }
        catch (Exception ex)
        {
            // One command going wrong mustn't take RomTrace down. Tell the user, and carry on.
            SendError($"Couldn't do \"{command.Type}\"", ex.Message, ex);
        }
        finally
        {
            SendStateOrError();
            _gate.Release();
        }
    }

    /// <summary>
    /// Stops reading, closes the log file, and disconnects everything.
    /// </summary>
    public void Dispose()
    {
        // We're closing, so each wait below gives up after a while rather than hang.
        _closing = true;

        // Wait for any command that's still running (a slow connect, say) to finish, so nothing
        // gets connected after it's all been disconnected below.
        bool haveGate = _gate.Wait(TimeSpan.FromSeconds(10));

        // Stop the reader and the other work's turns, and wait for them. They never need the gate,
        // so this can't get stuck on it.
        _stopReading?.Cancel();
        _stopTurns?.Cancel();
        bool readerStopped = WaitUntilStopped(_reader);
        bool turnsStopped = WaitUntilStopped(_turns);

        _stopReading?.Dispose();
        _stopReading = null; // so StopWhenTheReaderFailsAsync, if it's waiting, leaves it alone
        _stopTurns?.Dispose();
        _stopTurns = null; // the same, for DisconnectWhenTheTurnsFailAsync

        StopLogFile();
        // A thread that didn't stop is stuck inside a driver, and a command that didn't finish is
        // still using the connections. Closing one under them could crash RomTrace, so leave them:
        // RomTrace is closing anyway, and the system closes everything when it does.
        if (haveGate && readerStopped && turnsStopped)
        {
            DisconnectEcu();
            DisconnectDevices();
        }
        else
        {
            _logger.LogWarning("A command or the reading didn't stop in time, so the connections are left for the system to close");
        }
        if (haveGate)
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Waits for a thread that's been told to stop. Returns false if it still hadn't after 5 seconds.
    /// </summary>
    private static bool WaitUntilStopped(Task thread)
    {
        try
        {
            return thread.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            return true; // it went wrong, so it has stopped
        }
    }

    /// <summary>
    /// For tests: the log file's handling. They swap how a log file is made for one that fails.
    /// </summary>
    internal CsvLogging CsvLogging => _csvLogging;

    /// <summary>
    /// For tests: the other work's own thread. They wait for it to fail.
    /// </summary>
    internal Task Turns => _turns;

    /// <summary>
    /// For tests: what a Simulator cable connects to, given that cable's drive. They swap it for one
    /// that stops answering.
    /// </summary>
    internal Func<SimulatedDrive, IEcuConnection> OpenSimulator { get; set; } = drive => new SimulatedEcuConnection(drive);

    /// <summary>
    /// How long one call to a cable's driver, or connecting or closing a device, may take. Far longer
    /// than any should: the ECU's own time limits are a second or two. Tests make it shorter.
    /// </summary>
    internal TimeSpan LongestDriverWait { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Does one command. Only RunAsync calls this, while it holds _gate.
    /// </summary>
    /// <remarks>
    /// There's no Start or Stop: RomTrace reads whenever something is connected and ticked.
    /// So after anything that changes what's connected or ticked, UpdateReadingAsync makes the
    /// reader match. Anything that closes a connection the reader uses stops the reader first.
    /// <para>
    /// Restarting the reader while logging closes one CSV file and starts another. The status
    /// always says so (see UpdateReadingAsync's notes), after what the command itself did.
    /// </para>
    /// </remarks>
    private async Task RunCommandAsync(Command command)
    {
        switch (command.Type)
        {
            case "refreshCables":
                ReadFileOnlySettings(_settings); // so a change to showSimulator shows up now
                RefreshCables();
                break;
            case "connect":
                await ConnectAsync(command.Cable);
                break;
            case "disconnect":
                await DisconnectEcuAsync();
                break;
            case "connectDevice":
                await ConnectDeviceAsync(command.Device, command.Port);
                _status = WithNote(_status, await UpdateReadingAsync());
                break;
            case "disconnectDevices":
                await DisconnectDevicesAsync();
                break;
            case "select":
                Select(command.Key ?? "", command.On);
                // If a log file was saved or started, say where. Otherwise, say what's showing.
                string? logNote = await UpdateReadingAsync();
                _status = logNote ?? ReadingStatus();
                break;
            case "loadProfile":
                LoadProfile(command.Name);
                _status = WithNote(_status, await UpdateReadingAsync());
                break;
            case "saveProfile":
                SaveProfile(command.Name);
                break;
            case "deleteProfile":
                DeleteProfile(command.Name);
                break;
            case "setLogging":
                SetLogging(command.On);
                break;
            case "saveSettings":
                SaveSettings(command.Settings);
                // A change of fast polling restarts the reader with it.
                _status = WithNote(_status, await UpdateReadingAsync());
                break;
            case "openLogFolder":
                OpenLogFolder();
                break;
            case "tickForTable":
                RememberTableValues(command.Table, WithoutMissingText(command.Values));
                string? tableNote = TickTableValues();
                if (tableNote is not null)
                {
                    // Like a tick by hand: say where a log file went, or else what's showing.
                    string? tableReadingNote = await UpdateReadingAsync();
                    _status = WithNote(tableNote, tableReadingNote ?? ReadingStatus());
                }
                break;
            default:
                SendError("Unknown command", $"RomTrace doesn't know the command \"{command.Type}\".");
                break;
        }
    }

    private async Task DisconnectEcuAsync()
    {
        // The reader has to stop first if it's reading from the ECU, because it's using the
        // connection. If it's only reading device values, it carries on, and so does its log file.
        string? savedNote = null;
        if (IsReadingFromTheEcu())
        {
            savedNote = await StopReadingAsync();
        }

        await StopTurnsAsync();
        DisconnectEcu();
        string? readingNote = await UpdateReadingAsync(); // the devices' values may still be ticked
        _status = WithNote(WithNote("Disconnected.", savedNote), readingNote);
    }

    private async Task DisconnectDevicesAsync()
    {
        // As in DisconnectEcuAsync: if the reader is only reading from the ECU, it carries on.
        string? savedNote = null;
        if (IsReadingFromDevices())
        {
            savedNote = await StopReadingAsync();
        }

        DisconnectDevices();
        string? readingNote = await UpdateReadingAsync(); // the ECU's values may still be ticked
        _status = WithNote(WithNote("Devices disconnected.", savedNote), readingNote);
    }

    private bool IsReadingFromTheEcu()
    {
        return _stopReading is not null && _shownParameters.Any(parameter => parameter is Parameter);
    }

    private bool IsReadingFromDevices()
    {
        return _stopReading is not null && _shownParameters.Any(parameter => parameter is DeviceParameter);
    }

    /// <summary>
    /// A status message with a note on the end, like where a log file was saved. Without a note,
    /// just the message.
    /// </summary>
    private static string WithNote(string message, string? note)
    {
        if (note is null)
        {
            return message;
        }

        return $"{message} {note}";
    }

    /// <summary>
    /// What the status says about reading, after the ticks change.
    /// </summary>
    private string ReadingStatus()
    {
        if (_stopReading is not null)
        {
            return "Showing live values. Tick \"Log to CSV file\" to save them.";
        }

        if (_ecu is null && _devices.Count == 0)
        {
            return _status; // nothing connected: the ticks are just kept for later, so nothing to add
        }

        return "Tick the parameters you want to see.";
    }

    private void RefreshCables()
    {
        _ports = SerialEcuConnection.GetPortNames();

        var cables = new List<Cable>();
        foreach (string portName in _ports)
        {
            cables.Add(new Cable(portName, packetLogs => new SerialEcuConnection(portName, packetLogs?.CreateLogger<SerialEcuConnection>())));
        }

        foreach (ICableFinder finder in _cableFinders)
        {
            cables.AddRange(finder.FindCables());
        }

        if (_settings.ShowSimulator)
        {
            // One for each pretend drive, so the one to log is picked like a cable.
            foreach (SimulatedDrive drive in SimulatedDrive.All)
            {
                cables.Add(new Cable($"Simulator: {drive.Name}", _ => OpenSimulator(drive), IsSimulator: true));
            }
            // Two that go wrong, on the first drive, to try out what happens when writing fails.
            cables.Add(new Cable("Simulator: refuses every fifth write",
                _ => new SimulatedEcuConnection(writes: SimulatedWrites.RefusesEveryFifth), IsSimulator: true));
            cables.Add(new Cable("Simulator: stops answering at the tenth write",
                _ => new SimulatedEcuConnection(writes: SimulatedWrites.StopsAnsweringAtTheTenth), IsSimulator: true));
        }

        _cables = cables;
    }

    /// <summary>
    /// Where a cable connection logs every packet, or null when the LogRawPackets setting is
    /// off. Asked for when connecting, so a change counts from the next Connect.
    /// </summary>
    private ILoggerFactory? PacketLogs()
    {
        return _settings.LogRawPackets ? _loggerFactory : null;
    }

    private async Task ConnectAsync(string? cableName)
    {
        Cable? cable = _cables.FirstOrDefault(c => c.Name == cableName);
        if (cable is null)
        {
            SendError("Unknown cable", $"There's no cable called \"{cableName}\". Click Refresh and try again.");
            return;
        }

        string? definitionsPath = _settings.FindDefinitionsFile();
        if (definitionsPath is null)
        {
            SendError("logger.json not found",
                "RomTrace needs logger.json, which lists every parameter the ECU can log. " +
                "Make it with the LoggerXmlToJson tool and put it in one of these folders " +
                "(Settings changes the list):\n\n" + string.Join("\n", _settings.DefinitionFolders));
            return;
        }

        // The reader has to stop first if it's reading from the ECU, because that connection is
        // about to close. If it's only reading device values, it carries on, and so does its log
        // file (UpdateReadingAsync, below, restarts it only if the ticks change). Remember where
        // any log file went, to say so at the end.
        string? savedNote = null;
        if (IsReadingFromTheEcu())
        {
            savedNote = await StopReadingAsync();
        }

        await StopTurnsAsync();
        DisconnectEcu();
        _busy = true;
        _status = $"Connecting to {cable.Name}...";
        _logger.LogInformation("Connecting to {Cable}, with parameters from {DefinitionsPath}", cable.Name, definitionsPath);
        SendState();

        // Opening the port and talking to the ECU are slow, so they run on the thread pool.
        bool connected;
        string? tableNote = null; // what was ticked for the open ROM table
        string? leftOutNote = null; // parameters that couldn't be used
        try
        {
            IEcuConnection ecu = await Task.Run(() => Open(cable));
            _ecu = ecu;

            EcuInfo ecuInfo = await Task.Run(ecu.ReadEcuInfo);
            _ecuParameters = await Task.Run(() => ParameterDatabase.Load(definitionsPath, ecuInfo));
            leftOutNote = LeaveOutParametersThatCantBeShown();
            // The simulator needs to know which value is where, to make each one believable.
            if (ecu is SimulatedEcuConnection simulator)
            {
                simulator.Describe(_ecuParameters);
            }

            _ecuDescription = $"ROM ID: {ecuInfo.RomId}";
            _logger.LogInformation("Connected to ROM ID {RomId}. {Count} parameters available.", ecuInfo.RomId, _ecuParameters.Count);
            UntickWhatThisEcuDoesNotHave();
            tableNote = TickTableValues();
            connected = true;
            if (ecu is SimulatedEcuConnection connectedSimulator)
            {
                SaySimulatorConnected(connectedSimulator);
            }
        }
        catch (Exception ex)
        {
            DisconnectEcu();
            SendError("Could not connect", ex.Message, ex);
            connected = false;
        }
        finally
        {
            _busy = false;
        }

        // Start reading what's ticked (device values, if connecting failed).
        string? readingNote = await UpdateReadingAsync();

        string message = "Not connected.";
        if (connected)
        {
            message = WithNote(WithNote($"Connected. {_ecuParameters.Count} parameters available.", leftOutNote), tableNote);
            message = $"{message} {ReadingStatus()}";
        }

        _status = WithNote(WithNote(message, savedNote), readingNote);
    }

    /// <summary>
    /// Connects through a cable. The connection through a real one gives up on its driver when that
    /// doesn't come back from a call. A cable whose driver is still stuck from last time isn't opened
    /// again until it comes back: a second connection in the same driver might get stuck too, or
    /// crash RomTrace.
    /// </summary>
    private IEcuConnection Open(Cable cable)
    {
        ILoggerFactory? packetLogs = PacketLogs();
        if (cable.IsSimulator)
        {
            return cable.Open(packetLogs);
        }

        if (_lastConnections.TryGetValue(cable.Name, out TimeLimitedEcuConnection? last) && !last.IsClosed)
        {
            throw new IOException(
                $"The driver of the cable \"{cable.Name}\" is still stuck from the last connection. {TimeLimitedEcuConnection.WhatToDo}");
        }

        var connection = new TimeLimitedEcuConnection(cable.Name, LongestDriverWait, _logger);
        _lastConnections[cable.Name] = connection; // before opening it, as that can get stuck too
        connection.Open(() => cable.Open(packetLogs));
        return connection;
    }

    private void SaySimulatorConnected(SimulatedEcuConnection simulator)
    {
        try
        {
            SimulatorConnected?.Invoke(simulator);
        }
        catch (Exception ex)
        {
            // The handler's own problem. The simulator is connected all the same.
            _logger.LogError(ex, "Couldn't tell the rest of RomTrace that the simulator was connected");
        }
    }

    /// <summary>
    /// Copies a settings file that couldn't be read to the same name plus ".bad". The next Save
    /// writes over the file with the defaults, so this keeps what was in it, to put right by
    /// hand. Returns a sentence saying where the copy is, or "" if there's nothing to copy.
    /// </summary>
    private string KeepACopyOf(string settingsPath)
    {
        string copyPath = settingsPath + ".bad";
        try
        {
            File.Copy(settingsPath, copyPath, overwrite: true);
            return $" What was in it is kept in {copyPath}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Couldn't keep a copy of {SettingsPath}", settingsPath);
            return "";
        }
    }

    /// <summary>
    /// Leaves out each ECU parameter whose formula or format can't be used, as ticking it would
    /// stop the reading straight away. The application log says which and why. Returns a note
    /// for the status, or null if none were left out.
    /// </summary>
    private string? LeaveOutParametersThatCantBeShown()
    {
        var usable = new List<Parameter>();
        foreach (Parameter parameter in _ecuParameters)
        {
            string? whyNot = parameter.WhyItCantBeShown();
            if (whyNot is null)
            {
                usable.Add(parameter);
            }
            else
            {
                _logger.LogWarning("Left out {Parameter}, as {Reason}", parameter.DisplayName, whyNot);
            }
        }

        int leftOut = _ecuParameters.Count - usable.Count;
        _ecuParameters = usable;
        if (leftOut == 0)
        {
            return null;
        }
        return $"{leftOut} left out, as logger.json gives them a formula or format RomTrace can't use. The application log says which.";
    }

    private async Task ConnectDeviceAsync(string? deviceName, string? portName)
    {
        DeviceType? deviceType = _deviceTypes.FirstOrDefault(type => type.Name == deviceName);
        if (deviceType is null || string.IsNullOrEmpty(portName))
        {
            SendError("Pick a device", "Pick a device and the port its adapter is on.");
            return;
        }

        _busy = true;
        _status = $"Connecting to {deviceType.Name} on {portName}...";
        SendState();

        try
        {
            // Connecting runs the plugin's code, which may be slow, so keep it on the thread pool.
            ConnectedDevice connected = await ConnectWithTimeLimitAsync(deviceType, portName);

            _devices.Add(connected);
            _status = $"{deviceType.Name} connected on {portName}. Its {connected.Parameters.Count} values are in the parameter list.";
            _logger.LogInformation("Device {Device} connected on {Port}", deviceType.Name, portName);
            // Noted for whoever wrote the plugin, as the values are shown anyway.
            foreach (DeviceParameter parameter in connected.Parameters.Where(p => !p.UsesItsOwnFormat))
            {
                _logger.LogWarning("Device {Device}'s value {Parameter} has the format \"{Format}\", which can't show a number with decimals, so a plain one is used",
                    deviceType.Name, parameter.DisplayName, parameter.Info.Format);
            }
        }
        catch (Exception ex)
        {
            _status = $"Couldn't connect to {deviceType.Name}.";
            SendError("Could not connect device", ex.Message, ex);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>
    /// Connects a device, giving up if its plugin doesn't come back in time. If it connects after
    /// that, it's closed again, so its port is free for another try. Until then the port isn't
    /// tried again, as that would only get stuck too.
    /// </summary>
    private async Task<ConnectedDevice> ConnectWithTimeLimitAsync(DeviceType deviceType, string portName)
    {
        if (_stuckPorts.TryGetValue(portName, out Task? stuck) && !stuck.IsCompleted)
        {
            throw new IOException(
                $"The last device on {portName} is still stuck. Unplug its adapter and plug it in again. If that doesn't help, restart RomTrace.");
        }

        Task<ConnectedDevice> connecting = Task.Run(() => CreateAndConnect(deviceType, portName));
        Task first = await Task.WhenAny(connecting, Task.Delay(LongestDriverWait));
        if (first != connecting)
        {
            _stuckPorts[portName] = CloseWhenItConnectsAsync(connecting);
            throw new IOException(
                $"{deviceType.Name} didn't answer on {portName}. Unplug its adapter, plug it in again, and try once more.");
        }

        return await connecting;
    }

    private async Task CloseWhenItConnectsAsync(Task<ConnectedDevice> connecting)
    {
        try
        {
            ConnectedDevice connected = await connecting;
            connected.Device.Dispose();
        }
        catch (Exception ex)
        {
            // The user has been told it didn't connect, so this is only for the log.
            _logger.LogWarning(ex, "A device that was too slow to connect then failed");
        }
    }

    /// <summary>
    /// Makes a device from a plugin and connects it. If anything goes wrong, the device is
    /// disposed before the error is passed on, so its port is closed and connecting again can work.
    /// </summary>
    internal static ConnectedDevice CreateAndConnect(DeviceType deviceType, string portName)
    {
        IExternalDataSource device = deviceType.Create();
        try
        {
            device.Connect(portName);
            List<DeviceParameter> parameters = device.Parameters.Select(info => new DeviceParameter(device, info)).ToList();
            return new ConnectedDevice(device, portName, parameters);
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Closes the ECU connection, if there is one. Nothing may be using it any more.
    /// </summary>
    private void DisconnectEcu()
    {
        bool wasConnected = _ecu is not null;
        if (_ecu is not null)
        {
            try
            {
                _ecu.Dispose();
            }
            catch (Exception ex)
            {
                // A cable that was pulled out can fail to close. It's gone either way, so forget it
                // (below) and carry on, or every later Connect would fail too.
                _logger.LogWarning(ex, "The ECU connection didn't close cleanly");
            }

            _logger.LogInformation("Disconnected from the ECU");
        }

        _ecu = null;
        _ecuDescription = null;
        _ecuParameters = [];
        if (wasConnected)
        {
            TellTheWorkItsDisconnected();
        }
    }

    private void TellTheWorkItsDisconnected()
    {
        try
        {
            _ecuWork?.Disconnected();
        }
        catch (Exception ex)
        {
            // Its own problem. Whatever is closing the connection still has to finish.
            _logger.LogWarning(ex, "The work that shares the ECU connection failed when it was closed");
        }
    }

    private void DisconnectDevices()
    {
        foreach (ConnectedDevice connected in _devices)
        {
            try
            {
                // The plugin may never come back from this, so don't wait for ever.
                Task closing = Task.Run(connected.Device.Dispose);
                if (!closing.Wait(LongestDriverWait))
                {
                    _stuckPorts[connected.PortName] = closing;
                    _logger.LogWarning("Device {Device} didn't close in time, so it's left to itself", connected.Device.Name);
                }
            }
            catch (Exception ex)
            {
                // The plugin's code failed (an adapter that was pulled out, say). Still close the
                // other devices, and forget this one.
                _logger.LogWarning(ex, "Device {Device} didn't close cleanly", connected.Device.Name);
            }
        }

        _devices.Clear();
    }

    /// <summary>
    /// The ticked parameters that can be read right now (from what's connected), in list order.
    /// </summary>
    private List<ILogParameter> TickedParameters()
    {
        return AvailableParameters()
            .Where(available => _profiles.Ticked.Contains(available.Key))
            .Select(available => available.Parameter)
            .ToList();
    }

    /// <summary>
    /// Makes the reader match what's wanted: reading the ticked parameters, with the current fast
    /// polling setting, or not reading at all if nothing is ticked. Called after anything that
    /// can change that. If the reader already matches, it's left alone, so a change that doesn't
    /// affect it (like connecting a device with nothing of it ticked) doesn't start a new log file.
    /// </summary>
    /// <returns>
    /// What happened to log files, for the end of the status ("Saved 120 rows to ... Logging to
    /// ..."), or null if nothing did. It doesn't change the status itself: the command does,
    /// with this on the end.
    /// </returns>
    private async Task<string?> UpdateReadingAsync()
    {
        // The connection was lost during a turn, and DisconnectWhenTheTurnsFailAsync is waiting for
        // the gate to close it, then calls this again. Reading would only try it again.
        if (_stopTurns is not null && _turns.IsFaulted)
        {
            return null;
        }

        // The reader takes over the turns when it reads from the ECU. They have to stop before it
        // starts, as only one thread may use the connection.
        if (TickedParameters().Any(parameter => parameter is Parameter))
        {
            await StopTurnsAsync();
        }

        string? note = await UpdateReaderAsync();
        StartTurnsIfNeeded();
        return note;
    }

    /// <summary>
    /// The part of UpdateReadingAsync that's about the reader. Only it calls this.
    /// </summary>
    private async Task<string?> UpdateReaderAsync()
    {
        List<ILogParameter> wanted = TickedParameters();
        // Fast polling is how the ECU is asked for values, so a change of it only matters when
        // something is read from the ECU.
        bool readsFromTheEcu = wanted.Any(parameter => parameter is Parameter);
        bool fastPollingChanged = readsFromTheEcu && _readingWithFastPolling != _settings.FastPolling;
        bool alreadyReadingThese = _stopReading is not null
            && _shownParameters.SequenceEqual(wanted)
            && !fastPollingChanged;
        if (alreadyReadingThese)
        {
            return null;
        }

        // The reader has failed (the ECU stopped answering, say), and StopWhenTheReaderFailsAsync
        // is waiting for the gate to tidy up: if a connection failed, it closes it, then calls
        // this again. Starting a new reader now would only try the broken connection again.
        if (_stopReading is not null && _reader.IsFaulted)
        {
            return null;
        }

        // Stopping closes the log file. Starting again opens a new one if logging is on: a CSV
        // file has fixed columns, so different parameters need a file of their own.
        string? savedNote = await StopReadingAsync();
        string? loggingNote = null;
        if (_closing)
        {
            // This command was stuck, and Dispose has stopped waiting for it. Start nothing.
        }
        else if (wanted.Count > 0)
        {
            loggingNote = StartReading(wanted);
        }
        else
        {
            _shownParameters = []; // nothing to read, so empty the live values table
        }

        if (savedNote is null)
        {
            return loggingNote;
        }

        return WithNote(savedNote, loggingNote);
    }

    /// <summary>
    /// Starts the reader. Returns where the new log file is, if logging is on (see StartLogFile).
    /// </summary>
    private string? StartReading(List<ILogParameter> parameters)
    {
        _shownParameters = parameters;
        _rowCount = 0;
        string? loggingNote = null;
        if (_logWanted)
        {
            loggingNote = StartLogFile();
        }

        // Only now is RomTrace reading, so if anything above failed, it isn't left stuck "reading".
        var stopReading = new CancellationTokenSource();
        _stopReading = stopReading;

        // Send the new list of rows before the reader starts, so the page never shows the first
        // values under the names from the last time.
        SendState();

        // Remembered, so UpdateReadingAsync can tell when a change of setting needs a restart.
        _readingWithFastPolling = _settings.FastPolling;
        _logger.LogInformation("Started reading {Count} parameters (fast polling {FastPolling})", parameters.Count, _readingWithFastPolling ? "on" : "off");

        ILogger readerLogger = _loggerFactory.CreateLogger(typeof(LiveDataReader));
        _reader = LiveDataReader.RunAsync(_ecu, parameters, _readingWithFastPolling, new RowReporter(this), stopReading.Token, readerLogger, _ecuWork); // reads on the thread pool
        _ = StopWhenTheReaderFailsAsync(_reader, stopReading);
        return loggingNote;
    }

    /// <summary>
    /// Stops the reader, if it's running, waits for it to finish, and closes the log file.
    /// Returns where the log file was saved (see StopLogFile), or null if there wasn't one.
    /// </summary>
    /// <remarks>
    /// Called while holding _gate. Waiting for the reader here is safe, because the reader never
    /// waits for the gate: rows go straight to ShowRow.
    /// </remarks>
    private async Task<string?> StopReadingAsync()
    {
        if (_stopReading is null)
        {
            return null;
        }

        _stopReading.Cancel();
        Exception? failure = null;
        try
        {
            await _reader;
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        _stopReading.Dispose();
        _stopReading = null;
        _logger.LogInformation("Stopped reading after {Rows} rows", _rowCount);

        string? savedNote = StopLogFile();
        if (failure is not null)
        {
            SendError("Stopped reading", failure.Message, failure);
        }

        return savedNote;
    }

    /// <summary>
    /// The reader only stops by itself when something goes wrong. Then this tidies up. If the
    /// connection failed (the ECU no longer answering, say), it closes it, so the page shows it's
    /// gone and nothing tries the broken connection again; the ticks are kept, so connecting
    /// again carries on. If a value couldn't be worked out, the connections stay open.
    /// </summary>
    private async Task StopWhenTheReaderFailsAsync(Task reader, CancellationTokenSource run)
    {
        Exception failure;
        try
        {
            await reader;
            return; // it was stopped on purpose, by StopReadingAsync, which tidies up itself
        }
        catch (Exception ex)
        {
            // It failed. StopReadingAsync, below, tells the user.
            failure = ex;
        }

        await _gate.WaitAsync();
        try
        {
            // While this waited for the gate, a command may already have stopped this reader (and
            // maybe started a new one). Then there's nothing left to do.
            if (_stopReading == run)
            {
                // Working out a value fails with one of these when its definition can't be used
                // (a formula, format or length). That's not the connection's fault, so it stays open.
                bool aValueCouldNotBeWorkedOut = failure is FormatException or NotSupportedException;
                // Device values don't fail by themselves (a device with nothing new just shows
                // blank), so when the ECU was being read, it's the ECU that stopped answering.
                bool wasReadingFromTheEcu = IsReadingFromTheEcu();
                string? savedNote = await StopReadingAsync(); // also shows the user the error

                if (aValueCouldNotBeWorkedOut)
                {
                    // Not started again here: it would only stop the same way straight away.
                    string message = "Stopped reading, as a value couldn't be worked out. The connections are still open. " +
                        "Reading starts again with the next change, and stops the same way until that value is unticked.";
                    _status = WithNote(message, savedNote);
                    // The reader gave the other work its turns until now.
                    StartTurnsIfNeeded();
                }
                else
                {
                    string message;
                    if (wasReadingFromTheEcu)
                    {
                        DisconnectEcu();
                        message = "Stopped reading, and disconnected from the ECU. Connect again to carry on.";
                    }
                    else
                    {
                        DisconnectDevices();
                        message = "Stopped reading, and disconnected the devices. Connect again to carry on.";
                    }

                    string? readingNote = await UpdateReadingAsync(); // values from what's still connected carry on
                    _status = WithNote(WithNote(message, savedNote), readingNote);
                }
            }
        }
        catch (Exception ex)
        {
            // Nothing awaits this method, so an exception here would be lost, and the page would
            // still say it's reading. Tell the user instead, like RunAsync does for commands.
            SendError("Couldn't tidy up after reading stopped", ex.Message, ex);
        }
        finally
        {
            SendStateOrError();
            _gate.Release();
        }
    }

    /// <summary>
    /// Starts giving the other work its turns, if there is any, an ECU is connected, and the reader
    /// isn't the one using the connection.
    /// </summary>
    private void StartTurnsIfNeeded()
    {
        if (_closing || _ecuWork is null || _ecu is null || _stopTurns is not null || IsReadingFromTheEcu())
        {
            return;
        }

        var stopTurns = new CancellationTokenSource();
        _stopTurns = stopTurns;
        _turns = EcuWorkRunner.RunAsync(_ecu, _ecuWork, stopTurns.Token, _loggerFactory.CreateLogger(typeof(EcuWorkRunner)));
        _ = DisconnectWhenTheTurnsFailAsync(_turns, stopTurns);
    }

    /// <summary>
    /// Stops the other work's own thread, if it's running, and waits for it to finish. Called
    /// while holding _gate, which is safe, as that thread never waits for the gate.
    /// </summary>
    private async Task StopTurnsAsync()
    {
        if (_stopTurns is null)
        {
            return;
        }

        _stopTurns.Cancel();
        try
        {
            await _turns;
        }
        catch (Exception ex)
        {
            // The connection was lost just before this. Whoever stops the turns is about to close
            // it, or to read from it, which finds out too.
            _logger.LogWarning(ex, "The last request to the ECU had failed");
        }

        _stopTurns.Dispose();
        _stopTurns = null;
    }

    /// <summary>
    /// The other work's own thread only stops by itself when the connection is lost. Then this
    /// closes it, as when the reader finds that out. Devices aren't touched: their values, and
    /// the log file those go to, carry on.
    /// </summary>
    private async Task DisconnectWhenTheTurnsFailAsync(Task turns, CancellationTokenSource run)
    {
        Exception failure;
        try
        {
            await turns;
            return; // it was stopped on purpose
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        await _gate.WaitAsync();
        try
        {
            // While this waited for the gate, a command may have stopped these turns already.
            if (_stopTurns == run)
            {
                _stopTurns.Dispose();
                _stopTurns = null;
                DisconnectEcu();
                SendError("Disconnected from the ECU", failure.Message, failure);
                string? readingNote = await UpdateReadingAsync();
                _status = WithNote("Disconnected from the ECU, as it stopped answering. Connect again to carry on.", readingNote);
            }
        }
        catch (Exception ex)
        {
            // Nothing awaits this method, so an exception here would be lost.
            SendError("Couldn't tidy up after the ECU was lost", ex.Message, ex);
        }
        finally
        {
            SendStateOrError();
            _gate.Release();
        }
    }

    /// <summary>
    /// Called on the reader's thread for every row it makes.
    /// </summary>
    private void ShowRow(LogRow row)
    {
        var values = new string[_shownParameters.Count];
        var numbers = new double?[_shownParameters.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = _shownParameters[i].FormatValue(row.Values[i]);
            // NaN means no value. A formula can also give infinity (dividing by zero). JSON can
            // hold neither, and one would stop the whole row reaching the page, so both are sent
            // as null.
            numbers[i] = double.IsFinite(row.Values[i]) ? row.Values[i] : null;
        }

        // A failed write has closed the file. The live values below carry on regardless.
        FailedWrite? failedWrite = _csvLogging.Write(row);
        if (failedWrite is not null)
        {
            _ = LoggingFailedAsync(failedWrite.Path, failedWrite.Error);
        }

        _rowCount++;
        Post(new RowMessage(values, numbers, _rowCount / Math.Max(row.Elapsed.TotalSeconds, 0.001)));
        TellRowShown(values, numbers);
    }

    /// <summary>
    /// Hands a row to whoever listens to <see cref="RowShown"/>, with each value's parameter.
    /// </summary>
    private void TellRowShown(string[] values, double?[] numbers)
    {
        Action<IReadOnlyList<LiveValue>>? rowShown = RowShown;
        if (rowShown is null)
        {
            return;
        }

        var liveValues = new List<LiveValue>();
        for (int i = 0; i < values.Length; i++)
        {
            ILogParameter parameter = _shownParameters[i];
            // Only ECU parameters have an ID to match a ROM table's axes.
            string id = "";
            if (parameter is Parameter ecuParameter)
            {
                id = ecuParameter.Id;
            }
            liveValues.Add(new LiveValue(id, parameter.Name, parameter.Units, values[i], numbers[i]));
        }

        try
        {
            rowShown(liveValues);
        }
        catch (Exception ex)
        {
            // Something that follows the rows went wrong. The live values mustn't stop for it.
            _logger.LogWarning(ex, "Couldn't hand on a row of live values");
        }
    }

    /// <summary>
    /// Untick "Log to CSV file" and tell the user, after a failed write. This runs alongside
    /// the reader, which mustn't wait for the gate, so the reader doesn't await it.
    /// </summary>
    private async Task LoggingFailedAsync(string failedPath, Exception error)
    {
        await _gate.WaitAsync();
        try
        {
            // While this waited for the gate, a command may have started a new log file (another
            // tab ticking "Log to CSV file", say). Then logging is on again, so leave it ticked.
            if (!_csvLogging.IsOpen)
            {
                _logWanted = false;
                _status = $"Logging stopped: couldn't write to {failedPath}";
            }

            SendError("Logging stopped", $"Couldn't write to {failedPath}.\n\n{error.Message}\n\nLive values carry on.", error);
            SendStateOrError();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void SetLogging(bool on)
    {
        _logWanted = on;
        if (_stopReading is null)
        {
            return; // StartReading looks at _logWanted
        }

        string? note;
        if (on)
        {
            note = StartLogFile();
        }
        else
        {
            note = StopLogFile();
        }

        if (note is not null)
        {
            _status = note;
        }
    }

    /// <summary>
    /// Starts saving rows to a new CSV file. Returns "Logging to ...", for the status, or null if
    /// no file was started (it failed, or one is already open).
    /// </summary>
    private string? StartLogFile()
    {
        string logFolder = AppSettings.ExpandPath(_settings.LogFolder);
        string? path;
        try
        {
            path = _csvLogging.Start(logFolder, _shownParameters);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A log folder that can't be made, like one on a drive that isn't there. Live values carry on.
            _logWanted = false;
            SendError("Couldn't start a log file", $"{ex.Message}\n\nSettings changes where log files go.", ex);
            return null;
        }

        if (path is null)
        {
            return null; // already logging (another tab ticked the box too)
        }

        _logger.LogInformation("Logging to {Path}", path);
        return $"Logging to {path}.";
    }

    /// <summary>
    /// Stops saving rows and closes the CSV file. Live values keep updating. Returns where the
    /// file was saved, for the status, or null if there was no file to close.
    /// </summary>
    private string? StopLogFile()
    {
        StoppedLog? stopped = _csvLogging.Stop();
        if (stopped is null)
        {
            return null;
        }

        if (stopped.ClosedCleanly)
        {
            _logger.LogInformation("Saved {Rows} rows to {Path}", stopped.Rows, stopped.Path);
            return $"Saved {stopped.Rows} rows to {stopped.Path}.";
        }

        _logger.LogError("Couldn't finish writing {Path}", stopped.Path);
        return $"Couldn't finish writing {stopped.Path}. It may be missing its last rows.";
    }

    private void SaveSettings(AppSettings? settings)
    {
        if (settings is null || string.IsNullOrWhiteSpace(settings.LogFolder))
        {
            SendError("No log folder", "Pick a folder to save log files in.");
            return;
        }
        if (string.IsNullOrWhiteSpace(settings.RomDefinitionFolder))
        {
            SendError("No ECU definitions folder", "Pick the folder the ROM editor's definitions are in.");
            return;
        }

        // The page only sends what the Settings window shows. Keep the rest as settings.json has
        // it now, so a hand edit made while RomTrace is running isn't overwritten.
        ReadFileOnlySettings(settings);

        try
        {
            settings.Save(_settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SendError("Couldn't save the settings", ex.Message, ex);
            return;
        }

        _logger.LogInformation("Settings saved to {Path}", _settingsPath);

        // The log folder and logger.json folders are used from now on, and a change of fast
        // polling restarts the reader (see RunCommandAsync). Plugins are only loaded at startup,
        // so new plugin folders count from the next start.
        bool pluginFoldersChanged = !settings.PluginFolders.SequenceEqual(_settings.PluginFolders);
        _settings = settings;

        // showSimulator may have changed in the file. Rescanning is harmless even while
        // connected or reading: it only rebuilds the Cable list, not the connection in use.
        RefreshCables();

        _status = "Settings saved.";
        if (pluginFoldersChanged)
        {
            _status += " The new plugin folders are used from the next time RomTrace starts.";
        }

        // Last, once everything here is done, so a handler that fails can't leave it half done.
        SettingsSaved?.Invoke();
    }

    /// <summary>
    /// showSimulator and logRawPackets aren't in the Settings window: they're edited by hand in
    /// settings.json. Copies them from the file as it is now into <paramref name="settings"/>,
    /// so an edit made while RomTrace is running counts without a restart.
    /// </summary>
    private void ReadFileOnlySettings(AppSettings settings)
    {
        // Start from the values we have now. Settings from the page don't have these two at
        // all (just the defaults), so if the file can't be read, these are the ones to keep.
        settings.ShowSimulator = _settings.ShowSimulator;
        settings.LogRawPackets = _settings.LogRawPackets;

        AppSettings inFile;
        try
        {
            inFile = AppSettings.Load(_settingsPath);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Half-edited, most likely. Keep the values we have.
            _logger.LogWarning(ex, "Couldn't read {Path}, so showSimulator and logRawPackets stay as they were", _settingsPath);
            return;
        }

        settings.ShowSimulator = inFile.ShowSimulator;
        settings.LogRawPackets = inFile.LogRawPackets;
    }

    /// <summary>
    /// Ticks or unticks a parameter. Nothing is saved: to keep a set of ticks for next time,
    /// the user saves it to a profile.
    /// </summary>
    /// <remarks>
    /// A value is read in one units at a time, so this ticks or unticks the value, not just
    /// these units: ticking it in F unticks it in C, and unticking it in either unticks both.
    /// Changing units is then one tick, so reading restarts once, and logging starts one new
    /// file instead of an extra one in between.
    /// </remarks>
    private void Select(string key, bool on)
    {
        foreach (string sameValue in KeysOfTheSameValue(key))
        {
            _profiles.Tick(sameValue, on: false);
        }

        if (on)
        {
            _profiles.Tick(key, on: true);
        }
    }

    /// <summary>
    /// The keys of every units this parameter's value comes in, its own included. Just its own
    /// key when it isn't in the list now (an ECU parameter while no ECU is connected, say).
    /// </summary>
    private List<string> KeysOfTheSameValue(string key)
    {
        List<(string Key, ILogParameter Parameter, string Source)> available = AvailableParameters().ToList();

        string? valueKey = null;
        foreach (var candidate in available)
        {
            if (candidate.Key == key)
            {
                valueKey = ValueKey(candidate.Key, candidate.Parameter);
            }
        }

        if (valueKey is null)
        {
            return [key];
        }

        var keys = new List<string>();
        foreach (var candidate in available)
        {
            if (ValueKey(candidate.Key, candidate.Parameter) == valueKey)
            {
                keys.Add(candidate.Key);
            }
        }

        return keys;
    }

    /// <summary>
    /// Remembers which profile was used last, so RomTrace starts with it next time. If that
    /// fails, what the user just did still worked; they're told only that it won't be
    /// remembered.
    /// </summary>
    private void RememberCurrentProfile()
    {
        try
        {
            _profiles.RememberCurrentProfile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SendError("Couldn't remember the profile for next time", ex.Message, ex);
        }
    }

    /// <summary>
    /// After connecting: unticks the ECU parameters this ECU doesn't have, like ones from another
    /// car. The ECU's parameters are matched by their logger.json ID, not their address, so one
    /// that this ROM has at a different address stays ticked, and is read from this ROM's
    /// address. Device values are left alone: a device that isn't connected yet may be soon.
    /// </summary>
    private void UntickWhatThisEcuDoesNotHave()
    {
        List<string> notHere = _profiles.Ticked.Where(key => !CanTickNow(key)).ToList();
        foreach (string key in notHere)
        {
            _profiles.Tick(key, on: false);
        }
    }

    /// <summary>
    /// Remembers the values an open ROM table's axes follow, to be ticked. No values means the
    /// table was closed, so it's forgotten, or every table is when it isn't said which.
    /// </summary>
    private void RememberTableValues(string? table, List<TableValue> values)
    {
        if (values.Count == 0)
        {
            _romTables.RemoveAll(open => table is null || open.Name == table);
            return;
        }

        if (table is null)
        {
            // There's no telling it from the last one sent without a name, so it takes its place.
            _romTables.RemoveAll(open => open.Name is null);
        }
        else if (_romTables.Exists(open => open.Name == table))
        {
            // The page sends a table again when it reloads or the user goes back to it. Ticking
            // again would undo what the user has unticked since.
            return;
        }
        _romTables.Add(new OpenRomTable(table, values));
    }

    /// <summary>
    /// Ticks each value the open ROM tables' axes follow, in the units each table uses, so the
    /// tables can show where the car is. A value already ticked in units the table accepts is left
    /// as it is. While no ECU is connected the values wait, and are ticked when one is. They're
    /// ticked only once: if the user unticks one afterwards, it stays unticked.
    /// </summary>
    /// <returns>
    /// A line for the status saying what was ticked, and what the ECU can't log in the table's
    /// units. Null when there was nothing to say.
    /// </returns>
    private string? TickTableValues()
    {
        if (_ecuParameters.Count == 0)
        {
            return null;
        }

        var ticked = new List<Parameter>();
        var cantLog = new List<string>();
        var unknownAxes = new List<string>(); // axes given only by name, which no parameter has
        // Two tables often follow the same value: it's named only once in the status.
        List<TableValue> waiting = _romTables.SelectMany(open => open.Waiting).Distinct().ToList();
        foreach (TableValue wanted in waiting)
        {
            List<Parameter> matches = ParametersInTableUnits(wanted);
            if (matches.Count > 0)
            {
                // With no units given, more than one can match: the first is ticked, and the
                // status names it, so the user can see which.
                if (!AnyTicked(matches))
                {
                    Select(EcuKey(matches[0]), on: true);
                    ticked.Add(matches[0]);
                }
            }
            else if (IsGivenOnlyByName(wanted) && IsReadFromADevice(wanted))
            {
                // The table follows the device's value of that name instead: nothing to say.
            }
            else if (IsGivenOnlyByName(wanted) && !HasParameterNamed(wanted.Name))
            {
                unknownAxes.Add(DescribeUnknownAxis(wanted));
            }
            else
            {
                cantLog.Add(DescribeTableValue(wanted));
            }
        }

        // Done with them: a later connect mustn't tick them again.
        foreach (OpenRomTable open in _romTables)
        {
            open.Waiting = [];
        }

        string? note = null;
        // A value is read in one units at a time, so a table wanting it in others has unticked
        // what was ticked for the table before it.
        List<string> stillTicked = ticked.Where(parameter => _profiles.Ticked.Contains(EcuKey(parameter)))
            .Select(parameter => parameter.DisplayName).ToList();
        if (stillTicked.Count > 0)
        {
            note = $"Ticked {string.Join(" and ", stillTicked)} for the ROM table.";
        }
        if (cantLog.Count > 0)
        {
            string cantLogNote = $"This ECU can't log {string.Join(" or ", cantLog)}, so the ROM table can't show where the car is on that axis.";
            if (note is null)
            {
                note = cantLogNote;
            }
            else
            {
                note = WithNote(note, cantLogNote);
            }
        }
        if (unknownAxes.Count > 0)
        {
            string unknownNote = $"The ROM table's definition doesn't say which logged value its axis {string.Join(" or ", unknownAxes)} is, "
                + "and this ECU logs nothing of that name, so the table can't show where the car is on that axis.";
            if (note is null)
            {
                note = unknownNote;
            }
            else
            {
                note = WithNote(note, unknownNote);
            }
        }
        return note;
    }

    /// <summary>
    /// The connected ECU's parameters that are this value, in units the table accepts. A table
    /// that gives no units accepts all of them. A value given only by name is found by its name.
    /// </summary>
    private List<Parameter> ParametersInTableUnits(TableValue wanted)
    {
        var matches = new List<Parameter>();
        foreach (Parameter parameter in _ecuParameters)
        {
            if (IsTableValue(parameter, wanted) && UnitsMatch.Matches(wanted.Units, parameter.Units))
            {
                matches.Add(parameter);
            }
        }
        return matches;
    }

    // Whether the parameter is the value the table wants, before its units are checked. Some
    // definitions don't say which logger parameter an axis is, so then its name has to do.
    private static bool IsTableValue(Parameter parameter, TableValue wanted)
    {
        if (IsGivenOnlyByName(wanted))
        {
            return NameMatch.Matches(wanted.Name, parameter.Name);
        }
        return parameter.Id == wanted.Id;
    }

    private static bool IsGivenOnlyByName(TableValue wanted)
    {
        return string.IsNullOrWhiteSpace(wanted.Id);
    }

    // Whether the connected ECU has a parameter of this name, in any units.
    private bool HasParameterNamed(string name)
    {
        foreach (Parameter parameter in _ecuParameters)
        {
            if (NameMatch.Matches(name, parameter.Name))
            {
                return true;
            }
        }
        return false;
    }

    // Whether a device's value of this name, in units the table accepts, is being read. The
    // table follows an ECU's value first, and a device's only when the ECU has none.
    private bool IsReadFromADevice(TableValue wanted)
    {
        foreach (ILogParameter shown in _shownParameters)
        {
            if (shown is DeviceParameter && NameMatch.Matches(wanted.Name, shown.Name) && UnitsMatch.Matches(wanted.Units, shown.Units))
            {
                return true;
            }
        }
        return false;
    }

    // The page may leave out a value's name or units (an axis without them), so they're made
    // "" here, and nothing after this has to think about null.
    private static List<TableValue> WithoutMissingText(List<TableValue>? values)
    {
        var cleaned = new List<TableValue>();
        foreach (TableValue value in values ?? [])
        {
            cleaned.Add(new TableValue(value.Id ?? "", value.Name ?? "", value.Units ?? ""));
        }
        return cleaned;
    }

    // An axis given only by name, as the status names it, e.g. "Engine Speed" in quotes.
    private static string DescribeUnknownAxis(TableValue value)
    {
        string name = (value.Name ?? "").Trim();
        if (name.Length == 0)
        {
            return "with no name";
        }
        return $"\"{ShortenForStatus(name)}\"";
    }

    /// <summary>
    /// A value as the status names it, e.g. "Engine Load (kPa)". Some axes have no name, or
    /// no units, so either can be left out.
    /// </summary>
    private static string DescribeTableValue(TableValue value)
    {
        string id = value.Id ?? "";
        string name = ShortenForStatus(value.Name ?? "");
        string units = value.Units ?? "";
        if (name.Length == 0 && units.Length == 0)
        {
            return id;
        }
        if (name.Length == 0)
        {
            return units;
        }
        if (units.Length == 0)
        {
            return name;
        }
        return $"{name} ({units})";
    }

    // A name comes from the user's definition file, so it can be any length. A very long one
    // is cut short, so the status stays one readable line.
    private static string ShortenForStatus(string name)
    {
        const int MostCharacters = 80;
        if (name.Length <= MostCharacters)
        {
            return name;
        }
        return name.Substring(0, MostCharacters - 1) + "…";
    }

    private bool AnyTicked(List<Parameter> parameters)
    {
        foreach (Parameter parameter in parameters)
        {
            if (_profiles.Ticked.Contains(EcuKey(parameter)))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Whether a parameter can be ticked now: anything but an ECU parameter that the connected
    /// ECU doesn't have. With no ECU connected, ECU parameters stay ticked, because there's no
    /// telling yet which car comes next.
    /// </summary>
    private bool CanTickNow(string key)
    {
        // Every ECU parameter's key starts with "ecu/" (see AvailableParameters).
        bool isEcuParameter = key.StartsWith("ecu/", StringComparison.Ordinal);
        if (!isEcuParameter || _ecu is null)
        {
            return true;
        }

        return _ecuParameters.Any(parameter => EcuKey(parameter) == key);
    }

    /// <summary>
    /// Ticks what a profile has, instead of what's ticked now. ECU parameters the connected ECU
    /// doesn't have are left unticked (see CanTickNow); the profile itself keeps them, for a car
    /// that has them.
    /// </summary>
    private void LoadProfile(string? name)
    {
        LogProfile? profile;
        try
        {
            profile = name is null ? null : _profiles.Load(name, CanTickNow);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            SendError("Couldn't load the profile", ex.Message, ex);
            return;
        }

        if (profile is null)
        {
            SendError("No such profile", $"There's no profile called \"{name}\".");
            return;
        }

        RememberCurrentProfile();

        // The name as it's saved, which may have different capitals from the one asked for.
        string savedName = _profiles.CurrentProfile!;
        // Counted from the profile's keys, once each: a hand-edited file may list one twice.
        int ticked = _profiles.Ticked.Count;
        int notHere = profile.Parameters.Distinct().Count(key => !CanTickNow(key));
        _status = $"Loaded profile \"{savedName}\": ticked {ticked} of its {ticked + notHere} parameters.";
        if (notHere == 1)
        {
            _status += " The other one isn't on this car, so it's left unticked.";
        }
        else if (notHere > 1)
        {
            _status += $" The other {notHere} aren't on this car, so they're left unticked.";
        }

        _logger.LogInformation("Loaded profile {Name}", savedName);
    }

    /// <summary>
    /// Saves what's ticked as a named profile. A profile with that name (with any mix of
    /// capitals) is replaced: the page asks the user first.
    /// </summary>
    private void SaveProfile(string? name)
    {
        string? problem = ProfileStore.CheckName(name);
        if (problem is not null)
        {
            SendError("Couldn't save the profile", problem);
            return;
        }

        try
        {
            _profiles.Save(name!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SendError("Couldn't save the profile", ex.Message, ex);
            return;
        }

        string savedName = _profiles.CurrentProfile!; // as in LoadProfile
        _status = $"Saved the ticked parameters to profile \"{savedName}\".";
        _logger.LogInformation("Saved profile {Name}", savedName);
        RememberCurrentProfile();
    }

    private void DeleteProfile(string? name)
    {
        bool deleted;
        try
        {
            deleted = name is not null && _profiles.Delete(name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SendError("Couldn't delete the profile", ex.Message, ex);
            return;
        }

        if (!deleted)
        {
            SendError("No such profile", $"There's no profile called \"{name}\".");
            return;
        }

        _status = $"Deleted profile \"{name}\".";
        _logger.LogInformation("Deleted profile {Name}", name);
        RememberCurrentProfile(); // if it was the one used last, RomTrace won't look for it next time
    }

    private void OpenLogFolder()
    {
        string logFolder = AppSettings.ExpandPath(_settings.LogFolder);
        try
        {
            Directory.CreateDirectory(logFolder);

            // On macOS and Linux, .NET hands this to "open" or "xdg-open".
            Process.Start(new ProcessStartInfo { FileName = logFolder, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SendError("Couldn't open the log folder", ex.Message, ex);
        }
    }

    /// <summary>
    /// An ECU parameter's key: its logger.json ID and units, like "ecu/E12/psi". There's no
    /// address in it, so the same parameter on another car's ROM (at another address) has the
    /// same key, and stays ticked.
    /// </summary>
    private static string EcuKey(Parameter parameter) => $"ecu/{parameter.Id}/{parameter.Units}";

    /// <summary>
    /// The same for every units a value comes in. An ECU parameter in C and in F has one ID in
    /// logger.json, so that's used. A device value comes in one units only, so its own key will do.
    /// </summary>
    private static string ValueKey(string key, ILogParameter parameter)
    {
        if (parameter is Parameter ecuParameter)
        {
            return $"ecu/{ecuParameter.Id}";
        }

        return key;
    }

    /// <summary>
    /// Everything that can be ticked: the ECU's parameters, then each connected device's.
    /// A key stays the same when the ECU or device is connected again, so ticks are kept (and
    /// saved in profiles).
    /// </summary>
    private IEnumerable<(string Key, ILogParameter Parameter, string Source)> AvailableParameters()
    {
        foreach (Parameter parameter in _ecuParameters)
        {
            yield return (EcuKey(parameter), parameter, "ECU");
        }

        // A device's key doesn't have its COM port in it: a USB adapter often comes back on a
        // different port, and its ticks should still work. Two devices of the same kind are told
        // apart by the order they were connected in: the second is "#2", and so on.
        var connectedSoFar = new Dictionary<string, int>();
        foreach (ConnectedDevice connected in _devices)
        {
            string name = connected.Device.Name;
            int number = connectedSoFar.GetValueOrDefault(name) + 1;
            connectedSoFar[name] = number;
            string deviceKey = number == 1 ? name : $"{name}#{number}";
            string shownAs = number == 1 ? name : $"{name} #{number}"; // so the user can tell them apart too

            foreach (DeviceParameter parameter in connected.Parameters)
            {
                yield return ($"device/{deviceKey}/{parameter.Info.Id}", parameter, shownAs);
            }
        }
    }

    /// <summary>
    /// What the UI needs to show a value being read. Only ECU parameters can have a gauge range:
    /// device plugins don't give one.
    /// </summary>
    private static ParameterInfo ShownParameterInfo(ILogParameter parameter)
    {
        double? gaugeMin = null;
        double? gaugeMax = null;
        if (parameter is Parameter ecuParameter)
        {
            gaugeMin = ecuParameter.GaugeMin;
            gaugeMax = ecuParameter.GaugeMax;
        }

        return new ParameterInfo("", "", parameter.Name, parameter.Units, "", true, gaugeMin, gaugeMax);
    }

    private StateMessage BuildState()
    {
        List<ParameterInfo> parameters = AvailableParameters()
            .Select(a => new ParameterInfo(
                a.Key, ValueKey(a.Key, a.Parameter), a.Parameter.Name, a.Parameter.Units, a.Source, _profiles.Ticked.Contains(a.Key)))
            .ToList();

        // If the ECU stops answering, the last values read stay on screen until reading starts again.
        List<ParameterInfo> shown = _shownParameters.Select(ShownParameterInfo).ToList();

        return new StateMessage(
            Cables: _cables.Select(c => c.Name).ToList(),
            Ports: _ports,
            DeviceTypes: _deviceTypes.Select(t => t.Name).ToList(),
            Ecu: _ecuDescription,
            Devices: _devices.Select(d => $"{d.Device.Name} on {d.PortName}").ToList(),
            Parameters: parameters,
            Shown: shown,
            Busy: _busy,
            Reading: _stopReading is not null,
            Logging: _logWanted,
            Status: _status,
            Settings: _settings,
            SettingsPath: _settingsPath,
            KnockPresets: KnockSettings.Presets,
            Notices: _notices,
            Profiles: _profiles.Names(),
            Profile: _profiles.CurrentProfile);
    }

    private void SendState() => Post(BuildState());

    /// <summary>
    /// Sends the state, or says why it couldn't be made. For the end of a piece of work, where an
    /// exception would stop the page's later commands from running, or be lost.
    /// </summary>
    private void SendStateOrError()
    {
        try
        {
            SendState();
        }
        catch (Exception ex)
        {
            SendError("Couldn't show the new state", ex.Message, ex);
        }
    }

    /// <summary>
    /// Shows an error on the page, and writes it to the application log. Pass the exception
    /// when there is one, so the log has the whole story (where it happened, and what caused it).
    /// </summary>
    private void SendError(string title, string text, Exception? exception = null)
    {
        if (exception is null)
        {
            // Something the user can fix, like "Nothing selected".
            _logger.LogWarning("{Title}: {Text}", title, text);
        }
        else
        {
            _logger.LogError(exception, "{Title}: {Text}", title, text);
        }

        Post(new ErrorMessage(title, text));
    }

    /// <summary>
    /// Hands a message to the UI. A UI that fails to take it (a page gone wrong) mustn't stop
    /// the reader or leave a command half done, so a failure here is ignored: the UI that
    /// failed is the one that has to deal with it.
    /// </summary>
    private void Post(UiMessage message)
    {
        try
        {
            Send?.Invoke(message);
        }
        catch (Exception)
        {
            // See above.
        }
    }

    /// <summary>
    /// An external device that's connected, the port it's on, and the values it supplies.
    /// </summary>
    internal sealed record ConnectedDevice(IExternalDataSource Device, string PortName, List<DeviceParameter> Parameters);

    /// <summary>
    /// A ROM table that's open, by the name the page gave it (null if it gave none), and the
    /// values it wants ticked that are still waiting for an ECU.
    /// </summary>
    private sealed class OpenRomTable(string? name, List<TableValue> waiting)
    {
        public string? Name { get; } = name;
        public List<TableValue> Waiting { get; set; } = waiting;
    }

    /// <summary>
    /// Hands each row straight to ShowRow on the reader's thread. (Progress&lt;T&gt; would post
    /// it to the thread pool, and rows could arrive out of order.)
    /// </summary>
    private sealed class RowReporter(LoggerSession session) : IProgress<LogRow>
    {
        public void Report(LogRow value) => session.ShowRow(value);
    }
}
