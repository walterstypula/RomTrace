using System.Collections.Concurrent;
using RomTrace.Core;
using RomTrace.Session;
using RomTrace.Settings;

namespace RomTrace.Tests;

/// <summary>
/// A cable's driver or a device's plugin that never comes back from a call: the session gives up
/// on it, and every other command still works.
/// </summary>
public sealed class LoggerSessionStuckDriverTests : IDisposable
{
    private const string Simulator = "Simulator: around town";
    private const string RealCable = "Test cable";

    // Far longer than the session's limit in these tests, so reaching it means a command hung.
    private static readonly TimeSpan LongTime = TimeSpan.FromSeconds(20);

    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceStuck").FullName;
    private readonly ConcurrentQueue<UiMessage> _messages = new();
    private readonly StuckCable _cable = new();
    private readonly TestEcuWork _work = new();
    private readonly LoggerSession _session;

    public LoggerSessionStuckDriverTests()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.json"), Path.Combine(_folder, "logger.json"));
        TestPluginInstaller.Install(Path.Combine(_folder, "plugins"));
        string settingsPath = Path.Combine(_folder, "settings.json");
        new AppSettings
        {
            LogFolder = Path.Combine(_folder, "logs"),
            DefinitionFolders = [_folder],
            PluginFolders = [Path.Combine(_folder, "plugins")],
            ShowSimulator = true,
        }.Save(settingsPath);

