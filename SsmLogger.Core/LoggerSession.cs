using System.Diagnostics;
using System.Text.Json;
using J2534;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SsmLogger.PluginApi;

namespace SsmLogger.Core;

/// <summary>
/// Everything SsmLogger does, without the UI: connect to the ECU and external devices, tick
/// parameters, read live values, and log them to CSV.
/// </summary>
/// <remarks>
/// The UI sends a <see cref="Command"/> for each thing the user does, and SsmLogger answers
/// through <see cref="Send"/>: a <see cref="StateMessage"/> with everything the UI shows after
/// each change, a <see cref="RowMessage"/> for each row of live values, and an
/// <see cref="ErrorMessage"/> when something goes wrong.
///
/// Threading: commands run one at a time (_gate), so the fields they use need no other lock.
/// The exception is the log file: the reader's thread writes rows to it while commands switch
/// logging on and off, so it has a lock of its own (_logLock).
/// </remarks>
public sealed class LoggerSession : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _logLock = new();
    private readonly string _settingsPath;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly List<DeviceType> _deviceTypes;
    private readonly List<string> _notices = [];
    private AppSettings _settings = new();

    private List<Cable> _cables = [];
    private string[] _ports = [];
    private bool _busy;
    private string _status = "Pick your cable (or the simulator) and click Connect.";

    private IEcuConnection? _ecu;                   // null until connected
    private string? _ecuDescription;
    private List<Parameter> _ecuParameters = [];    // what the connected ECU can log
    private readonly List<ConnectedDevice> _devices = [];
    private readonly HashSet<string> _selected = [];// keys of the ticked parameters

    private CancellationTokenSource? _stopReading;  // null unless reading live values
    private Task _reading = Task.CompletedTask;
    private bool _readingWithFastPolling;           // the Fast polling setting when reading started
    private List<ILogParameter> _shownParameters = [];
    private int _rowCount;

    private bool _logWanted;                        // "Log to CSV file" is ticked
    private CsvLogWriter? _logFile;                 // null unless logging to a file; use only inside _logLock
    private string _logFilePath = "";
    private int _loggedRowCount;

    /// <summary>
    /// Loads the settings from <paramref name="settingsPath"/>, and the device plugins from the
    /// plugin folders they name. Problems with either end up in <see cref="StateMessage.Notices"/>.
    /// </summary>
    /// <param name="loggerFactory">
    /// Where SsmLogger's own log goes (what it did, and what went wrong). Without one, nothing is logged.
    /// </param>
    public LoggerSession(string settingsPath, ILoggerFactory? loggerFactory = null)
    {
        _settingsPath = settingsPath;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<LoggerSession>();

        try
        {
            _settings = AppSettings.Load(settingsPath);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _notices.Add($"Couldn't read {settingsPath}, so SsmLogger is using the default settings. {ex.Message}");
        }

        PluginScan scan = PluginLoader.Load(_settings.PluginFolders.Select(AppSettings.ExpandPath));
        _deviceTypes = scan.DeviceTypes;
        _notices.AddRange(scan.Problems.Select(problem => $"A device plugin couldn't be loaded. {problem}"));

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
    /// If a handler throws, SsmLogger itself carries on (see Post), but the handlers after it
    /// don't get that message.
    /// </summary>
    public event Action<UiMessage>? Send;

    /// <summary>
    /// Raised when the user clicks Quit. The host should then stop, and dispose this session.
    /// </summary>
    public event Action? QuitRequested;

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
        await _gate.WaitAsync();
        try
        {
            await RunCommandAsync(command);
        }
        catch (Exception ex)
        {
            // One command going wrong mustn't take SsmLogger down. Tell the user, and carry on.
            SendError($"Couldn't do \"{command.Type}\"", ex.Message, ex);
        }
        finally
        {
            SendState();
            _gate.Release();
        }
    }

    /// <summary>
    /// Stops reading, closes the log file, and disconnects everything.
    /// </summary>
    public void Dispose()
    {
        // We're closing, so each wait below gives up after a while rather than hang.

        // 1. Wait for any command that's still running (a slow connect, say) to finish, so
        //    nothing gets connected after step 3 has disconnected it. Then stop the reader.
        bool haveGate = _gate.Wait(TimeSpan.FromSeconds(10));
        _stopReading?.Cancel();
        if (haveGate)
        {
            _gate.Release();
        }

        // 2. Wait for the reader to stop. It tidies up in ReadAsync, which needs the gate:
        //    that's why step 1 let go of it.
        try
        {
            _reading.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // ReadAsync went wrong. Step 3 still has to run.
        }

        // 3. Close the log file and disconnect everything.
        haveGate = _gate.Wait(TimeSpan.FromSeconds(10));
        StopLogFile();
        DisconnectEcu();
        DisconnectDevices();
        if (haveGate)
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// For tests: how a log file is made. They swap it for one that fails.
    /// </summary>
    internal Func<string, IReadOnlyList<ILogParameter>, CsvLogWriter> CreateLogFile { get; set; } =
        (path, parameters) => new CsvLogWriter(path, parameters);

    /// <summary>
    /// Does one command. Only RunAsync calls this, while it holds _gate.
    /// </summary>
    private async Task RunCommandAsync(Command command)
    {
        // While reading, only these commands make sense. The page disables the others, but
        // a second tab might not have caught up yet.
        string[] allowedWhileReading = ["stop", "setLogging", "saveSettings", "openLogFolder", "quit"];
        if (_stopReading is not null && !allowedWhileReading.Contains(command.Type))
        {
            SendError("Still reading", "Click Stop first.");
            return;
        }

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
                DisconnectEcu();
                _status = "Disconnected.";
                break;
            case "connectDevice":
                await ConnectDeviceAsync(command.Device, command.Port);
                break;
            case "disconnectDevices":
                DisconnectDevices();
                _status = "Devices disconnected.";
                break;
            case "select":
                if (command.On)
                {
                    _selected.Add(command.Key ?? "");
                }
                else
                {
                    _selected.Remove(command.Key ?? "");
                }
                break;
            case "start":
                Start();
                break;
            case "stop":
                _stopReading?.Cancel(); // ReadAsync tidies up and sends the state once the reader has stopped
                break;
            case "setLogging":
                SetLogging(command.On);
                break;
            case "saveSettings":
                SaveSettings(command.Settings);
                break;
            case "openLogFolder":
                OpenLogFolder();
                break;
            case "quit":
                QuitRequested?.Invoke();
                break;
            default:
                SendError("Unknown command", $"SsmLogger doesn't know the command \"{command.Type}\".");
                break;
        }
    }

    private void RefreshCables()
    {
        _ports = SerialEcuConnection.GetPortNames();

        var cables = new List<Cable>();
        foreach (string portName in _ports)
        {
            cables.Add(new Cable(portName, () => new SerialEcuConnection(portName, PacketLogger<SerialEcuConnection>())));
        }

        foreach (PassThruDevice device in J2534EcuConnection.FindDevices())
        {
            cables.Add(new Cable($"J2534: {device.Name}", () => new J2534EcuConnection(device.LibraryPath, PacketLogger<J2534EcuConnection>())));
        }

        if (_settings.ShowSimulator)
        {
            cables.Add(new Cable("Simulator (no car needed)", () => new SimulatedEcuConnection()));
        }

        _cables = cables;
    }

    /// <summary>
    /// A logger for a cable connection to write every packet to, or null when the
    /// LogRawPackets setting is off. Asked for when connecting, so a change counts from the next Connect.
    /// </summary>
    private ILogger? PacketLogger<T>()
    {
        if (!_settings.LogRawPackets)
        {
            return null;
        }

        return _loggerFactory.CreateLogger<T>();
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
                "SsmLogger needs logger.json, which lists every parameter the ECU can log. " +
                "Make it with the LoggerXmlToJson tool and put it in one of these folders " +
                "(Settings changes the list):\n\n" + string.Join("\n", _settings.DefinitionFolders));
            return;
        }

        DisconnectEcu();
        _busy = true;
        _status = $"Connecting to {cable.Name}...";
        _logger.LogInformation("Connecting to {Cable}, with parameters from {DefinitionsPath}", cable.Name, definitionsPath);
        SendState();

        // Opening the port and talking to the ECU are slow, so they run on the thread pool.
        try
        {
            IEcuConnection ecu = await Task.Run(cable.Open);
            _ecu = ecu;

            EcuInfo ecuInfo = await Task.Run(ecu.ReadEcuInfo);
            _ecuParameters = await Task.Run(() => ParameterDatabase.Load(definitionsPath, ecuInfo));

            _ecuDescription = $"ROM ID: {ecuInfo.RomId}";
            _status = $"Connected. {_ecuParameters.Count} parameters available. Tick the ones you want.";
            _logger.LogInformation("Connected to ROM ID {RomId}. {Count} parameters available.", ecuInfo.RomId, _ecuParameters.Count);
        }
        catch (Exception ex)
        {
            DisconnectEcu();
            _status = "Not connected.";
            SendError("Could not connect", ex.Message, ex);
        }
        finally
        {
            _busy = false;
        }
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
            ConnectedDevice connected = await Task.Run(() => CreateAndConnect(deviceType, portName));

            _devices.Add(connected);
            _status = $"{deviceType.Name} connected on {portName}. Its {connected.Parameters.Count} values are in the parameter list.";
            _logger.LogInformation("Device {Device} connected on {Port}", deviceType.Name, portName);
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

    private void DisconnectEcu()
    {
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
    }

    private void DisconnectDevices()
    {
        foreach (ConnectedDevice connected in _devices)
        {
            try
            {
                connected.Device.Dispose();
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

    private void Start()
    {
        List<ILogParameter> parameters = AvailableParameters()
            .Where(available => _selected.Contains(available.Key))
            .Select(available => available.Parameter)
            .ToList();
        if (parameters.Count == 0)
        {
            SendError("Nothing selected", "Tick at least one parameter.");
            return;
        }

        _shownParameters = parameters;
        _rowCount = 0;
        _status = "Showing live values. Tick \"Log to CSV file\" to save them.";
        if (_logWanted)
        {
            StartLogFile();
        }

        // Only now is SsmLogger reading, so if anything above failed, it isn't left stuck "reading".
        _stopReading = new CancellationTokenSource();

        // Send the new list of rows before the reader starts, so the page never shows the first
        // values under the names from the last time.
        SendState();
        // The reader keeps this value until it stops, even if the setting changes meanwhile.
        _readingWithFastPolling = _settings.FastPolling;
        _logger.LogInformation("Started reading {Count} parameters (fast polling {FastPolling})", parameters.Count, _readingWithFastPolling ? "on" : "off");
        _reading = ReadAsync(_ecu, parameters, _readingWithFastPolling, _stopReading.Token);
    }

    /// <summary>
    /// Reads until stopped, then tidies up. Runs alongside the commands, not inside one.
    /// </summary>
    private async Task ReadAsync(IEcuConnection? ecu, List<ILogParameter> parameters, bool fastPolling, CancellationToken cancellationToken)
    {
        Exception? failure = null;
        try
        {
            ILogger readerLogger = _loggerFactory.CreateLogger(typeof(LiveDataReader));
            await LiveDataReader.RunAsync(ecu, parameters, fastPolling, new RowReporter(this), cancellationToken, readerLogger); // reads on the thread pool
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        await _gate.WaitAsync();
        try
        {
            // Not reading any more, first of all, so nothing below can leave SsmLogger stuck "reading".
            _stopReading?.Dispose();
            _stopReading = null;

            _status = "Stopped.";
            _logger.LogInformation("Stopped reading after {Rows} rows", _rowCount);
            StopLogFile(); // if we were logging, this changes the status to say where the file is

            if (failure is not null)
            {
                SendError("Stopped reading", failure.Message, failure);
            }

            SendState();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Called on the reader's thread for every row it makes.
    /// </summary>
    private void ShowRow(LogRow row)
    {
        var values = new string[_shownParameters.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = _shownParameters[i].FormatValue(row.Values[i]);
        }

        IOException? writeError = null;
        string failedPath = "";
        lock (_logLock)
        {
            if (_logFile is not null)
            {
                try
                {
                    _logFile.Write(row);
                    _loggedRowCount++;
                }
                catch (IOException ex)
                {
                    // The disk is full, or the USB drive was pulled out. Stop logging, but
                    // keep the live values coming.
                    writeError = ex;
                    failedPath = _logFilePath;
                    CloseLogFile();
                }
            }
        }

        if (writeError is not null)
        {
            _ = LoggingFailedAsync(failedPath, writeError);
        }

        _rowCount++;
        Post(new RowMessage(values, _rowCount / Math.Max(row.Elapsed.TotalSeconds, 0.001)));
    }

    /// <summary>
    /// Untick "Log to CSV file" and tell the user, after a failed write. This runs alongside
    /// the reader, which mustn't wait for the gate, so the reader doesn't await it.
    /// </summary>
    private async Task LoggingFailedAsync(string failedPath, IOException error)
    {
        await _gate.WaitAsync();
        try
        {
            // While this waited for the gate, a command may have started a new log file (another
            // tab ticking "Log to CSV file", say). Then logging is on again, so leave it ticked.
            bool loggingAgain;
            lock (_logLock)
            {
                loggingAgain = _logFile is not null;
            }

            if (!loggingAgain)
            {
                _logWanted = false;
                _status = $"Logging stopped: couldn't write to {failedPath}";
            }

            SendError("Logging stopped", $"Couldn't write to {failedPath}.\n\n{error.Message}\n\nLive values carry on.", error);
            SendState();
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
            return; // Start looks at _logWanted
        }

        if (on)
        {
            StartLogFile();
        }
        else
        {
            StopLogFile();
        }
    }

    /// <summary>
    /// Starts saving rows to a new CSV file.
    /// </summary>
    private void StartLogFile()
    {
        lock (_logLock)
        {
            if (_logFile is not null)
            {
                return; // already logging (another tab ticked the box too)
            }
        }

        string logFolder = AppSettings.ExpandPath(_settings.LogFolder);
        try
        {
            Directory.CreateDirectory(logFolder);
            string path = Path.Combine(logFolder, $"ssmlog-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.csv");
            CsvLogWriter logFile = CreateLogFile(path, _shownParameters);
            lock (_logLock)
            {
                _logFile = logFile;
                _logFilePath = path;
                _loggedRowCount = 0;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A log folder that can't be made, like one on a drive that isn't there. Live values carry on.
            _logWanted = false;
            SendError("Couldn't start a log file", $"{ex.Message}\n\nSettings changes where log files go.", ex);
            return;
        }

        _status = $"Logging to {_logFilePath}";
        _logger.LogInformation("Logging to {Path}", _logFilePath);
    }

    /// <summary>
    /// Stops saving rows and closes the CSV file. Live values keep updating.
    /// </summary>
    private void StopLogFile()
    {
        bool closed;
        lock (_logLock)
        {
            if (_logFile is null)
            {
                return;
            }

            closed = CloseLogFile();
        }

        if (closed)
        {
            _status = $"Saved {_loggedRowCount} rows to {_logFilePath}";
            _logger.LogInformation("Saved {Rows} rows to {Path}", _loggedRowCount, _logFilePath);
        }
        else
        {
            _status = $"Couldn't finish writing {_logFilePath}. It may be missing its last rows.";
            _logger.LogError("Couldn't finish writing {Path}", _logFilePath);
        }
    }

    /// <summary>
    /// Closes the log file, even if the last write to it fails. Returns false if that happened.
    /// Call it inside _logLock.
    /// </summary>
    private bool CloseLogFile()
    {
        try
        {
            _logFile?.Dispose();
            return true;
        }
        catch (IOException ex)
        {
            // The caller tells the user. This keeps the reason, for the application log.
            _logger.LogWarning(ex, "Couldn't close {Path}", _logFilePath);
            return false;
        }
        finally
        {
            _logFile = null;
        }
    }

    private void SaveSettings(AppSettings? settings)
    {
        if (settings is null || string.IsNullOrWhiteSpace(settings.LogFolder))
        {
            SendError("No log folder", "Pick a folder to save log files in.");
            return;
        }

        // The page only sends what the Settings window shows. Keep the rest as settings.json has
        // it now, so a hand edit made while SsmLogger is running isn't overwritten.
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

        // The log folder and logger.json folders are used from now on. Plugins are only
        // loaded at startup, so new plugin folders count from the next start. Fast polling is
        // picked when reading starts, so compare with the value the reader is using: that's
        // still right if the user saves several times while reading.
        bool pluginFoldersChanged = !settings.PluginFolders.SequenceEqual(_settings.PluginFolders);
        bool fastPollingChangedWhileReading = _stopReading is not null && settings.FastPolling != _readingWithFastPolling;
        _settings = settings;

        // showSimulator may have changed in the file. Rescanning is harmless even while
        // connected or reading: it only rebuilds the Cable list, not the connection in use.
        RefreshCables();

        _status = "Settings saved.";
        if (pluginFoldersChanged)
        {
            _status += " The new plugin folders are used from the next time SsmLogger starts.";
        }

        if (fastPollingChangedWhileReading)
        {
            _status += " Fast polling changes from the next time you start reading.";
        }
    }

    /// <summary>
    /// showSimulator and logRawPackets aren't in the Settings window: they're edited by hand in
    /// settings.json. Copies them from the file as it is now into <paramref name="settings"/>,
    /// so an edit made while SsmLogger is running counts without a restart.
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
    /// Everything that can be ticked: the ECU's parameters, then each connected device's.
    /// A key stays the same when the ECU or device is connected again, so ticks are kept.
    /// </summary>
    private IEnumerable<(string Key, ILogParameter Parameter, string Source)> AvailableParameters()
    {
        foreach (Parameter parameter in _ecuParameters)
        {
            yield return ($"ecu/{parameter.Id}/{parameter.Units}", parameter, "ECU");
        }

        foreach (ConnectedDevice connected in _devices)
        {
            foreach (DeviceParameter parameter in connected.Parameters)
            {
                yield return ($"device/{connected.Device.Name}/{connected.PortName}/{parameter.Info.Id}", parameter, connected.Device.Name);
            }
        }
    }

    private StateMessage BuildState()
    {
        List<ParameterInfo> parameters = AvailableParameters()
            .Select(a => new ParameterInfo(a.Key, a.Parameter.Name, a.Parameter.Units, a.Source, _selected.Contains(a.Key)))
            .ToList();

        // The last values read stay on screen after Stop, until the next Start.
        List<ParameterInfo> shown = _shownParameters.Select(p => new ParameterInfo("", p.Name, p.Units, "", true)).ToList();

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
            Notices: _notices);
    }

    private void SendState() => Post(BuildState());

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
    /// One entry in the Cable list: a name to show, and how to connect through it.
    /// </summary>
    private sealed record Cable(string Name, Func<IEcuConnection> Open);

    /// <summary>
    /// An external device that's connected, the port it's on, and the values it supplies.
    /// </summary>
    internal sealed record ConnectedDevice(IExternalDataSource Device, string PortName, List<DeviceParameter> Parameters);

    /// <summary>
    /// Hands each row straight to ShowRow on the reader's thread. (Progress&lt;T&gt; would post
    /// it to the thread pool, and rows could arrive out of order.)
    /// </summary>
    private sealed class RowReporter(LoggerSession session) : IProgress<LogRow>
    {
        public void Report(LogRow value) => session.ShowRow(value);
    }
}
