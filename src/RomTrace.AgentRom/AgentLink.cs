using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace RomTrace.AgentRom;

/// <summary>
/// RomTrace's end of the link: lets an AI agent's program on this computer work on the ROM open in
/// RomTrace, and do nothing else. It's there only while the user's switch is on.
/// </summary>
/// <remarks>
/// It has one background task, which serves one agent at a time, one request at a time. Nothing
/// waits for that task except the next one, and RomTrace closing. All it shares with the rest of
/// RomTrace is the open ROM, and it waits for that only as long as any other work on it may.
/// What an agent sends can be anything, so a wrong message is refused, and whatever else goes
/// wrong ends only that agent's connection.
/// </remarks>
public sealed class AgentLink
{
    private const int BufferSize = 64 * 1024;
    private const string AnotherRomTrace = "Another RomTrace on this computer already lets an AI agent work on its ROM. Turn the switch off there first.";

    // For an agent that doesn't read what it's sent, so it can't hold the link up for ever.
    private static readonly TimeSpan LongestSend = TimeSpan.FromSeconds(5);

    // For the last message, which nobody may be there to read.
    private static readonly TimeSpan LongestGoodbye = TimeSpan.FromSeconds(1);

    // After a connection goes wrong, so that one that always does can't keep the computer busy.
    private static readonly TimeSpan PauseAfterProblem = TimeSpan.FromMilliseconds(200);

    private readonly AgentAccess _access;
    private readonly string _name;
    private readonly string _programVersion;
    private readonly ILogger _logger;

    private readonly Lock _lock = new();
    private CancellationTokenSource? _stop;         // stops the task that's running; null while the switch is off
    private int? _servedSwitch;                     // the switch number that task is for
    private Task _running = Task.CompletedTask;     // never fails
    private bool _closing;

    /// <param name="name">where agents find it</param>
    /// <param name="programVersion">RomTrace's version, which the agent's end may show</param>
    public AgentLink(AgentAccess access, string name, string programVersion, ILoggerFactory? loggerFactory = null)
    {
        _access = access;
        _name = name;
        _programVersion = programVersion;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<AgentLink>();
        _access.Changed += FollowSwitch;
    }

