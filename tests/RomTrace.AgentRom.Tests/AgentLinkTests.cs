using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using RomTrace.Definitions.Json;
using RomTrace.RomEditor;
using RomTrace.RomEditor.Tests;

namespace RomTrace.AgentRom.Tests;

/// <summary>
/// The link between RomTrace and an AI agent's program, with both ends in the test. Its name is
/// made up, so a RomTrace that's running is never found.
/// </summary>
/// <remarks>
/// Sample Timing's cells are 0, 5, 10, 15, 20 and 25 degrees.
/// </remarks>
public sealed class AgentLinkTests : IAsyncLifetime
{
    private const string Timing = "Sample Timing";
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(10);

    private readonly TestRom _testRom = new();
    private readonly FakeFileDialogs _dialogs = new();
    private readonly string _name;
    private readonly RomSession _session;
    private readonly AgentAccess _access;
    private readonly AgentLink _link;

    public AgentLinkTests()
    {
        _name = OperatingSystem.IsWindows() ? $"RomTrace.Test.{Guid.NewGuid():N}" : Path.Combine(_testRom.Folder, "a.sock");
        _testRom.Write("test.bin");
        _testRom.Write("other.bin");
        _session = NewSession(_dialogs);
        _access = new AgentAccess(_session, longestWait: TimeSpan.FromMilliseconds(50));
        _link = new AgentLink(_access, _name, "1.2.3");
    }

    public async Task InitializeAsync() => await _session.RunAsync(new RomCommand("rom.open", File: PathOf("test.bin")));

    public async Task DisposeAsync()
    {
        await _link.CloseAsync();
        _testRom.Dispose();
    }

    private RomSession NewSession(FakeFileDialogs dialogs) => new(() => _testRom.DefinitionFolder, [new JsonDefinitionFormat()], dialogs);

    private string PathOf(string name) => Path.Combine(_testRom.Folder, name);

    private void Switch(bool on) => _access.Run(new AgentCommand("agent.allow", _session.OpenRomNumber, on));

    private AgentLinkClient Connect() => AgentLinkClient.Connect(_name, new LinkWaits { Connect = LongWait, FirstLine = LongWait, Answer = LongWait });

    // For when there's nothing to connect to, so the test doesn't wait long to find that out.
    private ToolException ConnectFails()
    {
        var waits = new LinkWaits { Connect = TimeSpan.FromMilliseconds(100), FirstLine = TimeSpan.FromMilliseconds(100) };
        return Assert.Throws<ToolException>(() => AgentLinkClient.Connect(_name, waits).Dispose());
    }

    private static JsonObject SetCell(double value) => new()
    {
        ["table"] = Timing,
        ["part"] = "cells",
        ["way"] = "set",
        ["amount"] = value,
        ["range"] = new JsonObject { ["fromX"] = 1, ["toX"] = 1, ["fromY"] = 1, ["toY"] = 1 },
    };

    private static JsonElement Json(JsonObject arguments) => JsonSerializer.SerializeToElement(arguments);

    private static async Task WaitUntilAsync(Func<bool> isSo)
    {
        using var limit = new CancellationTokenSource(LongWait);
        while (!isSo())
        {
            await Task.Delay(10, limit.Token);
        }
    }

    // An agent's program that sends whatever the test says.
    private async Task<NamedPipeClientStream> ConnectRawAsync()
    {
        var pipe = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync((int)LongWait.TotalMilliseconds);
        return pipe;
    }

    private static async Task<JsonObject?> ReadAsync(LinkLines lines)
    {
        using var limit = new CancellationTokenSource(LongWait);
        byte[]? line = await lines.ReadAsync(limit.Token);
        return line is null ? null : JsonNode.Parse(line)!.AsObject();
    }

