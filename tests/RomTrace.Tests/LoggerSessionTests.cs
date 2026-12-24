using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RomTrace.Core;
using RomTrace.Session;
using RomTrace.Settings;
using RomTrace.PluginApi;
using RomTrace.Trace;

namespace RomTrace.Tests;

/// <summary>
/// Drives LoggerSession the way the web page does, with the simulator as the ECU.
/// </summary>
public sealed class LoggerSessionTests : IDisposable
{
    private const string Simulator = "Simulator: around town";

    // Each test gets a folder of its own, standing in for .romtrace, with the made-up logger.json in it.
    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceSession").FullName;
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
    public async Task AStateThatCantBeMade_IsSaid_AndTheNextCommandStillRuns()
    {
        var finder = new BrokenAtFirstCables();
        using var session = new LoggerSession(SettingsPath, cableFinders: [finder]);
        session.Send += _messages.Enqueue;
        await session.RunAsync(new Command("refreshCables"));
        Assert.Contains(_messages, m => m is ErrorMessage);

        finder.Cables = [];
        await session.RunAsync(new Command("refreshCables")).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(LastState().Busy);
    }

    [Fact]
    public async Task AnEmptyEntryInThePluginFolders_IsSkipped()
    {
        new AppSettings { LogFolder = _folder, DefinitionFolders = [_folder], PluginFolders = [null!, ""], ShowSimulator = true }.Save(SettingsPath);

        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Equal("ROM ID: 2F12785206", LastState().Ecu);
    }

    /// <summary>
    /// Finds a cable that isn't there at all, as a finder with a mistake in it could.
    /// </summary>
    private sealed class BrokenAtFirstCables : ICableFinder
    {
        public IReadOnlyList<Cable> Cables { get; set; } = [null!];

        public IReadOnlyList<Cable> FindCables() => Cables;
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
    public async Task Connect_ToTheSimulator_TellsItWhichValueIsWhere()
    {
        // Named as the simulator expects, so it gives the pretend drive's rpm at that address.
        string loggerJson = Path.Combine(_folder, "logger.json");
        File.WriteAllText(loggerJson, File.ReadAllText(loggerJson).Replace("\"Test Speed\"", "\"Engine Speed\""));
        var ecu = new SimulatedEcuConnection(() => 27);
        using LoggerSession session = CreateSession();
        session.OpenSimulator = _ => ecu;

        await session.RunAsync(new Command("connect", Cable: Simulator));

        byte[] raw = ecu.ReadAddresses([0x104, 0x105]);
        double rpm = (raw[0] * 256 + raw[1]) / 8.0; // the made-up formula, x/8
        Assert.Equal(SimulatedDrive.AroundTown.At(27).EngineSpeed, rpm, tolerance: 0.125);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACableFromACableFinder_IsListed_AndLogsPacketsOnlyWhenAskedTo(bool logRawPackets)
    {
        AppSettings settings = AppSettings.Load(SettingsPath);
        settings.LogRawPackets = logRawPackets;
        settings.Save(SettingsPath);
        var finder = new TestCableFinder();
        using var session = new LoggerSession(SettingsPath, cableFinders: [finder]);
        session.Send += _messages.Enqueue;

        await session.RunAsync(new Command("connect", Cable: "Test cable"));

        Assert.Contains("Test cable", LastState().Cables);
        Assert.Equal("ROM ID: 2F12785206", LastState().Ecu);
        Assert.Equal(logRawPackets, finder.WasGivenPacketLogs);
    }

    [Fact]
    public async Task EachSimulatedDrive_IsACable_ThatConnectsToThatDrive()
    {
        using LoggerSession session = CreateSession();
        SimulatedDrive? opened = null;
        session.OpenSimulator = drive =>
        {
            opened = drive;
            return new SimulatedEcuConnection(() => 0, drive);
        };
        await session.RunAsync(new Command("refreshCables"));
        foreach (SimulatedDrive drive in SimulatedDrive.All)
        {
            Assert.Contains($"Simulator: {drive.Name}", LastState().Cables);
        }

        await session.RunAsync(new Command("connect", Cable: "Simulator: 4th gear pulls with knock"));

        Assert.Same(SimulatedDrive.FourthGearPullsWithKnock, opened);
    }

    [Fact]
    public async Task TheSimulatorsThatGoWrong_AreCables_ThatEachDoWhatTheyreCalled()
    {
        using LoggerSession session = CreateSession();
        SimulatedEcuConnection? connected = null;
        session.SimulatorConnected += simulator => connected = simulator;
        await session.RunAsync(new Command("refreshCables"));

        await session.RunAsync(new Command("connect", Cable: "Simulator: refuses every fifth write"));
        connected!.PutInMemory(0x200, [0]);
        Assert.Equal([1, 2, 3, 4, 4], WriteOneToFive(connected));

        await session.RunAsync(new Command("connect", Cable: "Simulator: stops answering at the tenth write"));
        connected.PutInMemory(0x200, [0]);
        Assert.Equal([1, 2, 3, 4, 5], WriteOneToFive(connected));
        WriteOneToFourAgain(connected);
        Assert.Throws<TimeoutException>(() => connected.WriteBlock(0x200, [10]));
    }

    // What the pretend ECU answers to each of five blocks.
    private static List<byte> WriteOneToFive(SimulatedEcuConnection ecu)
    {
        var answers = new List<byte>();
        for (byte value = 1; value <= 5; value++)
        {
            answers.Add(ecu.WriteBlock(0x200, [value])[0]);
        }
        return answers;
    }

    private static void WriteOneToFourAgain(SimulatedEcuConnection ecu)
    {
        for (byte value = 1; value <= 4; value++)
        {
            ecu.WriteBlock(0x200, [value]);
        }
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
    public async Task TheProfileSavedLast_IsTickedAgain_InTheNextSession()
    {
        string key;
        using (LoggerSession first = CreateSession())
        {
            await first.RunAsync(new Command("connect", Cable: Simulator));
            key = LastState().Parameters[1].Key;
            await first.RunAsync(new Command("select", Key: key, On: true));
            await first.RunAsync(new Command("saveProfile", Name: "Track day"));
        }

        using LoggerSession second = CreateSession();
        await second.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Equal([key], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        Assert.Equal("Track day", LastState().Profile);
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task UnsavedTicks_AreKept_ThroughADisconnectAndReconnect()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        string key = LastState().Parameters[1].Key;
        await session.RunAsync(new Command("select", Key: key, On: true));

        await session.RunAsync(new Command("disconnect"));
        // No ECU connected: its ticks are kept, though nothing can read them.
        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Equal([key], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task UnsavedTicks_AreNotThere_InTheNextSession()
    {
        using (LoggerSession first = CreateSession())
        {
            await first.RunAsync(new Command("connect", Cable: Simulator));
            await first.RunAsync(new Command("select", Key: LastState().Parameters[1].Key, On: true));
        }

        using LoggerSession second = CreateSession();
        await second.RunAsync(new Command("connect", Cable: Simulator));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
    }

    [Fact]
    public async Task SaveProfile_ThenLoadIt_TicksItsParameters()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);
        string first = LastState().Parameters[0].Key;
        string second = LastState().Parameters[1].Key;

        await session.RunAsync(new Command("saveProfile", Name: "Track day"));
        Assert.Equal(["Track day"], LastState().Profiles);
        Assert.Equal("Track day", LastState().Profile);

        await session.RunAsync(new Command("select", Key: second, On: true));
        await session.RunAsync(new Command("select", Key: first, On: false));
        await session.RunAsync(new Command("loadProfile", Name: "Track day"));

        StateMessage state = LastState();
        Assert.Equal([first], state.Parameters.Where(p => p.Selected).Select(p => p.Key));
        Assert.Equal("Loaded profile \"Track day\": ticked 1 of its 1 parameters.", state.Status);
        Assert.True(state.Reading);
    }

    [Fact]
    public async Task SaveProfile_WithABadName_IsRefused()
    {
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("saveProfile", Name: @"..\outside"));

        ErrorMessage error = Assert.Single(_messages.OfType<ErrorMessage>());
        Assert.Equal("Couldn't save the profile", error.Title);
        Assert.Empty(LastState().Profiles);
    }

    [Fact]
    public async Task DeleteProfile_RemovesItFromTheList()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("saveProfile", Name: "Track day"));

        await session.RunAsync(new Command("deleteProfile", Name: "Track day"));

        Assert.Empty(LastState().Profiles);
        Assert.Null(LastState().Profile);
        Assert.Equal("Deleted profile \"Track day\".", LastState().Status);
    }

