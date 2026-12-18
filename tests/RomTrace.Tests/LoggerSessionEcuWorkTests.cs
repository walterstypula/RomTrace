using System.Collections.Concurrent;
using RomTrace.Core;
using RomTrace.Session;
using RomTrace.Settings;

namespace RomTrace.Tests;

/// <summary>
/// Other work sharing the ECU connection with a whole session: whatever is connected and ticked,
/// it gets its turns, and the live values and the log file carry on.
/// </summary>
public sealed class LoggerSessionEcuWorkTests : IDisposable
{
    private const string Simulator = "Simulator: around town";

    // Each test gets a folder of its own, standing in for .romtrace, with the made-up logger.json in it.
    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceWork").FullName;
    private readonly ConcurrentQueue<UiMessage> _messages = new();
    private readonly WatchedEcu _ecu = new();
    private readonly TestEcuWork _work = new();

    public LoggerSessionEcuWorkTests()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.json"), Path.Combine(_folder, "logger.json"));
        SaveSettings(fastPolling: false);
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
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
            // A loaded plugin DLL stays locked until the test run ends.
        }
    }

    private void SaveSettings(bool fastPolling)
    {
        new AppSettings
        {
            LogFolder = Path.Combine(_folder, "logs"),
            DefinitionFolders = [_folder],
            PluginFolders = [Path.Combine(_folder, "plugins")],
            ShowSimulator = true,
            FastPolling = fastPolling,
        }.Save(SettingsPath);
    }

    private LoggerSession CreateSession(TestEcuWork? work = null, TestLoggerFactory? logs = null)
    {
        var session = new LoggerSession(SettingsPath, logs, ecuWork: work ?? _work);
        session.OpenSimulator = _ => _ecu;
        session.Send += _messages.Enqueue;
        return session;
    }

    private StateMessage LastState() => _messages.OfType<StateMessage>().Last();

    private static Task ConnectAsync(LoggerSession session) => session.RunAsync(new Command("connect", Cable: Simulator));

    private string EcuKey() => LastState().Parameters.First(p => p.Source == "ECU").Key;

    private static Task TickAsync(LoggerSession session, string key, bool on) =>
        session.RunAsync(new Command("select", Key: key, On: on));

    private async Task ReadADeviceAsync(LoggerSession session)
    {
        await session.RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        await TickAsync(session, LastState().Parameters.Single(p => p.Source == "Fake Device").Key, on: true);
    }

    private string[] LogFiles() => Directory.GetFiles(Path.Combine(_folder, "logs"), "romtrace-*.csv");

    private int RowsSoFar() => _messages.OfType<RowMessage>().Count();

    private Task WaitForMoreTurnsAsync(int more)
    {
        int enough = _work.Turns + more;
        return WaitUntilAsync(() => _work.Turns >= enough);
    }

    private Task WaitForMoreRowsAsync(int more)
    {
        int enough = RowsSoFar() + more;
        return WaitUntilAsync(() => RowsSoFar() >= enough);
    }

    // Looks again and again, as what's waited for happens on another thread.
    private static async Task WaitUntilAsync(Func<bool> happened)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(20);
        while (!happened())
        {
            Assert.True(DateTime.UtcNow < giveUp, "It never happened.");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task WithNothingTicked_TheWorkGetsTurns_UntilTheEcuIsDisconnected()
    {
        using LoggerSession session = CreateSession();
        Assert.Equal(0, _work.Turns);

        await ConnectAsync(session);
        await WaitForMoreTurnsAsync(3);
        Assert.False(LastState().Reading);

        await session.RunAsync(new Command("disconnect"));

        Assert.True(_ecu.Closed);
        Assert.Equal(1, _work.TimesDisconnected);
        Assert.Empty(_ecu.Mistakes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhileLoggingEcuValues_TheRowsAndTheLogFileCarryOn(bool fastPolling)
    {
        SaveSettings(fastPolling);
        using LoggerSession session = CreateSession();
        await ConnectAsync(session);
        await session.RunAsync(new Command("setLogging", On: true));
        await TickAsync(session, EcuKey(), on: true);

        await WaitForMoreTurnsAsync(2);
        await WaitForMoreRowsAsync(3);

        Assert.True(LastState().Reading);
        await session.RunAsync(new Command("setLogging", On: false));
        string file = Assert.Single(LogFiles());
        Assert.True(File.ReadAllLines(file).Length > 3);
        Assert.Empty(_ecu.Mistakes);
    }

    [Fact]
    public async Task WhileLoggingOnlyADevice_TheWorkGetsTurns_AndLosingTheEcuLeavesTheDeviceAlone()
    {
        using LoggerSession session = CreateSession();
        await session.RunAsync(new Command("setLogging", On: true));
        await ReadADeviceAsync(session);
        await ConnectAsync(session); // the reader is already running, and is left as it is
        await WaitForMoreTurnsAsync(3);

        _work.Turn = _ => throw new TimeoutException("No answer.");
        await WaitUntilAsync(() => LastState().Ecu is null);

        StateMessage state = LastState();
        Assert.True(state.Reading);
        Assert.Single(state.Devices);
        Assert.Equal("Disconnected from the ECU, as it stopped answering. Connect again to carry on.", state.Status);
        Assert.Equal("Disconnected from the ECU", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
        Assert.Equal(1, _work.TimesDisconnected);
        await WaitForMoreRowsAsync(3);
        Assert.Single(LogFiles());
        Assert.True(_ecu.Closed);
        Assert.Empty(_ecu.Mistakes);
    }

    [Fact]
    public async Task TickingAndUnticking_NeverPutsTwoThreadsOnTheConnection()
    {
        using LoggerSession session = CreateSession();
        await ConnectAsync(session);
        string key = EcuKey();

        for (int i = 0; i < 10; i++)
        {
            await TickAsync(session, key, on: true);
            await WaitForMoreRowsAsync(2);
            await TickAsync(session, key, on: false);
            await WaitForMoreTurnsAsync(2);
        }

        Assert.Empty(_ecu.Mistakes);
        Assert.Empty(_messages.OfType<ErrorMessage>());
    }

    [Fact]
    public async Task ABadAnswerInATurn_WhileReading_KeepsTheEcuConnected()
    {
        _work.Turn = _ => throw new InvalidDataException("Bad bytes.");
        using LoggerSession session = CreateSession();
        _work.Wanted = false; // until it's reading, as five in a row with nothing read mean it's lost
        await ConnectAsync(session);
        await TickAsync(session, EcuKey(), on: true);
        _work.Wanted = true;

        await WaitUntilAsync(() => _work.AnswersFailed >= 1);
        await WaitForMoreRowsAsync(3);

        Assert.True(LastState().Reading);
        Assert.NotNull(LastState().Ecu);
        Assert.Empty(_messages.OfType<ErrorMessage>());
    }

    [Fact]
    public async Task ALostConnectionInATurn_WhileReadingBoth_DisconnectsOnlyTheEcu()
    {
        _work.Wanted = false;
        // Of a type that, from the reader itself, would leave the connection open.
        _work.Turn = _ => throw new FormatException("made up");
        using LoggerSession session = CreateSession();
        await ConnectAsync(session);
        await ReadADeviceAsync(session);
        await TickAsync(session, EcuKey(), on: true);
        await WaitForMoreRowsAsync(1);

        _work.Wanted = true;
        await WaitUntilAsync(() => LastState().Ecu is null);

        Assert.True(LastState().Reading);
        Assert.Single(LastState().Devices);
        Assert.Equal(1, _work.TimesDisconnected);
        Assert.Empty(_ecu.Mistakes);
    }

    [Fact]
    public async Task AfterTheEcuIsLost_ConnectingAgain_GivesTurnsAgain()
    {
        using LoggerSession session = CreateSession();
        _work.Turn = _ => throw new InvalidOperationException("The port is closed.");
        await ConnectAsync(session);
        await WaitUntilAsync(() => LastState().Ecu is null && _work.TimesDisconnected == 1);

        _work.Turn = ecu => ecu.ReadEcuInfo();
        session.OpenSimulator = _ => new SimulatedEcuConnection();
        await ConnectAsync(session);

        await WaitForMoreTurnsAsync(3);
        Assert.NotNull(LastState().Ecu);
    }

    [Fact]
    public async Task WorkThatFailsWhenDisconnected_DoesntStopTheDisconnect()
    {
        var work = new TestEcuWork { DisconnectedFailure = new InvalidOperationException("made up") };
        using LoggerSession session = CreateSession(work);
        await ConnectAsync(session);

        await session.RunAsync(new Command("disconnect"));

        Assert.Null(LastState().Ecu);
        Assert.Equal("Disconnected.", LastState().Status);
        Assert.Equal(1, work.TimesDisconnected);
    }

    [Fact]
    public async Task ClosingTheSession_StopsTheTurnsBeforeTheConnectionCloses()
    {
        LoggerSession session = CreateSession();
        await ConnectAsync(session);
        await WaitForMoreTurnsAsync(2);

        session.Dispose();

        Assert.True(_ecu.Closed);
        Assert.Empty(_ecu.Mistakes);
        Assert.Equal(1, _work.TimesDisconnected);
    }

    [Fact]
    public async Task ChangingFastPolling_WhileReadingEcuValues_KeepsTheRowsAndTheTurnsComing()
    {
        using LoggerSession session = CreateSession();
        await ConnectAsync(session);
        await TickAsync(session, EcuKey(), on: true);
        await WaitForMoreRowsAsync(2);

        await ChangeFastPollingAsync(session, on: true);
        await WaitForMoreTurnsAsync(2);
        await WaitForMoreRowsAsync(2);
        int startsWhileOn = _ecu.FastPollStarts;
        await ChangeFastPollingAsync(session, on: false);
        int startsOnceOff = _ecu.FastPollStarts;
        await WaitForMoreTurnsAsync(2);
        await WaitForMoreRowsAsync(2);

        Assert.True(startsWhileOn > 0);
        Assert.Equal(startsOnceOff, _ecu.FastPollStarts);
        Assert.True(LastState().Reading);
        Assert.Empty(_ecu.Mistakes);
        Assert.Empty(_messages.OfType<ErrorMessage>());
    }

    private Task ChangeFastPollingAsync(LoggerSession session, bool on)
    {
        AppSettings settings = AppSettings.Load(SettingsPath);
        settings.FastPolling = on;
        return session.RunAsync(new Command("saveSettings", Settings: settings));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectingAgain_WhileStillConnected_MovesTheTurnsToTheNewConnection(bool readingEcuValues)
    {
        var secondEcu = new WatchedEcu();
        using LoggerSession session = CreateSession();
        await ConnectAsync(session);
        if (readingEcuValues)
        {
            await TickAsync(session, EcuKey(), on: true);
        }
        await WaitForMoreTurnsAsync(1);

        session.OpenSimulator = _ => secondEcu;
        await ConnectAsync(session);
        await WaitForMoreTurnsAsync(2);

        Assert.True(_ecu.Closed);
        Assert.False(secondEcu.Closed);
        Assert.Equal(readingEcuValues, LastState().Reading);
        Assert.Equal(1, _work.TimesDisconnected);
        Assert.Empty(_ecu.Mistakes);
        Assert.Empty(secondEcu.Mistakes);
        Assert.Empty(_messages.OfType<ErrorMessage>());
    }

    [Fact]
    public async Task TheTurnsFailing_WhileACommandRuns_DisconnectsTheEcuOnce_AndTheDeviceIsStillRead()
    {
        using LoggerSession session = CreateSession();
        await ReadADeviceAsync(session);
        await ConnectAsync(session);
        await WaitForMoreTurnsAsync(1);
        string ecuKey = EcuKey();
        Task ticking = Task.CompletedTask;
        bool turnsFailed = false;
        // This runs in the middle of saving the settings, so the tick and the tidying up both wait
        // for that to finish. The tick, first in line, then finds the turns failed but not tidied up.
        session.SettingsSaved += () =>
        {
            ticking = TickAsync(session, ecuKey, on: true);
            _work.Turn = _ => throw new InvalidOperationException("The port is closed.");
            turnsFailed = SpinWait.SpinUntil(() => session.Turns.IsFaulted, TimeSpan.FromSeconds(20));
        };

        await session.RunAsync(new Command("saveSettings", Settings: AppSettings.Load(SettingsPath)));
        await ticking;
        Assert.True(turnsFailed);
        await WaitUntilAsync(() => LastState().Ecu is null);

        await WaitForMoreRowsAsync(3);
        Assert.True(LastState().Reading);
        Assert.Single(LastState().Devices);
        Assert.Equal("Disconnected from the ECU", Assert.Single(_messages.OfType<ErrorMessage>()).Title);
        Assert.Equal(1, _work.TimesDisconnected);
        Assert.True(_ecu.Closed);
        Assert.Empty(_ecu.Mistakes);
    }

    [Fact]
    public async Task SimulatorConnected_IsRaisedEachTime_BeforeAnyTurnOrRow()
    {
        var firstBytes = new ConcurrentQueue<byte>(); // what each turn read
        _work.Turn = ecu => firstBytes.Enqueue(ecu.ReadAddresses([0x9000])[0]);
        using LoggerSession session = CreateSession();
        session.OpenSimulator = _ => new SimulatedEcuConnection();
        var soFar = new List<(int Turns, int Rows)>(); // at each raise
        session.SimulatorConnected += simulator =>
        {
            soFar.Add((_work.Turns, RowsSoFar()));
            simulator.PutInMemory(0x9000, [0xA5]);
        };

        await ConnectAsync(session);
        await WaitForMoreTurnsAsync(2);
        await TickAsync(session, EcuKey(), on: true);
        await WaitForMoreRowsAsync(2);
        await session.RunAsync(new Command("disconnect"));
        (int Turns, int Rows) beforeConnectingAgain = (_work.Turns, RowsSoFar());
        await ConnectAsync(session); // the value is still ticked, so this starts reading it
        await WaitForMoreRowsAsync(2);
        await WaitForMoreTurnsAsync(1);
        await session.RunAsync(new Command("disconnect"));

        Assert.Equal([(0, 0), beforeConnectingAgain], soFar);
        Assert.All(firstBytes, value => Assert.Equal(0xA5, value));
    }

    [Fact]
    public async Task SimulatorConnected_IsNotRaised_ForAnotherKindOfConnection()
    {
        bool raised = false;
        using LoggerSession session = CreateSession(); // it opens a connection that isn't the simulator's own type
        session.SimulatorConnected += _ => raised = true;

        await ConnectAsync(session);

        Assert.NotNull(LastState().Ecu);
        Assert.False(raised);
    }

    [Fact]
    public async Task ASimulatorConnectedHandlerThatThrows_IsLogged_AndItConnectsAnyway()
    {
        var logs = new TestLoggerFactory();
        using LoggerSession session = CreateSession(logs: logs);
        session.OpenSimulator = _ => new SimulatedEcuConnection();
        session.SimulatorConnected += _ => throw new InvalidOperationException("made up");

        await ConnectAsync(session);

        Assert.NotNull(LastState().Ecu);
        await WaitForMoreTurnsAsync(1);
        Assert.Empty(_messages.OfType<ErrorMessage>());
        Assert.Contains(logs.Entries, e => e.Message == "Couldn't tell the rest of RomTrace that the simulator was connected");
    }
}
