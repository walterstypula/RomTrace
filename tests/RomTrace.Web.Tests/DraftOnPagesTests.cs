using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using RomTrace.Core;
using RomTrace.Definitions.Json;
using RomTrace.PatchDataFinder;
using RomTrace.PatchMaker;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchMaker.Tests;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Session;
using RomTrace.Settings;
using static RomTrace.Web.Tests.TestSite;
using MadeUpRom = RomTrace.PatchDataFinder.Tests.MadeUpRom;

namespace RomTrace.Web.Tests;

/// <summary>
/// Drafting the open ROM's patch data file from the page. The server is in memory.
/// </summary>
public sealed class DraftOnPagesTests : IAsyncLifetime
{
    private const string Simulator = "Simulator: around town";
    private const string PretendCar = "Pretend car"; // with the simulator behind it, but not named as one

    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceDraftPages").FullName;
    private readonly LoggerSession _session;
    private readonly RomSession _romSession;
    private readonly WebApplication _app;

    public DraftOnPagesTests()
    {
        File.WriteAllText(Path.Combine(_folder, "definition.json"), MadeUpRom.Definition());
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.json"), Path.Combine(_folder, "logger.json"));
        string settingsPath = Path.Combine(_folder, "settings.json");
        new AppSettings { LogFolder = Path.Combine(_folder, "logs"), DefinitionFolders = [_folder], PluginFolders = [], ShowSimulator = true }.Save(settingsPath);
        _session = new LoggerSession(settingsPath, cableFinders: [new PretendCarFinder()]);
        _romSession = new RomSession(() => _folder, [new JsonDefinitionFormat()]);
        _app = BuildApp(_session, _romSession, new ReplaySession(() => _folder, () => null));
        ClientHub hub = _app.Services.GetRequiredService<ClientHub>();
        var patch = new OpenRomPatch(_romSession, new RomPatcher(DataFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));
        _ = new PatchOnPages(patch, hub);
        _ = new DraftOnPages(new OpenRomDraft(_romSession, DataFolder), patch, _session, hub);
    }

    private string DataFolder => Path.Combine(_folder, "patch-data");

    private string DataFile => Path.Combine(DataFolder, MadeUpRom.InternalId + ".json");

