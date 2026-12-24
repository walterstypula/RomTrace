using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RomTrace.Core;
using RomTrace.Definitions.Json;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Session;
using RomTrace.Settings;

namespace RomTrace.Web.Tests;

/// <summary>
/// Runs ClientHub in an in-memory web server (TestServer), and connects to it the way the page does.
/// </summary>
public sealed class ClientHubTests : IAsyncLifetime
{
    private const string GoodOrigin = "http://localhost:5280";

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

        // The same setup as Program.cs, but in memory.
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(_session);
        builder.Services.AddSingleton(romSession);
        // Finding logger.json waits while a test holds it up, to make a replay command slow.
        builder.Services.AddSingleton(new ReplaySession(() => _folder, () =>
        {
            _replayCanCarryOn.Wait(TimeSpan.FromSeconds(10));
            return null;
        }));
        builder.Services.AddSingleton<ClientHub>();
        _app = builder.Build();
        _app.UseWebSockets();
        _app.Map("/ws", (HttpContext context, ClientHub hub) => hub.AcceptAsync(context));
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
        using WebSocket socket = await ConnectAsync(GoodOrigin);

        Assert.Equal("state", TypeOf(await ReceiveAsync(socket)));
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket)));
        Assert.Equal("replayState", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task ANewPage_DoesntSendTheRomStateToThePagesAlreadyOpen()
    {
        using WebSocket first = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(first);

        using WebSocket second = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(second);

        // The first page gets the logger's state again (harmless), but no ROM state: that
        // would close a value it was typing into a table. Then the reply to its own command.
        Assert.Equal("state", TypeOf(await ReceiveAsync(first)));
        await SendAsync(first, "{\"type\":\"rom.undo\"}");
        Assert.Equal("error", TypeOf(await ReceiveAsync(first)));
    }

    [Fact]
    public async Task TheSaveDefinitionAsJsonCommand_ReachesTheRomEditor()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        // No ROM is open, so there's nothing to save, but the ROM editor says so.
        await SendAsync(socket, """{"type":"rom.saveDefinitionAsJson"}""");

        string error = await ReceiveAsync(socket);
        Assert.Equal("error", TypeOf(error));
        using JsonDocument json = JsonDocument.Parse(error);
        Assert.Equal("Couldn't save the definition as JSON", json.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ARomCommand_ReachesTheRomEditor()
    {
        string romPath = Path.Combine(_folder, "test.bin");
        File.WriteAllBytes(romPath, new byte[16]);
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        // No definition in the folder has this ROM, so it can't be opened, but the ROM editor says so.
        await SendAsync(socket, JsonSerializer.Serialize(new { type = "rom.open", file = romPath }));

        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket))); // busy, opening
        Assert.Equal("error", TypeOf(await ReceiveAsync(socket)));
        string state = await ReceiveAsync(socket);
        using JsonDocument json = JsonDocument.Parse(state);
        Assert.Equal("Couldn't open the ROM.", json.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ABadRomCommand_IsIgnored()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        // indexes should be a list of numbers.
        await SendAsync(socket, "{\"type\":\"rom.set\",\"indexes\":\"all\"}");
        // Then a good one. With no ROM open it can't undo, and says so.
        await SendAsync(socket, "{\"type\":\"rom.undo\"}");

        Assert.Equal("error", TypeOf(await ReceiveAsync(socket)));
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket)));
        Assert.Equal(WebSocketState.Open, socket.State);
    }

    [Fact]
    public async Task CheckingACombinedTable_ReadsTheRecipeAsThePageSendsIt()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        // The names are made up. With no ROM open it can't be checked, but the recipe was read:
        // without it, the answer would say the command has none.
        await SendAsync(socket, JsonSerializer.Serialize(new
        {
            type = "rom.checkCombined",
            checkId = "check 1",
            recipe = new { name = "My Total", @base = new[] { "My Base" }, parts = new[] { new { tables = new[] { "My Comp" }, way = "add", times = (string?)null } } },
        }));

        using JsonDocument answer = JsonDocument.Parse(await ReceiveAsync(socket));
        Assert.Equal("romCombinedCheck", answer.RootElement.GetProperty("type").GetString());
        Assert.Equal("check 1", answer.RootElement.GetProperty("checkId").GetString());
        Assert.Equal("Open a ROM first.", answer.RootElement.GetProperty("problems")[0].GetString());
        Assert.Equal(JsonValueKind.Null, answer.RootElement.GetProperty("preview").ValueKind);
        using JsonDocument state = JsonDocument.Parse(await ReceiveAsync(socket));
        Assert.Equal(0, state.RootElement.GetProperty("otherRecipes").GetArrayLength());
    }

    [Fact]
    public async Task RemovingACombinedTable_WithNoFileForThem_IsRefused()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        await SendAsync(socket, JsonSerializer.Serialize(new { type = "rom.removeCombined", table = "My Total" }));

        using JsonDocument error = JsonDocument.Parse(await ReceiveAsync(socket));
        Assert.Equal("RomTrace has no folder to keep combined tables in, so it couldn't be saved.", error.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task SavingOrRemovingACombinedTable_IsAnsweredWithItsRequestId_BeforeTheState()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        // With no ROM open, the save is refused, and the answer says why.
        await SendAsync(socket, """{"type":"rom.saveCombined","requestId":"save 1","recipe":{"name":"My Total","base":["My Base"],"parts":[{"tables":["My Comp"],"way":"add","times":null}]}}""");

        Assert.Equal("error", TypeOf(await ReceiveAsync(socket)));
        AssertCombinedDone(await ReceiveAsync(socket), "save 1", "Open a ROM first.");
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket)));

        // With no requestId sent, the answer has none.
        await SendAsync(socket, """{"type":"rom.removeCombined","table":"My Total"}""");

        Assert.Equal("error", TypeOf(await ReceiveAsync(socket)));
        AssertCombinedDone(await ReceiveAsync(socket), null, "RomTrace has no folder to keep combined tables in, so it couldn't be saved.");
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket)));
    }

    // Exactly { type, requestId, problem }, with these values.
    private static void AssertCombinedDone(string json, string? requestId, string? problem)
    {
        using JsonDocument done = JsonDocument.Parse(json);
        JsonElement root = done.RootElement;
        Assert.Equal(["problem", "requestId", "type"], root.EnumerateObject().Select(property => property.Name).Order());
        Assert.Equal("romCombinedDone", root.GetProperty("type").GetString());
        Assert.Equal(requestId, root.GetProperty("requestId").GetString());
        Assert.Equal(problem, root.GetProperty("problem").GetString());
    }

    // The JSON below is what the builder page sends, as JSON.stringify writes it: a part with no
    // way picked yet goes as "", and times is null for anything but addTimes. The server reads
    // with RespectNullableAnnotations, so a null where a string is wanted would drop the command
    // without an answer, and ReceiveAsync would time out. The names are made up.

    [Fact]
    public async Task CheckingACombinedTable_AsTheBuilderSendsIt_WithAWayNotPickedYet_IsAnswered()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        await SendAsync(socket, """
            {"type":"rom.checkCombined","recipe":{"name":"","base":[],"parts":[{"tables":[],"way":"","times":null}]},"oldName":null,"checkId":"0.123/1"}
            """);

        using JsonDocument answer = JsonDocument.Parse(await ReceiveAsync(socket));
        Assert.Equal("romCombinedCheck", answer.RootElement.GetProperty("type").GetString());
        Assert.Equal("0.123/1", answer.RootElement.GetProperty("checkId").GetString());
    }

    [Fact]
    public async Task CheckingACombinedTable_BeingChanged_AsTheBuilderSendsIt_IsAnswered()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        await SendAsync(socket, """
            {"type":"rom.checkCombined","recipe":{"name":"My Total","base":["My Base","My Other Base"],"parts":[{"tables":["My Advance"],"way":"addTimes","times":"IAM"},{"tables":["My Comp"],"way":"percent","times":null}]},"oldName":"My Total","checkId":"0.5/7"}
            """);

        using JsonDocument answer = JsonDocument.Parse(await ReceiveAsync(socket));
        Assert.Equal("romCombinedCheck", answer.RootElement.GetProperty("type").GetString());
        Assert.Equal("0.5/7", answer.RootElement.GetProperty("checkId").GetString());
    }

    [Fact]
    public async Task SavingACombinedTable_AsTheBuilderSendsIt_WithItsRomNumber_IsReadAndAnswered()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        // romNumber is 0 before any ROM is opened, so it's taken, and the save is refused only
        // because there's no ROM. Without the command read, no error would come.
        await SendAsync(socket, """
            {"type":"rom.saveCombined","recipe":{"name":"My Total","base":["My Base"],"parts":[{"tables":["My Comp"],"way":"","times":null}]},"oldName":null,"romNumber":0,"requestId":"0.42/request 1"}
            """);

        using JsonDocument error = JsonDocument.Parse(await ReceiveAsync(socket));
        Assert.Equal("error", error.RootElement.GetProperty("type").GetString());
        Assert.Equal("Couldn't save the combined table", error.RootElement.GetProperty("title").GetString());
        Assert.Equal("Open a ROM first.", error.RootElement.GetProperty("text").GetString());
        // Then the answer to the page that asked, and the state.
        AssertCombinedDone(await ReceiveAsync(socket), "0.42/request 1", "Open a ROM first.");
        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task SavingACombinedTable_WithAnOlderRomNumber_IsRefused()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        await SendAsync(socket, """
            {"type":"rom.saveCombined","recipe":{"name":"My Total","base":["My Base"],"parts":[{"tables":["My Comp"],"way":"add","times":null}]},"oldName":"My Old Total","romNumber":3}
            """);

        using JsonDocument error = JsonDocument.Parse(await ReceiveAsync(socket));
        Assert.Equal("Another ROM was opened after this was sent, so it wasn't done.", error.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task PickingAFolder_AnswersWithTheSamePickId()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        await SendAsync(socket, JsonSerializer.Serialize(new { type = "rom.pickFolder", pickId = "pick 1", folder = "" }));
        Assert.True(_dialogs.OpenWindowShowing.Wait(TimeSpan.FromSeconds(10)));
        _dialogs.UserCancels.Set();

        Assert.Equal("romState", TypeOf(await ReceiveAsync(socket))); // busy, waiting for the window
        using JsonDocument answer = JsonDocument.Parse(await ReceiveAsync(socket));
        Assert.Equal("folderPicked", answer.RootElement.GetProperty("type").GetString());
        Assert.Equal("pick 1", answer.RootElement.GetProperty("pickId").GetString());
        Assert.Equal(JsonValueKind.Null, answer.RootElement.GetProperty("folder").ValueKind);
    }

    [Fact]
    public async Task ACommand_ReachesTheSession_AndTheNewStateComesBack()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        await SendAsync(socket, "{\"type\":\"refreshCables\"}");

        Assert.Equal("state", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task TheValuesARomTableFollows_ReachTheSession()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        // What the page sends when a table opens. If it couldn't be read, it would be ignored, with no state back.
        await SendAsync(socket, "{\"type\":\"tickForTable\",\"table\":\"1/Timing\",\"values\":[{\"id\":\"P8\",\"name\":\"Engine Speed\",\"units\":\"rpm\"}]}");

        Assert.Equal("state", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task WhileTheOpenWindowIsShowing_ThePagesOtherCommandsStillRun()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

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
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);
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
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        await SendAsync(socket, "not json");
        await SendAsync(socket, "{}");
        // A list that's missing (null) is refused, not taken as empty. Settings must stay as they are.
        await SendAsync(socket, "{\"type\":\"saveSettings\",\"settings\":{\"logFolder\":\"x\",\"definitionFolders\":null,\"pluginFolders\":[]}}");
        await SendAsync(socket, "{\"type\":\"refreshCables\"}");

        // Only the last one does anything, so the next message is its state.
        string reply = await ReceiveAsync(socket);
        Assert.Equal("state", TypeOf(reply));
        using JsonDocument json = JsonDocument.Parse(reply);
        Assert.Equal(_folder, json.RootElement.GetProperty("settings").GetProperty("logFolder").GetString());
        Assert.Equal(WebSocketState.Open, socket.State);
    }

    [Fact]
    public async Task APageFromAnotherSite_IsRefused()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => ConnectAsync("http://evil.example"));
        Assert.Equal(0, Hub.PageCount);
    }

    [Fact]
    public async Task APageThatCloses_IsForgotten_AndGetsAnAnswer()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);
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
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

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
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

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
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveFirstMessagesAsync(socket);

        await SendAsync(socket, "{\"type\":\"connect\",\"cable\":\"Slow cable\"}");
        Assert.Contains("\"busy\":true", await ReceiveAsync(socket)); // it's connecting now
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

    private async Task<WebSocket> ConnectAsync(string origin)
    {
        WebSocketClient client = _app.GetTestServer().CreateWebSocketClient();
        client.ConfigureRequest = request => request.Headers.Origin = origin;
        return await client.ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);
    }

    // Every page gets the logger's state, the ROM editor's state and the replay's state first.
    private static async Task ReceiveFirstMessagesAsync(WebSocket socket)
    {
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
        await ReceiveAsync(socket);
    }

    private static async Task SendAsync(WebSocket socket, string text)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    // Every message from RomTrace has a "type", like state, row, romState or error.
    private static string? TypeOf(string message)
    {
        using JsonDocument json = JsonDocument.Parse(message);
        return json.RootElement.GetProperty("type").GetString();
    }

    private static async Task<string> ReceiveAsync(WebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, timeout.Token);
            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return Encoding.UTF8.GetString(message.ToArray());
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > giveUp)
            {
                throw new TimeoutException("It didn't happen in time.");
            }

            await Task.Delay(20);
        }
    }
}
