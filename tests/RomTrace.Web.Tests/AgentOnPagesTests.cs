using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RomTrace.AgentRom;
using RomTrace.Core;
using RomTrace.Definitions.Json;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.RomEditor.Tests;
using RomTrace.Session;
using RomTrace.Settings;

namespace RomTrace.Web.Tests;

/// <summary>
/// The page's switch for an AI agent, from the page to the agent's end of the link. The server is
/// in memory, and the link's name is made up, so a RomTrace that's running is never reached.
/// </summary>
public sealed class AgentOnPagesTests : IAsyncLifetime
{
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(10);

    private readonly TestRom _testRom = new();
    private readonly WaitingFileDialogs _dialogs = new();
    private readonly SlowCables _cables = new();
    private readonly string _name;
    private readonly LoggerSession _session;
    private readonly RomSession _romSession;
    private readonly AgentAccess _access;
    private readonly AgentLink _link;
    private readonly WebApplication _app;
    private readonly SemaphoreSlim _pageEnded = new(0); // let go of once for each page whose connection is all over

    public AgentOnPagesTests()
    {
        _name = OperatingSystem.IsWindows() ? $"RomTrace.Test.{Guid.NewGuid():N}" : Path.Combine(_testRom.Folder, "a.sock");
        new AppSettings { LogFolder = _testRom.Folder, DefinitionFolders = [_testRom.Folder], PluginFolders = [] }.Save(SettingsPath);
        _session = new LoggerSession(SettingsPath, cableFinders: [_cables]);
        _romSession = new RomSession(() => _testRom.DefinitionFolder, [new JsonDefinitionFormat()], _dialogs);
        _access = new AgentAccess(_romSession);
        _link = new AgentLink(_access, _name, "1.2.3");
        _app = BuildApp(_session);
    }

    private string SettingsPath => Path.Combine(_testRom.Folder, "settings.json");