    // A RomTrace that sends these lines to whoever connects, and reads what it's sent. Then, once
    // a request has come, hangs up if it should.
    private async Task PretendRomTraceAsync(NamedPipeServerStream pipe, string firstLine, bool hangsUp = false)
    {
        await pipe.WaitForConnectionAsync();
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(firstLine + "\n"));
        await new LinkLines(pipe).ReadAsync(CancellationToken.None);
        if (hangsUp)
        {
            pipe.Dispose();
        }
    }

    private NamedPipeServerStream PretendPipe() =>
        new(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    [Fact]
    public void TheAgent_IsToldWhichRomIsOpen()
    {
        Switch(on: true);

        using AgentLinkClient agent = Connect();

        Assert.Equal(PathOf("test.bin"), agent.RomPath);
        Assert.Equal("TEST0001", agent.IdInRom);
        Assert.Null(agent.WhyEnded);
    }

    [Fact]
    public async Task EveryTool_AnswersTheSame_ForACopyAndForTheOpenRom()
    {
        // The copy is in a folder of its own, so both can be saved with the same name.
        string copyFolder = Directory.CreateDirectory(PathOf("copy")).FullName;
        string copyPath = _testRom.Write(Path.Combine("copy", "test.bin"));
        RomDraft copy = await OpenCopyAsync(copyPath);
        Switch(on: true);
        using AgentLinkClient agent = Connect();

        var readTiming = new JsonObject { ["table"] = Timing };
        var save = new JsonObject { ["fileName"] = "saved.bin" };
        AssertSame(TableReader.ListTables(copy, Arguments([])), agent.Call("list_tables", Json([])));
        AssertSame(TableReader.ReadTable(copy, Arguments(readTiming)), agent.Call("read_table", Json(readTiming)));
        AssertSame(TableShape.Describe(copy, Arguments(readTiming)), agent.Call("table_shape", Json(readTiming)));
        AssertSame(TableChanger.ChangeTable(copy, Arguments(SetCell(1))), agent.Call("change_table", Json(SetCell(1))));
        AssertSame(TableChanger.ListChanges(copy, Arguments([])), agent.Call("list_changes", Json([])));
        AssertSame(RomSaver.Save(copy, Arguments(save), path => path, _ => { }), agent.Call("save_rom", Json(save)));

        Assert.Equal(File.ReadAllBytes(Path.Combine(copyFolder, "saved.bin")), File.ReadAllBytes(PathOf("saved.bin")));
    }

    // Opened by another session, only to have a ROM of its own.
    private async Task<RomDraft> OpenCopyAsync(string path)
    {
        RomSession other = NewSession(new FakeFileDialogs());
        await other.RunAsync(new RomCommand("rom.open", File: path));
        var access = new AgentAccess(other);
        access.Run(new AgentCommand("agent.allow", other.OpenRomNumber, On: true));
        return await access.RunAsync(access.SwitchNumber!.Value, rom => rom with { Id = "rom-1", IsOpenInRomTrace = false });
    }

    private static ToolArguments Arguments(JsonObject arguments) => new(Json(arguments));

    // Only which ROM it is may differ, and what becomes of it once it's saved.
    private static void AssertSame(JsonObject fromCopy, JsonObject fromOpenRom)
    {
        Assert.Equal("a copy of the file, not the ROM open in RomTrace", (string?)fromCopy["where"]);
        Assert.Equal("the ROM open in RomTrace", (string?)fromOpenRom["where"]);
        foreach (string name in new[] { "romId", "where", "path", "savedAs", "changeList", "closed", "note" })
        {
            fromCopy.Remove(name);
            fromOpenRom.Remove(name);
        }
        Assert.NotEmpty(fromCopy);
        Assert.Equal(fromCopy.ToJsonString(), fromOpenRom.ToJsonString());
    }

    [Theory]
    [InlineData("rom.open")]
    [InlineData("rom.save")]
    [InlineData("connect")]
    [InlineData("agent.allow")]
    [InlineData("open_rom")]
    [InlineData("List_Tables")]
    public void AnythingButTheSixRequests_IsRefusedByName_AndTheAgentCanGoOn(string tool)
    {
        Switch(on: true);
        using AgentLinkClient agent = Connect();

        var refused = Assert.Throws<ToolException>(() => agent.Call(tool, Json(new JsonObject { ["file"] = PathOf("other.bin") })));

        Assert.Contains($"\"{tool}\"", refused.Message);
        Assert.Equal(PathOf("test.bin"), (string?)agent.Call("list_changes", Json([]))["path"]);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("5")]
    [InlineData("{}")]
    [InlineData("{\"tool\":5,\"arguments\":{}}")]
    [InlineData("{\"tool\":\"list_tables\"}")]
    [InlineData("{\"tool\":\"list_tables\",\"arguments\":[]}")]
    [InlineData("{\"tool\":\"read_table\",\"arguments\":{\"table\":{\"a\":1}}}")]
    [InlineData("{\"tool\":\"\\ud800\",\"arguments\":{}}")]
    [InlineData("{\"tool\":\"read_table\",\"arguments\":{\"table\":\"\\ud800\"}}")]
    public async Task AWrongRequest_IsRefused_AndTheNextOneIsAnswered(string request)
    {
        Switch(on: true);
        await AssertRefusedThenAnsweredAsync(Encoding.UTF8.GetBytes(request + "\n"));
    }

    [Fact]
    public async Task DeepNesting_AndBytesThatArentText_AreRefused()
    {
        Switch(on: true);
        string deep = new string('[', 100_000) + new string(']', 100_000);
        await AssertRefusedThenAnsweredAsync(Encoding.UTF8.GetBytes($"{{\"tool\":\"list_tables\",\"arguments\":{deep}}}\n"));
        await AssertRefusedThenAnsweredAsync([0xFF, 0xFE, 0x00, (byte)'\n']);
    }

    private async Task AssertRefusedThenAnsweredAsync(byte[] request)
    {
        using NamedPipeClientStream pipe = await ConnectRawAsync();
        var lines = new LinkLines(pipe);
        await ReadAsync(lines);

        await pipe.WriteAsync(request);
        Assert.NotNull((string?)(await ReadAsync(lines))!["refused"]);

        await pipe.WriteAsync("{\"tool\":\"list_changes\",\"arguments\":{}}\n"u8.ToArray());
        Assert.NotNull((await ReadAsync(lines))!["answer"]);
    }

    [Fact]
    public async Task ALineThatsTooLong_EndsThatConnection_AndTheNextAgentGetsIn()
    {
        Switch(on: true);
        using (NamedPipeClientStream pipe = await ConnectRawAsync())
        {
            var lines = new LinkLines(pipe);
            await ReadAsync(lines);
            // It may hang up before all of it is written.
            await Assert.ThrowsAnyAsync<IOException>(async () =>
            {
                while (true)
                {
                    await pipe.WriteAsync(new byte[64 * 1024]).AsTask().WaitAsync(LongWait);
                }
            });
        }

        using AgentLinkClient agent = Connect();
        Assert.NotNull(agent.Call("list_changes", Json([])));
    }

    [Fact]
    public async Task AnAgentThatSaysNothing_DoesntHoldUpTheRomOrTheSwitch()
    {
        Switch(on: true);
        using NamedPipeClientStream silent = await ConnectRawAsync();

        await _session.RunAsync(new RomCommand("rom.openTable", Table: Timing)).WaitAsync(LongWait);
        Switch(on: false);

        Assert.False(_access.State.Allowed);
        await _link.CloseAsync().WaitAsync(LongWait);
    }

    [Fact]
    public async Task AnAgentThatNeverReads_DoesntHoldUpTheRomOrTheSwitch()
    {
        Switch(on: true);
        using NamedPipeClientStream pipe = await ConnectRawAsync();
        using var enough = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        byte[] request = "{\"tool\":\"list_tables\",\"arguments\":{}}\n"u8.ToArray();
        // Until the answers it doesn't read have filled the pipe, and then the requests have.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            while (true)
            {
                await pipe.WriteAsync(request, enough.Token);
            }
        });

        await _session.RunAsync(new RomCommand("rom.openTable", Table: Timing)).WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Run(() => Switch(on: false)).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(_access.State.Allowed);
    }

    [Fact]
    public void ASecondAgent_IsToldAnotherMayHaveIt_AndGetsInOnceItsGone()
    {
        Switch(on: true);
        using (AgentLinkClient first = Connect())
        {
            Assert.Contains("Another AI agent", ConnectFails().Message);
            Assert.NotNull(first.Call("list_changes", Json([])));
        }

        using AgentLinkClient second = Connect();
        Assert.NotNull(second.Call("list_changes", Json([])));
    }

    [Fact]
    public async Task TurnedOff_TheAgentIsToldWhy_AndNobodyCanConnect()
    {
        Switch(on: true);
        using AgentLinkClient agent = Connect();
        agent.Call("change_table", Json(SetCell(1)));

        _access.TurnOff("The page was closed.");
        await WaitUntilAsync(() => agent.WhyEnded is not null);

        Assert.StartsWith("The page was closed.", agent.WhyEnded);
        var refused = Assert.Throws<ToolException>(() => agent.Call("change_table", Json(SetCell(2))));
        Assert.Contains("Nothing was done", refused.Message);
        await WaitUntilAsync(() => ConnectFails().Message.StartsWith("RomTrace has no ROM for an AI agent now."));
    }

    [Fact]
    public async Task TurnedOffAndOnAgain_TheOldConnectionStaysEnded()
    {
        Switch(on: true);
        using AgentLinkClient old = Connect();

        Switch(on: false);
        Switch(on: true);

        using AgentLinkClient next = Connect();
        Assert.NotNull(next.Call("list_changes", Json([])));
        await WaitUntilAsync(() => old.WhyEnded is not null);
        Assert.Throws<ToolException>(() => old.Call("list_changes", Json([])));
    }

    [Fact]
    public async Task AnotherRomOpened_EndsTheConnection()
    {
        Switch(on: true);
        using AgentLinkClient agent = Connect();

        await _session.RunAsync(new RomCommand("rom.open", File: PathOf("other.bin")));
        await WaitUntilAsync(() => agent.WhyEnded is not null);

        Assert.StartsWith("Another ROM has been opened in RomTrace", agent.WhyEnded);
    }

    [Fact]
    public async Task WhenRomTraceCloses_TheAgentIsTold_AndTheLinkCantStartAgain()
    {
        Switch(on: true);
        using AgentLinkClient agent = Connect();

        await _link.CloseAsync().WaitAsync(LongWait);
        await WaitUntilAsync(() => agent.WhyEnded is not null);

        Assert.StartsWith("RomTrace has closed.", agent.WhyEnded);
        Switch(on: true);
        ConnectFails();
    }

    [Fact]
    public async Task WhileTheRomIsBusy_TheAgentIsToldSo_AndCanConnectLater()
    {
        Switch(on: true);
        using var userPicks = new ManualResetEventSlim();
        _dialogs.UserPicks = userPicks;
        Task opening = Task.Run(() => _session.RunAsync(new RomCommand("rom.open")));
        try
        {
            Assert.True(_dialogs.OpenWindowShowing.Wait(LongWait));
            Assert.Contains("RomTrace is busy", Assert.Throws<ToolException>(() => Connect().Dispose()).Message);
        }
        finally
        {
            userPicks.Set();
            await opening;
        }

        using AgentLinkClient agent = Connect();
        Assert.Equal(PathOf("test.bin"), agent.RomPath);
    }

    [Fact]
    public async Task ASecondRomTrace_CantTurnItsSwitchOn_AndTheFirstGoesOn()
    {
        Switch(on: true);
        using (AgentLinkClient agent = Connect())
        {
            Assert.NotNull(agent.Call("list_changes", Json([])));
        }
        RomSession secondSession = NewSession(new FakeFileDialogs());
        await secondSession.RunAsync(new RomCommand("rom.open", File: PathOf("other.bin")));
        var secondAccess = new AgentAccess(secondSession);
        var second = new AgentLink(secondAccess, _name, "1.2.3");

        secondAccess.Run(new AgentCommand("agent.allow", secondSession.OpenRomNumber, On: true));
        await WaitUntilAsync(() => !secondAccess.State.Allowed);

        Assert.Contains("Another RomTrace", secondAccess.State.Why);
        Assert.True(_access.State.Allowed);
        using AgentLinkClient still = Connect();
        Assert.Equal(PathOf("test.bin"), still.RomPath);
        await second.CloseAsync();
    }

    [Theory]
    [InlineData("{\"link\":1,\"version\":\"1.0.0\",\"rom\":{\"name\":\"a\",\"path\":\"a\",\"idInRom\":\"a\"}}")]
    [InlineData("{\"link\":3,\"version\":\"9.0.0\",\"rom\":{\"name\":\"a\",\"path\":\"a\",\"idInRom\":\"a\"}}")]
    [InlineData("{\"version\":\"9.0.0\"}")]
    [InlineData("not json")]
    public async Task ARomTraceFromAnotherRelease_IsRefused(string firstLine)
    {
        using NamedPipeServerStream romTrace = PretendPipe();
        Task serving = PretendRomTraceAsync(romTrace, firstLine);

        var refused = Assert.Throws<ToolException>(() => Connect().Dispose());

        Assert.Contains("the same release", refused.Message);
        await serving.WaitAsync(LongWait);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithNoAnswer_ItsSaidNotToBeKnown_AndTheConnectionHasEnded(bool hangsUp)
    {
        using NamedPipeServerStream romTrace = PretendPipe();
        string hello = "{\"link\":2,\"version\":\"1.2.3\",\"rom\":{\"name\":\"a\",\"path\":\"a\",\"idInRom\":\"a\"}}";
        Task serving = PretendRomTraceAsync(romTrace, hello, hangsUp);
        TimeSpan answer = hangsUp ? LongWait : TimeSpan.FromMilliseconds(200);
        using AgentLinkClient agent = AgentLinkClient.Connect(_name, new LinkWaits { Connect = LongWait, FirstLine = LongWait, Answer = answer });

        var failed = Assert.Throws<ToolException>(() => agent.Call("change_table", Json(SetCell(1))));

        Assert.Contains("It isn't known whether this was done", failed.Message);
        Assert.NotNull(agent.WhyEnded);
        Assert.Contains("Nothing was done", Assert.Throws<ToolException>(() => agent.Call("list_changes", Json([]))).Message);
        await serving.WaitAsync(LongWait);
    }

    [Fact]
    public void ARequestThatsTooLong_IsNotSent_AndTheAgentCanGoOn()
    {
        Switch(on: true);
        using AgentLinkClient agent = Connect();

        var tooLong = new JsonObject { ["table"] = new string('a', LinkLines.MaxLineBytes) };
        Assert.Contains("too much", Assert.Throws<ToolException>(() => agent.Call("read_table", Json(tooLong))).Message);

        Assert.NotNull(agent.Call("list_changes", Json([])));
    }

    [Fact]
    public void ANameThatCantBeUsed_TurnsTheSwitchOffAndSaysWhy()
    {
        // "anonymous" is kept for other use on Windows; the other path is past what a socket can have.
        string badName = OperatingSystem.IsWindows() ? "anonymous" : Path.Combine(_testRom.Folder, new string('a', 110));
        var access = new AgentAccess(_session);
        var log = new LogLines();
        _ = new AgentLink(access, badName, "1.2.3", log);

        access.Run(new AgentCommand("agent.allow", _session.OpenRomNumber, On: true));

        Assert.True(SpinWait.SpinUntil(() => !access.State.Allowed, LongWait));
        string why = OperatingSystem.IsWindows() ? "The link for it stopped working." : "The path of RomTrace's settings folder is too long for this computer's links between programs.";
        Assert.Equal($"RomTrace couldn't let an AI agent in. {why}", access.State.Why);
        // Neither the error's own words nor the path, which could have a customer's name in it.
        string line = Assert.Single(log.Lines, line => line.StartsWith("Error"));
        Assert.Contains(why, line);
        Assert.DoesNotContain(badName, line);
        Assert.DoesNotContain("   at ", line);
    }

    [Fact]
    public void ALinkName_IsTheSameForTheSameFolder_AndDoesntShowIt()
    {
        string folder = _testRom.Folder;
        string name = AgentLinkName.For(folder);

        Assert.Equal(name, AgentLinkName.For(folder + Path.DirectorySeparatorChar));
        Assert.NotEqual(name, AgentLinkName.For(Path.Combine(folder, "other")));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(name, AgentLinkName.For(folder.ToUpperInvariant()));
            Assert.StartsWith("RomTrace.Agent.", name);
            Assert.DoesNotContain(Path.GetFileName(folder), name);
        }
        else
        {
            Assert.Equal(Path.Combine(folder, "agent.sock"), name);
        }
    }

    [Fact]
    public void ASocketPath_IsCountedInBytes()
    {
        Assert.False(AgentLinkName.IsTooLong(new string('a', 103)));
        Assert.True(AgentLinkName.IsTooLong(new string('a', 104)));
        Assert.True(AgentLinkName.IsTooLong(new string('é', 52)));
    }

    [WindowsFact]
    public void AnAgentThatLeavesBeforeItsWaitedFor_DoesntStopTheNextOne()
    {
        // The link logs this line when its pipe is there, just before it waits for an agent.
        using var hasLeft = new ManualResetEventSlim();
        var log = new CallsOnLine("An AI agent can now work on the open ROM", () =>
        {
            using var pipe = new NamedPipeClientStream(".", _name + ".2", PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(LongWait);
            pipe.Dispose();
            hasLeft.Set();
        });
        var access = new AgentAccess(_session);
        _ = new AgentLink(access, _name + ".2", "1.2.3", log);
        access.Run(new AgentCommand("agent.allow", _session.OpenRomNumber, On: true));
        Assert.True(hasLeft.Wait(LongWait)); // or the next one could get in first

        using (AgentLinkClient agent = AgentLinkClient.Connect(_name + ".2", new LinkWaits { Connect = LongWait }))
        {
            Assert.Equal(PathOf("test.bin"), agent.RomPath);
        }
        Assert.True(access.State.Allowed);
        access.TurnOff("The test is over.");
    }

    /// <summary>
    /// Does something at the moment a line is logged.
    /// </summary>
    private sealed class CallsOnLine(string text, Action call) : ILoggerFactory, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception) == text)
            {
                call();
            }
        }
    }

    // The rights are checked, not a try over the network: for this PC by its own name, Windows uses
    // the user's normal sign-in, which isn't in the NETWORK group. Only another PC would be refused.
    [WindowsFact]
    public async Task OnlyThisUserMayUseThePipe_AndNotOverTheNetwork()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // skipped there anyway; this is for the compiler
        }
        Switch(on: true);
        using NamedPipeClientStream pipe = await ConnectRawAsync();
        using WindowsIdentity user = WindowsIdentity.GetCurrent();

        PipeSecurity security = pipe.GetAccessControl();

        var rules = new List<string>();
        foreach (PipeAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            rules.Add($"{rule.AccessControlType} {rule.IdentityReference} {rule.PipeAccessRights}");
        }
        Assert.Equal(["Deny S-1-5-2 FullControl", $"Allow {user.User} FullControl"], rules); // S-1-5-2 is the NETWORK group
        Assert.Equal(user.Owner, security.GetOwner(typeof(SecurityIdentifier)));
    }

    [UnixFact]
    public async Task ASocketLeftByACrash_IsReplaced_AndOnlyThisUserMayUseTheNewOne()
    {
        await File.WriteAllTextAsync(_name, "");

        Switch(on: true);
        using AgentLinkClient agent = Connect();

        Assert.Equal(PathOf("test.bin"), agent.RomPath);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_name));
        }
    }
}