        _session = new LoggerSession(settingsPath, cableFinders: [new OneCable(_cable)], ecuWork: _work)
        {
            LongestDriverWait = TimeSpan.FromSeconds(1),
        };
        _session.Send += _messages.Enqueue;
    }

    public void Dispose()
    {
        _cable.LetGo();
        _session.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // A loaded plugin DLL stays locked until the test run ends.
        }
    }

    [Fact]
    public async Task ConnectingThatGetsStuck_IsGivenUp_AndAnotherCableWorks()
    {
        _cable.GetStuck();

        await RunAsync(new Command("connect", Cable: RealCable));

        Assert.Equal("Not connected.", LastState().Status);
        Assert.Contains("stopped answering", LastError().Text);

        await RunAsync(new Command("connect", Cable: Simulator));
        Assert.StartsWith("Connected.", LastState().Status);
    }

    [Fact]
    public async Task ReadingThatGetsStuck_StopsByItself_AndTheSameCableWorksOnceTheDriverComesBack()
    {
        await RunAsync(new Command("connect", Cable: RealCable));
        await RunAsync(new Command("select", Key: LastState().Parameters[0].Key, On: true));
        await WaitUntilAsync(() => _messages.Any(message => message is RowMessage));

        _cable.GetStuck();
        await WaitUntilAsync(() => LastState().Ecu is null);
        Assert.Contains("stopped answering", LastError().Text);

        // The driver is still busy, so it mustn't be opened a second time.
        await RunAsync(new Command("connect", Cable: RealCable));
        Assert.Contains("still stuck", LastError().Text);

        _cable.LetGo();
        await WaitUntilAsync(async () =>
        {
            await RunAsync(new Command("connect", Cable: RealCable));
            return LastState().Ecu is not null;
        });
        Assert.True(_cable.Closed.IsSet); // the first connection, before the second was made
    }

    [Fact]
    public async Task DisconnectingWhileTheReaderIsStuck_Finishes()
    {
        await RunAsync(new Command("connect", Cable: RealCable));
        await RunAsync(new Command("select", Key: LastState().Parameters[0].Key, On: true));
        _cable.GetStuck();

        await RunAsync(new Command("disconnect"));

        Assert.Null(LastState().Ecu);
    }

    [Fact]
    public async Task DisconnectingThatGetsStuckClosing_Finishes()
    {
        await RunAsync(new Command("connect", Cable: RealCable));
        _cable.StuckWhenClosing = true;

        await RunAsync(new Command("disconnect"));

        Assert.Null(LastState().Ecu);
        Assert.Equal("Disconnected.", LastState().Status);
    }

    [Fact]
    public async Task OtherWorkThatGetsStuckWriting_IsDisconnected_AndTheWriteIsSentOnce()
    {
        await RunAsync(new Command("connect", Cable: RealCable));
        _cable.GetStuck();
        _work.Turn = ecu => ecu.WriteBlock(0x100, [1]);

        await WaitUntilAsync(() => LastState().Ecu is null);
        Assert.True(_work.AnswersFailed > 0);

        _cable.LetGo();
        Assert.True(_cable.Closed.Wait(LongTime));
        Assert.Equal(1, _cable.Writes);
    }

    [Fact]
    public async Task ClosingWhileACommandIsStuck_LeavesNothingReadingAfterwards()
    {
        _session.LongestDriverWait = TimeSpan.FromSeconds(12); // longer than closing waits for a command
        await RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        await RunAsync(new Command("select", Key: LastState().Parameters[0].Key, On: true));
        Assert.True(LastState().Reading);
        _cable.GetStuck();
        Task connecting = _session.RunAsync(new Command("connect", Cable: RealCable));

        _session.Dispose();

        Assert.False(connecting.IsCompleted);
        await connecting.WaitAsync(LongTime);
        Assert.False(LastState().Reading);
    }

    [Fact]
    public async Task Quit_DoesNotWaitForAStuckCommand()
    {
        _session.LongestDriverWait = TimeSpan.FromSeconds(5);
        bool quit = false;
        _session.QuitRequested += () => quit = true;
        _cable.GetStuck();
        Task connecting = _session.RunAsync(new Command("connect", Cable: RealCable));

        await RunAsync(new Command("quit"));

        Assert.True(quit);
        Assert.False(connecting.IsCompleted);
        _cable.LetGo();
        await connecting;
    }

    [Fact]
    public async Task ADeviceThatGetsStuckConnecting_IsGivenUp()
    {
        await RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "STUCK"));

        Assert.Equal("Couldn't connect to Fake Device.", LastState().Status);
        Assert.Contains("didn't answer on STUCK", LastError().Text);

        await RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "COM9"));
        Assert.StartsWith("Fake Device connected", LastState().Status);
    }

    [Fact]
    public async Task ADeviceThatConnectsTooLate_IsntTriedAgainUntilItsClosed()
    {
        await RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "SLOW"));
        Assert.Contains("didn't answer on SLOW", LastError().Text);

        await RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "SLOW"));
        Assert.Contains("still stuck", LastError().Text);

        // It connects after three seconds and is closed, so the port is tried again.
        await WaitUntilAsync(async () =>
        {
            await RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "SLOW"));
            return LastError().Text.Contains("didn't answer on SLOW");
        });
        Assert.Empty(LastState().Devices);
    }

    [Fact]
    public async Task ADeviceThatGetsStuckClosing_IsLeftToItself()
    {
        await RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "STUCKCLOSING"));

        await RunAsync(new Command("disconnectDevices"));

        Assert.Equal("Devices disconnected.", LastState().Status);

        // Its port is still in use, so it isn't tried again.
        await RunAsync(new Command("connectDevice", Device: "Fake Device", Port: "STUCKCLOSING"));
        Assert.Contains("still stuck", LastError().Text);
    }

    private Task RunAsync(Command command) => _session.RunAsync(command).WaitAsync(LongTime);

    private StateMessage LastState() => _messages.OfType<StateMessage>().Last();

    private ErrorMessage LastError() => _messages.OfType<ErrorMessage>().Last();

    private static Task WaitUntilAsync(Func<bool> isSo) => WaitUntilAsync(() => Task.FromResult(isSo()));

    private static async Task WaitUntilAsync(Func<Task<bool>> isSo)
    {
        DateTime giveUp = DateTime.Now + LongTime;
        while (!await isSo())
        {
            Assert.True(DateTime.Now < giveUp, "It never happened.");
            await Task.Delay(20);
        }
    }

    private sealed class OneCable(StuckCable cable) : ICableFinder
    {
        public IReadOnlyList<Cable> FindCables() => [new Cable(RealCable, _ => cable.Open())];
    }
}
