using System.Diagnostics;
using System.Text.Json;
using J2534;
using SsmLogger.Core;
using SsmLogger.PluginApi;

namespace SsmLogger.App;

/// <summary>
/// Pick a cable, connect, tick some parameters, and watch the values live.
/// Tick "Log to CSV file" at any time to save them, and untick it to stop saving.
/// </summary>
/// <remarks>
/// Anything slow (opening the port, talking to the ECU, reading logger.json) runs on a
/// background thread with Task.Run and is awaited, so the window never freezes.
/// Code after an await is back on the UI thread, so it can update controls.
///
/// The CSV file is written in ShowRow, which always runs on the UI thread. So the
/// checkbox and the file are only ever touched by one thread, and there's nothing to lock.
///
/// External devices (wideband O2 and so on) come from plugins in the plugin folders. They
/// connect separately from the ECU, and their values join the parameter list next to the ECU's.
/// </remarks>
public partial class MainForm : Form
{
    // Where logger.json, plugins and log files are. Kept in .ssmlogger\settings.json in the home folder.
    private AppSettings _settings = new();
    private string? _settingsProblem;               // why settings.json couldn't be read, if it couldn't

    private IEcuConnection? _ecu;                   // null until connected
    private List<Parameter> _ecuParameters = [];    // what the connected ECU can log
    private readonly List<ConnectedDevice> _devices = [];
    private CancellationTokenSource? _stopReading;  // null unless reading live values
    private List<ILogParameter> _shownParameters = [];
    private int _rowCount;
    private bool _closeWhenReadingStops;

    private CsvLogWriter? _logFile;                 // null unless logging to a file
    private string _logFilePath = "";
    private int _loggedRowCount;

    public MainForm()
    {
        InitializeComponent();

        try
        {
            _settings = AppSettings.Load(AppSettings.SettingsPath);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _settingsProblem = ex.Message; // shown once the window is up; the defaults are used meanwhile
        }

        RefreshCableList();
        UpdateButtons();
    }