    public Task InitializeAsync() => _app.StartAsync();

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _session.Dispose();
        TestFolder.Delete(_folder);
    }

    private sealed class PretendCarFinder : ICableFinder
    {
        public IReadOnlyList<Cable> FindCables() => [new Cable(PretendCar, _ => new SimulatedEcuConnection())];
    }

    [Fact]
    public async Task ADraft_IsMade_ThenThePatchFromIt_ThenItsChecked()
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync(_app);

        await SendCommandAsync(socket, new { type = "patchDraft.look", romNumber = 1 });
        JsonElement offer = await ReceiveAsync(socket, "patchDraftOffer");
        Assert.Equal(["canDraft", "romId", "romIdText", "romNumber", "type", "whyNot"], NamesIn(offer));
        Assert.True(offer.GetProperty("canDraft").GetBoolean());

        await SendCommandAsync(socket, new { type = "patchDraft.make", romNumber = 1, romId = offer.GetProperty("romId").GetString() });
        JsonElement result = await ReceiveAsync(socket, "patchDraftResult");
        Assert.Equal(["file", "freeRam", "freeRom", "leftOut", "missing", "problem", "romNumber", "tables", "type"], NamesIn(result));
        Assert.Equal("", result.GetProperty("problem").GetString());
        Assert.Equal(DataFile, result.GetProperty("file").GetString());

        JsonElement drafted = await ReceiveAsync(socket, "patchState", state => state.GetProperty("tables").GetArrayLength() > 0);
        Assert.Equal("", drafted.GetProperty("problem").GetString());
        string[] toCheck = TextsIn(drafted, "toCheck");
        Assert.NotEmpty(toCheck);

        string[] tables = drafted.GetProperty("tables").EnumerateArray().Select(table => table.GetProperty("name").GetString()!).ToArray();
        await SendCommandAsync(socket, new { type = "patch.make", romNumber = 1, tables });
        JsonElement patched = await ReceiveAsync(socket, "patchState", state => state.GetProperty("hasPatch").GetBoolean());
        Assert.Equal(toCheck, TextsIn(patched, "toCheck"));

        await SendCommandAsync(socket, new { type = "patchDraft.checked", romNumber = 1, toCheck });
        JsonElement isChecked = await ReceiveAsync(socket, "patchState", state => state.GetProperty("toCheck").GetArrayLength() == 0);
        Assert.True(isChecked.GetProperty("hasPatch").GetBoolean());
        Assert.Equal("", isChecked.GetProperty("problem").GetString());
    }

    [Fact]
    public async Task TwoPages_BothAskingForADraft_AreEachToldOfBothAnswers()
    {
        await OpenRomAsync();
        using WebSocket first = await ConnectPageAsync(_app);
        using WebSocket second = await ConnectPageAsync(_app);
        // Each page is in once it has its first message.
        await ReceiveAsync(first, "state");
        await ReceiveAsync(second, "state");
        var command = new { type = "patchDraft.make", romNumber = 1, romId = MadeUpRom.RomId };

        await SendCommandAsync(first, command);
        await SendCommandAsync(second, command);

        foreach (WebSocket page in new[] { first, second })
        {
            string?[] files =
            [
                (await ReceiveAsync(page, "patchDraftResult")).GetProperty("file").GetString(),
                (await ReceiveAsync(page, "patchDraftResult")).GetProperty("file").GetString(),
            ];
            Assert.Equal(["", DataFile], files.Order());
        }
    }

    [Fact]
    public async Task WhileItsBusy_ThePagesOtherCommandsAreAnswered()
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync(_app);
        await ReceiveAsync(socket, "state");
        using var letGo = new ManualResetEventSlim();
        var isHeld = new TaskCompletionSource();
        // The draft can't be made for as long as something else has the ROM.
        Task holding = Task.Run(() => _romSession.EditOpenRomAsync(1, changedBy: null, LongWait, _ =>
        {
            isHeld.SetResult();
            letGo.Wait(HoldLimit);
            return new RomEdit<bool>(true);
        }));
        await isHeld.Task;

        await SendCommandAsync(socket, new { type = "patchDraft.make", romNumber = 1, romId = MadeUpRom.RomId });
        await SendCommandAsync(socket, new { type = "refreshCables" });

        JsonElement next = await ReceiveAsync(socket);
        while (TypeOf(next) != "state")
        {
            Assert.NotEqual("patchDraftResult", TypeOf(next));
            next = await ReceiveAsync(socket);
        }
        letGo.Set();
        await holding;
        JsonElement result = await ReceiveAsync(socket, "patchDraftResult");
        Assert.Equal("", result.GetProperty("problem").GetString());
    }

    [Theory]
    [InlineData(PretendCar, "", "The connected car gives 2F12785206, but the ROM's definition says 0102030405.")]
    [InlineData(Simulator, "0102030405", "From the ROM's definition.")]
    public async Task TheConnectedCarsRomId_IsUsed_ButNeverTheSimulators(string cable, string romId, string romIdText)
    {
        await OpenRomAsync();
        await _session.RunAsync(new Command("connect", Cable: cable));
        using WebSocket socket = await ConnectPageAsync(_app);

        await SendCommandAsync(socket, new { type = "patchDraft.look", romNumber = 1 });

        JsonElement offer = await ReceiveAsync(socket, "patchDraftOffer");
        Assert.Equal(romId, offer.GetProperty("romId").GetString());
        Assert.StartsWith(romIdText, offer.GetProperty("romIdText").GetString());
    }

    [Fact]
    public async Task ADraftThatCantBeMade_IsAnswered()
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync(_app);

        await SendCommandAsync(socket, new { type = "patchDraft.make", romNumber = 7, romId = MadeUpRom.RomId });

        JsonElement result = await ReceiveAsync(socket, "patchDraftResult");
        Assert.Equal(7, result.GetProperty("romNumber").GetInt32());
        Assert.NotEqual("", result.GetProperty("problem").GetString());
        Assert.False(File.Exists(DataFile));
    }

    [Fact]
    public async Task ChecksThatArentTheFiles_AreRefused_AndTheStateIsSentAgain()
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync(_app);
        await SendCommandAsync(socket, new { type = "patchDraft.make", romNumber = 1, romId = MadeUpRom.RomId });
        await ReceiveAsync(socket, "patchState", state => state.GetProperty("toCheck").GetArrayLength() > 0);

        await SendCommandAsync(socket, new { type = "patchDraft.checked", romNumber = 1, toCheck = new[] { "Something else" } });

        JsonElement error = await ReceiveAsync(socket, "error");
        Assert.Equal("Couldn't take the checks out of the patch data file", error.GetProperty("title").GetString());
        JsonElement state = await ReceiveAsync(socket, "patchState");
        Assert.NotEqual(0, state.GetProperty("toCheck").GetArrayLength());
    }

    [Theory]
    [InlineData("patchDraft.look", "Couldn't see if a draft can be made")]
    [InlineData("patchDraft.other", "Couldn't do that")]
    public async Task WhatCantBeDone_IsSaid(string type, string title)
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync(_app);

        await SendCommandAsync(socket, new { type, romNumber = 7 });

        JsonElement error = await ReceiveAsync(socket, "error");
        Assert.Equal(title, error.GetProperty("title").GetString());
    }

    private static string[] TextsIn(JsonElement message, string name) =>
        message.GetProperty(name).EnumerateArray().Select(text => text.GetString()!).ToArray();

    private async Task OpenRomAsync()
    {
        string path = Path.Combine(_folder, "test.bin");
        File.WriteAllBytes(path, MadeUpRom.Build());
        await _romSession.RunAsync(new RomCommand("rom.open", File: path));
    }

    private static Task SendCommandAsync(WebSocket socket, object command) => SendAsync(socket, JsonSerializer.Serialize(command));
}
