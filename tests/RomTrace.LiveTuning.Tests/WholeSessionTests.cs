using RomTrace.Core;
using RomTrace.Session;
using RomTrace.Settings;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// Live tuning with the simulator: on its own, and through the logger's own session while the ROM
/// is open in the ROM editor.
/// </summary>
public sealed class WholeSessionTests : IDisposable
{
    private readonly LiveSetup _setup = new();

    public void Dispose() => _setup.Dispose();

    private LoggerSession CreateSession()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.json"), Path.Combine(_setup.Folder, "logger.json"));
        string settingsPath = Path.Combine(_setup.Folder, "settings.json");
        new AppSettings
        {
            LogFolder = Path.Combine(_setup.Folder, "logs"),
            DefinitionFolders = [_setup.Folder],
            PluginFolders = [],
            ShowSimulator = true,
        }.Save(settingsPath);
        var session = new LoggerSession(settingsPath, ecuWork: _setup.Tuner);
        session.SimulatorConnected += _setup.Tuner.FillSimulator;
        return session;
    }

    private static Task ConnectAsync(LoggerSession session) =>
        session.RunAsync(new Command("connect", Cable: "Simulator: around town"));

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
    public async Task TheSimulator_IsFilledWithTheRomAsOpened()
    {
        await _setup.OpenAsync(PatchedRom.Make());
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 1);
        using var simulator = new SimulatedEcuConnection();

        _setup.Tuner.FillSimulator(simulator);

        byte[] ram = simulator.ReadAddresses(Enumerable.Range(0xFF8010, 16).ToArray());
        Assert.Equal([.. PatchedRom.Make()[PatchedRom.TimingAt..(PatchedRom.TimingAt + 15)], 0], ram);
    }

    [Fact]
    public async Task ConnectedToTheSimulator_TheTablesAreCompared_AndTheRomCanStartFromTheCar()
    {
        await _setup.OpenAsync(PatchedRom.Make());
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 1); // so it isn't in the "car"
        using LoggerSession session = CreateSession();

        await ConnectAsync(session);
        await WaitUntilAsync(() => _setup.Tuner.State.Tables.All(table => table.State != LiveTableStates.NotChecked));

        LiveTableInfo timing = _setup.Table(PatchedRom.Timing);
        Assert.Equal((LiveTableStates.Differs, 1), (timing.State, timing.CellsDiffering));
        Assert.Equal(LiveTableStates.InStep, _setup.Table(PatchedRom.Fuel).State);
        Assert.Equal(LiveTableStates.InStep, _setup.Table(PatchedRom.Boost).State);

        await new StartFromCar(_setup.Tuner, _setup.RomSession).RunAsync(_setup.Command("live.startFrom", PatchedRom.Timing, "car"));
        Assert.Equal(PatchedRom.Make()[PatchedRom.TimingAt], _setup.Rom.ReadBytes(PatchedRom.TimingAt, 1)[0]);
        Assert.Equal(LiveTableStates.InStep, _setup.Table(PatchedRom.Timing).State);

        await session.RunAsync(new Command("disconnect"));
        Assert.All(_setup.Tuner.State.Tables, table => Assert.Equal(LiveTableStates.NotChecked, table.State));
    }

    [Fact]
    public async Task ARomOpenedAfterTheSimulatorIsConnected_IsntInIt_UntilItsConnectedAgain()
    {
        using LoggerSession session = CreateSession();
        await ConnectAsync(session);

        await _setup.OpenAsync(PatchedRom.Make());
        await WaitUntilAsync(() => _setup.Tuner.State.Problem != "");
        Assert.StartsWith("The car has no", _setup.Tuner.State.Problem);

        await session.RunAsync(new Command("disconnect"));
        await ConnectAsync(session);
        await WaitUntilAsync(() => _setup.Tuner.State.Tables.All(table => table.State == LiveTableStates.InStep));
    }
}
