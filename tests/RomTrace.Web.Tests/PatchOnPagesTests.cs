using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RomTrace.Definitions.Json;
using RomTrace.PatchMaker;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchMaker.Tests;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Session;
using RomTrace.Settings;

namespace RomTrace.Web.Tests;

/// <summary>
/// What the page is told about the open ROM's patch, and what it can ask for. The server is in
/// memory.
/// </summary>
public sealed class PatchOnPagesTests : IAsyncLifetime
{
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(20);

    private readonly string _folder = Directory.CreateTempSubdirectory("RomTracePatchPages").FullName;
    private readonly LoggerSession _session;
    private readonly RomSession _romSession;
    private readonly WebApplication _app;

    public PatchOnPagesTests()
    {
        File.WriteAllText(Path.Combine(_folder, "definition.json"), MadeUpRom.Definition);
        string dataFolder = Path.Combine(_folder, "patch-data");
        Directory.CreateDirectory(dataFolder);
        File.WriteAllText(Path.Combine(dataFolder, PatchDataText.InternalId + ".json"), PatchDataText.Good);
        string settingsPath = Path.Combine(_folder, "settings.json");
        new AppSettings { LogFolder = Path.Combine(_folder, "logs"), DefinitionFolders = [_folder], PluginFolders = [] }.Save(settingsPath);
        _session = new LoggerSession(settingsPath);
        _romSession = new RomSession(() => _folder, [new JsonDefinitionFormat()]);

        // Set up as in the real app, but in memory.
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(_session);
        builder.Services.AddSingleton(_romSession);
        builder.Services.AddSingleton(new ReplaySession(() => _folder, () => null));
        builder.Services.AddSingleton<ClientHub>();
        _app = builder.Build();
        _app.UseWebSockets();
        _app.Map("/ws", (HttpContext context, ClientHub hub) => hub.AcceptAsync(context));
        var patch = new OpenRomPatch(_romSession, new RomPatcher(dataFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));
        _ = new PatchOnPages(patch, _app.Services.GetRequiredService<ClientHub>());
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
    public async Task APage_IsToldTheState_AndAgainWhenTheRomChanges()
    {
        using WebSocket socket = await ConnectPageAsync();
        JsonElement nothing = await ReceiveAsync(socket, "patchState");
        Assert.Equal(0, nothing.GetProperty("romNumber").GetInt32());

        await OpenRomAsync();

        JsonElement state = await ReceiveAsync(socket, "patchState");
        Assert.Equal(["changes", "checksums", "hasPatch", "problem", "ramFree", "romNumber", "tables", "type"], NamesIn(state));
        Assert.Equal(1, state.GetProperty("romNumber").GetInt32());
        JsonElement table = state.GetProperty("tables")[0];
        Assert.Equal(["bytes", "goesWith", "group", "name", "picked", "problem"], NamesIn(table));
        Assert.Equal(MadeUpRom.Timing, table.GetProperty("name").GetString());
        Assert.Equal(MadeUpRom.TimingB, table.GetProperty("goesWith")[0].GetString());
    }

    [Fact]
    public async Task ThePatch_IsMadeAndTakenOut()
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync();

        await SendAsync(socket, new { type = "patch.make", romNumber = 1, tables = new[] { MadeUpRom.Idle } });
        JsonElement made = await ReceiveAsync(socket, "patchState", state => state.GetProperty("hasPatch").GetBoolean());
        Assert.NotEqual(0, made.GetProperty("changes").GetArrayLength());

        await SendAsync(socket, new { type = "patch.look", romNumber = 1 });
        await ReceiveAsync(socket, "patchState", state => state.GetProperty("hasPatch").GetBoolean());

        await SendAsync(socket, new { type = "patch.takeOut", romNumber = 1 });
        await ReceiveAsync(socket, "patchState", state => !state.GetProperty("hasPatch").GetBoolean());
    }

    [Theory]
    [InlineData("patch.make", 1, "Couldn't make the patch", "No tables are picked")]
    [InlineData("patch.make", 7, "Couldn't make the patch", "")]
    [InlineData("patch.takeOut", 1, "Couldn't take the patch out", "no live tuning patch")]
    [InlineData("patch.look", 7, "Couldn't look at the patch", "")]
    [InlineData("patch.other", 1, "Couldn't do that", "There's no command")]
    public async Task WhatCantBeDone_IsSaid_AndTheStateIsSentAgain(string type, int romNumber, string title, string text)
    {
        await OpenRomAsync();
        using WebSocket socket = await ConnectPageAsync();

        await SendAsync(socket, new { type, romNumber, tables = Array.Empty<string>() });

        JsonElement error = await ReceiveAsync(socket, "error");
        Assert.Equal(title, error.GetProperty("title").GetString());
        Assert.Contains(text, error.GetProperty("text").GetString());
        await ReceiveAsync(socket, "patchState");
    }

    private async Task OpenRomAsync()
    {
        string path = Path.Combine(_folder, "test.bin");
        File.WriteAllBytes(path, MadeUpRom.Make());
        await _romSession.RunAsync(new RomCommand("rom.open", File: path));
    }

    private async Task<WebSocket> ConnectPageAsync()
    {
        WebSocketClient client = _app.GetTestServer().CreateWebSocketClient();
        client.ConfigureRequest = request => request.Headers.Origin = "http://localhost:5280";
        return await client.ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);
    }

    private static Task SendAsync(WebSocket socket, object command) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(command), WebSocketMessageType.Text, true, CancellationToken.None);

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

        using JsonDocument json = JsonDocument.Parse(Encoding.UTF8.GetString(message.ToArray()));
        return json.RootElement.Clone();
    }

    private static string[] NamesIn(JsonElement thing) => thing.EnumerateObject().Select(property => property.Name).Order().ToArray();
}