    private async void MainForm_Shown(object sender, EventArgs e)
    {
        if (_settingsProblem is not null)
        {
            MessageBox.Show(this,
                $"Couldn't read {AppSettings.SettingsPath}, so SsmLogger is using the default settings.\n\n{_settingsProblem}",
                "Settings problem", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Loading plugins runs their constructors, so do it off the UI thread.
        List<string> pluginFolders = _settings.PluginFolders.Select(AppSettings.ExpandPath).ToList();
        PluginScan scan = await Task.Run(() => PluginLoader.Load(pluginFolders));

        deviceComboBox.Items.AddRange(scan.DeviceTypes.ToArray());
        if (deviceComboBox.Items.Count > 0)
        {
            deviceComboBox.SelectedIndex = 0;
        }
        else
        {
            devicesLabel.Text = "No device plugins installed";
        }

        UpdateButtons();

        if (scan.Problems.Count > 0)
        {
            MessageBox.Show(this,
                "Some device plugins couldn't be loaded:\n\n" + string.Join("\n\n", scan.Problems),
                "Plugin problems", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void refreshButton_Click(object sender, EventArgs e) => RefreshCableList();

    private async void connectButton_Click(object sender, EventArgs e)
    {
        string? definitionsPath = _settings.FindDefinitionsFile();
        if (definitionsPath is null)
        {
            MessageBox.Show(this,
                "SsmLogger needs logger.json, which lists every parameter the ECU can log. " +
                "Make it with the LoggerXmlToJson tool and put it in one of these folders " +
                "(Settings changes the list):\n\n" + string.Join("\n", _settings.DefinitionFolders),
                "logger.json not found", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var cable = (CableChoice)cableComboBox.SelectedItem!;

        Disconnect();
        UpdateButtons();
        connectButton.Enabled = false;
        statusLabel.Text = $"Connecting to {cable.Name}...";

        try
        {
            IEcuConnection ecu = await Task.Run(cable.Open);
            _ecu = ecu;

            EcuInfo ecuInfo = await Task.Run(() => ecu.ReadEcuInfo());
            _ecuParameters = await Task.Run(() => ParameterDatabase.Load(definitionsPath, ecuInfo));

            RefreshParameterList();
            ecuLabel.Text = $"ROM ID: {ecuInfo.RomId}";
            statusLabel.Text = $"Connected. {_ecuParameters.Count} parameters available. Tick the ones you want.";
        }
        catch (Exception ex)
        {
            Disconnect();
            statusLabel.Text = "Not connected.";
            MessageBox.Show(this, ex.Message, "Could not connect", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        UpdateButtons();
    }

    private async void connectDeviceButton_Click(object sender, EventArgs e)
    {
        var deviceType = (DeviceType)deviceComboBox.SelectedItem!;
        var portName = (string)devicePortComboBox.SelectedItem!;

        connectDeviceButton.Enabled = false;
        statusLabel.Text = $"Connecting to {deviceType.Name} on {portName}...";

        IExternalDataSource device = deviceType.Create();
        try
        {
            // Connect and Parameters are the plugin's code, which may be slow, so keep them off the UI thread.
            List<DeviceParameter> parameters = await Task.Run(() =>
            {
                device.Connect(portName);
                return device.Parameters.Select(info => new DeviceParameter(device, info)).ToList();
            });

            _devices.Add(new ConnectedDevice(device, portName, parameters));
            RefreshParameterList();
            ShowConnectedDevices();
            statusLabel.Text = $"{deviceType.Name} connected on {portName}. Its {parameters.Count} values are in the parameter list.";
        }
        catch (Exception ex)
        {
            device.Dispose();
            statusLabel.Text = $"Couldn't connect to {deviceType.Name}.";
            MessageBox.Show(this, ex.Message, "Could not connect device", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        UpdateButtons();
    }

    private void disconnectDevicesButton_Click(object sender, EventArgs e)
    {
        DisconnectDevices();
        statusLabel.Text = "Devices disconnected.";
        UpdateButtons();
    }

    private async void startButton_Click(object sender, EventArgs e)
    {
        List<ILogParameter> parameters = parameterList.CheckedItems.Cast<ILogParameter>().ToList();
        if (parameters.Count == 0)
        {
            MessageBox.Show(this, "Tick at least one parameter.", "Nothing selected");
            return;
        }

        ShowParametersInGrid(parameters);
        _rowCount = 0;
        _stopReading = new CancellationTokenSource();
        UpdateButtons();

        statusLabel.Text = "Showing live values. Tick \"Log to CSV file\" to save them.";
        if (logToFileCheckBox.Checked)
        {
            StartLogFile();
        }

        // Progress remembers that it was created on the UI thread, and always calls ShowRow there.
        var progress = new Progress<LogRow>(ShowRow);

        try
        {
            await LiveDataReader.RunAsync(_ecu, parameters, progress, _stopReading.Token);
        }
        catch (Exception ex)
        {
            if (!_closeWhenReadingStops)
            {
                MessageBox.Show(this, ex.Message, "Stopped reading from the ECU", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            statusLabel.Text = "Stopped.";
            StopLogFile(); // if we were logging, this changes the status to say where the file is
            _stopReading.Dispose();
            _stopReading = null;
            UpdateButtons();
        }

        if (_closeWhenReadingStops)
        {
            Close();
        }
    }

    private void stopButton_Click(object sender, EventArgs e) => _stopReading?.Cancel();

    private void logToFileCheckBox_CheckedChanged(object sender, EventArgs e)
    {
        // When we're not reading, there's nothing to do yet: Start looks at the checkbox.
        if (_stopReading is null)
        {
            return;
        }

        if (logToFileCheckBox.Checked)
        {
            StartLogFile();
        }
        else
        {
            StopLogFile();
        }
    }

    private void openLogFolderButton_Click(object sender, EventArgs e)
    {
        string logFolder = AppSettings.ExpandPath(_settings.LogFolder);
        try
        {
            Directory.CreateDirectory(logFolder);
            Process.Start(new ProcessStartInfo { FileName = logFolder, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Couldn't open the log folder", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void settingsButton_Click(object sender, EventArgs e)
    {
        using var form = new SettingsForm(_settings);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        AppSettings settings = form.Settings;
        try
        {
            settings.Save(AppSettings.SettingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Couldn't save the settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        // The log folder and logger.json folders are used from now on. Plugins are only
        // loaded at startup, so new plugin folders count from the next start.
        _settings = settings;
        statusLabel.Text = $"Settings saved to {AppSettings.SettingsPath}";
    }

    private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (_stopReading is not null)
        {
            // Stop reading first, so the log file (if any) is closed properly.
            // startButton_Click calls Close() again once reading has stopped.
            e.Cancel = true;
            _closeWhenReadingStops = true;
            _stopReading.Cancel();
            return;
        }

        Disconnect();
        DisconnectDevices();
    }

    /// <summary>
    /// Called on the UI thread for every row the reader makes.
    /// </summary>
    private void ShowRow(LogRow row)
    {
        for (int i = 0; i < _shownParameters.Count; i++)
        {
            liveGrid.Rows[i].Cells[valueColumn.Index].Value = _shownParameters[i].FormatValue(row.Values[i]);
        }

        if (_logFile is not null)
        {
            _logFile.Write(row);
            _loggedRowCount++;
        }

        _rowCount++;
        double rowsPerSecond = _rowCount / Math.Max(row.Elapsed.TotalSeconds, 0.001);
        rateLabel.Text = $"{rowsPerSecond:0.0} rows per second";
    }

    /// <summary>
    /// Starts saving rows to a new CSV file.
    /// </summary>
    private void StartLogFile()
    {
        string logFolder = AppSettings.ExpandPath(_settings.LogFolder);
        try
        {
            Directory.CreateDirectory(logFolder);
            _logFilePath = Path.Combine(logFolder, $"ssmlog-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.csv");
            _logFile = new CsvLogWriter(_logFilePath, _shownParameters);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A log folder that can't be made, like one on a drive that isn't there. Live values carry on.
            logToFileCheckBox.Checked = false;
            MessageBox.Show(this, $"{ex.Message}\n\nSettings changes where log files go.", "Couldn't start a log file",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _loggedRowCount = 0;
        statusLabel.Text = $"Logging to {_logFilePath}";
    }

    /// <summary>
    /// Stops saving rows and closes the CSV file. Live values keep updating.
    /// </summary>
    private void StopLogFile()
    {
        if (_logFile is null)
        {
            return;
        }

        _logFile.Dispose();
        _logFile = null;
        statusLabel.Text = $"Saved {_loggedRowCount} rows to {_logFilePath}";
    }

    private void ShowParametersInGrid(List<ILogParameter> parameters)
    {
        _shownParameters = parameters;
        liveGrid.Rows.Clear();
        foreach (ILogParameter parameter in parameters)
        {
            liveGrid.Rows.Add(parameter.Name, "", parameter.Units);
        }

        // The grid highlights the first row by default, which looks like it means something.
        liveGrid.ClearSelection();
    }

    /// <summary>
    /// Fills the parameter list: the ECU's parameters, then each connected device's.
    /// Anything that was ticked and is still there stays ticked.
    /// </summary>
    private void RefreshParameterList()
    {
        var ticked = parameterList.CheckedItems.Cast<ILogParameter>().ToHashSet();

        parameterList.Items.Clear();
        IEnumerable<ILogParameter> all = _ecuParameters.Concat<ILogParameter>(_devices.SelectMany(d => d.Parameters));
        foreach (ILogParameter parameter in all)
        {
            parameterList.Items.Add(parameter, ticked.Contains(parameter));
        }
    }

    private void RefreshCableList()
    {
        cableComboBox.Items.Clear();
        devicePortComboBox.Items.Clear();

        foreach (string portName in SerialEcuConnection.GetPortNames())
        {
            cableComboBox.Items.Add(new CableChoice(portName, () => new SerialEcuConnection(portName)));
            devicePortComboBox.Items.Add(portName);
        }

        foreach (PassThruDevice device in J2534EcuConnection.FindDevices())
        {
            cableComboBox.Items.Add(new CableChoice($"J2534: {device.Name}", () => new J2534EcuConnection(device.LibraryPath)));
        }

        cableComboBox.Items.Add(new CableChoice("Simulator (no car needed)", () => new SimulatedEcuConnection()));
        cableComboBox.SelectedIndex = 0;

        if (devicePortComboBox.Items.Count > 0)
        {
            devicePortComboBox.SelectedIndex = 0;
        }

        UpdateButtons();
    }

    private void Disconnect()
    {
        _ecu?.Dispose();
        _ecu = null;
        _ecuParameters = [];
        RefreshParameterList();
        ecuLabel.Text = "Not connected";
    }

    private void DisconnectDevices()
    {
        foreach (ConnectedDevice connected in _devices)
        {
            connected.Device.Dispose();
        }

        _devices.Clear();
        RefreshParameterList();
        ShowConnectedDevices();
    }

    private void ShowConnectedDevices()
    {
        devicesLabel.Text = _devices.Count == 0
            ? "No devices connected"
            : "Connected: " + string.Join(", ", _devices.Select(d => $"{d.Device.Name} on {d.PortName}"));
    }

    private void UpdateButtons()
    {
        bool connected = _ecu is not null || _devices.Count > 0;
        bool reading = _stopReading is not null;
        bool havePlugins = deviceComboBox.Items.Count > 0;

        cableComboBox.Enabled = !reading;
        refreshButton.Enabled = !reading;
        connectButton.Enabled = !reading;
        deviceComboBox.Enabled = havePlugins && !reading;
        devicePortComboBox.Enabled = havePlugins && !reading;
        connectDeviceButton.Enabled = havePlugins && devicePortComboBox.Items.Count > 0 && !reading;
        disconnectDevicesButton.Enabled = _devices.Count > 0 && !reading;
        parameterList.Enabled = connected && !reading;
        startButton.Enabled = connected && !reading;
        stopButton.Enabled = reading;
    }

    /// <summary>
    /// One entry in the Cable list: a name to show, and how to connect through it.
    /// </summary>
    private sealed record CableChoice(string Name, Func<IEcuConnection> Open)
    {
        // The combo box calls ToString to decide what text to show.
        public override string ToString() => Name;
    }

    /// <summary>
    /// An external device that's connected, the port it's on, and the values it supplies.
    /// </summary>
    private sealed record ConnectedDevice(IExternalDataSource Device, string PortName, List<DeviceParameter> Parameters);
}