    /// <summary>
    /// Ends the link for good, for when RomTrace closes. An agent using it is told. Waits a moment
    /// for that, but not for work that's stuck.
    /// </summary>
    public async Task CloseAsync()
    {
        _access.TurnOff("RomTrace has closed.");
        Task running;
        lock (_lock)
        {
            _closing = true;
            _ = _stop?.CancelAsync();
            running = _running;
        }
        await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(2)));
    }

    // Starts or stops the link, to match the switch as it is now. It only asks the task to stop,
    // so whoever turned the switch off never waits for an agent.
    private void FollowSwitch()
    {
        lock (_lock)
        {
            int? number = _access.SwitchNumber;
            if (_closing || number == _servedSwitch)
            {
                return;
            }

            _servedSwitch = number;
            _ = _stop?.CancelAsync(); // not Cancel, which would carry on with the task's work right here
            _stop = null;
            if (number is not null)
            {
                _stop = new CancellationTokenSource();
                CancellationToken stop = _stop.Token;
                Task before = _running;
                _running = Task.Run(() => RunAsync(number.Value, before, stop));
            }
        }
    }

    private async Task RunAsync(int switchNumber, Task before, CancellationToken stop)
    {
        try
        {
            await before; // both can't have the same name at once
            if (stop.IsCancellationRequested)
            {
                return;
            }

            await ServeAgentsAsync(switchNumber, stop);
        }
        catch (Exception ex)
        {
            // Only our own sentences go to the user and the agent: another one could have a full
            // path in it, with a customer's name.
            string why = ex is CantOpenException ? ex.Message : "The link for it stopped working.";
            _logger.LogError("The link for the AI agent doesn't work: {Why} ({Problem})", why, (ex.InnerException ?? ex).GetType().Name);
            // If it's been turned on again since, the next task says for itself if it can't start.
            if (_access.SwitchNumber == switchNumber)
            {
                _access.TurnOff($"RomTrace couldn't let an AI agent in. {why}");
            }
        }
        _logger.LogInformation("No AI agent can work on the open ROM now");
    }

    // Serves one agent after another, until the switch goes off.
    private async Task ServeAgentsAsync(int switchNumber, CancellationToken stop)
    {
        // The same one for as long as it works, so no other program can take the name between
        // two agents.
        NamedPipeServerStream pipe = await OpenPipeAsync();
        try
        {
            _logger.LogInformation("An AI agent can now work on the open ROM");
            while (!stop.IsCancellationRequested)
            {
                bool canBeUsedAgain = await ServeNextAgentAsync(pipe, switchNumber, stop);
                if (!canBeUsedAgain)
                {
                    pipe.Dispose();
                    pipe = await OpenPipeAsync();
                }
            }
        }
        finally
        {
            pipe.Dispose();
        }
    }

    // Throws, with a message for the user where we know the reason, if it can't be opened.
    private async Task<NamedPipeServerStream> OpenPipeAsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            if (AgentLinkName.IsTooLong(_name))
            {
                throw new CantOpenException("The path of RomTrace's settings folder is too long for this computer's links between programs.");
            }
            // A file left by a RomTrace that crashed is replaced below, and so would one still in
            // use be. So ask first if anyone's there.
            if (File.Exists(_name) && await DoesAnyoneAnswerAsync())
            {
                throw new CantOpenException(AnotherRomTrace);
            }
        }

        NamedPipeServerStream pipe;
        try
        {
            pipe = OperatingSystem.IsWindows()
                ? MakeWindowsPipe()
                : new NamedPipeServerStream(_name, PipeDirection.InOut, maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, BufferSize, BufferSize);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            // Windows lets only one have the name, so this says the name is taken.
            throw new CantOpenException(AnotherRomTrace, ex);
        }

        if (!OperatingSystem.IsWindows())
        {
            try
            {
                // Other users are refused when they connect. This way they can't even try.
                File.SetUnixFileMode(_name, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (Exception)
            {
                pipe.Dispose();
                throw;
            }
        }
        return pipe;
    }

    // Windows lets other computers open a pipe too, over the network. CurrentUserOnly would still
    // let this user in from there, and can't be used together with rights of our own.
    [SupportedOSPlatform("windows")]
    private NamedPipeServerStream MakeWindowsPipe()
    {
        using WindowsIdentity user = WindowsIdentity.GetCurrent();
        var rights = new PipeSecurity();
        rights.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        // The agent's end checks that the owner is the same as its own would be. As administrator
        // that's the Administrators group, not the user.
        rights.SetOwner(user.Owner!);
        rights.AddAccessRule(new PipeAccessRule(user.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, domainSid: null);
        rights.AddAccessRule(new PipeAccessRule(network, PipeAccessRights.FullControl, AccessControlType.Deny));
        return NamedPipeServerStreamAcl.Create(_name, PipeDirection.InOut, maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, BufferSize, BufferSize, rights);
    }

    private async Task<bool> DoesAnyoneAnswerAsync()
    {
        using var client = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            // The second limit is for a system that doesn't keep to the first, as when a program
            // has the socket but never takes a connection.
            await client.ConnectAsync(200).WaitAsync(TimeSpan.FromSeconds(1));
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    // Waits for an agent, and answers it until it goes away or the switch goes off. Whatever goes
    // wrong with one agent must not stop the next one. Gives false if this pipe can't be used for
    // the next one.
    private async Task<bool> ServeNextAgentAsync(NamedPipeServerStream pipe, int switchNumber, CancellationToken stop)
    {
        var lines = new LinkLines(pipe);
        try
        {
            await pipe.WaitForConnectionAsync(stop);
            await AnswerAgentAsync(lines, switchNumber, stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Not hung up here: that would take back a message the agent hasn't read yet. Closing
            // the pipe doesn't.
            if (pipe.IsConnected)
            {
                await SayGoodbyeAsync(lines, _access.WhyEnded(switchNumber) ?? "RomTrace has ended this.");
            }
            return true;
        }
        catch (Exception ex)
        {
            // Without the details, as a bad program could have this written again and again.
            _logger.LogWarning("The connection with an AI agent went wrong, and was ended ({Problem})", ex.GetType().Name);
            await Task.Delay(PauseAfterProblem, CancellationToken.None);
        }
        return HangUp(pipe);
    }

    private async Task AnswerAgentAsync(LinkLines lines, int switchNumber, CancellationToken stop)
    {
        JsonObject hello;
        try
        {
            hello = await _access.RunAsync(switchNumber, rom => LinkMessages.Hello(_programVersion, rom));
        }
        catch (ToolException ex)
        {
            await SayGoodbyeAsync(lines, ex.Message);
            await WaitUntilItHangsUpAsync(lines);
            return;
        }

        await SendAsync(lines, LinkLines.ToLine(hello));
        while (await lines.ReadAsync(stop) is { } line)
        {
            // From here to the answer it isn't stopped, so the agent is always told what was done.
            await SendAsync(lines, await AnswerToAsync(line, switchNumber));
        }
    }

    private static async Task SendAsync(LinkLines lines, byte[] line)
    {
        using var tooLong = new CancellationTokenSource(LongestSend);
        await lines.SendAsync(line, tooLong.Token);
    }

    private async Task SayGoodbyeAsync(LinkLines lines, string why)
    {
        try
        {
            using var tooLong = new CancellationTokenSource(LongestGoodbye);
            await lines.SendAsync(LinkLines.ToLine(LinkMessages.Closed(why)), tooLong.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            _logger.LogDebug("The AI agent was gone already, or didn't read the last message ({Problem})", ex.GetType().Name);
        }
    }

    // Hanging up first could take the last message away before it's read.
    private static async Task WaitUntilItHangsUpAsync(LinkLines lines)
    {
        using var tooLong = new CancellationTokenSource(LongestGoodbye);
        try
        {
            while (await lines.ReadAsync(tooLong.Token) is not null)
            {
                // Whatever it still sends is passed over.
            }
        }
        catch (OperationCanceledException)
        {
            // It had its time.
        }
    }

    // Makes the pipe ready for the next agent. Gives false if it can't be.
    private static bool HangUp(NamedPipeServerStream pipe)
    {
        try
        {
            pipe.Disconnect();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            // Waiting for an agent failed. On Windows, that's one that came and went before the
            // wait began. The pipe then counts as never connected, so it can't be hung up, and
            // every later wait would fail too.
            return false;
        }
    }

    // The line to send back. Never throws: whatever is wrong with the request is said in it.
    private async Task<byte[]> AnswerToAsync(byte[] line, int switchNumber)
    {
        JsonObject answer;
        try
        {
            using JsonDocument request = JsonDocument.Parse(line);
            answer = LinkMessages.Answer(await RunToolAsync(request.RootElement, switchNumber));
        }
        catch (ToolException ex)
        {
            answer = LinkMessages.Refused(ex.Message);
        }
        catch (JsonException)
        {
            answer = LinkMessages.Refused("That isn't a request RomTrace can read.");
        }
        catch (Exception ex)
        {
            _logger.LogError("Something the AI agent asked for went wrong ({Problem})", ex.GetType().Name);
            answer = LinkMessages.Refused("Something went wrong in RomTrace. Look at the ROM again before going on.");
        }

        try
        {
            return LinkLines.ToLine(answer);
        }
        catch (InvalidDataException)
        {
            return LinkLines.ToLine(LinkMessages.Refused("It was done, but the answer is too long to send. Ask for less at once."));
        }
    }

    // The only tools an agent can use here, and a table's shape, which is only read. Nothing it
    // sends is passed on to any other part of RomTrace.
    private async Task<JsonObject> RunToolAsync(JsonElement request, int switchNumber)
    {
        if (request.ValueKind != JsonValueKind.Object)
        {
            throw new ToolException("A request must be an object, with a \"tool\" and its \"arguments\".");
        }
        string tool = new ToolArguments(request).RequiredText("tool");
        if (!request.TryGetProperty("arguments", out JsonElement given) || given.ValueKind != JsonValueKind.Object)
        {
            throw new ToolException("A request needs the tool's \"arguments\", as an object.");
        }

        var arguments = new ToolArguments(given);
        return tool switch
        {
            "list_tables" => await _access.RunAsync(switchNumber, rom => TableReader.ListTables(rom, arguments)),
            "read_table" => await _access.RunAsync(switchNumber, rom => TableReader.ReadTable(rom, arguments)),
            TableShape.Request => await _access.RunAsync(switchNumber, rom => TableShape.Describe(rom, arguments)),
            "change_table" => await _access.RunAsync(switchNumber, rom => TableChanger.ChangeTable(rom, arguments)),
            "list_changes" => await _access.RunAsync(switchNumber, rom => TableChanger.ListChanges(rom, arguments)),
            "save_rom" => await _access.SaveAsync(switchNumber, arguments),
            _ => throw new ToolException($"RomTrace has nothing called \"{Shorten(tool)}\" for an AI agent."),
        };
    }

    private static string Shorten(string text) => text.Length <= 50 ? text : text[..50] + "...";

    // For a reason we know, in a sentence the user and the agent may see.
    private sealed class CantOpenException(string message, Exception? innerException = null) : Exception(message, innerException);
}
