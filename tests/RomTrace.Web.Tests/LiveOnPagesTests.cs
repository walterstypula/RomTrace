using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RomTrace.Definitions.Json;
using RomTrace.LiveTuning;
using RomTrace.LiveTuning.Tests;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Session;
using RomTrace.Settings;

namespace RomTrace.Web.Tests;

/// <summary>
/// What the page is told about live tuning, and what it can ask for, with the simulator as the
/// car. The server is in memory.
/// </summary>
public sealed class LiveOnPagesTests : IAsyncLifetime
{
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(20);

    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceLivePages").FullName;
    private readonly LiveTuner _tuner = new();
    private readonly LoggerSession _session;
    private readonly RomSession _romSession;
    private readonly WebApplication _app;

    public LiveOnPagesTests()
    {
        File.WriteAllText(Path.Combine(_folder, "definition.json"), PatchedRom.Definition());
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.json"), Path.Combine(_folder, "logger.json"));
        string settingsPath = Path.Combine(_folder, "settings.json");
        new AppSettings { LogFolder = Path.Combine(_folder, "logs"), DefinitionFolders = [_folder], PluginFolders = [], ShowSimulator = true }.Save(settingsPath);
        _session = new LoggerSession(settingsPath, ecuWork: _tuner);
        string recipesPath = Path.Combine(_folder, "recipes.json");
        File.WriteAllText(recipesPath, $$"""
            {
              "formatVersion": 2,
              "stacks": [
                { "name": "Test Total", "base": ["Not In This ROM", "{{PatchedRom.Boost}}"], "parts": [ { "tables": ["{{PatchedRom.Timing}}"], "way": "add" } ] },
                { "name": "{{PatchedRom.Timing}}", "base": ["{{PatchedRom.Boost}}"], "parts": [ { "tables": ["{{PatchedRom.Fuel}}"], "way": "add" } ] }
              ]
            }
            """);
        _romSession = new RomSession(() => _folder, [new JsonDefinitionFormat()], recipesPath: recipesPath);
        _app = BuildApp();
    }