    // The same setup as Program.cs, but in memory.
    private WebApplication BuildApp(LoggerSession session)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(session);
        builder.Services.AddSingleton(_romSession);
        builder.Services.AddSingleton(new ReplaySession(() => _testRom.Folder, () => null));
        builder.Services.AddSingleton<ClientHub>();
        WebApplication app = builder.Build();
        app.UseWebSockets();
        app.Map("/ws", async (HttpContext context, ClientHub hub) =>
        {
            try
            {
                await hub.AcceptAsync(context);
            }
            finally
            {
                _pageEnded.Release();
            }
        });
        _ = new AgentOnPages(_access, app.Services.GetRequiredService<ClientHub>());
        return app;
    }

    public async Task InitializeAsync()
    {
        await _romSession.RunAsync(new RomCommand("rom.open", File: _testRom.Write()));
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        _dialogs.UserCancels.Set(); // closes any window a test left open
        _cables.CanCarryOn.Set();
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _link.CloseAsync();
        _session.Dispose();
        _testRom.Dispose();
    }

    private Task<WebSocket> ConnectAsync() => ConnectAsync(_app);

    private static async Task<WebSocket> ConnectAsync(WebApplication app)
    {
        WebSocketClient client = app.GetTestServer().CreateWebSocketClient();
        client.ConfigureRequest = request => request.Headers.Origin = "http://localhost:5280";
        return await client.ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);
    }

    private static Task SendAsync(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    private static Task SwitchAsync(WebSocket socket, bool on, int romNumber = 1) =>
        SendAsync(socket, JsonSerializer.Serialize(new { type = "agent.allow", romNumber, on }));

    // The next message of this type. Any other that comes first is passed over.
    private static async Task<JsonElement> ReceiveAsync(WebSocket socket, string type)
    {
        while (true)
        {
            JsonElement message = await ReceiveAsync(socket);
            if (message.GetProperty("type").GetString() == type)
            {
                return message;
            }
        }
    }

    private static async Task<JsonElement> ReceiveAsync(WebSocket socket)
    {
        using var limit = new CancellationTokenSource(LongWait);
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, limit.Token);
            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        using JsonDocument json = JsonDocument.Parse(message.ToArray());
        return json.RootElement.Clone();
    }

    private async Task<WebSocket> ConnectWithTheSwitchOnAsync()
    {
        WebSocket socket = await ConnectAsync();
        await ReceiveAsync(socket, "agentState");
        await SwitchAsync(socket, on: true);
        Assert.True((await ReceiveAsync(socket, "agentState")).GetProperty("allowed").GetBoolean());
        return socket;
    }

    private AgentLinkClient ConnectAgent() => AgentLinkClient.Connect(_name, new LinkWaits { Connect = LongWait });

    private static async Task WaitUntilAsync(Func<bool> isSo)
    {
        using var limit = new CancellationTokenSource(LongWait);
        while (!isSo())
        {
            await Task.Delay(10, limit.Token);
        }
    }

    [Fact]
    public async Task ANewPage_IsToldTheSwitchIsOff_AfterItsOtherFirstMessages()
    {
        using WebSocket socket = await ConnectAsync();

        Assert.Equal("state", (await ReceiveAsync(socket)).GetProperty("type").GetString());
        Assert.Equal("romState", (await ReceiveAsync(socket)).GetProperty("type").GetString());
        Assert.Equal("replayState", (await ReceiveAsync(socket)).GetProperty("type").GetString());
        JsonElement state = await ReceiveAsync(socket);
        Assert.Equal(["allowed", "romNumber", "type", "why"], state.EnumerateObject().Select(property => property.Name).Order());
        Assert.Equal("agentState", state.GetProperty("type").GetString());
        Assert.False(state.GetProperty("allowed").GetBoolean());
    }

    [Fact]
    public async Task TurnedOnByOnePage_AnAgentsChangeReachesEveryPage()
    {
        using WebSocket other = await ConnectAsync();
        using WebSocket socket = await ConnectWithTheSwitchOnAsync();

        using AgentLinkClient agent = ConnectAgent();
        agent.Call("change_table", JsonSerializer.SerializeToElement(new
        {
            table = "Sample Timing",
            part = "cells",
            way = "set",
            amount = 1,
            range = new { fromX = 1, toX = 1, fromY = 1, toY = 1 },
        }));

        Assert.Equal("1.0", (await ReceiveAsync(socket, "romTable")).GetProperty("cells")[0].GetString());
        Assert.Equal("1.0", (await ReceiveAsync(other, "romTable")).GetProperty("cells")[0].GetString());
    }

    [Fact]
    public async Task APageGoingAway_TurnsItOff_AlsoWithAnOnJustBefore()
    {
        using WebSocket staying = await ConnectAsync();
        using (WebSocket leaving = await ConnectWithTheSwitchOnAsync())
        {
            await SwitchAsync(leaving, on: false);
            await SwitchAsync(leaving, on: true);
            await leaving.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        }

        // Its connection has been tidied up by now, so nothing it sent can still run.
        await WaitUntilAsync(() => _app.Services.GetRequiredService<ClientHub>().PageCount == 1);
        Assert.False(_access.State.Allowed);
        Assert.StartsWith("RomTrace's page was closed", _access.State.Why);

        // The page that stays can turn it on again.
        await SwitchAsync(staying, on: true);
        await WaitUntilAsync(() => _access.State.Allowed);
    }

    [Fact]
    public async Task APageThatVanishes_WithItsFileWindowOpen_TurnsItOff()
    {
        using WebSocket socket = await ConnectWithTheSwitchOnAsync();
        await SendAsync(socket, """{"type":"rom.open"}""");
        Assert.True(_dialogs.OpenWindowShowing.Wait(LongWait));

        socket.Abort();

        await WaitUntilAsync(() => !_access.State.Allowed);
        Assert.False(_dialogs.UserCancels.IsSet); // the window was open all along
    }

    [Fact]
    public async Task Off_DoesntWaitForThePagesOwnFileWindow()
    {
        using WebSocket socket = await ConnectWithTheSwitchOnAsync();
        await SendAsync(socket, """{"type":"rom.open"}""");
        Assert.True(_dialogs.OpenWindowShowing.Wait(LongWait));

        await SwitchAsync(socket, on: false);

        Assert.False((await ReceiveAsync(socket, "agentState")).GetProperty("allowed").GetBoolean());
        Assert.False(_dialogs.UserCancels.IsSet);
    }

    [Fact]
    public async Task Off_DoesntWaitForASlowCable()
    {
        using WebSocket socket = await ConnectWithTheSwitchOnAsync();
        _cables.CanCarryOn.Reset();
        await SendAsync(socket, """{"type":"refreshCables"}""");
        Assert.True(_cables.Looking.Wait(LongWait));

        await SwitchAsync(socket, on: false);

        Assert.False((await ReceiveAsync(socket, "agentState")).GetProperty("allowed").GetBoolean());
        Assert.False(_cables.CanCarryOn.IsSet);
    }

    [Fact]
    public async Task OnForAnotherRom_IsRefused_AndThePageIsToldItsOff()
    {
        using WebSocket socket = await ConnectAsync();
        await ReceiveAsync(socket, "agentState");

        await SwitchAsync(socket, on: true, romNumber: 7);

        JsonElement error = await ReceiveAsync(socket, "error");
        Assert.Equal("Couldn't change the AI agent switch", error.GetProperty("title").GetString());
        Assert.Contains("Another ROM was opened", error.GetProperty("text").GetString());
        Assert.False((await ReceiveAsync(socket, "agentState")).GetProperty("allowed").GetBoolean());
    }

    [Fact]
    public async Task ALinkThatCantStart_TurnsItOff_AndThePageIsToldWhy()
    {
        // Another RomTrace, with the same link.
        var other = new RomSession(() => _testRom.DefinitionFolder, [new JsonDefinitionFormat()], _dialogs);
        await other.RunAsync(new RomCommand("rom.open", File: _testRom.Write("other.bin")));
        var otherAccess = new AgentAccess(other);
        var otherLink = new AgentLink(otherAccess, _name, "1.2.3");
        otherAccess.Run(new AgentCommand("agent.allow", other.OpenRomNumber, On: true));
        ConnectAgent().Dispose(); // so it's there for sure

        using WebSocket socket = await ConnectAsync();
        await SwitchAsync(socket, on: true);

        // It may go off again before the page is sent that it's on, so only the reason counts.
        JsonElement state;
        do
        {
            state = await ReceiveAsync(socket, "agentState");
        }
        while (state.GetProperty("why").GetString()?.Contains("Another RomTrace") != true);
        Assert.False(state.GetProperty("allowed").GetBoolean());
        await otherLink.CloseAsync();
    }

    [Fact]
    public async Task RomTraceClosing_TellsTheAgent_AndDoesntWaitForIt()
    {
        using WebSocket socket = await ConnectWithTheSwitchOnAsync();
        using AgentLinkClient agent = ConnectAgent();

        await _app.StopAsync().WaitAsync(LongWait);
        await _link.CloseAsync().WaitAsync(LongWait);

        await WaitUntilAsync(() => agent.WhyEnded is not null);
        Assert.Contains("closed", agent.WhyEnded); // whether the page or the link went first
    }

    [Fact]
    public async Task APageThatFailsAsItConnects_TurnsItOff_AndIsForgotten()
    {
        // Its state can't be made, so the page's first message fails.
        using var session = new LoggerSession(SettingsPath, cableFinders: [new BrokenCables()]);
        await Assert.ThrowsAsync<NullReferenceException>(session.SendStateAsync);
        await using WebApplication app = BuildApp(session);
        await app.StartAsync();
        _access.Run(new AgentCommand("agent.allow", _romSession.OpenRomNumber, On: true));

        // Kept open, so it's not the page that ends it.
        using WebSocket socket = await ConnectAsync(app);
        Assert.True(await _pageEnded.WaitAsync(LongWait));

        Assert.False(_access.State.Allowed);
        Assert.Equal(0, app.Services.GetRequiredService<ClientHub>().PageCount);
    }

    // A page with a slow command running and two more waiting behind it.
    private async Task<WebSocket> ConnectWithCommandsWaitingAsync()
    {
        WebSocket socket = await ConnectAsync();
        await ReceiveAsync(socket, "agentState");
        _cables.CanCarryOn.Reset();
        await SendAsync(socket, """{"type":"refreshCables"}""");
        Assert.True(_cables.Looking.Wait(LongWait));
        await SendAsync(socket, """{"type":"setLogging","on":true}""");
        await SendAsync(socket, """{"type":"refreshCables"}""");
        // This one doesn't wait behind them, so once it's answered, they have arrived.
        await SwitchAsync(socket, on: true);
        await ReceiveAsync(socket, "agentState");
        return socket;
    }

    [Fact]
    public async Task CommandsSentDuringASlowOne_RunAfterIt_InOrder()
    {
        using WebSocket socket = await ConnectWithCommandsWaitingAsync();
        await SendAsync(socket, """{"type":"setLogging","on":false}""");
        int searchesBefore = _cables.Searches;

        _cables.CanCarryOn.Set();

        // One state after each command, and the last one's says logging is off again.
        var logging = new List<bool>();
        for (int i = 0; i < 4; i++)
        {
            logging.Add((await ReceiveAsync(socket, "state")).GetProperty("logging").GetBoolean());
        }
        Assert.Equal([false, true, true, false], logging);
        Assert.Equal(searchesBefore + 1, _cables.Searches);
    }

    [Fact]
    public async Task APageThatClosesNormally_StillHasItsCommandsRun()
    {
        using WebSocket socket = await ConnectWithCommandsWaitingAsync();
        int searchesBefore = _cables.Searches;

        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        await WaitUntilAsync(() => !_access.State.Allowed);
        _cables.CanCarryOn.Set();

        Assert.True(await _pageEnded.WaitAsync(LongWait));
        Assert.Equal(searchesBefore + 1, _cables.Searches);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenRomTraceStopsOrThePageIsLost_CommandsStillWaitingArentRun(bool romTraceStops)
    {
        using WebSocket socket = await ConnectWithCommandsWaitingAsync();
        int searchesBefore = _cables.Searches;

        Task stopping = Task.CompletedTask;
        if (romTraceStops)
        {
            stopping = _app.StopAsync();
        }
        else
        {
            socket.Abort();
        }
        await WaitUntilAsync(() => !_access.State.Allowed); // the page is known to be gone
        Assert.False(_pageEnded.Wait(0)); // the one that's running is waited for
        _cables.CanCarryOn.Set();

        Assert.True(await _pageEnded.WaitAsync(LongWait));
        await stopping.WaitAsync(LongWait);
        Assert.Equal(searchesBefore, _cables.Searches);
    }

    /// <summary>
    /// Finds a cable that isn't there at all, as a finder with a mistake in it could.
    /// </summary>
    private sealed class BrokenCables : ICableFinder
    {
        public IReadOnlyList<Cable> FindCables() => [null!];
    }

    /// <summary>
    /// Finds no cables, but takes as long as the test says.
    /// </summary>
    private sealed class SlowCables : ICableFinder
    {
        public ManualResetEventSlim CanCarryOn { get; } = new(initialState: true);

        /// <summary>Set once it has had to wait.</summary>
        public ManualResetEventSlim Looking { get; } = new();

        /// <summary>How many times it has been asked to look.</summary>
        public int Searches => _searches;

        private int _searches;

        public IReadOnlyList<Cable> FindCables()
        {
            Interlocked.Increment(ref _searches);
            if (!CanCarryOn.IsSet)
            {
                Looking.Set();
                CanCarryOn.Wait(TimeSpan.FromSeconds(20)); // a limit, so a broken test can't hang
            }
            return [];
        }
    }
}
