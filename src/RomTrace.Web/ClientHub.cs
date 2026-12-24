using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Session;

namespace RomTrace.Web;

/// <summary>
/// Connects web pages to the <see cref="LoggerSession"/>, the <see cref="RomSession"/> and the
/// <see cref="ReplaySession"/>: commands come in over each page's WebSocket, and every message
/// from any of them goes out to every open page.
/// </summary>
/// <remarks>
/// Messages are JSON text. Each page has an outbox and a loop that sends from it, because a
/// WebSocket can only send one message at a time while the sessions send from several
/// threads (rows come from the reader's thread).
///
/// Commands whose type starts with "rom." are for the ROM editor, those starting "replay." are
/// for the replay, and the rest are for the logger. Other code can add a kind of its own with
/// <see cref="AddCommands"/>.
/// </remarks>
public sealed class ClientHub
{
    // camelCase names, like JavaScript.
    private static readonly JsonSerializerOptions OutgoingJson = new(JsonSerializerDefaults.Web);

    // Commands are checked more strictly: a missing list (null) in a command is a mistake, not an empty list.
    private static readonly JsonSerializerOptions IncomingJson = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    // A page that falls this far behind (a sleeping laptop, say) skips rows until it catches up,
    // so its outbox can't grow without end. State and error messages are never skipped.
    internal const int MaxWaitingMessages = 100;

    private readonly LoggerSession _session;
    private readonly RomSession _romSession;
    private readonly ReplaySession _replaySession;
    private readonly CancellationToken _stopping;   // RomTrace is shutting down
    private readonly ILogger<ClientHub> _logger;
    private readonly Lock _lock = new();
    private readonly List<Channel<string>> _outboxes = [];
    private readonly Dictionary<string, Action<string>> _addedCommands = []; // by the start of their type; each is given the JSON

    public ClientHub(LoggerSession session, RomSession romSession, ReplaySession replaySession, IHostApplicationLifetime lifetime, ILogger<ClientHub> logger)
    {
        _session = session;
        _romSession = romSession;
        _replaySession = replaySession;
        _stopping = lifetime.ApplicationStopping;
        _logger = logger;
        _session.Send += SendToPages;
        _romSession.Send += SendRomMessageToPages;
        _replaySession.Send += SendReplayMessageToPages;
    }

    /// <summary>
    /// A page has connected, and is sent every message from now on. The action it gives sends a
    /// message to that page only, for what it should know from the start.
    /// </summary>
    public event Action<Action<object>>? PageJoined;

    /// <summary>
    /// A page went away: closed, reloaded, or its connection lost. No more of its added commands
    /// run after this. What it asked of the sessions may still be running.
    /// </summary>
    public event Action? PageClosed;

    /// <summary>
    /// Adds a kind of command, for types that start with <paramref name="prefix"/>. Call it
    /// before any page connects.
    /// </summary>
    /// <param name="run">
    /// Runs one command, on the page's own loop. No command that waits for the user or the car
    /// holds it up, and it must be quick itself, as the page's next one waits for it.
    /// </param>
    public void AddCommands<T>(string prefix, Action<T> run) where T : class
    {
        _addedCommands.Add(prefix, json =>
        {
            T? command = JsonSerializer.Deserialize<T>(json, IncomingJson);
            if (command is not null)
            {
                run(command);
            }
        });
    }

    /// <summary>
    /// Sends a message to every page. Never throws: what goes wrong is logged.
    /// </summary>
    /// <param name="message">has its type in a "Type" of its own, as the page reads it</param>
    public void SendToEveryPage(object message) => SendToPagesSafely(message, message.GetType().Name);

    /// <summary>
    /// True for pages loaded from RomTrace itself (see <see cref="SiteAddress.Origins"/>).
    /// </summary>
    public static bool IsAllowedOrigin(string origin) => SiteAddress.Origins.Contains(origin);