    // The same setup as Program.cs, but in memory.
    private WebApplication BuildApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(_session);
        builder.Services.AddSingleton(_romSession);
        builder.Services.AddSingleton(new ReplaySession(() => _folder, () => null));
        builder.Services.AddSingleton<ClientHub>();
        WebApplication app = builder.Build();
        app.UseWebSockets();
        app.Map("/ws", (HttpContext context, ClientHub hub) => hub.AcceptAsync(context));
        _ = new LiveOnPages(_tuner, _session, _romSession, app.Services.GetRequiredService<ClientHub>());
        return app;
    }

    public Task InitializeAsync() => _app.StartAsync();

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _session.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private async Task OpenRomAsync()
    {
        string path = Path.Combine(_folder, "test.bin");
        File.WriteAllBytes(path, PatchedRom.Make());
        await _romSession.RunAsync(new RomCommand("rom.open", File: path));
    }

    private Task ChangeFirstTimingCellAsync() =>
        _romSession.RunAsync(new RomCommand("rom.set", Table: PatchedRom.Timing, Part: "cells", Indexes: [0], Value: "20"));

    private Task ConnectSimulatorAsync() => _session.RunAsync(new Command("connect", Cable: "Simulator: around town"));

    private async Task<WebSocket> ConnectPageAsync()
    {
        WebSocketClient client = _app.GetTestServer().CreateWebSocketClient();
        client.ConfigureRequest = request => request.Headers.Origin = "http://localhost:5280";
        return await client.ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);
    }

    private static Task SendAsync(WebSocket socket, string type, string table,
        string? from = null, uint patchNumber = PatchedRom.PatchNumber, bool? on = null, int? cells = null)
    {
        string json = JsonSerializer.Serialize(new { type, romNumber = 1, patchNumber, table, from, on, cells });
        return socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    // The next message of this type that the test is waiting for. Any other that comes first is
    // passed over.
    private static async Task<JsonElement> ReceiveAsync(WebSocket socket, string type, Func<JsonElement, bool>? isIt = null)
    {
        using var limit = new CancellationTokenSource(LongWait);
        while (true)
        {
            JsonElement message = await ReceiveAnyAsync(socket, limit.Token);
            if (message.GetProperty("type").GetString() == type && (isIt is null || isIt(message)))
            {
                return message;
            }
        }
    }

    private static async Task<JsonElement> ReceiveAnyAsync(WebSocket socket, CancellationToken limit)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, limit);
            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        using JsonDocument json = JsonDocument.Parse(message.ToArray());
        return json.RootElement.Clone();
    }

    private static JsonElement Table(JsonElement liveState, string name) =>
        liveState.GetProperty("tables").EnumerateArray().Single(table => table.GetProperty("name").GetString() == name);

    private static Func<JsonElement, bool> TableIs(string name, string state) => liveState =>
        liveState.GetProperty("tables").GetArrayLength() > 0 && Table(liveState, name).GetProperty("state").GetString() == state;

    private static string[] NamesIn(JsonElement thing) => thing.EnumerateObject().Select(property => property.Name).Order().ToArray();

    private async Task WaitUntilAsync(Func<LiveStateMessage, bool> isSo)
    {
        using var limit = new CancellationTokenSource(LongWait);
        while (!isSo(_tuner.State))
        {
            await Task.Delay(10, limit.Token);
        }
    }

    private static bool IsFromTheEcu(JsonElement parameter) => parameter.GetProperty("source").GetString() == "ECU";

    private static bool HasEcuValues(JsonElement state) => state.GetProperty("parameters").EnumerateArray().Any(IsFromTheEcu);

    private static bool IsChecked(LiveStateMessage state, string name) =>
        state.Tables.Single(table => table.Name == name).State != LiveTableStates.NotChecked;

    [Fact]
    public async Task ANewPage_IsToldTheState()
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync();

        JsonElement state = await ReceiveAsync(socket, "liveState");

        Assert.Equal(["patch", "patchNumber", "problem", "romId", "romNumber", "tables", "type", "writing", "writingText"], NamesIn(state));
        Assert.Equal(1, state.GetProperty("romNumber").GetInt32());
        Assert.Equal(PatchedRom.PatchNumber, state.GetProperty("patchNumber").GetUInt32());
        Assert.Equal("ok", state.GetProperty("patch").GetString());
        Assert.Equal("off", state.GetProperty("writing").GetString());
        JsonElement timing = Table(state, PatchedRom.Timing);
        Assert.Equal(["canStartFromTable", "cellsDiffering", "cellsPastLimits", "name", "state", "text", "waitingCells"], NamesIn(timing));
        Assert.Equal("notChecked", timing.GetProperty("state").GetString());
    }

    [Fact]
    public async Task ADifference_IsShown_AndStartingFromTheCarPutsItRight()
    {
        await OpenRomAsync();
        await ChangeFirstTimingCellAsync();
        using WebSocket socket = await ConnectPageAsync();

        await ConnectSimulatorAsync(); // filled with the ROM as it was opened
        JsonElement differs = await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Timing, "differs"));
        Assert.Equal(1, Table(differs, PatchedRom.Timing).GetProperty("cellsDiffering").GetInt32());

        await SendAsync(socket, "live.startFrom", PatchedRom.Timing, from: "car");
        await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Timing, "inStep"));
    }

    [Fact]
    public async Task ReadAgain_ReadsTheTableAgain()
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync();
        await ConnectSimulatorAsync();
        await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Boost, "inStep")); // the last one read

        await SendAsync(socket, "live.readAgain", PatchedRom.Timing);

        await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Timing, "notChecked"));
        await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Timing, "inStep"));
    }

    [Theory]
    [InlineData("live.startFrom", "table", PatchedRom.PatchNumber, "Couldn't start from this table", "Writing to the car is off")]
    [InlineData("live.startFrom", "car", PatchedRom.PatchNumber, "Couldn't start from the car", "hasn't all been read from the car")]
    [InlineData("live.startFrom", "car", 99u, "Couldn't start from the car", "for another ROM or patch")]
    [InlineData("live.readAgain", null, 99u, "Couldn't read the table again", "for another ROM or patch")]
    [InlineData("live.startFrom", "both", PatchedRom.PatchNumber, "Couldn't start from the car", "doesn't say")]
    [InlineData("live.allowWriting", null, PatchedRom.PatchNumber, "Couldn't turn on writing", "doesn't say")]
    [InlineData("live.other", null, PatchedRom.PatchNumber, "Couldn't do that", "There's no command")]
    public async Task WhatCantBeDone_IsSaid_AndTheStateIsSentAgain(string type, string? from, uint patchNumber, string title, string text)
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync();

        await SendAsync(socket, type, PatchedRom.Timing, from, patchNumber);

        JsonElement error = await ReceiveAsync(socket, "error");
        Assert.Equal(title, error.GetProperty("title").GetString());
        Assert.Contains(text, error.GetProperty("text").GetString());
        await ReceiveAsync(socket, "liveState");
    }

    [Fact]
    public async Task WithACombinedTableOnScreen_ItsBaseTableIsTheOneRead()
    {
        await OpenRomAsync();
        _tuner.SayIfLogFileIsOpen(true); // so only the table on screen isn't waiting
        Assert.False(_tuner.HasWork);

        await _romSession.RunAsync(new RomCommand("rom.openTable", Table: "Test Total"));

        Assert.Equal("Not read from the car yet.", _tuner.State.Tables.Single(table => table.Name == PatchedRom.Boost).Text);
        Assert.StartsWith("Waiting", _tuner.State.Tables.Single(table => table.Name == PatchedRom.Timing).Text);
    }

    [Fact]
    public async Task ARomTableWithTheNameOfACombinedOne_IsTheOneRead()
    {
        await OpenRomAsync();
        _tuner.SayIfLogFileIsOpen(true); // so only the table on screen isn't waiting

        await _romSession.RunAsync(new RomCommand("rom.openTable", Table: PatchedRom.Timing));

        Assert.Equal("Not read from the car yet.", _tuner.State.Tables.Single(table => table.Name == PatchedRom.Timing).Text);
        Assert.StartsWith("Waiting", _tuner.State.Tables.Single(table => table.Name == PatchedRom.Boost).Text);
    }

    [Fact]
    public async Task WhileALogFileIsWritten_OnlyTheTableOnScreenIsRead()
    {
        await OpenRomAsync();
        await _romSession.RunAsync(new RomCommand("rom.openTable", Table: PatchedRom.Boost));
        using WebSocket socket = await ConnectPageAsync();
        await ConnectSimulatorAsync();
        JsonElement connected = await ReceiveAsync(socket, "state", HasEcuValues);
        string key = connected.GetProperty("parameters").EnumerateArray().First(IsFromTheEcu).GetProperty("key").GetString()!;

        // Connected again with logging on and a value ticked, so the log file is there from the start.
        await _session.RunAsync(new Command("setLogging", On: true));
        await _session.RunAsync(new Command("select", Key: key, On: true));
        await _session.RunAsync(new Command("disconnect"));
        await ConnectSimulatorAsync();
        await WaitUntilAsync(state => IsChecked(state, PatchedRom.Boost));

        // The others may have been begun before the file was, but can't be finished while it's open.
        Assert.False(IsChecked(_tuner.State, PatchedRom.Fuel));
        Assert.StartsWith("Waiting", _tuner.State.Tables.Single(table => table.Name == PatchedRom.Fuel).Text);

        await _session.RunAsync(new Command("setLogging", On: false));
        await WaitUntilAsync(state => IsChecked(state, PatchedRom.Fuel));
    }

    // Turns writing on from this page, with every table in step.
    private async Task TurnOnWritingAsync(WebSocket socket)
    {
        await ConnectSimulatorAsync();
        await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Boost, "inStep")); // the last one read
        await SendAsync(socket, "live.allowWriting", "", on: true);
        await ReceiveAsync(socket, "liveState", state => state.GetProperty("writing").GetString() == "on");
    }

    [Fact]
    public async Task WritingTurnedOn_SendsAChange_UntilItsTurnedOff()
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync();
        await TurnOnWritingAsync(socket);
        await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Timing, "inStep")); // all are read again

        await ChangeFirstTimingCellAsync();
        await ReceiveAsync(socket, "liveState", state => Table(state, PatchedRom.Timing).GetProperty("waitingCells").GetInt32() == 1);
        await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Timing, "inStep"));

        await SendAsync(socket, "live.allowWriting", "", on: false);
        await ReceiveAsync(socket, "liveState", state => state.GetProperty("writing").GetString() == "ask");
        await _romSession.RunAsync(new RomCommand("rom.undo"));
        await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Timing, "differs"));
    }

    [Fact]
    public async Task StartingFromTheTable_SendsItToTheCar()
    {
        await OpenRomAsync();
        await ChangeFirstTimingCellAsync();
        using WebSocket socket = await ConnectPageAsync();
        await TurnOnWritingAsync(socket);
        await ReceiveAsync(socket, "liveState", state => Table(state, PatchedRom.Timing).GetProperty("canStartFromTable").GetBoolean());

        await SendAsync(socket, "live.startFrom", PatchedRom.Timing, from: "table", cells: 1);

        await ReceiveAsync(socket, "liveState", TableIs(PatchedRom.Timing, "inStep"));
        byte inRom = await _romSession.EditOpenRomAsync(1, null, LongWait, open => new RomEdit<byte>(open.Rom.ReadBytes(PatchedRom.TimingAt, 1)[0]));
        Assert.Equal(60, inRom); // the ROM kept its change
    }

    [Fact]
    public async Task WhenAPageCloses_WritingIsTurnedOff()
    {
        await OpenRomAsync();
        using WebSocket staying = await ConnectPageAsync();
        using WebSocket closing = await ConnectPageAsync();
        await TurnOnWritingAsync(staying);

        await closing.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);

        JsonElement state = await ReceiveAsync(staying, "liveState", state => state.GetProperty("writing").GetString() == "ask");
        Assert.Contains("page was closed", state.GetProperty("writingText").GetString());
    }

    [Fact]
    public async Task WhileWritingIsOn_AnAgentsChangeToALiveTable_IsRefused()
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync();
        await TurnOnWritingAsync(socket);

        await Assert.ThrowsAsync<RomEditRefusedException>(() => _romSession.EditOpenRomAsync(1, "an agent", LongWait, open =>
        {
            open.Rom.Apply([new ByteEdit(PatchedRom.TimingAt, [40], [99])], "a test");
            return new RomEdit<bool>(true);
        }));
    }
}
