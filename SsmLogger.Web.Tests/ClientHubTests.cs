using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SsmLogger.Session;

namespace SsmLogger.Web.Tests;

/// <summary>
/// Runs ClientHub in an in-memory web server (TestServer), and connects to it the way the page does.
/// </summary>
public sealed class ClientHubTests : IAsyncLifetime
{
    private const string GoodOrigin = "http://localhost:5280";

    private readonly string _folder = Directory.CreateTempSubdirectory("SsmLoggerWeb").FullName;
    private LoggerSession _session = null!;
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        // Settings of its own, so the test never touches the user's .ssmlogger folder.
        string settingsPath = Path.Combine(_folder, "settings.json");
        new AppSettings { LogFolder = _folder, DefinitionFolders = [_folder], PluginFolders = [] }.Save(settingsPath);
        _session = new LoggerSession(settingsPath);

        // The same setup as Program.cs, but in memory.
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(_session);
        builder.Services.AddSingleton<ClientHub>();
        _app = builder.Build();
        _app.UseWebSockets();
        _app.Map("/ws", (HttpContext context, ClientHub hub) => hub.AcceptAsync(context));
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _session.Dispose();
        Directory.Delete(_folder, recursive: true);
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
    public void IsAllowedOrigin_OnlyAllowsSsmLoggersOwnPage(string origin, bool allowed)
    {
        Assert.Equal(allowed, ClientHub.IsAllowedOrigin(origin));
    }

    [Fact]
    public async Task APageFromSsmLogger_GetsTheStateFirst()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);

        string first = await ReceiveAsync(socket);

        Assert.Equal("state", TypeOf(first));
    }

    [Fact]
    public async Task ACommand_ReachesTheSession_AndTheNewStateComesBack()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveAsync(socket); // the state every page gets first

        await SendAsync(socket, "{\"type\":\"refreshCables\"}");

        Assert.Equal("state", TypeOf(await ReceiveAsync(socket)));
    }

    [Fact]
    public async Task BadMessages_AreIgnored_AndThePageStaysConnected()
    {
        using WebSocket socket = await ConnectAsync(GoodOrigin);
        await ReceiveAsync(socket);

        await SendAsync(socket, "not json");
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
        await ReceiveAsync(socket);
        Assert.Equal(1, Hub.PageCount);

        // CloseAsync waits for the hub to answer the close.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);

        Assert.Equal(WebSocketState.Closed, socket.State);
        await WaitUntilAsync(() => Hub.PageCount == 0);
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

    private async Task<WebSocket> ConnectAsync(string origin)
    {
        WebSocketClient client = _app.GetTestServer().CreateWebSocketClient();
        client.ConfigureRequest = request => request.Headers.Origin = origin;
        return await client.ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);
    }

    private static async Task SendAsync(WebSocket socket, string text)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    // Every message from SsmLogger has a "type": state, row or error.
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
