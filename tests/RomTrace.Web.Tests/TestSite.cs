using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Session;

namespace RomTrace.Web.Tests;

/// <summary>
/// RomTrace's web server, set up as in the real app but in memory, and what the tests do as a
/// page connected to it.
/// </summary>
internal static class TestSite
{
    /// <summary>How long a test waits for something before it fails.</summary>
    public static readonly TimeSpan LongWait = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The longest a test holds something up on purpose, so a broken test can't hang. It's more
    /// than <see cref="LongWait"/>, so the hold can't end by itself while the test waits.
    /// </summary>
    public static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The server, not started yet. <paramref name="pageEnded"/> is run each time a page's
    /// connection is all over.
    /// </summary>
    public static WebApplication BuildApp(LoggerSession session, RomSession romSession, ReplaySession replaySession, Action? pageEnded = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(session);
        builder.Services.AddSingleton(romSession);
        builder.Services.AddSingleton(replaySession);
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
                pageEnded?.Invoke();
            }
        });
        return app;
    }

    public static async Task<WebSocket> ConnectPageAsync(WebApplication app, string origin = "http://localhost:5280")
    {
        WebSocketClient client = app.GetTestServer().CreateWebSocketClient();
        client.ConfigureRequest = request => request.Headers.Origin = origin;
        return await client.ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);
    }

    public static Task SendAsync(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>The next message, whatever it is.</summary>
    public static async Task<JsonElement> ReceiveAsync(WebSocket socket)
    {
        using var limit = new CancellationTokenSource(LongWait);
        return await ReceiveAsync(socket, limit.Token);
    }

    /// <summary>
    /// The next message of this type that the test is waiting for. Any other that comes first
    /// is passed over.
    /// </summary>
    public static async Task<JsonElement> ReceiveAsync(WebSocket socket, string type, Func<JsonElement, bool>? isIt = null)
    {
        using var limit = new CancellationTokenSource(LongWait);
        while (true)
        {
            JsonElement message = await ReceiveAsync(socket, limit.Token);
            if (TypeOf(message) == type && (isIt is null || isIt(message)))
            {
                return message;
            }
        }
    }

    private static async Task<JsonElement> ReceiveAsync(WebSocket socket, CancellationToken limit)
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

    /// <summary>Every message from RomTrace has a "type", like state, row, romState or error.</summary>
    public static string? TypeOf(JsonElement message) => message.GetProperty("type").GetString();

    /// <summary>The names of everything in it, in order of the alphabet.</summary>
    public static string[] NamesIn(JsonElement thing) => thing.EnumerateObject().Select(property => property.Name).Order().ToArray();

    public static async Task WaitUntilAsync(Func<bool> isSo)
    {
        var waited = Stopwatch.StartNew();
        while (!isSo())
        {
            if (waited.Elapsed > LongWait)
            {
                throw new TimeoutException("It didn't happen in time.");
            }
            await Task.Delay(10);
        }
    }
}
