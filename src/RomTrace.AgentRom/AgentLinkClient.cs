using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RomTrace.AgentRom;

/// <summary>
/// How long the agent's end of the link waits for RomTrace.
/// </summary>
public sealed record LinkWaits
{
    /// <summary>
    /// For the link to be there.
    /// </summary>
    public TimeSpan Connect { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// For RomTrace to say which ROM it is. Longer than RomTrace itself waits for its ROM while it's
    /// busy, so that it's RomTrace that says so.
    /// </summary>
    public TimeSpan FirstLine { get; init; } = TimeSpan.FromSeconds(7);

    public TimeSpan Answer { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// The agent's end of the link: one connection to the ROM open in RomTrace. Once it has ended it
/// can't be used again, and says why. Use it from one thread at a time.
/// </summary>
public sealed class AgentLinkClient : IDisposable
{
    /// <summary>
    /// What the agent is told when RomTrace's end of the link isn't there.
    /// </summary>
    public const string NothingThere =
        "RomTrace has no ROM for an AI agent now. It may not be running, have no ROM open, or have its switch for AI agents off. " +
        "Ask the user to turn it on, in RomTrace's ROM tab.";
    private const string AnotherAgent = "Another AI agent may be working on the ROM open in RomTrace. Only one can at a time. " +
        "The user can close the other one, or have it use close_rom.";
    private const string RunTheSameWay =
        "RomTrace won't let this program in, as they don't run the same way. Run RomTrace and the AI agent's app as the same user, " +
        "and on Windows both as administrator or neither.";
    private const string RomTraceClosed = "RomTrace closed, or ended the connection.";
    private const string Unreadable = "RomTrace sent something this program can't read. Use both programs from the same release.";

    private readonly NamedPipeClientStream _pipe;
    private readonly LinkLines _lines;
    private readonly LinkWaits _waits;
    private Task<byte[]?> _nextLine;    // always being read, so the end is seen even when nothing was asked
    private string? _whyEnded;

    private AgentLinkClient(NamedPipeClientStream pipe, LinkWaits waits)
    {
        _pipe = pipe;
        _lines = new LinkLines(pipe);
        _waits = waits;
        _nextLine = ReadNextLine();
    }

    /// <summary>
    /// The ROM's file when the connection was made. Saving moves the ROM to another file.
    /// </summary>
    public string RomPath { get; private set; } = "";

    public string IdInRom { get; private set; } = "";

    /// <summary>
    /// Why the connection has ended, in a sentence or two. Null while it hasn't.
    /// </summary>
    public string? WhyEnded
    {
        get
        {
            // Nothing was asked, so whatever has come is the end, or wrong.
            if (_whyEnded is null && _nextLine.IsCompleted)
            {
                JsonObject? message = TakeMessage();
                End(message is null ? RomTraceClosed : TextIn(message, "closed") ?? Unreadable);
            }
            return _whyEnded;
        }
    }

    /// <summary>
    /// Connects to RomTrace, and asks which ROM is open there.
    /// </summary>
    /// <exception cref="ToolException">there's no ROM to work on; says what the reason could be</exception>
    public static AgentLinkClient Connect(string linkName, LinkWaits? waits = null) =>
        TryConnect(linkName, waits ?? new LinkWaits()) ?? throw new ToolException(NothingThere);

    /// <summary>
    /// As <see cref="Connect"/>, but gives null if RomTrace's end isn't there now, and doesn't wait
    /// for it. For asking often.
    /// </summary>
    /// <exception cref="ToolException">it's there, but can't be used now; says why</exception>
    public static AgentLinkClient? ConnectIfThere(string linkName, LinkWaits? waits = null) =>
        IsThere(linkName) ? TryConnect(linkName, waits ?? new LinkWaits()) : null;

    // Null if there's nothing to connect to.
    private static AgentLinkClient? TryConnect(string linkName, LinkWaits waits)
    {
        NamedPipeClientStream? pipe = OpenPipe(linkName, waits.Connect);
        if (pipe is null)
        {
            return null;
        }
        var client = new AgentLinkClient(pipe, waits);
        try
        {
            client.ReadHello();
            return client;
        }
        catch (Exception)
        {
            client.Dispose();
            throw;
        }
    }

    // Null if there's nothing to connect to.
    private static NamedPipeClientStream? OpenPipe(string linkName, TimeSpan longestWait)
    {
        var pipe = new NamedPipeClientStream(".", linkName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            // The second limit is for a system that doesn't keep to the first.
            WaitFor(() => pipe.ConnectAsync((int)longestWait.TotalMilliseconds).WaitAsync(longestWait + longestWait));
            return pipe;
        }
        catch (UnauthorizedAccessException ex)
        {
            pipe.Dispose();
            throw new ToolException(RunTheSameWay, ex);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or ArgumentException or System.Net.Sockets.SocketException)
        {
            pipe.Dispose();
            // Windows makes the next agent wait to connect. Elsewhere it gets in, and waits for the
            // first line, so there it's only a file left by a crash.
            if (OperatingSystem.IsWindows() && IsThere(linkName))
            {
                throw new ToolException(AnotherAgent, ex);
            }
            return null;
        }
    }

    // Looks without connecting, which would take the link from someone else.
    private static bool IsThere(string linkName)
    {
        try
        {
            return OperatingSystem.IsWindows()
                ? Directory.EnumerateFiles(@"\\.\pipe\", linkName).Any()
                : File.Exists(linkName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void ReadHello()
    {
        if (!WaitForLine(_waits.FirstLine))
        {
            throw new ToolException(AnotherAgent);
        }
        JsonObject? hello = TakeMessage();
        if (hello is null)
        {
            throw new ToolException(RomTraceClosed);
        }
        if (TextIn(hello, "closed") is { } why)
        {
            throw new ToolException(why);
        }

        bool isSameLink = hello["link"] is JsonValue link && link.TryGetValue(out int number) && number == LinkMessages.Version;
        if (!isSameLink || hello["rom"] is not JsonObject rom)
        {
            throw new ToolException("RomTrace and this program are from different releases, and can't work together. Use both from the same release.");
        }
        RomPath = TextIn(rom, "path") ?? "";
        IdInRom = TextIn(rom, "idInRom") ?? "";
        _nextLine = ReadNextLine();
    }

    /// <summary>
    /// Has RomTrace run one of its tools on the ROM open there, and gives its answer.
    /// </summary>
    /// <exception cref="ToolException">RomTrace refused, or the connection has ended; says why, and whether it's known what was done</exception>
    public JsonObject Call(string tool, JsonElement arguments)
    {
        if (WhyEnded is { } whyEnded)
        {
            throw new ToolException($"{whyEnded} Nothing was done.");
        }

        Send(MakeRequest(tool, arguments));
        if (!WaitForLine(_waits.Answer))
        {
            throw EndWithoutAnswer("RomTrace didn't answer in time.");
        }
        JsonObject? message = TakeMessage();
        if (message is null)
        {
            throw EndWithoutAnswer(RomTraceClosed);
        }
        if (TextIn(message, "closed") is { } why)
        {
            End(why);
            throw new ToolException($"{why} This was not done.");
        }

        if (message["answer"] is JsonObject answer)
        {
            _nextLine = ReadNextLine();
            message.Remove("answer"); // so it can be put in another message
            return answer;
        }
        if (TextIn(message, "refused") is { } refused)
        {
            _nextLine = ReadNextLine();
            throw new ToolException(refused);
        }
        throw EndWithoutAnswer(Unreadable);
    }

    private static byte[] MakeRequest(string tool, JsonElement arguments)
    {
        try
        {
            return LinkLines.ToLine(LinkMessages.Request(tool, arguments));
        }
        catch (InvalidDataException ex)
        {
            throw new ToolException("That's too much to send to RomTrace at once. Nothing was done.", ex);
        }
    }

    private void Send(byte[] line)
    {
        try
        {
            using var tooLong = new CancellationTokenSource(_waits.Answer);
            WaitFor(() => _lines.SendAsync(line, tooLong.Token));
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            // RomTrace may have said why before it went, so what's read next decides.
        }
    }

    // For when it was sent but nothing came back: it may have been done just before.
    private ToolException EndWithoutAnswer(string why)
    {
        End(why);
        return new ToolException($"{why} It isn't known whether this was done. If it was to change or save the ROM, " +
            "have the user look in RomTrace before doing it again.");
    }

    private void End(string why)
    {
        _whyEnded ??= why;
        _pipe.Dispose(); // an answer that still comes must not be taken for the next one's
    }

    private Task<byte[]?> ReadNextLine() => Task.Run(() => _lines.ReadAsync(CancellationToken.None));

    private bool WaitForLine(TimeSpan longestWait) => Task.WaitAny([_nextLine], longestWait) == 0;

    // What has come, once it has. Null if RomTrace has gone. Something unreadable gives an empty message.
    private JsonObject? TakeMessage()
    {
        try
        {
            byte[]? line = _nextLine.GetAwaiter().GetResult();
            return line is null ? null : JsonNode.Parse(line) as JsonObject ?? [];
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            return [];
        }
    }

    private static string? TextIn(JsonObject message, string name) =>
        message[name] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    // The agent's program does one thing at a time, so it waits right here.
    private static void WaitFor(Func<Task> work) => Task.Run(work).GetAwaiter().GetResult();

    public void Dispose() => End("The connection was ended.");
}
