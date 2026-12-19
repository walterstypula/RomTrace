using System.Buffers.Binary;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RomTrace.Core;
using RomTrace.Definitions.Json;
using RomTrace.LiveTuning;
using RomTrace.PatchMaker;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchMaker.Tests;
using RomTrace.PatchRecord;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Session;
using RomTrace.Settings;

namespace RomTrace.Web.Tests;

/// <summary>
/// The whole way: a patch is made in the open ROM, saved as a new file, that file is
/// opened again, and live tuning finds the patch with the simulator as the car. Set
/// up as in the real app, with the server in memory.
/// </summary>
public sealed class MadePatchToLiveTuningTests : IAsyncLifetime
{
    private const string SimulatorsRomId = "2F12785206"; // the one the simulator gives
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(20);

    private readonly string _folder = Directory.CreateTempSubdirectory("RomTracePatchLive").FullName;
    private readonly LiveTuner _tuner = new();
    private readonly LoggerSession _session;
    private readonly RomSession _romSession;
    private readonly OpenRomPatch _patch;
    private readonly WebApplication _app;

    public MadePatchToLiveTuningTests()
    {
        // The made-up ROM says it's for the ECU the simulator pretends to be.
        File.WriteAllText(Path.Combine(_folder, "definition.json"), MadeUpRom.Definition.Replace("0102030405", SimulatorsRomId));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.json"), Path.Combine(_folder, "logger.json"));
        string dataFolder = Path.Combine(_folder, "patch-data");
        Directory.CreateDirectory(dataFolder);
        File.WriteAllText(Path.Combine(dataFolder, PatchDataText.InternalId + ".json"), PatchDataText.Good.Replace("0102030405", SimulatorsRomId));
        string settingsPath = Path.Combine(_folder, "settings.json");
        new AppSettings { LogFolder = Path.Combine(_folder, "logs"), DefinitionFolders = [_folder], PluginFolders = [], ShowSimulator = true }.Save(settingsPath);
        _session = new LoggerSession(settingsPath, ecuWork: _tuner);
        _romSession = new RomSession(() => _folder, [new JsonDefinitionFormat()]);
        _patch = new OpenRomPatch(_romSession, new RomPatcher(dataFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(_session);
        builder.Services.AddSingleton(_romSession);
        builder.Services.AddSingleton(new ReplaySession(() => _folder, () => null));
        builder.Services.AddSingleton<ClientHub>();
        _app = builder.Build();
        ClientHub hub = _app.Services.GetRequiredService<ClientHub>();
        _ = new LiveOnPages(_tuner, _session, _romSession, hub);
        _ = new PatchOnPages(_patch, hub);
    }

    public Task InitializeAsync() => _app.StartAsync();

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _session.Dispose();
        TestFolder.Delete(_folder);
    }

    [Fact]
    public async Task ANewPatch_SavedAndOpenedAgain_IsFoundByLiveTuning_AndTheSimulatorHoldsWhatTheStartUpMakes()
    {
        string originalPath = await OpenAsync("car.bin", MadeUpRom.Make());
        byte[] original = File.ReadAllBytes(originalPath);
        await WaitUntilAsync(() => _tuner.State.Patch == "none" && _patch.State.RomNumber == _romSession.OpenRomNumber);
        Assert.Empty(_tuner.State.Tables);

        // Making the patch in the open ROM is seen by live tuning at once, before anything is saved.
        await _patch.MakeAsync(new PatchCommand("patch.make", _romSession.OpenRomNumber, MadeUpRom.All));
        await WaitUntilAsync(() => _tuner.State.Patch == "ok");
        Assert.Equal(MadeUpRom.All.Order(), _tuner.State.Tables.Select(table => table.Name).Order());

        string savedPath = Path.Combine(_folder, "car patched.bin"); // a name with a space
        await _romSession.RunAsync(new RomCommand("rom.saveAs", File: savedPath));
        Assert.Equal(original, File.ReadAllBytes(originalPath)); // never over the original
        byte[] saved = File.ReadAllBytes(savedPath);
        FoundPatchRecord found = PatchRecordFinder.Find(saved);
        Assert.Equal(PatchRecordStatus.Ok, found.Status);
        Assert.Equal(SimulatorsRomId, found.Patch!.RomId);

        // Opened again, as the user would a day later.
        int numberBefore = _romSession.OpenRomNumber;
        await _romSession.RunAsync(new RomCommand("rom.open", File: savedPath));
        Assert.NotEqual(numberBefore, _romSession.OpenRomNumber);
        await WaitUntilAsync(() => _tuner.State.RomNumber == _romSession.OpenRomNumber && _tuner.State.Patch == "ok");
        Assert.Equal(found.Patch.PatchNumber, _tuner.State.PatchNumber);
        Assert.Equal(SimulatorsRomId, _tuner.State.RomId);
        await WaitUntilAsync(() => _patch.State.RomNumber == _romSession.OpenRomNumber && _patch.State.HasPatch);
        Assert.Equal([true, true, true, true], _patch.State.Tables.Select(table => table.Picked)); // what it covers

        await _session.RunAsync(new Command("connect", Cable: "Simulator: around town"));
        await WaitUntilAsync(() => _tuner.State.Tables.Count == 4 && _tuner.State.Tables.All(table => table.State == LiveTableStates.InStep));
        Assert.Equal("", _tuner.State.Problem);

        // What the simulator pretends the car holds after start-up is what the real routine
        // makes, run on a processor: so the page shows what the car will hold.
        Assert.Equal(RamAfterStartUp(saved, found.Patch), SimulatorsRam(found.Patch));
    }

    [Fact]
    public async Task ThePatch_TakenOutAndMadeAgainWithAnotherChoice_IsAnotherPatchToLiveTuning()
    {
        await OpenAsync("car.bin", MadeUpRom.Make());
        await _patch.MakeAsync(new PatchCommand("patch.make", _romSession.OpenRomNumber, MadeUpRom.All));
        await WaitUntilAsync(() => _tuner.State.Patch == "ok");
        uint first = _tuner.State.PatchNumber!.Value;

        await _patch.TakeOutAsync(new PatchCommand("patch.takeOut", _romSession.OpenRomNumber));
        await WaitUntilAsync(() => _tuner.State.Patch == "none");
        Assert.Empty(_tuner.State.Tables);
        Assert.Null(_tuner.State.PatchNumber);

        await _patch.MakeAsync(new PatchCommand("patch.make", _romSession.OpenRomNumber, [MadeUpRom.Fuel]));
        await WaitUntilAsync(() => _tuner.State.Patch == "ok");
        Assert.Equal([MadeUpRom.Fuel], _tuner.State.Tables.Select(table => table.Name));
        Assert.NotEqual(first, _tuner.State.PatchNumber); // another patch, so another car's marker can't pass for it

        await _session.RunAsync(new Command("connect", Cable: "Simulator: around town"));
        await WaitUntilAsync(() => _tuner.State.Tables.All(table => table.State == LiveTableStates.InStep));
        Assert.Equal(LiveTableStates.InStep, _tuner.State.Tables.Single().State);
    }

    [Fact]
    public async Task APatchUndone_ReturnsLiveTuningToNoPatch_WithTheSimulatorStillConnected()
    {
        await OpenAsync("car.bin", MadeUpRom.Make());
        await _session.RunAsync(new Command("connect", Cable: "Simulator: around town"));
        await _patch.MakeAsync(new PatchCommand("patch.make", _romSession.OpenRomNumber, MadeUpRom.All));
        await WaitUntilAsync(() => _tuner.State.Patch == "ok");

        await _romSession.RunAsync(new RomCommand("rom.undo"));

        await WaitUntilAsync(() => _tuner.State.Patch == "none");
        Assert.Empty(_tuner.State.Tables);
        await _romSession.RunAsync(new RomCommand("rom.redo"));
        await WaitUntilAsync(() => _tuner.State.Patch == "ok");
        Assert.Equal(4, _tuner.State.Tables.Count);
    }

    private byte[] RamAfterStartUp(byte[] rom, RomPatch patch)
    {
        var runner = new Sh2eRunner();
        uint startUp = BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(0x1000, 4)); // the start-up pointer
        byte[] ram = new byte[runner.RamLength]; // cleared, as the ECU's own function does
        RomRun run = runner.Run(rom, startUp, ram, seed: 1, mostSteps: 100_000);
        Assert.Null(run.Problem);
        return run.Ram.AsSpan((int)(patch.Ram.Start - runner.RamStart), (int)patch.Ram.Length).ToArray();
    }

    private byte[] SimulatorsRam(RomPatch patch)
    {
        var simulator = new SimulatedEcuConnection();
        _tuner.FillSimulator(simulator);
        int[] addresses = Enumerable.Range((int)(patch.Ram.Start & 0xFFFFFF), (int)patch.Ram.Length).ToArray();
        return simulator.ReadAddresses(addresses);
    }

    private async Task<string> OpenAsync(string name, byte[] bytes)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, bytes);
        await _romSession.RunAsync(new RomCommand("rom.open", File: path));
        return path;
    }

    private static async Task WaitUntilAsync(Func<bool> isSo)
    {
        using var limit = new CancellationTokenSource(LongWait);
        while (!isSo())
        {
            await Task.Delay(10, limit.Token);
        }
    }
}
