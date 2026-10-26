using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using SsmLogger.Core;
using SsmLogger.PluginApi;

namespace SsmLogger.Tests;

/// <summary>
/// Drives LoggerSession the way the web page does, with the simulator as the ECU.
/// </summary>
public sealed class LoggerSessionTests : IDisposable
{
    private const string Simulator = "Simulator (no car needed)";

    // Each test gets a folder of its own, standing in for .ssmlogger, with the made-up logger.json in it.
    private readonly string _folder = Directory.CreateTempSubdirectory("SsmLoggerSession").FullName;
    private readonly ConcurrentQueue<UiMessage> _messages = new();

    public LoggerSessionTests()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.json"), Path.Combine(_folder, "logger.json"));
        new AppSettings
        {
            LogFolder = Path.Combine(_folder, "logs"),
            DefinitionFolders = [_folder],
            PluginFolders = [Path.Combine(_folder, "plugins")],
            ShowSimulator = true, // the tests use it, and it's off by default in a Release build
        }.Save(SettingsPath);
    }

    private string SettingsPath => Path.Combine(_folder, "settings.json");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // A loaded plugin DLL stays locked until the test run ends. Windows clears out temp folders eventually.
        }
    }

    [Fact]
    public async Task Connect_ToTheSimulator_ListsItsParameters()
    {
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("connect", Cable: Simulator));

        StateMessage state = LastState();
        Assert.Equal("ROM ID: 2F12785206", state.Ecu);
        Assert.Contains(state.Parameters, p => p.Name == "Test Speed" && p.Source == "ECU");
        Assert.False(state.Busy);
    }

    [Fact]
    public async Task Connect_WithoutLoggerJson_SaysWhereToPutIt()
    {
        File.Delete(Path.Combine(_folder, "logger.json"));
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("connect", Cable: Simulator));

        ErrorMessage error = Assert.Single(_messages.OfType<ErrorMessage>());
        Assert.Equal("logger.json not found", error.Title);
        Assert.Contains(_folder, error.Text);
        Assert.Null(LastState().Ecu);
    }

    [Fact]
    public async Task Start_WithNothingTicked_SaysSo()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("start"));

        Assert.Equal("Nothing selected", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
        Assert.False(LastState().Reading);
    }

    [Fact]
    public async Task StartAndStop_SendsRows_AndKeepsTheLastValuesOnScreen()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        string key = LastState().Parameters.First(p => p.Name == "Test Speed").Key;
        await session.RunAsync(new Command("select", Key: key, On: true));

        await session.RunAsync(new Command("start"));
        RowMessage row = await WaitForAsync<RowMessage>(_ => true);
        await session.RunAsync(new Command("stop"));
        await WaitForAsync<StateMessage>(state => !state.Reading);

        Assert.Single(row.Values);
        StateMessage stopped = LastState();
        Assert.Equal("Test Speed", Assert.Single(stopped.Shown).Name);
        Assert.True(Assert.Single(stopped.Parameters, p => p.Key == key).Selected);
    }

    [Fact]
    public async Task Logging_WritesACsvFileInTheLogFolder()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("select", Key: LastState().Parameters[0].Key, On: true));
        await session.RunAsync(new Command("setLogging", On: true));

        await session.RunAsync(new Command("start"));
        await WaitForAsync<RowMessage>(_ => true);
        await session.RunAsync(new Command("stop"));
        StateMessage stopped = await WaitForAsync<StateMessage>(state => !state.Reading);

        string csv = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "ssmlog-*.csv"));
        Assert.StartsWith("Saved ", stopped.Status);
        Assert.Contains(csv, stopped.Status);
        Assert.True(File.ReadAllLines(csv).Length > 1); // the header, then at least one row
    }

    [Fact]
    public async Task LoggingTurnedOnTwice_KeepsWritingTheSameFile()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("setLogging", On: true));
        await session.RunAsync(new Command("setLogging", On: true)); // a second tab, say
        await WaitForRowsAsync(3);
        await session.RunAsync(new Command("stop"));
        await WaitForAsync<StateMessage>(state => !state.Reading);

        string csv = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "ssmlog-*.csv"));
        Assert.True(File.ReadAllLines(csv).Length > 1);
    }

    [Fact]
    public async Task Dispose_WhileLogging_ClosesTheFile()
    {
        LoggerSession session = CreateSession();
        await StartReadingAsync(session);
        await session.RunAsync(new Command("setLogging", On: true));
        await WaitForRowsAsync(3);

        session.Dispose();

        // Closed and complete: it can be opened for writing, and has the rows.
        string csv = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "ssmlog-*.csv"));
        using (File.Open(csv, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        Assert.True(File.ReadAllLines(csv).Length > 1);
    }

    [Fact]
    public async Task LoggingTurnedOffWhileReading_SavesTheFile_AndReadingCarriesOn()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);
        await session.RunAsync(new Command("setLogging", On: true));
        await WaitForRowsAsync(3);

        await session.RunAsync(new Command("setLogging", On: false));

        StateMessage state = LastState();
        string csv = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "ssmlog-*.csv"));
        Assert.Equal($"Saved {File.ReadAllLines(csv).Length - 1} rows to {csv}", state.Status);
        Assert.False(state.Logging);
        Assert.True(state.Reading);
    }

    [Fact]
    public async Task Connect_WhileReading_IsRefused()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Equal("Still reading", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task ASendHandlerThatFails_DoesNotStopTheSession()
    {
        using LoggerSession session = CreateSession();
        // Added after CreateSession's handler, which records the messages. A handler that throws
        // stops the ones after it from getting that message, so this one has to come last.
        session.Send += _ => throw new InvalidOperationException("A broken page");

        await StartReadingAsync(session);
        await WaitForRowsAsync(3);
        await session.RunAsync(new Command("stop"));

        StateMessage stopped = await WaitForAsync<StateMessage>(state => !state.Reading);
        Assert.Equal("ROM ID: 2F12785206", stopped.Ecu);
        Assert.Empty(_messages.OfType<ErrorMessage>());
    }

    [Fact]
    public async Task LogFileWriteFails_StopsLogging_AndReadingCarriesOn()
    {
        using LoggerSession session = CreateSession();
        session.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsAfterThreeLines(), parameters);
        await StartReadingAsync(session);

        await session.RunAsync(new Command("setLogging", On: true));

        ErrorMessage error = await WaitForAsync<ErrorMessage>(_ => true);
        Assert.Equal("Logging stopped", error.Title);
        Assert.Contains("The disk is full", error.Text);
        StateMessage state = await WaitForAsync<StateMessage>(s => !s.Logging);
        Assert.True(state.Reading);

        int rowsSoFar = _messages.OfType<RowMessage>().Count();
        await WaitForRowsAsync(rowsSoFar + 3); // rows still arrive
    }

    [Fact]
    public async Task LogFileWriteFails_IsLoggedOnce_WithTheException()
    {
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs);
        session.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsAfterThreeLines(), parameters);
        await StartReadingAsync(session);

        await session.RunAsync(new Command("setLogging", On: true));
        await WaitForAsync<ErrorMessage>(_ => true);

        TestLoggerFactory.Entry entry = Assert.Single(logs.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.StartsWith("Logging stopped: ", entry.Message);
        Assert.IsAssignableFrom<IOException>(entry.Exception);
    }

    [Fact]
    public async Task LogFileThatCantBeClosed_SaysItMayBeMissingRows()
    {
        using LoggerSession session = CreateSession();
        session.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsWhenClosed(), parameters);
        await StartReadingAsync(session);
        await session.RunAsync(new Command("setLogging", On: true));
        await WaitForRowsAsync(3);

        await session.RunAsync(new Command("setLogging", On: false));

        Assert.StartsWith("Couldn't finish writing", LastState().Status);
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task Start_SendsTheNewRowsBeforeAnyValues()
    {
        // A slow page: it takes its time over the first "reading" state. If the reader were
        // already running, a row would arrive meanwhile, and be recorded before that state.
        // The wait gives up after half a second, which is what happens when Start gets it right.
        using var rowArrived = new ManualResetEventSlim();
        bool waitedOnce = false;
        var session = new LoggerSession(SettingsPath);
        session.Send += message =>
        {
            if (message is RowMessage)
            {
                rowArrived.Set();
            }
            else if (message is StateMessage { Reading: true } && !waitedOnce)
            {
                waitedOnce = true;
                rowArrived.Wait(TimeSpan.FromMilliseconds(500));
            }
        };
        session.Send += _messages.Enqueue; // after the slow handler, so it records what the page would see
        using (session)
        {
            await StartReadingAsync(session);
            await WaitForRowsAsync(1);
        }

        // Everything up to the first row, in the order it was sent.
        List<UiMessage> beforeFirstRow = _messages.TakeWhile(message => message is not RowMessage).ToList();
        StateMessage lastState = Assert.IsType<StateMessage>(beforeFirstRow.Last());
        Assert.True(lastState.Reading);
        Assert.Single(lastState.Shown);
    }

    [Fact]
    public async Task ConnectDevice_ThenReadOnlyItsValue()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));
        await session.RunAsync(new Command("start")); // no ECU: only the device's value
        RowMessage row = await WaitForAsync<RowMessage>(_ => true);
        await session.RunAsync(new Command("stop"));

        Assert.Equal(["Fake Device on COM9"], LastState().Devices);
        Assert.Equal(["42.5"], row.Values);
    }

    [Fact]
    public async Task DisconnectDevices_WhenOneFailsToClose_StillForgetsIt_AndConnectingAgainWorks()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "UNPLUGGED"));

        await session.RunAsync(new Command("disconnectDevices"));
        Assert.Empty(LastState().Devices);

        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        Assert.Equal(["Fake Device on COM9"], LastState().Devices);
        Assert.Empty(_messages.OfType<ErrorMessage>());
    }

    [Fact]
    public void ADeviceThatFailsToConnect_IsDisposed()
    {
        var device = new DeviceThatWontConnect();
        var deviceType = new DeviceType("Won't connect", () => device);

        Assert.Throws<IOException>(() => LoggerSession.CreateAndConnect(deviceType, "COM9"));

        Assert.True(device.Disposed); // so its port is closed, and connecting again can work
    }

    [Fact]
    public async Task SaveSettings_WritesTheFile()
    {
        using LoggerSession session = CreateSession();
        var settings = new AppSettings { LogFolder = Path.Combine(_folder, "other logs"), DefinitionFolders = [_folder], PluginFolders = [] };

        await session.RunAsync(new Command("saveSettings", Settings: settings));

        Assert.Equal(settings.LogFolder, AppSettings.Load(SettingsPath).LogFolder);
        Assert.Equal(settings.LogFolder, LastState().Settings.LogFolder);
    }

    [Fact]
    public async Task SaveSettings_ChangingFastPollingWhileReading_SaysItCountsFromTheNextStart()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(false)));

        // Still reading, so the reader hasn't sent a state of its own: the last state is the one after the save.
        Assert.Equal("Settings saved. Fast polling changes from the next time you start reading.", LastState().Status);
    }

    [Fact]
    public async Task SaveSettings_WhileReadingWithoutChangingFastPolling_JustSaysSaved()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(true)));

        Assert.Equal("Settings saved.", LastState().Status);
    }

    [Fact]
    public async Task SaveSettings_TurningFastPollingOffAndBackOnWhileReading_JustSaysSaved()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(false)));
        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(true)));

        // Back to what the reader is using, so nothing is waiting for the next start.
        Assert.Equal("Settings saved.", LastState().Status);
    }

    [Fact]
    public async Task SaveSettings_SavingAgainWhileReading_StillSaysFastPollingIsWaiting()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(false)));
        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(false)));

        Assert.Equal("Settings saved. Fast polling changes from the next time you start reading.", LastState().Status);
    }

    [Fact]
    public async Task SaveSettings_ChangingFastPollingWhileStopped_JustSaysSaved()
    {
        // Read with fast polling on, then stop: the session still remembers that last reading
        // used it, so only "not reading any more" keeps the note away.
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);
        await session.RunAsync(new Command("stop"));
        await WaitForAsync<StateMessage>(state => !state.Reading);

        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(false)));

        Assert.Equal("Settings saved.", LastState().Status);
    }

    [Fact]
    public async Task SaveSettings_WithoutALogFolder_IsRefused()
    {
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("saveSettings", Settings: new AppSettings { LogFolder = " " }));

        Assert.Equal("No log folder", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
        Assert.Equal(Path.Combine(_folder, "logs"), AppSettings.Load(SettingsPath).LogFolder);
    }

    [Fact]
    public async Task LogFolderThatCantBeUsed_SaysSo_AndReadingCarriesOn()
    {
        // A log folder inside a file can't be made, like one on a drive that isn't there.
        string file = Path.Combine(_folder, "a file");
        File.WriteAllText(file, "");
        new AppSettings { LogFolder = Path.Combine(file, "logs"), DefinitionFolders = [_folder], PluginFolders = [], ShowSimulator = true }.Save(SettingsPath);
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("setLogging", On: true));

        await StartReadingAsync(session);
        await WaitForRowsAsync(3);

        Assert.Equal("Couldn't start a log file", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
        StateMessage state = LastState();
        Assert.False(state.Logging);
        Assert.True(state.Reading);
    }

    [Fact]
    public async Task ShowSimulatorOff_LeavesTheSimulatorOutOfTheCableList()
    {
        new AppSettings { LogFolder = _folder, DefinitionFolders = [_folder], PluginFolders = [], ShowSimulator = false }.Save(SettingsPath);

        using LoggerSession session = CreateSession();
        await session.SendStateAsync();

        StateMessage state = LastState();
        Assert.DoesNotContain(Simulator, state.Cables);
        Assert.DoesNotContain("simulator", state.Status);
    }

    [Fact]
    public async Task SaveSettings_KeepsAHandEditMadeWhileRunning()
    {
        using LoggerSession session = CreateSession();
        EditSettingsFileByHand(settings => settings.LogRawPackets = true);

        // Like the page: only what the Settings window shows, so logRawPackets is left at its default.
        var fromThePage = new AppSettings { LogFolder = _folder, DefinitionFolders = [_folder], PluginFolders = [] };
        await session.RunAsync(new Command("saveSettings", Settings: fromThePage));

        Assert.True(AppSettings.Load(SettingsPath).LogRawPackets);
        Assert.True(LastState().Settings.LogRawPackets);
    }

    [Fact]
    public async Task Refresh_UsesAHandEditOfShowSimulator()
    {
        using LoggerSession session = CreateSession();
        EditSettingsFileByHand(settings => settings.ShowSimulator = false);

        await session.RunAsync(new Command("refreshCables"));

        Assert.DoesNotContain(Simulator, LastState().Cables);
    }

    [Fact]
    public async Task Refresh_WithAHalfEditedFile_KeepsTheSettingsItHas()
    {
        // logRawPackets on, which isn't its default, so going back to the defaults would show.
        EditSettingsFileByHand(settings => settings.LogRawPackets = true);
        using LoggerSession session = CreateSession();
        File.WriteAllText(SettingsPath, "{ not finished");

        await session.RunAsync(new Command("refreshCables"));

        Assert.Empty(_messages.OfType<ErrorMessage>()); // not an error: the user is part way through an edit
        Assert.True(LastState().Settings.LogRawPackets);
        Assert.Contains(Simulator, LastState().Cables);
    }

    [Fact]
    public async Task SaveSettings_WithAHalfEditedFile_KeepsTheFileOnlySettings()
    {
        EditSettingsFileByHand(settings => settings.LogRawPackets = true);
        using LoggerSession session = CreateSession();
        File.WriteAllText(SettingsPath, "{ not finished");

        // Like the page: only what the Settings window shows, so logRawPackets is left at its default.
        var fromThePage = new AppSettings { LogFolder = _folder, DefinitionFolders = [_folder], PluginFolders = [] };
        await session.RunAsync(new Command("saveSettings", Settings: fromThePage));

        Assert.True(LastState().Settings.LogRawPackets);
        Assert.True(AppSettings.Load(SettingsPath).LogRawPackets);
    }

    [Fact]
    public async Task SaveSettings_ChangingPluginFolders_SaysTheyCountFromTheNextStart()
    {
        using LoggerSession session = CreateSession();
        AppSettings settings = AppSettings.Load(SettingsPath);
        settings.PluginFolders = [Path.Combine(_folder, "other plugins")];

        await session.RunAsync(new Command("saveSettings", Settings: settings));

        Assert.Equal("Settings saved. The new plugin folders are used from the next time SsmLogger starts.", LastState().Status);
    }

    [Fact]
    public async Task AnErrorTheUserCanFix_IsLoggedAsAWarning()
    {
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs);

        await session.RunAsync(new Command("start")); // nothing ticked

        TestLoggerFactory.Entry entry = Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning);
        Assert.Equal("Nothing selected: Tick at least one parameter.", entry.Message);
    }

    [Fact]
    public async Task AnErrorWithAnException_IsLoggedAsAnError_WithTheException()
    {
        // A log folder inside a file can't be made, so starting a log file fails with an IOException.
        string file = Path.Combine(_folder, "a file");
        File.WriteAllText(file, "");
        new AppSettings { LogFolder = Path.Combine(file, "logs"), DefinitionFolders = [_folder], PluginFolders = [], ShowSimulator = true }.Save(SettingsPath);
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs);
        await session.RunAsync(new Command("setLogging", On: true));

        await StartReadingAsync(session);

        TestLoggerFactory.Entry entry = Assert.Single(logs.Entries, e => e.Level == LogLevel.Error);
        Assert.StartsWith("Couldn't start a log file: ", entry.Message);
        Assert.IsAssignableFrom<IOException>(entry.Exception);
    }

    [Fact]
    public async Task ConnectingAndReading_AreLogged()
    {
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs);

        await StartReadingAsync(session);
        await session.RunAsync(new Command("stop"));
        await WaitForAsync<StateMessage>(state => !state.Reading);

        string[] messages = logs.Entries.Where(e => e.Level == LogLevel.Information).Select(e => e.Message).ToArray();
        Assert.Contains(messages, m => m.StartsWith("Connecting to Simulator (no car needed)"));
        Assert.Contains(messages, m => m.StartsWith("Connected to ROM ID "));
        Assert.Contains("Started reading 1 parameters (fast polling on)", messages);
        Assert.Contains(messages, m => m.StartsWith("Stopped reading after "));
    }

    [Fact]
    public async Task BrokenSettingsFile_IsANotice_AndTheDefaultsAreUsed()
    {
        File.WriteAllText(SettingsPath, "not json");
        using LoggerSession session = CreateSession();

        await session.SendStateAsync();

        StateMessage state = LastState();
        Assert.Contains(state.Notices, notice => notice.StartsWith($"Couldn't read {SettingsPath}"));
        Assert.Equal(new AppSettings().LogFolder, state.Settings.LogFolder);
    }

    [Fact]
    public async Task UnknownCommand_IsAnError()
    {
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("fly"));

        Assert.Equal("Unknown command", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
    }

    private LoggerSession CreateSession(TestLoggerFactory? logs = null)
    {
        var session = new LoggerSession(SettingsPath, logs);
        session.Send += _messages.Enqueue;
        return session;
    }

    private StateMessage LastState() => _messages.OfType<StateMessage>().Last();

    /// <summary>
    /// Changes settings.json the way someone with a text editor would, while the session runs.
    /// </summary>
    private void EditSettingsFileByHand(Action<AppSettings> change)
    {
        AppSettings settings = AppSettings.Load(SettingsPath);
        change(settings);
        settings.Save(SettingsPath);
    }

    /// <summary>
    /// The settings in settings.json (the constructor's, unless a test saved others), with only
    /// fast polling set. A new object each time, like the page sends.
    /// </summary>
    private AppSettings SavedSettingsWithFastPolling(bool fastPolling)
    {
        AppSettings settings = AppSettings.Load(SettingsPath);
        settings.FastPolling = fastPolling;
        return settings;
    }

    /// <summary>
    /// Connects to the simulator, ticks its first parameter, and starts reading.
    /// </summary>
    private async Task StartReadingAsync(LoggerSession session)
    {
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("select", Key: LastState().Parameters[0].Key, On: true));
        await session.RunAsync(new Command("start"));
    }

    private Task WaitForRowsAsync(int count) =>
        WaitForAsync<RowMessage>(_ => _messages.OfType<RowMessage>().Count() >= count);

    /// <summary>
    /// Waits (up to 5 seconds) until the latest message of type T matches, for messages the
    /// session sends from another thread, like rows from the reader.
    /// </summary>
    private async Task<T> WaitForAsync<T>(Func<T, bool> matches) where T : UiMessage
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < giveUp)
        {
            T? found = _messages.OfType<T>().LastOrDefault();
            if (found is not null && matches(found))
            {
                return found;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException($"No {typeof(T).Name} arrived.");
    }

    /// <summary>
    /// Stands in for a log file on a disk that fills up: the header and two rows, then an error.
    /// </summary>
    private sealed class FailsAfterThreeLines : StringWriter
    {
        private int _lines;

        public override void WriteLine(string? value)
        {
            _lines++;
            if (_lines > 3)
            {
                throw new IOException("The disk is full.");
            }

            base.WriteLine(value);
        }
    }

    /// <summary>
    /// A device plugin whose adapter doesn't answer.
    /// </summary>
    private sealed class DeviceThatWontConnect : IExternalDataSource
    {
        public bool Disposed { get; private set; }

        public string Name => "Won't connect";

        public IReadOnlyList<ExternalParameter> Parameters => [];

        public void Connect(string portName) => throw new IOException($"Nothing answered on {portName}.");

        public double? GetLatestValue(string parameterId) => null;

        public void Dispose() => Disposed = true;
    }

    /// <summary>
    /// Stands in for a log file whose last rows can't be written when it's closed (a USB drive pulled out).
    /// </summary>
    private sealed class FailsWhenClosed : StringWriter
    {
        protected override void Dispose(bool disposing)
        {
            throw new IOException("The drive has gone.");
        }
    }
}