    /// <summary>
    /// How many pages are connected. Tests use this to check a closed page is forgotten.
    /// </summary>
    internal int PageCount
    {
        get
        {
            lock (_lock)
            {
                return _outboxes.Count;
            }
        }
    }

    public async Task AcceptAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // Any web page can open a WebSocket to localhost. Only RomTrace's own page may control the car.
        if (!IsAllowedOrigin(context.Request.Headers.Origin.ToString()))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        // Stop when the page goes away, or when RomTrace shuts down (which waits for open requests to finish).
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, _stopping);
        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
        await RunAsync(socket, stop);
    }

    private async Task RunAsync(WebSocket socket, CancellationTokenSource stop)
    {
        Channel<string> outbox = AddOutbox();
        Task sending = SendLoopAsync(socket, outbox.Reader, stop);
        // The sessions' commands each run in a loop of their own (see below), so this one is
        // always free to read the next. Each session catches every error in its own commands, so
        // the loops can't fail.
        Channel<Command> loggerCommands = Channel.CreateUnbounded<Command>();
        Task runningLoggerCommands = RunLoggerCommandsAsync(loggerCommands.Reader, stop.Token);
        Channel<RomCommand> romCommands = Channel.CreateUnbounded<RomCommand>();
        _ = RunRomCommandsAsync(romCommands.Reader);
        Channel<ReplayCommand> replayCommands = Channel.CreateUnbounded<ReplayCommand>();
        _ = RunReplayCommandsAsync(replayCommands.Reader);
        // The page counts as connected now. So whatever goes wrong from here on, the end of this
        // method must run, to forget the page and say it went away.
        try
        {
            await SendFirstMessagesAsync(outbox);
            while (true)
            {
                string? json = await ReceiveAsync(socket, stop.Token);
                if (json is null)
                {
                    break; // the page closed the socket
                }

                RunCommand(json, loggerCommands.Writer, romCommands.Writer, replayCommands.Writer);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // The page was closed or reloaded, sending to it failed, or RomTrace is closing. So
            // what it sent that hasn't begun mustn't reach the car any more.
            stop.Cancel();
        }
        finally
        {
            // First, as what follows can take a while. Each is told on its own, so one that fails
            // doesn't stop the next, which may be the one that turns off writing to the car.
            foreach (Action tellPageClosed in Delegate.EnumerateInvocationList(PageClosed))
            {
                RunSafely(tellPageClosed);
            }
            // These loops aren't waited for: an Open window left showing, or a long analysis,
            // mustn't stop the page closing, or RomTrace quitting. Each ends once it has run the
            // commands it was sent already.
            romCommands.Writer.TryComplete();
            replayCommands.Writer.TryComplete();
            // This one is, so nothing is connected or logged after RomTrace has closed the car's
            // connection. If the page closed normally, it runs what it was sent already. Otherwise
            // it only finishes the command it's running.
            loggerCommands.Writer.TryComplete();
            RemoveOutbox(outbox);
            await runningLoggerCommands;
            await sending;
        }

        // The page asked to close. Answer, so it sees a clean close rather than an error.
        if (socket.State == WebSocketState.CloseReceived)
        {
            try
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            }
            catch (WebSocketException)
            {
                // It went away first. Nothing to do.
            }
        }
    }

    private async Task SendFirstMessagesAsync(Channel<string> outbox)
    {
        // The page gets the broadcasts already, so the session can send its state to everyone. It
        // sends states in the order it makes them, so this page's first state can't be overtaken
        // by an older one. (A few rows may arrive before it; the page skips those.)
        // The ROM editor's and the replay's last states go to this page only: sent to every
        // page, the ROM editor's would close a value half typed into a table in another tab.
        await _session.SendStateAsync();
        _romSession.SendLastState(message => outbox.Writer.TryWrite(Serialize(message)));
        _replaySession.SendLastState(message => outbox.Writer.TryWrite(Serialize(message)));
        RunSafely(() => PageJoined?.Invoke(message => outbox.Writer.TryWrite(Serialize(message))));
    }

    /// <summary>
    /// Hands a command from a page to the session it's for. Anything that isn't a command our
    /// page sends is ignored.
    /// </summary>
    private void RunCommand(string json, ChannelWriter<Command> loggerCommands, ChannelWriter<RomCommand> romCommands,
        ChannelWriter<ReplayCommand> replayCommands)
    {
        try
        {
            string? type = CommandType(json);
            if (type is null)
            {
                return;
            }

            if (type.StartsWith("rom.", StringComparison.Ordinal))
            {
                RomCommand? romCommand = JsonSerializer.Deserialize<RomCommand>(json, IncomingJson);
                if (romCommand is not null)
                {
                    romCommands.TryWrite(romCommand);
                }
            }
            else if (type.StartsWith("replay.", StringComparison.Ordinal))
            {
                ReplayCommand? replayCommand = JsonSerializer.Deserialize<ReplayCommand>(json, IncomingJson);
                if (replayCommand is not null)
                {
                    replayCommands.TryWrite(replayCommand);
                }
            }
            else if (FindAddedCommand(type) is { } runAdded)
            {
                runAdded(json);
            }
            else
            {
                Command? command = JsonSerializer.Deserialize<Command>(json, IncomingJson);
                if (command is { Type: "quit" })
                {
                    // Not queued, as the command before it may be stuck in a cable's driver. Any
                    // others still waiting behind that one are dropped when the page closes.
                    _ = _session.RunAsync(command);
                }
                else if (command is not null)
                {
                    loggerCommands.TryWrite(command);
                }
            }
        }
        catch (JsonException)
        {
            // Not something our page sends; ignore it.
        }
        catch (Exception ex)
        {
            // Only from a command other code added. The page can still send others.
            _logger.LogError(ex, "A command from the page failed");
        }
    }

    private Action<string>? FindAddedCommand(string type)
    {
        foreach ((string prefix, Action<string> run) in _addedCommands)
        {
            if (type.StartsWith(prefix, StringComparison.Ordinal))
            {
                return run;
            }
        }
        return null;
    }

    // For telling other code about a page: a mistake there mustn't stop the page's connection,
    // or its tidying up.
    private void RunSafely(Action tell)
    {
        try
        {
            tell();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Something went wrong as a page connected or went away");
        }
    }

    /// <summary>
    /// The command's "type", or null if it has none (like {}).
    /// </summary>
    /// <remarks>
    /// Only the type is read here, so each command is then read once, as the kind it is.
    /// </remarks>
    private static string? CommandType(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!root.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return type.GetString();
    }

    /// <summary>
    /// Runs one page's logger commands, one after another in the order they came. Once stopped, it
    /// finishes the one it's running and drops the rest.
    /// </summary>
    /// <remarks>
    /// A loop of its own, because connecting to the car can take a while.
    /// </remarks>
    private async Task RunLoggerCommandsAsync(ChannelReader<Command> loggerCommands, CancellationToken stop)
    {
        await foreach (Command command in loggerCommands.ReadAllAsync())
        {
            if (stop.IsCancellationRequested)
            {
                return;
            }
            await _session.RunAsync(command);
        }
    }

    /// <summary>
    /// Runs one page's ROM commands, one after another in the order they came.
    /// </summary>
    /// <remarks>
    /// A loop of its own, because a ROM command can take a long time: the Open and Save As
    /// windows wait for the user. The page's other commands, like Quit, mustn't wait behind it.
    /// </remarks>
    private async Task RunRomCommandsAsync(ChannelReader<RomCommand> romCommands)
    {
        await foreach (RomCommand command in romCommands.ReadAllAsync())
        {
            await _romSession.RunAsync(command);
        }
    }

    /// <summary>
    /// Runs one page's replay commands, one after another in the order they came.
    /// </summary>
    /// <remarks>
    /// A loop of its own, because opening or analysing a long log takes a while, and the page's
    /// other commands, like Quit, mustn't wait behind it. Not the ROM commands' loop either, or
    /// an analysis would wait for an Open window to close.
    /// </remarks>
    private async Task RunReplayCommandsAsync(ChannelReader<ReplayCommand> replayCommands)
    {
        await foreach (ReplayCommand command in replayCommands.ReadAllAsync())
        {
            await _replaySession.RunAsync(command);
        }
    }

    /// <summary>
    /// Adds a page's outbox, so it gets every broadcast from now on.
    /// </summary>
    internal Channel<string> AddOutbox()
    {
        // Unbounded channels can count the messages waiting in them (Reader.Count),
        // which Broadcast uses to skip rows for slow pages.
        Channel<string> outbox = Channel.CreateUnbounded<string>();
        lock (_lock)
        {
            _outboxes.Add(outbox);
        }

        return outbox;
    }

    /// <summary>
    /// Stops broadcasting to a page, and ends its send loop once the messages already waiting are sent.
    /// </summary>
    internal void RemoveOutbox(Channel<string> outbox)
    {
        lock (_lock)
        {
            _outboxes.Remove(outbox);
        }

        outbox.Writer.TryComplete();
    }

    internal void Broadcast(string json, bool canSkip)
    {
        lock (_lock)
        {
            foreach (Channel<string> outbox in _outboxes)
            {
                if (canSkip && outbox.Reader.Count >= MaxWaitingMessages)
                {
                    continue;
                }

                outbox.Writer.TryWrite(json);
            }
        }
    }

    // Each session's messages are a type of their own, so each has a method to hand to its
    // Send event. They all do the same.
    private void SendToPages(UiMessage message) => SendToPagesSafely(message, message.Type);

    private void SendRomMessageToPages(RomMessage message) => SendToPagesSafely(message, message.Type);

    private void SendReplayMessageToPages(ReplayMessage message)
    {
        bool sent = SendToPagesSafely(message, message.Type);

        // A page waits for a log it asked to analyze, so it has to hear if that isn't coming.
        if (!sent && message is LogAnalysisMessage)
        {
            var error = new ReplayErrorMessage("Couldn't analyze the log", "That log was too much to send to the page. Try a shorter one.");
            SendToPagesSafely(error, error.Type);
        }
    }

    // Runs on whichever thread the session sends from. A failure here must not reach the session.
    // Gives false if the message could not be sent.
    private bool SendToPagesSafely(object message, string type)
    {
        try
        {
            Broadcast(Serialize(message), CanSkip(message));
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't send a \"{Type}\" message to the pages", type);
            return false;
        }
    }

    /// <summary>
    /// Whether a page that has fallen behind can miss this message: a row of live values, or
    /// the trace that goes with it. The next one comes straight after. Everything else must
    /// arrive.
    /// </summary>
    internal static bool CanSkip(object message)
    {
        return message is RowMessage || message is RomTraceMessage;
    }

    private static async Task SendLoopAsync(WebSocket socket, ChannelReader<string> outbox, CancellationTokenSource stop)
    {
        try
        {
            await foreach (string json in outbox.ReadAllAsync(stop.Token))
            {
                await socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, stop.Token);
            }
        }
        catch (Exception)
        {
            // Whatever went wrong, this page can't be sent to any more. Stop the receive loop
            // too, so RunAsync removes the page's outbox and nothing piles up in it.
            stop.Cancel();
        }
    }

    /// <summary>
    /// The next text message from the page, or null once the page closes the socket.
    /// </summary>
    private static async Task<string?> ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var message = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(message.ToArray());
            }
        }
    }

    // By the message's own type, so all of its fields are written, not just the base record's.
    private static string Serialize(object message) => JsonSerializer.Serialize(message, message.GetType(), OutgoingJson);
}
