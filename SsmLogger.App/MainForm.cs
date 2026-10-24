using System.Diagnostics;
using J2534;
using SsmLogger.Core;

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
/// </remarks>
public partial class MainForm : Form
{
    private static readonly string LogFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SsmLogger");

    // The parameter definitions. They don't ship with the app, so the user puts the file here.
    private static readonly string DefinitionsPath = Path.Combine(LogFolder, "logger.json");

    private IEcuConnection? _ecu;                   // null until connected
    private CancellationTokenSource? _stopReading;  // null unless reading live values
    private List<Parameter> _shownParameters = [];
    private int _rowCount;
    private bool _closeWhenReadingStops;

    private CsvLogWriter? _logFile;                 // null unless logging to a file
    private string _logFilePath = "";
    private int _loggedRowCount;

    public MainForm()
    {
        InitializeComponent();
        RefreshCableList();
        UpdateButtons();
    }

    private void refreshButton_Click(object sender, EventArgs e) => RefreshCableList();

    private async void connectButton_Click(object sender, EventArgs e)
    {
        if (!File.Exists(DefinitionsPath))
        {
            MessageBox.Show(this,
                "SsmLogger needs logger.json, which lists every parameter the ECU can log. " +
                $"Make it with the LoggerXmlToJson tool and put it here:\n\n{DefinitionsPath}\n\n" +
                "\"Open log folder\" opens that folder.",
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
            List<Parameter> parameters = await Task.Run(() => ParameterDatabase.Load(DefinitionsPath, ecuInfo));

            parameterList.Items.AddRange(parameters.ToArray());
            ecuLabel.Text = $"ROM ID: {ecuInfo.RomId}";
            statusLabel.Text = $"Connected. {parameters.Count} parameters available. Tick the ones you want.";
        }
        catch (Exception ex)
        {
            Disconnect();
            statusLabel.Text = "Not connected.";
            MessageBox.Show(this, ex.Message, "Could not connect", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        UpdateButtons();
    }

    private async void startButton_Click(object sender, EventArgs e)
    {
        List<Parameter> parameters = parameterList.CheckedItems.Cast<Parameter>().ToList();
        if (_ecu is null || parameters.Count == 0)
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
        Directory.CreateDirectory(LogFolder);
        Process.Start(new ProcessStartInfo { FileName = LogFolder, UseShellExecute = true });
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
    }

    /// <summary>
    /// Called on the UI thread for every row the reader gets from the ECU.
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
        Directory.CreateDirectory(LogFolder);
        _logFilePath = Path.Combine(LogFolder, $"ssmlog-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.csv");
        _logFile = new CsvLogWriter(_logFilePath, _shownParameters);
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

    private void ShowParametersInGrid(List<Parameter> parameters)
    {
        _shownParameters = parameters;
        liveGrid.Rows.Clear();
        foreach (Parameter parameter in parameters)
        {
            liveGrid.Rows.Add(parameter.Name, "", parameter.Units);
        }

        // The grid highlights the first row by default, which looks like it means something.
        liveGrid.ClearSelection();
    }

    private void RefreshCableList()
    {
        cableComboBox.Items.Clear();

        foreach (string portName in SerialEcuConnection.GetPortNames())
        {
            cableComboBox.Items.Add(new CableChoice(portName, () => new SerialEcuConnection(portName)));
        }

        foreach (PassThruDevice device in J2534EcuConnection.FindDevices())
        {
            cableComboBox.Items.Add(new CableChoice($"J2534: {device.Name}", () => new J2534EcuConnection(device.LibraryPath)));
        }

        cableComboBox.Items.Add(new CableChoice("Simulator (no car needed)", () => new SimulatedEcuConnection()));
        cableComboBox.SelectedIndex = 0;
    }

    private void Disconnect()
    {
        _ecu?.Dispose();
        _ecu = null;
        parameterList.Items.Clear();
        ecuLabel.Text = "Not connected";
    }

    private void UpdateButtons()
    {
        bool connected = _ecu is not null;
        bool reading = _stopReading is not null;

        cableComboBox.Enabled = !reading;
        refreshButton.Enabled = !reading;
        connectButton.Enabled = !reading;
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
}