    [Fact]
    public async Task Connect_WithNothingTicked_DoesNotRead()
    {
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("connect", Cable: Simulator));

        StateMessage state = LastState();
        Assert.False(state.Reading);
        Assert.StartsWith("Connected. ", state.Status);
        Assert.Empty(_messages.OfType<ErrorMessage>());
    }

    [Fact]
    public async Task Ticking_StartsReading_AndUntickingTheLastOneStops()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        string key = LastState().Parameters.First(p => p.Name == "Test Speed").Key;

        await session.RunAsync(new Command("select", Key: key, On: true));
        RowMessage row = await WaitForAsync<RowMessage>(_ => true);
        Assert.Single(row.Values);

        await session.RunAsync(new Command("select", Key: key, On: false));
        StateMessage stopped = LastState();
        Assert.False(stopped.Reading);
        Assert.Empty(stopped.Shown);
        Assert.Equal("Tick the parameters you want to see.", stopped.Status);
    }

    [Fact]
    public async Task TickingAnotherWhileReading_ReadsBoth()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("select", Key: LastState().Parameters[1].Key, On: true));
        await WaitForAsync<RowMessage>(r => r.Values.Count == 2);

        StateMessage state = LastState();
        Assert.True(state.Reading);
        Assert.Equal(2, state.Shown.Count);
    }

    [Fact]
    public async Task Logging_WritesACsvFileInTheLogFolder()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("setLogging", On: true));
        string key = LastState().Parameters[0].Key;

        await session.RunAsync(new Command("select", Key: key, On: true));
        await WaitForAsync<RowMessage>(_ => true);
        await session.RunAsync(new Command("select", Key: key, On: false));

        string csv = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv"));
        StateMessage stopped = LastState();
        Assert.StartsWith("Saved ", stopped.Status);
        Assert.Contains(csv, stopped.Status);
        Assert.True(File.ReadAllLines(csv).Length > 1); // the header, then at least one row
    }

    [Fact]
    public async Task TickingAnotherWhileLogging_StartsANewCsvFile()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);
        await session.RunAsync(new Command("setLogging", On: true));
        await WaitForRowsAsync(3);

        await session.RunAsync(new Command("select", Key: LastState().Parameters[1].Key, On: true));
        await WaitForAsync<RowMessage>(r => r.Values.Count == 2);
        await session.RunAsync(new Command("setLogging", On: false));

        // A CSV file's columns are fixed, so each set of parameters has a file of its own.
        // (Both may start in the same second: the second one then ends in "-2".)
        string[] files = Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv");
        Assert.Equal(2, files.Length);
        string[] headers = files.Select(file => File.ReadLines(file).First()).Order().ToArray();
        Assert.Equal(2, headers.Distinct().Count());
    }

    [Fact]
    public async Task LoggingTurnedOnTwice_KeepsWritingTheSameFile()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("setLogging", On: true));
        await session.RunAsync(new Command("setLogging", On: true)); // a second tab, say
        await WaitForRowsAsync(3);
        await UntickEverythingAsync(session);

        string csv = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv"));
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
        string csv = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv"));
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
        string csv = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv"));
        Assert.Equal($"Saved {File.ReadAllLines(csv).Length - 1} rows to {csv}.", state.Status);
        Assert.False(state.Logging);
        Assert.True(state.Reading);
    }

    [Fact]
    public async Task Connect_WhileReading_ConnectsAgain_AndCarriesOnReading()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("connect", Cable: Simulator));
        int rowsSoFar = _messages.OfType<RowMessage>().Count();
        await WaitForRowsAsync(rowsSoFar + 3);

        Assert.Empty(_messages.OfType<ErrorMessage>());
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task Disconnect_WhileReading_StopsReading()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);

        await session.RunAsync(new Command("disconnect"));

        StateMessage state = LastState();
        Assert.False(state.Reading);
        Assert.Null(state.Ecu);
        Assert.Equal("Disconnected.", state.Status);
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
        await UntickEverythingAsync(session);

        StateMessage stopped = LastState();
        Assert.False(stopped.Reading);
        Assert.Equal("ROM ID: 2F12785206", stopped.Ecu);
        Assert.Empty(_messages.OfType<ErrorMessage>());
    }

    [Fact]
    public async Task LogFileWriteFails_StopsLogging_AndReadingCarriesOn()
    {
        using LoggerSession session = CreateSession();
        session.CsvLogging.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsAfterThreeLines(), parameters);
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
        session.CsvLogging.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsAfterThreeLines(), parameters);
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
        session.CsvLogging.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsWhenClosed(), parameters);
        await StartReadingAsync(session);
        await session.RunAsync(new Command("setLogging", On: true));
        await WaitForRowsAsync(3);

        await session.RunAsync(new Command("setLogging", On: false));

        Assert.StartsWith("Couldn't finish writing", LastState().Status);
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task StartingToRead_SendsTheNewRowsBeforeAnyValues()
    {
        // A slow page: it takes its time over the first "reading" state. If the reader were
        // already running, a row would arrive meanwhile, and be recorded before that state.
        // The wait gives up after half a second, which is what happens when it's done right.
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
        await session.RunAsync(new Command("select", Key: level.Key, On: true)); // no ECU: only the device's value
        RowMessage row = await WaitForAsync<RowMessage>(_ => true);
        await UntickEverythingAsync(session);

        Assert.Equal(["Fake Device on COM9"], LastState().Devices);
        Assert.Equal(["42.5"], row.Values);
        Assert.Equal([42.5], row.Numbers);
    }

    [Fact]
    public async Task Reading_SendsEachValueAsANumberToo_AndTheGaugeRangeFromTheDefinitions()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        string key = LastState().Parameters.First(p => p.Name == "Test Temperature" && p.Units == "C").Key;

        await session.RunAsync(new Command("select", Key: key, On: true));
        RowMessage row = await WaitForAsync<RowMessage>(_ => true);
        await UntickEverythingAsync(session);

        // The number is the same value as the text, before it was formatted (with "0", for °C).
        double? number = Assert.Single(row.Numbers);
        Assert.NotNull(number);
        Assert.Equal(row.Values[0], number.Value.ToString("0", CultureInfo.InvariantCulture));
        ParameterInfo shown = Assert.Single(_messages.OfType<StateMessage>().Last(s => s.Shown.Count == 1).Shown);
        Assert.Equal(-50, shown.GaugeMin);
        Assert.Equal(200, shown.GaugeMax);
    }

    [Fact]
    public async Task OneValueInTwoUnits_SharesAValueKey()
    {
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("connect", Cable: Simulator));

        List<ParameterInfo> temperatures = LastState().Parameters.Where(p => p.Name == "Test Temperature").ToList();
        Assert.Equal(["C", "F"], temperatures.Select(p => p.Units).Order());
        Assert.Single(temperatures.Select(p => p.ValueKey).Distinct());
        Assert.NotEqual(temperatures[0].Key, temperatures[1].Key);
    }

    [Fact]
    public async Task TickingOtherUnits_UnticksTheOldOnes_AndStartsOneNewLogFile()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        string speed = LastState().Parameters.First(p => p.Name == "Test Speed").Key;
        string celsius = LastState().Parameters.First(p => p.Name == "Test Temperature" && p.Units == "C").Key;
        string fahrenheit = LastState().Parameters.First(p => p.Name == "Test Temperature" && p.Units == "F").Key;
        await session.RunAsync(new Command("select", Key: speed, On: true));
        await session.RunAsync(new Command("select", Key: celsius, On: true));
        await session.RunAsync(new Command("setLogging", On: true)); // the first file: speed and C

        await session.RunAsync(new Command("select", Key: fahrenheit, On: true));
        StateMessage changed = LastState();
        int rowsSoFar = _messages.OfType<RowMessage>().Count();
        await WaitForRowsAsync(rowsSoFar + 1);
        await session.RunAsync(new Command("setLogging", On: false)); // or unticking would start more files
        await UntickEverythingAsync(session);

        Assert.Equal(["Test Speed", "Test Temperature"], changed.Shown.Select(p => p.Name).Order());
        Assert.Equal("F", changed.Shown.Single(p => p.Name == "Test Temperature").Units);
        Assert.DoesNotContain(changed.Parameters, p => p.Key == celsius && p.Selected);
        // The second file: speed and F. Unticking C on its own first would have started a file
        // with only speed in it, in between.
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv").Length);
    }

    [Fact]
    public async Task UntickingAValue_InUnitsThatArentTicked_StillUnticksIt()
    {
        // The page can send the units the user picked a moment ago, before RomTrace has
        // answered, so unticking in F has to untick C too.
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        string celsius = LastState().Parameters.First(p => p.Name == "Test Temperature" && p.Units == "C").Key;
        string fahrenheit = LastState().Parameters.First(p => p.Name == "Test Temperature" && p.Units == "F").Key;
        await session.RunAsync(new Command("select", Key: celsius, On: true));

        await session.RunAsync(new Command("select", Key: fahrenheit, On: false));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        Assert.False(LastState().Reading);
    }

    [Fact]
    public async Task Reading_AValueThatIsMissingOrInfinite_IsSentAsNoNumber()
    {
        // Two made-up formulas: dividing by zero gives infinity, and zero by zero gives no value.
        File.WriteAllText(Path.Combine(_folder, "logger.json"), """
            { "formatVersion": 1, "protocols": [ { "id": "SSM", "parameters": [
              { "id": "P1", "name": "Infinite", "ecuByteIndex": 9, "ecuBit": 1, "addresses": ["0x000104"],
                "conversions": [ { "units": "x", "expression": "1/(x-x)", "format": "0" } ] },
              { "id": "P2", "name": "Nothing", "ecuByteIndex": 9, "ecuBit": 1, "addresses": ["0x000105"],
                "conversions": [ { "units": "x", "expression": "(x-x)/(x-x)", "format": "0" } ] }
            ] } ] }
            """);
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        foreach (ParameterInfo parameter in LastState().Parameters)
        {
            await session.RunAsync(new Command("select", Key: parameter.Key, On: true));
        }

        RowMessage row = await WaitForAsync<RowMessage>(r => r.Values.Count == 2);
        await UntickEverythingAsync(session);

        Assert.Equal([null, null], row.Numbers);
        Assert.Empty(_messages.OfType<ErrorMessage>());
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
    public async Task SaveSettings_KeepsTheTheme_AndSendsItToThePage()
    {
        using LoggerSession session = CreateSession();
        var settings = new AppSettings { LogFolder = _folder, Theme = "rally" };

        await session.RunAsync(new Command("saveSettings", Settings: settings));

        Assert.Equal("rally", AppSettings.Load(SettingsPath).Theme);
        Assert.Equal("rally", LastState().Settings.Theme);
    }

    [Fact]
    public async Task SaveSettings_KeepsIgnoreDefinitionLimits_AndSendsItToThePage()
    {
        using LoggerSession session = CreateSession();
        var settings = new AppSettings { LogFolder = _folder, IgnoreDefinitionLimits = true };

        await session.RunAsync(new Command("saveSettings", Settings: settings));

        Assert.True(AppSettings.Load(SettingsPath).IgnoreDefinitionLimits);
        Assert.True(LastState().Settings.IgnoreDefinitionLimits);
        Assert.True(session.Settings.IgnoreDefinitionLimits);
    }

    [Fact]
    public async Task SaveSettings_KeepsTheKnockValues_AndSaysTheyChanged()
    {
        using LoggerSession session = CreateSession();
        bool saved = false;
        session.SettingsSaved += () => saved = true;
        var settings = new AppSettings
        {
            LogFolder = _folder,
            Knock = new KnockSettings { FallingValues = ["Test Correction"], RisingValues = [], DetailValues = ["Test Speed"] },
        };

        await session.RunAsync(new Command("saveSettings", Settings: settings));

        Assert.True(saved);
        Assert.Equal(["Test Correction"], AppSettings.Load(SettingsPath).Knock.FallingValues);
        Assert.Equal(["Test Speed"], LastState().Settings.Knock.DetailValues);
        Assert.Equal("Subaru", Assert.Single(LastState().KnockPresets).Name); // for the Settings window
    }

    [Fact]
    public async Task SaveSettings_ChangingFastPollingWhileReading_RestartsTheReaderWithIt()
    {
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs);
        await StartReadingAsync(session);

        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(false)));

        Assert.Contains(logs.Entries, e => e.Message == "Started reading 1 parameters (fast polling off)");
        StateMessage state = LastState();
        Assert.True(state.Reading);
        Assert.Equal("Settings saved.", state.Status);
    }

    [Fact]
    public async Task SaveSettings_WithoutChangingFastPolling_LeavesTheReaderAlone()
    {
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs);
        await StartReadingAsync(session);

        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(true)));

        // A restart would start a new log file, so it only happens when something changed.
        Assert.Single(logs.Entries, e => e.Message.StartsWith("Started reading"));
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
    public async Task SaveSettings_WithoutAnEcuDefinitionsFolder_IsRefused()
    {
        using LoggerSession session = CreateSession();
        string folderBefore = AppSettings.Load(SettingsPath).RomDefinitionFolder;

        await session.RunAsync(new Command("saveSettings", Settings: new AppSettings { LogFolder = _folder, RomDefinitionFolder = " " }));

        Assert.Equal("No ECU definitions folder", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
        Assert.Equal(folderBefore, AppSettings.Load(SettingsPath).RomDefinitionFolder);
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
        Assert.DoesNotContain(state.Cables, cable => cable.StartsWith("Simulator"));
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

        Assert.DoesNotContain(LastState().Cables, cable => cable.StartsWith("Simulator"));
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

        Assert.Equal("Settings saved. The new plugin folders are used from the next time RomTrace starts.", LastState().Status);
    }

    [Fact]
    public async Task AnErrorTheUserCanFix_IsLoggedAsAWarning()
    {
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs);

        await session.RunAsync(new Command("connect", Cable: "No such cable"));

        TestLoggerFactory.Entry entry = Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning);
        Assert.StartsWith("Unknown cable: ", entry.Message);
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
        await UntickEverythingAsync(session);

        string[] messages = logs.Entries.Where(e => e.Level == LogLevel.Information).Select(e => e.Message).ToArray();
        Assert.Contains(messages, m => m.StartsWith("Connecting to Simulator: around town"));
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
        // Saving would write over it with the defaults, so a copy is kept first.
        Assert.Equal("not json", File.ReadAllText(SettingsPath + ".bad"));
    }

    [Fact]
    public async Task UnknownCommand_IsAnError()
    {
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("fly"));

        Assert.Equal("Unknown command", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
    }

    [Fact]
    public async Task Connect_LeavesOutParametersWhoseFormulaOrFormatCantBeUsed()
    {
        // A formula with a bracket missing, and a format for whole numbers only.
        string loggerJson = Path.Combine(_folder, "logger.json");
        string text = File.ReadAllText(loggerJson)
            .Replace("\"expression\": \"x/8\"", "\"expression\": \"(x/8\"")
            .Replace("\"expression\": \"x/2\", \"format\": \"0.0\"", "\"expression\": \"x/2\", \"format\": \"D1\"");
        File.WriteAllText(loggerJson, text);
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs);

        await session.RunAsync(new Command("connect", Cable: Simulator));

        StateMessage state = LastState();
        Assert.DoesNotContain(state.Parameters, p => p.Name is "Test Speed" or "Test Load");
        Assert.Contains("2 left out, as logger.json gives them a formula or format RomTrace can't use.", state.Status);

        // The rest still read.
        await session.RunAsync(new Command("select", Key: state.Parameters.First(p => p.Source == "ECU").Key, On: true));
        await WaitForRowsAsync(3);
        Assert.NotNull(LastState().Ecu);
    }

    [Fact]
    public async Task AValueThatCantBeWorkedOut_StopsReading_ButKeepsTheEcuConnected()
    {
        var ecu = new EcuThatCanStopAnswering { Failure = new FormatException("Unexpected '(' in \"((x\".") };
        using LoggerSession session = CreateSession();
        session.OpenSimulator = _ => ecu;
        await StartReadingAsync(session);
        await WaitForRowsAsync(3);

        ecu.Answering = false;
        StateMessage stopped = await WaitForAsync<StateMessage>(state => !state.Reading);

        Assert.NotNull(stopped.Ecu);
        Assert.StartsWith("Stopped reading, as a value couldn't be worked out. The connections are still open.", stopped.Status);
        Assert.Equal("Stopped reading", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
    }

    [Fact]
    public async Task AValueThatCantBeWorkedOut_LeavesOtherWorkGettingItsTurns()
    {
        var ecu = new EcuThatCanStopAnswering { Failure = new FormatException("Unexpected '(' in \"((x\".") };
        var gotATurn = new TaskCompletionSource();
        // Nothing to do until the reader has stopped, so the turn can't be one the reader gave.
        var work = new TestEcuWork { Wanted = false, Turn = _ => gotATurn.TrySetResult() };
        using var session = new LoggerSession(SettingsPath, ecuWork: work);
        session.Send += _messages.Enqueue;
        session.OpenSimulator = _ => ecu;
        await StartReadingAsync(session);
        await WaitForRowsAsync(3);

        ecu.Answering = false;
        await WaitForAsync<StateMessage>(state => state.Status.StartsWith("Stopped reading, as a value"));
        work.Wanted = true;

        await gotATurn.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.NotNull(LastState().Ecu);
    }

    [Fact]
    public async Task AClosedPort_CountsAsTheEcuStoppingAnswering()
    {
        // A USB cable pulled out can show as the port being closed, not as a timeout.
        var ecu = new EcuThatCanStopAnswering { Failure = new InvalidOperationException("The port is closed.") };
        using LoggerSession session = CreateSession();
        session.OpenSimulator = _ => ecu;
        await StartReadingAsync(session);
        await WaitForRowsAsync(3);

        ecu.Answering = false;
        StateMessage stopped = await WaitForAsync<StateMessage>(state => state.Ecu is null);

        Assert.Equal("Stopped reading, and disconnected from the ECU. Connect again to carry on.", stopped.Status);
    }

    [Fact]
    public async Task TheEcuStoppingAnswering_DisconnectsIt_SoTickingDoesNotTryAgain()
    {
        var ecu = new EcuThatCanStopAnswering();
        using LoggerSession session = CreateSession();
        session.OpenSimulator = _ => ecu;
        await StartReadingAsync(session);
        await WaitForRowsAsync(3);

        ecu.Answering = false;
        StateMessage stopped = await WaitForAsync<StateMessage>(state => state.Ecu is null);

        Assert.False(stopped.Reading);
        Assert.Equal("Stopped reading, and disconnected from the ECU. Connect again to carry on.", stopped.Status);
        ErrorMessage error = Assert.Single(_messages.OfType<ErrorMessage>());
        Assert.Equal("Stopped reading", error.Title);

        // Nothing is connected, so ticking something just keeps the tick, for later.
        await session.RunAsync(new Command("select", Key: "ecu/anything", On: true));
        Assert.False(LastState().Reading);
        Assert.Single(_messages.OfType<ErrorMessage>());
    }

    [Fact]
    public async Task Disconnect_WhileLogging_SaysWhereTheFileWasSaved()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);
        await session.RunAsync(new Command("setLogging", On: true));
        await WaitForRowsAsync(3);

        await session.RunAsync(new Command("disconnect"));

        string csv = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv"));
        Assert.Equal($"Disconnected. Saved {File.ReadAllLines(csv).Length - 1} rows to {csv}.", LastState().Status);
    }

    [Fact]
    public async Task ALogFileStartedInTheSameSecondAsAnother_GetsANumberOnTheEnd()
    {
        // Files named for this second and the next are already there, so whichever second the
        // new file starts in, its name is taken.
        string logs = Path.Combine(_folder, "logs");
        Directory.CreateDirectory(logs);
        DateTime now = DateTime.Now;
        File.WriteAllText(Path.Combine(logs, $"romtrace-{now:yyyy-MM-dd_HH-mm-ss}.csv"), "");
        File.WriteAllText(Path.Combine(logs, $"romtrace-{now.AddSeconds(1):yyyy-MM-dd_HH-mm-ss}.csv"), "");
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("setLogging", On: true));
        await StartReadingAsync(session);

        Assert.EndsWith("-2.csv.", LastState().Status);
        Assert.Single(Directory.GetFiles(logs, "romtrace-*-2.csv"));
    }

    [Fact]
    public async Task ChangingADeviceThatIsNotBeingRead_WhileLogging_KeepsTheSameFile()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session); // an ECU value only
        await session.RunAsync(new Command("setLogging", On: true));

        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        await session.RunAsync(new Command("disconnectDevices"));
        await WaitForRowsAsync(_messages.OfType<RowMessage>().Count() + 3);

        Assert.True(LastState().Reading);
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv"));
    }

    [Fact]
    public async Task DisconnectingTheEcu_WhileReadingOnlyADevice_CarriesOnReading()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));

        await session.RunAsync(new Command("disconnect"));
        await WaitForRowsAsync(_messages.OfType<RowMessage>().Count() + 3);

        Assert.True(LastState().Reading);
        Assert.Equal("Disconnected.", LastState().Status);
    }

    [Fact]
    public async Task ADeviceTick_IsKept_WhenTheAdapterComesBackOnAnotherPort()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));
        await session.RunAsync(new Command("disconnectDevices"));

        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM7"));

        Assert.True(Assert.Single(LastState().Parameters, p => p.Source == "Fake Device").Selected);
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task ConnectingTheEcuAgain_KeepsTheDeviceTicks()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));

        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.True(Assert.Single(LastState().Parameters, p => p.Source == "Fake Device").Selected);
    }

    [Fact]
    public async Task ABrokenProfileFromLastTime_IsANotice()
    {
        string profiles = Path.Combine(_folder, "profiles");
        Directory.CreateDirectory(profiles);
        File.WriteAllText(Path.Combine(profiles, "Track day.json"), "{ not json");
        File.WriteAllText(Path.Combine(profiles, "last-used.txt"), "Track day");

        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("refreshCables")); // any command, to get a state

        Assert.Contains(LastState().Notices, notice => notice.StartsWith("Couldn't read the profile used last time"));
    }

    [Fact]
    public async Task LoadProfile_WithNothingConnected_KeepsTheEcuTicks_ForWhenItIs()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        string key = LastState().Parameters[0].Key;
        await session.RunAsync(new Command("select", Key: key, On: true));
        await session.RunAsync(new Command("saveProfile", Name: "Track day"));
        await session.RunAsync(new Command("disconnect"));
        await session.RunAsync(new Command("select", Key: key, On: false));

        await session.RunAsync(new Command("loadProfile", Name: "Track day"));
        Assert.Equal("Loaded profile \"Track day\": ticked 1 of its 1 parameters.", LastState().Status);
        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Equal([key], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task LoadProfile_LeavesParametersThisCarDoesNotHave_Unticked()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);
        string first = LastState().Parameters[0].Key;
        await session.RunAsync(new Command("select", Key: "ecu/NOT-ON-THIS-ECU/rpm", On: true));
        await session.RunAsync(new Command("saveProfile", Name: "Other car"));

        await session.RunAsync(new Command("loadProfile", Name: "Other car"));

        Assert.Equal(
            "Loaded profile \"Other car\": ticked 1 of its 2 parameters. The other one isn't on this car, so it's left unticked.",
            LastState().Status);
        Assert.Equal([first], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        // The profile itself still has both, for a car that has them.
        Assert.Contains("NOT-ON-THIS-ECU", File.ReadAllText(Path.Combine(_folder, "profiles", "Other car.json")));
    }

    [Fact]
    public async Task Connect_UnticksEcuParametersThisEcuDoesNotHave()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("select", Key: "ecu/NOT-ON-THIS-ECU/rpm", On: true));

        await session.RunAsync(new Command("connect", Cable: Simulator));

        // Saving a profile writes down everything ticked, seen or not.
        await session.RunAsync(new Command("saveProfile", Name: "Check"));
        Assert.DoesNotContain("NOT-ON-THIS-ECU", File.ReadAllText(Path.Combine(_folder, "profiles", "Check.json")));
    }

    [Fact]
    public async Task LoadProfile_WhenItCanNotBeRememberedForNextTime_StillLoadsIt_AndSaysSo()
    {
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);
        await session.RunAsync(new Command("saveProfile", Name: "Track day"));
        // A folder where last-used.txt should be, so remembering the profile fails.
        string lastUsed = Path.Combine(_folder, "profiles", "last-used.txt");
        File.Delete(lastUsed);
        Directory.CreateDirectory(lastUsed);

        await session.RunAsync(new Command("loadProfile", Name: "Track day"));

        ErrorMessage error = Assert.Single(_messages.OfType<ErrorMessage>());
        Assert.Equal("Couldn't remember the profile for next time", error.Title);
        Assert.StartsWith("Loaded profile \"Track day\"", LastState().Status);
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task TheEcuStoppingAnswering_WhileAlsoReadingADevice_CarriesOnWithTheDevice_InANewFile()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        var ecu = new EcuThatCanStopAnswering();
        using LoggerSession session = CreateSession();
        session.OpenSimulator = _ => ecu;
        await StartReadingAsync(session);
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));
        await session.RunAsync(new Command("setLogging", On: true));
        await WaitForRowsAsync(_messages.OfType<RowMessage>().Count() + 3);

        ecu.Answering = false;
        StateMessage stopped = await WaitForAsync<StateMessage>(state => state.Ecu is null);

        Assert.True(stopped.Reading);
        Assert.StartsWith("Stopped reading, and disconnected from the ECU.", stopped.Status);
        Assert.Contains("Saved ", stopped.Status);
        Assert.Contains("Logging to ", stopped.Status);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv").Length);
    }

    [Fact]
    public async Task DisconnectDevices_WhileReadingBoth_CarriesOnWithTheEcuValue_InANewFile()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await StartReadingAsync(session);
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));
        await session.RunAsync(new Command("setLogging", On: true));

        await session.RunAsync(new Command("disconnectDevices"));
        await WaitForRowsAsync(_messages.OfType<RowMessage>().Count() + 3);

        Assert.True(LastState().Reading);
        Assert.Contains("Logging to ", LastState().Status);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv").Length);
    }

    [Fact]
    public async Task ConnectingADeviceWhoseValueIsTicked_WhileLogging_StartsANewFile()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));
        await session.RunAsync(new Command("disconnectDevices")); // the tick is kept
        await StartReadingAsync(session); // an ECU value
        await session.RunAsync(new Command("setLogging", On: true));

        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));

        Assert.True(Assert.Single(LastState().Parameters, p => p.Source == "Fake Device").Selected);
        Assert.Contains("Logging to ", LastState().Status);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv").Length);
    }

    [Fact]
    public async Task ASecondDeviceOfTheSameKind_KeepsItsOwnTicks_WhenTheyComeBack()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM8"));
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo second = Assert.Single(LastState().Parameters, p => p.Key.StartsWith("device/Fake Device#2/"));
        Assert.Equal("Fake Device #2", second.Source); // so the page can tell the two apart
        await session.RunAsync(new Command("select", Key: second.Key, On: true));
        await session.RunAsync(new Command("disconnectDevices"));

        // Back on other ports, in the same order.
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM3"));
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM4"));

        Assert.Equal([second.Key], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task AProfileTick_OnAnotherRom_IsReadFromThatRomsAddress()
    {
        // In sample-logger.json, E101 is at 0xFF1000 on ROM AAAAAAAAAA, and at 0xFF2000 on
        // ROM BBBBBBBBBB.
        using LoggerSession session = CreateSession();
        session.OpenSimulator = _ => new EcuWithRomId("AAAAAAAAAA");
        await session.RunAsync(new Command("connect", Cable: Simulator));
        ParameterInfo onFirstCar = Assert.Single(LastState().Parameters, p => p.Name == "Test Float Value");
        await session.RunAsync(new Command("select", Key: onFirstCar.Key, On: true));
        await session.RunAsync(new Command("saveProfile", Name: "Track day"));
        await session.RunAsync(new Command("select", Key: onFirstCar.Key, On: false));
        await session.RunAsync(new Command("disconnect"));

        var otherCar = new EcuWithRomId("BBBBBBBBBB");
        session.OpenSimulator = _ => otherCar;
        await session.RunAsync(new Command("connect", Cable: Simulator));
        Assert.False(LastState().Reading); // so it's the profile that ticks it
        await session.RunAsync(new Command("loadProfile", Name: "Track day"));
        await WaitForRowsAsync(_messages.OfType<RowMessage>().Count() + 3);

        Assert.True(Assert.Single(LastState().Parameters, p => p.Name == "Test Float Value").Selected);
        Assert.Contains(0xFF2000, otherCar.AddressesRead);
        Assert.DoesNotContain(0xFF1000, otherCar.AddressesRead);
    }

    [Fact]
    public async Task LoadProfile_ThatListsAParameterTwice_CountsItOnce()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        string key = LastState().Parameters[0].Key;
        string profiles = Path.Combine(_folder, "profiles");
        Directory.CreateDirectory(profiles);
        File.WriteAllText(
            Path.Combine(profiles, "Track day.json"),
            $$"""{ "parameters": ["{{key}}", "{{key}}", "ecu/NOT-ON-THIS-ECU/rpm"] }""");

        await session.RunAsync(new Command("loadProfile", Name: "Track day"));

        Assert.Equal(
            "Loaded profile \"Track day\": ticked 1 of its 2 parameters. The other one isn't on this car, so it's left unticked.",
            LastState().Status);
    }

    [Fact]
    public async Task ConnectFailing_WhileLoggingOnlyADevice_KeepsTheSameFile()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        session.OpenSimulator = _ => throw new IOException("Nothing answered.");
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));
        await session.RunAsync(new Command("setLogging", On: true));

        await session.RunAsync(new Command("connect", Cable: Simulator));
        await WaitForRowsAsync(_messages.OfType<RowMessage>().Count() + 3);

        Assert.Equal("Not connected.", LastState().Status);
        Assert.True(LastState().Reading);
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv"));
    }

    [Fact]
    public async Task SaveSettings_ChangingFastPolling_WhileReadingOnlyADevice_LeavesTheReaderAlone()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs);
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));

        await session.RunAsync(new Command("saveSettings", Settings: SavedSettingsWithFastPolling(false)));

        // Fast polling is about asking the ECU, so it makes no difference to a device.
        Assert.Single(logs.Entries, e => e.Message.StartsWith("Started reading"));
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task SaveProfile_WithANameThatDiffersOnlyInCase_ReplacesTheOneThere()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("saveProfile", Name: "Track day"));

        await session.RunAsync(new Command("saveProfile", Name: "TRACK DAY"));

        Assert.Equal(["Track day"], LastState().Profiles);
        Assert.Equal("Track day", LastState().Profile);
        Assert.Equal("Saved the ticked parameters to profile \"Track day\".", LastState().Status);
    }

    /// <summary>
    /// Finds one pretend cable, with the simulator at the other end.
    /// </summary>
    private sealed class TestCableFinder : ICableFinder
    {
        public bool? WasGivenPacketLogs { get; private set; } // null until the cable is connected to

        public IReadOnlyList<Cable> FindCables() => [new Cable("Test cable", Open)];

        private IEcuConnection Open(ILoggerFactory? packetLogs)
        {
            WasGivenPacketLogs = packetLogs is not null;
            return new SimulatedEcuConnection();
        }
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
    /// Connects to the simulator and ticks its first parameter, which starts reading.
    /// </summary>
    private async Task StartReadingAsync(LoggerSession session)
    {
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("select", Key: LastState().Parameters[0].Key, On: true));
    }

    /// <summary>
    /// Unticks every ticked parameter, which stops reading.
    /// </summary>
    private async Task UntickEverythingAsync(LoggerSession session)
    {
        List<string> ticked = LastState().Parameters.Where(p => p.Selected).Select(p => p.Key).ToList();
        foreach (string key in ticked)
        {
            await session.RunAsync(new Command("select", Key: key, On: false));
        }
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
    /// The simulator, until Answering is set to false: then it's like a cable pulled out of the
    /// car, and every read times out.
    /// </summary>
    private sealed class EcuThatCanStopAnswering : IEcuConnection
    {
        private readonly SimulatedEcuConnection _simulator = new();

        public volatile bool Answering = true; // set by the test, read on the reader's thread

        // What reading throws once it isn't answering. A test can make it something else.
        public volatile Exception Failure = new TimeoutException("The ECU didn't answer.");

        public EcuInfo ReadEcuInfo() => _simulator.ReadEcuInfo();

        public byte[] ReadAddresses(IReadOnlyList<int> addresses)
        {
            ThrowIfNotAnswering();
            return _simulator.ReadAddresses(addresses);
        }

        public byte[] WriteBlock(int address, byte[] bytes)
        {
            ThrowIfNotAnswering();
            return _simulator.WriteBlock(address, bytes);
        }

        public void StartFastPolling(IReadOnlyList<int> addresses) => _simulator.StartFastPolling(addresses);

        public byte[] ReadNextFastPoll()
        {
            ThrowIfNotAnswering();
            return _simulator.ReadNextFastPoll();
        }

        public void StopFastPolling() => _simulator.StopFastPolling();

        public void Dispose() => _simulator.Dispose();

        private void ThrowIfNotAnswering()
        {
            if (!Answering)
            {
                throw Failure;
            }
        }
    }

    /// <summary>
    /// The simulator, saying it's a ROM with another ROM ID, and noting every address it's asked
    /// for, so a test can check which addresses are read.
    /// </summary>
    private sealed class EcuWithRomId(string romId) : IEcuConnection
    {
        private readonly SimulatedEcuConnection _simulator = new();

        // Added to on the reader's thread, read by the test.
        public ConcurrentBag<int> AddressesRead { get; } = [];

        public EcuInfo ReadEcuInfo()
        {
            EcuInfo simulated = _simulator.ReadEcuInfo();
            return new EcuInfo(simulated.SsmId, romId, simulated.InitData);
        }

        public byte[] ReadAddresses(IReadOnlyList<int> addresses)
        {
            Remember(addresses);
            return _simulator.ReadAddresses(addresses);
        }

        public byte[] WriteBlock(int address, byte[] bytes) => _simulator.WriteBlock(address, bytes);

        public void StartFastPolling(IReadOnlyList<int> addresses)
        {
            Remember(addresses);
            _simulator.StartFastPolling(addresses);
        }

        public byte[] ReadNextFastPoll() => _simulator.ReadNextFastPoll();

        public void StopFastPolling() => _simulator.StopFastPolling();

        public void Dispose() => _simulator.Dispose();

        private void Remember(IReadOnlyList<int> addresses)
        {
            foreach (int address in addresses)
            {
                AddressesRead.Add(address);
            }
        }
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

    [Fact]
    public async Task TickForTable_TicksEachValue_InTheUnitsTheTableUses()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("select", Key: "ecu/P102/C", On: true));

        await session.RunAsync(new Command("tickForTable", Values:
        [
            new TableValue("P102", "Coolant", "Degrees F"),
            new TableValue("P103", "Engine Speed", "RPM"),
        ]));

        StateMessage state = LastState();
        Assert.Equal(["ecu/P102/F", "ecu/P103/rpm"], state.Parameters.Where(p => p.Selected).Select(p => p.Key).Order());
        Assert.StartsWith("Ticked Test Temperature (F) and Test Speed (rpm) for the ROM table.", state.Status);
        Assert.True(state.Reading);
    }

    [Fact]
    public async Task TickForTable_BeforeConnecting_TicksThemWhenTheEcuIsConnected()
    {
        using LoggerSession session = CreateSession();

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("P103", "Engine Speed", "rpm")]));
        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Equal(["ecu/P103/rpm"], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        Assert.Contains("Ticked Test Speed (rpm) for the ROM table.", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_InUnitsTheEcuCantLog_SaysSo_AndTicksNothing()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("P101", "Engine Load", "kPa")]));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        Assert.StartsWith("This ECU can't log Engine Load (kPa), so the ROM table can't show where the car is on that axis.", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AValueGivenOnlyByName_TicksTheParameterOfThatName()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        // Capitals and spaces at the ends don't matter.
        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("", " test SPEED ", "RPM")]));

        Assert.Equal(["ecu/P103/rpm"], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        Assert.StartsWith("Ticked Test Speed (rpm) for the ROM table.", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AValueGivenOnlyByName_InUnitsTheEcuCantLog_SaysSo()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("", "Test Speed", "Hz")]));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        Assert.StartsWith("This ECU can't log Test Speed (Hz), so the ROM table can't show where the car is on that axis.", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AValueGivenOnlyByName_ThatNoParameterHas_SaysTheDefinitionDoesntSay()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("", "Made Up Axis", "rpm")]));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        Assert.StartsWith(
            "The ROM table's definition doesn't say which logged value its axis \"Made Up Axis\" is, and this ECU logs nothing of that name, so the table can't show where the car is on that axis.",
            LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AValueWithNoIdAndNoName_TicksNothingAndSaysSo()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("", "  ", "rpm")]));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        Assert.Contains("with no name", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_OneAxisFoundByName_AndOneThatIsNot_TicksTheFirstAndNamesTheSecond()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("tickForTable", Values:
            [new TableValue("", "Test Speed", "rpm"), new TableValue("", "Made Up Axis", "kPa")]));

        Assert.Equal(["ecu/P103/rpm"], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        Assert.StartsWith("Ticked Test Speed (rpm) for the ROM table.", LastState().Status);
        Assert.Contains("\"Made Up Axis\"", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AValueGivenOnlyByName_ThatADeviceIsReading_SaysNothingAboutIt()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));
        string statusBefore = LastState().Status;

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("", " fake LEVEL", "%")]));

        // The ECU has no value of that name, but the device's is followed instead.
        Assert.Equal(statusBefore, LastState().Status);
        Assert.Equal([level.Key], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        await UntickEverythingAsync(session);
    }

    [Fact]
    public async Task TickForTable_AValueGivenOnlyByName_ADevicesInOtherUnits_StillSaysTheDefinitionDoesntSay()
    {
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        ParameterInfo level = Assert.Single(LastState().Parameters, p => p.Source == "Fake Device");
        await session.RunAsync(new Command("select", Key: level.Key, On: true));

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("", "Fake Level", "kPa")]));

        Assert.Contains("doesn't say which logged value its axis \"Fake Level\" is", LastState().Status);
        await UntickEverythingAsync(session);
    }

    [Fact]
    public async Task TickForTable_AValueWithNoNameProperty_IsTakenAsNoName()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        var pageJson = new JsonSerializerOptions(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };
        Command command = JsonSerializer.Deserialize<Command>(
            """{ "type": "tickForTable", "values": [{ "id": "" }, { "id": "P101", "units": "kPa" }] }""", pageJson)!;

        await session.RunAsync(command);

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        Assert.Contains("This ECU can't log kPa, so", LastState().Status);
        Assert.Contains("its axis with no name is", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AValueGivenOnlyByName_WithNoUnits_TicksTheFirstAndNamesIt()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        // The simulator has its temperature in C and in F.
        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("", "Test Temperature", "")]));

        ParameterInfo ticked = Assert.Single(LastState().Parameters, p => p.Selected);
        Assert.StartsWith($"Ticked Test Temperature ({ticked.Units}) for the ROM table.", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AVeryLongAxisName_IsCutShortInTheStatus()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        string longName = new string('A', 200);

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("", longName, "rpm")]));

        string status = LastState().Status;
        Assert.DoesNotContain(longName, status);
        Assert.Contains($"\"{new string('A', 79)}…\"", status);
    }

    [Fact]
    public async Task TickForTable_AnIdTheEcuCantLog_AndANameItDoesntKnow_SaysBoth()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("tickForTable", Values:
            [new TableValue("P101", "Engine Load", "kPa"), new TableValue("", "Made Up Axis", "rpm")]));

        string status = LastState().Status;
        Assert.StartsWith("This ECU can't log Engine Load (kPa), so the ROM table can't show where the car is on that axis.", status);
        Assert.Contains("The ROM table's definition doesn't say which logged value its axis \"Made Up Axis\" is", status);
    }

    [Fact]
    public async Task TickForTable_AValueWithAnId_IsNotFoundByName()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        // The name is the simulator's engine speed, but the ID given is one it hasn't.
        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("P999", "Test Speed", "rpm")]));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        Assert.StartsWith("This ECU can't log Test Speed (rpm), so", LastState().Status);
    }

    [Fact]
    public async Task RowShown_HandsOnEachRow_WithTheParametersIds()
    {
        using LoggerSession session = CreateSession();
        var rows = new ConcurrentQueue<IReadOnlyList<LiveValue>>();
        session.RowShown += rows.Enqueue;
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("select", Key: "ecu/P103/rpm", On: true));
        DateTime giveUp = DateTime.UtcNow.AddSeconds(5);
        while (rows.IsEmpty && DateTime.UtcNow < giveUp)
        {
            await Task.Delay(20);
        }

        Assert.True(rows.TryPeek(out IReadOnlyList<LiveValue>? row));
        LiveValue speed = Assert.Single(row);
        Assert.Equal("P103", speed.Id);
        Assert.Equal("rpm", speed.Units);
        Assert.NotNull(speed.Number);
    }

    [Fact]
    public async Task RowShown_AHandlerThatThrows_DoesntStopTheLiveValues()
    {
        using LoggerSession session = CreateSession();
        session.RowShown += _ => throw new InvalidOperationException("Broken.");
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("select", Key: "ecu/P103/rpm", On: true));
        // Rows keep coming after the first.
        await WaitForAsync<RowMessage>(_ => _messages.OfType<RowMessage>().Count() >= 3);
        Assert.True(LastState().Reading);
    }

    [Fact]
    public async Task TickForTable_AValueTheUserUnticks_StaysUnticked_WhenTheEcuIsConnectedAgain()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("P103", "Engine Speed", "rpm")]));

        await session.RunAsync(new Command("select", Key: "ecu/P103/rpm", On: false));
        await session.RunAsync(new Command("disconnect"));
        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        Assert.DoesNotContain("ROM table", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_TheSameTableAgain_LeavesWhatTheUserUnticked()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("tickForTable", Table: "1/Timing", Values: [new TableValue("P103", "Engine Speed", "rpm")]));
        await session.RunAsync(new Command("select", Key: "ecu/P103/rpm", On: false));

        // The page was reloaded, so it sends the table it shows again.
        await session.RunAsync(new Command("tickForTable", Table: "1/Timing", Values: [new TableValue("P103", "Engine Speed", "rpm")]));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
    }

    // The two ROM tables the tests below have open, and the value each follows.
    private static Command TickForTiming() =>
        new("tickForTable", Table: "1/Timing", Values: [new TableValue("P103", "Engine Speed", "rpm")]);

    private static Command TickForWarmUp() =>
        new("tickForTable", Table: "1/Warm Up", Values: [new TableValue("P102", "Coolant", "C")]);

    private List<string> TickedKeys() => LastState().Parameters.Where(p => p.Selected).Select(p => p.Key).Order().ToList();

    [Fact]
    public async Task TickForTable_TwoTablesWaiting_AreBothTicked_WhenAnEcuIsConnected()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(TickForTiming());
        await session.RunAsync(TickForWarmUp());

        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Equal(["ecu/P102/C", "ecu/P103/rpm"], TickedKeys());
        Assert.Contains("Ticked Test Speed (rpm) and Test Temperature (C) for the ROM table.", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_GoingBackToATable_LeavesWhatTheUserUnticked()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(TickForTiming());
        await session.RunAsync(TickForWarmUp());
        await session.RunAsync(new Command("select", Key: "ecu/P103/rpm", On: false));

        await session.RunAsync(TickForTiming());
        await session.RunAsync(TickForWarmUp());

        Assert.Equal(["ecu/P102/C"], TickedKeys());
    }

    [Fact]
    public async Task TickForTable_ATableClosed_AndOpenedAgain_IsTickedForAgain()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(TickForTiming());
        await session.RunAsync(TickForWarmUp());
        await session.RunAsync(new Command("select", Key: "ecu/P103/rpm", On: false));
        await session.RunAsync(new Command("select", Key: "ecu/P102/C", On: false));

        await session.RunAsync(new Command("tickForTable", Table: "1/Timing", Values: []));
        await session.RunAsync(TickForTiming());
        await session.RunAsync(TickForWarmUp()); // it was never closed

        Assert.Equal(["ecu/P103/rpm"], TickedKeys());
    }

    [Fact]
    public async Task TickForTable_ATableClosedWhileWaiting_LeavesTheOtherWaiting()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(TickForTiming());
        await session.RunAsync(TickForWarmUp());

        await session.RunAsync(new Command("tickForTable", Table: "1/Timing", Values: []));
        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Equal(["ecu/P102/C"], TickedKeys());
    }

    [Fact]
    public async Task TickForTable_AnEmptyListWithNoTable_ForgetsEveryTable()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(TickForTiming());
        await session.RunAsync(TickForWarmUp());

        await session.RunAsync(new Command("tickForTable", Values: []));
        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Empty(TickedKeys());
    }

    [Fact]
    public async Task TickForTable_TwoTablesWaiting_ForOneValueInDifferentUnits_TicksTheLast_AndNamesOnlyThat()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(TickForWarmUp());
        await session.RunAsync(new Command("tickForTable", Table: "1/Fan", Values: [new TableValue("P102", "Coolant", "F")]));

        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.Equal(["ecu/P102/F"], TickedKeys());
        Assert.Contains("Ticked Test Temperature (F) for the ROM table.", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AnAxisWithNoName_IsNamedByItsUnits()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("P101", "", "kPa")]));

        Assert.StartsWith("This ECU can't log kPa, so", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AnEmptyList_DropsValuesStillWaitingForAnEcu()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("P103", "Engine Speed", "rpm")]));

        // The table was closed before an ECU was connected.
        await session.RunAsync(new Command("tickForTable", Values: []));
        await session.RunAsync(new Command("connect", Cable: Simulator));

        Assert.DoesNotContain(LastState().Parameters, p => p.Selected);
        Assert.DoesNotContain("ROM table", LastState().Status);
    }

    [Fact]
    public async Task TickForTable_WithNoUnits_KeepsTheUnitsTheUserTicked()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("select", Key: "ecu/P102/F", On: true));
        string statusBefore = LastState().Status;

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("P102", "Coolant", "")]));

        Assert.Equal(["ecu/P102/F"], LastState().Parameters.Where(p => p.Selected).Select(p => p.Key));
        Assert.Equal(statusBefore, LastState().Status);
    }

    [Fact]
    public async Task TickForTable_AValueAlreadyTicked_SaysNothing_AndDoesntSplitTheLogFile()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("connect", Cable: Simulator));
        await session.RunAsync(new Command("select", Key: "ecu/P103/rpm", On: true));
        await session.RunAsync(new Command("setLogging", On: true));
        string statusBefore = LastState().Status;

        await session.RunAsync(new Command("tickForTable", Values: [new TableValue("P103", "Engine Speed", "RPM")]));

        // Restarting the reader would have saved the log file and said so.
        Assert.Equal(statusBefore, LastState().Status);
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
