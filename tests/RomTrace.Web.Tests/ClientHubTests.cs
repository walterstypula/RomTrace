using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RomTrace.Core;
using RomTrace.Definitions.Json;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Session;
using RomTrace.Settings;
using static RomTrace.Web.Tests.TestSite;

namespace RomTrace.Web.Tests;

/// <summary>
/// Runs ClientHub in an in-memory web server (TestServer), and connects to it the way the page does.
/// </summary>
public sealed class ClientHubTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceWeb").FullName;
    private readonly WaitingFileDialogs _dialogs = new();
    private readonly ManualResetEventSlim _replayCanCarryOn = new(initialState: true);
    private readonly ManualResetEventSlim _cableAnswers = new();
    private LoggerSession _session = null!;
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        // Settings of its own, so the test never touches the user's .romtrace folder.
        string settingsPath = Path.Combine(_folder, "settings.json");
        new AppSettings { LogFolder = _folder, DefinitionFolders = [_folder], PluginFolders = [] }.Save(settingsPath);
        _session = new LoggerSession(settingsPath, cableFinders: [new SlowCable(_cableAnswers)]);
        var romSession = new RomSession(() => _folder, [new JsonDefinitionFormat()], _dialogs);

        // Finding logger.json waits while a test holds it up, to make a replay command slow.
        var replaySession = new ReplaySession(() => _folder, () =>
        {
            _replayCanCarryOn.Wait(HoldLimit);
            return null;
        });
        _app = BuildApp(_session, romSession, replaySession);
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        _dialogs.UserCancels.Set(); // closes any window a test left open
        _cableAnswers.Set();
        _replayCanCarryOn.Set(); // and finishes any replay command a test held up
        await _app.StopAsync();
        await _app.DisposeAsync();
        _session.Dispose();
        Directory.Delete(_folder, recursive: true);
        _replayCanCarryOn.Dispose();
    }

    private ClientHub Hub => _app.Services.GetRequiredService<ClientHub>();

    [Theory]
    [InlineData("http://localhost:5280", true)]
    [InlineData("http://127.0.0.1:5280", true)]
    [InlineData("http://localhost:5281", false)]
    [InlineData("https://localhost:5280", false)]
    [InlineData("http://evil.example", false)]
    [InlineData("null", false)]
    [InlineData("", false)]
    public void IsAllowedOrigin_OnlyAllowsRomTracesOwnPage(string origin, bool allowed)
    {
        Assert.Equal(allowed, ClientHub.IsAllowedOrigin(origin));
    }

    [Fact]
    public async Task APageFromRomTrace_GetsTheStateFirst_ThenTheRomState_ThenTheReplayState()
    {
        using WebSocket socket = await ConnectPageAsync(_app);

        Assert.Equal("state", TypeOf(await ReceiveAsync(socket)));
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket)));
        Assert.Equal("replayState", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task ANewPage_DoesntSendTheRomStateToThePagesAlreadyOpen()
    {
        using WebSocket first = await ConnectReadyPageAsync();

        using WebSocket second = await ConnectReadyPageAsync();

        // The first page gets the logger's state again (harmless), but no ROM state: that
        // would close a value it was typing into a table. Then the reply to its own command.
        Assert.Equal("state", TypeOf(await ReceiveAsync(first)));
        await SendAsync(first, "{\"type\":\"rom.undo\"}");
        Assert.Equal("error", TypeOf(await ReceiveAsync(first)));
    }

    [Fact]
    public async Task TheSaveDefinitionAsJsonCommand_ReachesTheRomEditor()
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        // No ROM is open, so there's nothing to save, but the ROM editor says so.
        await SendAsync(socket, """{"type":"rom.saveDefinitionAsJson"}""");

        JsonElement error = await ReceiveAsync(socket);
        Assert.Equal("error", TypeOf(error));
        Assert.Equal("Couldn't save the definition as JSON", error.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ARomCommand_ReachesTheRomEditor()
    {
        string romPath = Path.Combine(_folder, "test.bin");
        File.WriteAllBytes(romPath, new byte[16]);
        using WebSocket socket = await ConnectReadyPageAsync();

        // No definition in the folder has this ROM, so it can't be opened, but the ROM editor says so.
        await SendAsync(socket, JsonSerializer.Serialize(new { type = "rom.open", file = romPath }));

        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket))); // busy, opening
        Assert.Equal("error", TypeOf(await ReceiveAsync(socket)));
        JsonElement state = await ReceiveAsync(socket);
        Assert.Equal("Couldn't open the ROM.", state.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ABadRomCommand_IsIgnored()
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        // indexes should be a list of numbers.
        await SendAsync(socket, "{\"type\":\"rom.set\",\"indexes\":\"all\"}");
        // Then a good one. With no ROM open it can't undo, and says so.
        await SendAsync(socket, "{\"type\":\"rom.undo\"}");

        Assert.Equal("error", TypeOf(await ReceiveAsync(socket)));
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket)));
        Assert.Equal(WebSocketState.Open, socket.State);
    }

    // The JSON in the next two tests is what the builder page sends, as JSON.stringify writes it:
    // a part with no way picked yet goes as "", and times is null for anything but addTimes. The
    // server reads with RespectNullableAnnotations, so a null where a string is wanted would drop
    // the command without an answer, and ReceiveAsync would time out. The names are made up. No
    // ROM is open, so each is refused, but an answer comes only if the command was read.

    [Theory]
    [InlineData("check 1", """{"type":"rom.checkCombined","checkId":"check 1","recipe":{"name":"My Total","base":["My Base"],"parts":[{"tables":["My Comp"],"way":"add","times":null}]}}""")]
    // With no way picked yet.
    [InlineData("0.123/1", """{"type":"rom.checkCombined","recipe":{"name":"","base":[],"parts":[{"tables":[],"way":"","times":null}]},"oldName":null,"checkId":"0.123/1"}""")]
    // One that's being changed.
    [InlineData("0.5/7", """{"type":"rom.checkCombined","recipe":{"name":"My Total","base":["My Base","My Other Base"],"parts":[{"tables":["My Advance"],"way":"addTimes","times":"IAM"},{"tables":["My Comp"],"way":"percent","times":null}]},"oldName":"My Total","checkId":"0.5/7"}""")]
    public async Task CheckingACombinedTable_AsTheBuilderSendsIt_IsAnswered(string checkId, string command)
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        await SendAsync(socket, command);

        JsonElement answer = await ReceiveAsync(socket);
        Assert.Equal("romCombinedCheck", TypeOf(answer));
        Assert.Equal(checkId, answer.GetProperty("checkId").GetString());
        Assert.Equal("Open a ROM first.", answer.GetProperty("problems")[0].GetString());
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("preview").ValueKind);
        JsonElement state = await ReceiveAsync(socket);
        Assert.Equal(0, state.GetProperty("otherRecipes").GetArrayLength());
    }

    [Theory]
    [InlineData("""{"type":"rom.saveCombined","requestId":"save 1","recipe":{"name":"My Total","base":["My Base"],"parts":[{"tables":["My Comp"],"way":"add","times":null}]}}""",
        "save 1", "Couldn't save the combined table", "Open a ROM first.")]
    // romNumber is 0 before any ROM is opened, so it's taken.
    [InlineData("""{"type":"rom.saveCombined","recipe":{"name":"My Total","base":["My Base"],"parts":[{"tables":["My Comp"],"way":"","times":null}]},"oldName":null,"romNumber":0,"requestId":"0.42/request 1"}""",
        "0.42/request 1", "Couldn't save the combined table", "Open a ROM first.")]
    [InlineData("""{"type":"rom.saveCombined","recipe":{"name":"My Total","base":["My Base"],"parts":[{"tables":["My Comp"],"way":"add","times":null}]},"oldName":"My Old Total","romNumber":3}""",
        null, "Couldn't save the combined table", "Another ROM was opened after this was sent, so it wasn't done.")]
    [InlineData("""{"type":"rom.removeCombined","table":"My Total"}""",
        null, "Couldn't remove the combined table", "RomTrace has no folder to keep combined tables in, so it couldn't be saved.")]
    public async Task SavingOrRemovingACombinedTable_ThatsRefused_SaysWhy_ThenAnswersWithItsRequestId_BeforeTheState(
        string command, string? requestId, string title, string problem)
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        await SendAsync(socket, command);

        JsonElement error = await ReceiveAsync(socket);
        Assert.Equal("error", TypeOf(error));
        Assert.Equal(title, error.GetProperty("title").GetString());
        Assert.Equal(problem, error.GetProperty("text").GetString());
        JsonElement done = await ReceiveAsync(socket);
        Assert.Equal(["problem", "requestId", "type"], NamesIn(done));
        Assert.Equal("romCombinedDone", TypeOf(done));
        Assert.Equal(requestId, done.GetProperty("requestId").GetString());
        Assert.Equal(problem, done.GetProperty("problem").GetString());
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task PickingAFolder_AnswersWithTheSamePickId()
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        await SendAsync(socket, JsonSerializer.Serialize(new { type = "rom.pickFolder", pickId = "pick 1", folder = "" }));
        Assert.True(_dialogs.OpenWindowShowing.Wait(TimeSpan.FromSeconds(10)));
        _dialogs.UserCancels.Set();

        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket))); // busy, waiting for the window
        JsonElement answer = await ReceiveAsync(socket);
        Assert.Equal("folderPicked", answer.GetProperty("type").GetString());
        Assert.Equal("pick 1", answer.GetProperty("pickId").GetString());
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("folder").ValueKind);
    }

    [Fact]
    public async Task ACommand_ReachesTheSession_AndTheNewStateComesBack()
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        await SendAsync(socket, "{\"type\":\"refreshCables\"}");

        Assert.Equal("state", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task TheValuesARomTableFollows_ReachTheSession()
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        // What the page sends when a table opens. If it couldn't be read, it would be ignored, with no state back.
        await SendAsync(socket, "{\"type\":\"tickForTable\",\"table\":\"1/Timing\",\"values\":[{\"id\":\"P8\",\"name\":\"Engine Speed\",\"units\":\"rpm\"}]}");

        Assert.Equal("state", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task WhileTheOpenWindowIsShowing_ThePagesOtherCommandsStillRun()
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        await SendAsync(socket, "{\"type\":\"rom.open\"}");
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket))); // busy, waiting for the window
        Assert.True(_dialogs.OpenWindowShowing.Wait(TimeSpan.FromSeconds(5)));

        await SendAsync(socket, "{\"type\":\"refreshCables\"}");
        Assert.Equal("state", TypeOf(await ReceiveAsync(socket)));

        // Once the user cancels, the ROM editor says it's finished.
        _dialogs.UserCancels.Set();
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task WhileAReplayCommandIsSlow_ThePagesOtherCommandsStillRun()
    {
        using WebSocket socket = await ConnectReadyPageAsync();
        _replayCanCarryOn.Reset();

        await SendAsync(socket, "{\"type\":\"replay.open\",\"files\":[\"a.csv\"]}");
        await SendAsync(socket, "{\"type\":\"refreshCables\"}");
        Assert.Equal("state", TypeOf(await ReceiveAsync(socket)));

        // Once it carries on, the replay says it couldn't open (there's no logger.json).
        _replayCanCarryOn.Set();
        Assert.Equal("replayError", TypeOf(await ReceiveAsync(socket)));
        Assert.Equal("replayState", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public void PageHeaders_StopOtherSitesShowingThePage()
    {
        IHeaderDictionary headers = new HeaderDictionary();

        PageHeaders.Add(headers);

        Assert.Equal("frame-ancestors 'none'", headers.ContentSecurityPolicy);
        Assert.Equal("DENY", headers.XFrameOptions);
        Assert.Equal("no-cache", headers.CacheControl);
    }

    [Fact]
    public async Task BadMessages_AreIgnored_AndThePageStaysConnected()
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        await SendAsync(socket, "not json");
        await SendAsync(socket, "{}");
        // A list that's missing (null) is refused, not taken as empty. Settings must stay as they are.
        await SendAsync(socket, "{\"type\":\"saveSettings\",\"settings\":{\"logFolder\":\"x\",\"definitionFolders\":null,\"pluginFolders\":[]}}");
        await SendAsync(socket, "{\"type\":\"refreshCables\"}");

        // Only the last one does anything, so the next message is its state.
        JsonElement reply = await ReceiveAsync(socket);
        Assert.Equal("state", TypeOf(reply));
        Assert.Equal(_folder, reply.GetProperty("settings").GetProperty("logFolder").GetString());
        Assert.Equal(WebSocketState.Open, socket.State);
    }

    [Fact]
    public async Task APageFromAnotherSite_IsRefused()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => ConnectPageAsync(_app, "http://evil.example"));
        Assert.Equal(0, Hub.PageCount);
    }

    [Fact]
    public async Task APageThatCloses_IsForgotten_AndGetsAnAnswer()
    {
        using WebSocket socket = await ConnectReadyPageAsync();
        Assert.Equal(1, Hub.PageCount);

        // CloseAsync waits for the hub to answer the close.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);

        Assert.Equal(WebSocketState.Closed, socket.State);
        await WaitUntilAsync(() => Hub.PageCount == 0);
    }

    [Fact]
    public async Task WhenAPageCloses_EveryoneIsTold_EvenIfTheFirstToldFails()
    {
        bool secondWasTold = false;
        Hub.PageClosed += () => throw new InvalidOperationException("Made to fail.");
        Hub.PageClosed += () => secondWasTold = true;
        using WebSocket socket = await ConnectReadyPageAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);

        // The hub answers the close only after telling everyone.
        Assert.True(secondWasTold);
    }

    [Fact]
    public void ASlowPage_SkipsRows_ButNotOtherMessages()
    {
        var outbox = Hub.AddOutbox(); // a page that never reads its messages

        for (int i = 0; i < ClientHub.MaxWaitingMessages + 50; i++)
        {
            Hub.Broadcast("row", canSkip: true);
        }

        Hub.Broadcast("state", canSkip: false);

        Assert.Equal(ClientHub.MaxWaitingMessages + 1, outbox.Reader.Count);
        Hub.RemoveOutbox(outbox);
    }

    [Fact]
    public async Task AReplayCommand_ReachesTheReplay()
    {
        using WebSocket socket = await ConnectReadyPageAsync();

        await SendAsync(socket, "{\"type\":\"replay.refresh\"}");

        Assert.Equal("replayState", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public void OnlyRows_AndTheTraceThatGoesWithThem_CanBeSkipped()
    {
        Assert.True(ClientHub.CanSkip(new RowMessage([], [], 10)));
        Assert.True(ClientHub.CanSkip(new RomTraceMessage(1, "Timing", null, [], [])));
        Assert.False(ClientHub.CanSkip(new ErrorMessage("Title", "Text")));
        Assert.False(ClientHub.CanSkip(new RomErrorMessage("Title", "Text")));
    }

    [Fact]
    public async Task Quit_DoesNotWaitForTheSamePagesStuckConnect()
    {
        // Connecting needs a logger.json.
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-logger.json"), Path.Combine(_folder, "logger.json"));
        var quit = new TaskCompletionSource();
        _session.QuitRequested += () => quit.TrySetResult();
        _session.QuitRequested += _app.Lifetime.StopApplication; // as in Program.cs
        using WebSocket socket = await ConnectReadyPageAsync();

        await SendAsync(socket, "{\"type\":\"connect\",\"cable\":\"Slow cable\"}");
        Assert.True((await ReceiveAsync(socket)).GetProperty("busy").GetBoolean()); // it's connecting now
        await SendAsync(socket, "{\"type\":\"quit\"}");

        await quit.Task.WaitAsync(TimeSpan.FromSeconds(5));
        // RomTrace is closing, so the page is forgotten while its connect is still stuck.
        await WaitUntilAsync(() => Hub.PageCount == 0);
        Assert.False(_cableAnswers.IsSet);
    }

    /// <summary>
    /// A cable that doesn't come back from connecting until the test lets it.
    /// </summary>
    private sealed class SlowCable(ManualResetEventSlim answers) : ICableFinder
    {
        public IReadOnlyList<Cable> FindCables() => [new Cable("Slow cable", _ =>
        {
            answers.Wait();
            throw new IOException("Nothing answered.");
        })];
    }

    // A page past the first messages every page gets: the logger's state, the ROM editor's and
    // the replay's.
    private async Task<WebSocket> ConnectReadyPageAsync()
    {
        WebSocket socket = await ConnectPageAsync(_app);
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
        return socket;
    }
}
