using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using RomTrace.AgentRom;
using RomTrace.Definitions.Json;
using RomTrace.RomEditor;

namespace RomTrace.Mcp.Tests;

/// <summary>
/// The ROM tools on the ROM open in RomTrace. RomTrace's end of the link is in the test, with a
/// name made from the test's own folder, so a RomTrace that's running is never found.
/// </summary>
/// <remarks>
/// Sample Timing's cells are 0, 5, 10, 15, 20 and 25 degrees.
/// </remarks>
public sealed class RomInRomTraceTests : IAsyncLifetime
{
    private static readonly object InRomTrace = new { openInRomTrace = true };
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(10);
    private static readonly LinkWaits PatientWaits = new() { Connect = LongWait };

    private readonly TestFolders _folders = new();
    private readonly string _openRom;
    private readonly RomSession _session;
    private readonly AgentAccess _access;
    private readonly AgentLink _link;

    public RomInRomTraceTests()
    {
        // Outside the folders the agent may open copies from, which this ROM doesn't need.
        _openRom = _folders.WriteRom(Path.Combine(_folders.Outside, "open.bin"));
        _session = new RomSession(() => _folders.Definitions, [new JsonDefinitionFormat()], dialogs: null);
        _access = new AgentAccess(_session, longestWait: TimeSpan.FromMilliseconds(500));
        _link = new AgentLink(_access, _folders.LinkName, "1.2.3");
    }

    public Task InitializeAsync() => OpenInRomTraceAsync(_openRom);

    public async Task DisposeAsync()
    {
        await _link.CloseAsync();
        _folders.Dispose();
    }

    private Task OpenInRomTraceAsync(string path) => _session.RunAsync(new RomCommand("rom.open", File: path));

    private void Switch(bool on)
    {
        _access.Run(new AgentCommand("agent.allow", _session.OpenRomNumber, on));
        if (on)
        {
            AgentLinkClient.Connect(_folders.LinkName, PatientWaits).Dispose(); // so the link is there for sure
        }
    }

    private RomToolCaller Tools(bool allowSave = false) => new(_folders, allowSave, PatientWaits);

    private static object SetTo(string romId, double amount) => new
    {
        romId,
        table = "Sample Timing",
        part = "cells",
        way = "set",
        amount,
        range = new { fromX = 1, toX = 1, fromY = 1, toY = 1 },
    };

    private static string? TextIn(JsonElement answer, string name) => answer.GetProperty(name).GetString();

    private Task<bool> HasChangesAsync() => _session.EditOpenRomAsync(_session.OpenRomNumber, null, LongWait, rom => new RomEdit<bool>(rom.Rom.HasUnsavedChanges));

    [Fact]
    public async Task TheAgent_WorksOnTheRomOpenInRomTrace()
    {
        Switch(on: true);
        var agent = new TestAgent(_folders); // with no folder allowed, as this ROM needs none

        JsonElement changes = agent
            .Then("open_rom", InRomTrace)
            .Then("list_tables", new { romId = "rom-1" })
            .Then("read_table", new { romId = "rom-1", table = "Sample Timing" })
            .Then("change_table", SetTo("rom-1", 1))
            .Ask("list_changes", new { romId = "rom-1" });

        Assert.Equal("rom-1", TextIn(changes, "romId"));
        Assert.Equal("the ROM open in RomTrace", TextIn(changes, "where"));
        Assert.Equal(_openRom, TextIn(changes, "path"));
        Assert.Equal(1, changes.GetProperty("changesInRom").GetInt32());
        Assert.True(await HasChangesAsync());
    }

    [Fact]
    public void OpenedAgain_ItKeepsItsId_AndSaysWhichRomItIs()
    {
        Switch(on: true);
        using RomToolCaller tools = Tools();

        JsonElement first = tools.Call("open_rom", InRomTrace);
        tools.Call("change_table", SetTo("rom-1", 1));
        JsonElement again = tools.Call("open_rom", InRomTrace);

        Assert.Equal("rom-1", TextIn(first, "romId"));
        Assert.Equal(_openRom, TextIn(first, "path"));
        Assert.Equal("MADEUP01", TextIn(first, "idInRom"));
        Assert.False(first.GetProperty("wasAlreadyOpen").GetBoolean());
        Assert.Equal("rom-1", TextIn(again, "romId"));
        Assert.True(again.GetProperty("wasAlreadyOpen").GetBoolean());
        Assert.Equal(1, again.GetProperty("changes").GetInt32());
    }

    [Fact]
    public void WithTheSwitchOff_ItsRefused_AndNoCopyIsOpenedInstead()
    {
        using var tools = new RomToolCaller(_folders, waits: new LinkWaits { Connect = TimeSpan.FromMilliseconds(100) });

        var refused = Assert.Throws<ToolException>(() => tools.Call("open_rom", InRomTrace));

        Assert.Contains("have its switch for AI agents off", refused.Message);
        Assert.Throws<ToolException>(() => tools.Call("list_changes", new { romId = "rom-1" }));
    }

    [Fact]
    public void ACopy_IsRefusedWhileRomTraceHasOne_ButOneOpenedBeforeStays()
    {
        string path = _folders.WriteRom("copy.bin");
        string other = _folders.WriteRom("other.bin");
        using RomToolCaller tools = Tools();
        JsonElement copy = tools.Call("open_rom", new { path });
        Assert.StartsWith("a copy of the file", TextIn(copy, "where"));

        Switch(on: true);
        Assert.Contains("no copy was opened", Assert.Throws<ToolException>(() => tools.Call("open_rom", new { path = other })).Message);
        Assert.Equal("rom-2", TextIn(tools.Call("open_rom", InRomTrace), "romId"));
        Assert.Contains("no copy was opened", Assert.Throws<ToolException>(() => tools.Call("open_rom", new { path = other })).Message);

        // A change to the one doesn't show in the other.
        tools.Call("change_table", SetTo("rom-2", 1));
        JsonElement changes = tools.Call("list_changes", new { romId = "rom-1" });
        Assert.StartsWith("a copy of the file", TextIn(changes, "where"));
        Assert.Equal(0, changes.GetProperty("changesInRom").GetInt32());
    }

    [Fact]
    public async Task ACopy_IsRefusedWhileRomTraceIsBusy()
    {
        string path = _folders.WriteRom("copy.bin");
        Switch(on: true);
        using RomToolCaller tools = Tools();
        using var done = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        Task working = Task.Run(() => _session.EditOpenRomAsync(_session.OpenRomNumber, null, LongWait, _ =>
        {
            started.Set();
            done.Wait(LongWait);
            return new RomEdit<bool>(true);
        }));
        try
        {
            Assert.True(started.Wait(LongWait));
            string refused = Assert.Throws<ToolException>(() => tools.Call("open_rom", new { path })).Message;
            Assert.StartsWith("No copy was opened", refused);
            Assert.Contains("RomTrace is busy", refused);
        }
        finally
        {
            done.Set();
            await working;
        }
    }

    [Fact]
    public void ACopy_IsRefusedWhileAnotherAgentHasTheRom_UntilTheSwitchIsOff()
    {
        string path = _folders.WriteRom("copy.bin");
        Switch(on: true);
        var shortWaits = new LinkWaits { Connect = TimeSpan.FromMilliseconds(200), FirstLine = TimeSpan.FromMilliseconds(200) };
        using var tools = new RomToolCaller(_folders, waits: shortWaits);
        using (AgentLinkClient.Connect(_folders.LinkName, PatientWaits))
        {
            string refused = Assert.Throws<ToolException>(() => tools.Call("open_rom", new { path })).Message;
            Assert.StartsWith("No copy was opened", refused);
            Assert.Contains("Another AI agent", refused);
        }

        Switch(on: false);
        Assert.True(SpinWait.SpinUntil(() => new RomInRomTrace(_folders.LinkName, new RomDrafts(), shortWaits).WhyNoCopy() is null, LongWait));
        Assert.Equal("rom-1", tools.Call("open_rom", new { path }).GetProperty("romId").GetString());
    }

    [Fact]
    public async Task AnOldId_IsRefused_OnceTheUserHasAnotherRomOpen()
    {
        Switch(on: true);
        using RomToolCaller tools = Tools(allowSave: true);
        tools.Call("open_rom", InRomTrace);
        string other = _folders.WriteRom("other.bin");

        await OpenInRomTraceAsync(other);
        Assert.Contains("Another ROM has been opened", await FailsOnceToldAsync(tools));
        Switch(on: true);

        JsonElement opened = tools.Call("open_rom", InRomTrace);
        Assert.Equal("rom-2", TextIn(opened, "romId"));
        Assert.Equal(other, TextIn(opened, "path"));
        foreach (string tool in new[] { "list_tables", "list_changes", "close_rom", "save_rom" })
        {
            Assert.Contains("rom-1 can't be used any more", Assert.Throws<ToolException>(() => tools.Call(tool, new { romId = "rom-1" })).Message);
        }
        Assert.Throws<ToolException>(() => tools.Call("change_table", SetTo("rom-1", 1)));
        Assert.False(await HasChangesAsync());
    }

    // The old connection's end is told a moment after the switch goes off.
    private static async Task<string> FailsOnceToldAsync(RomToolCaller tools)
    {
        using var limit = new CancellationTokenSource(LongWait);
        while (true)
        {
            string message = Assert.Throws<ToolException>(() => tools.Call("change_table", SetTo("rom-1", 1))).Message;
            if (message.StartsWith("rom-1 can't be used any more"))
            {
                return message;
            }
            await Task.Delay(10, limit.Token);
        }
    }

    [Fact]
    public async Task Saving_IsRefusedWithoutAllowSave_BeforeRomTraceIsAsked()
    {
        Switch(on: true);
        using (RomToolCaller tools = Tools())
        {
            tools.Call("open_rom", InRomTrace);
            tools.Call("change_table", SetTo("rom-1", 1));
            var refused = Assert.Throws<ToolException>(() => tools.Call("save_rom", new { romId = "rom-1", fileName = "saved.bin" }));
            Assert.Contains("--allow-save", refused.Message);
        }
        Assert.True(await HasChangesAsync());
        Assert.False(File.Exists(Path.Combine(_folders.Outside, "saved.bin")));
    }

    [Fact]
    public async Task Saved_TheNewFileIsTheOneOpenInRomTrace_UnderTheSameId()
    {
        Switch(on: true);
        using RomToolCaller tools = Tools(allowSave: true);
        tools.Call("open_rom", InRomTrace);
        tools.Call("change_table", SetTo("rom-1", 1));

        JsonElement saved = tools.Call("save_rom", new { romId = "rom-1", fileName = "saved.bin" });

        string newPath = Path.Combine(_folders.Outside, "saved.bin");
        Assert.Equal(newPath, TextIn(saved, "savedAs"));
        Assert.Contains("now the ROM open in RomTrace", TextIn(saved, "note"));
        Assert.Equal(newPath, TextIn(tools.Call("list_changes", new { romId = "rom-1" }), "path"));
        Assert.Equal(newPath, TextIn(tools.Call("list_roms", new { }).GetProperty("openInRomTrace"), "path"));
        Assert.False(await HasChangesAsync());
    }

    [Fact]
    public async Task Closing_OnlyLetsGoOfIt()
    {
        Switch(on: true);
        using RomToolCaller tools = Tools();
        tools.Call("open_rom", InRomTrace);
        tools.Call("change_table", SetTo("rom-1", 1));

        Assert.True(tools.Call("close_rom", new { romId = "rom-1" }).GetProperty("closed").GetBoolean());

        Assert.True(await HasChangesAsync());
        Assert.True(_access.State.Allowed);
        Assert.Throws<ToolException>(() => tools.Call("list_changes", new { romId = "rom-1" }));
        Assert.Equal("rom-2", TextIn(tools.Call("open_rom", InRomTrace), "romId"));
    }

    [Fact]
    public void ListRoms_SaysWhetherThereIsOneInRomTrace()
    {
        string inFolder = _folders.WriteRom("copy.bin");
        JsonElement off = new TestAgent(_folders, _folders.Roms).Ask("list_roms");
        Assert.False(off.GetProperty("openInRomTrace").GetProperty("available").GetBoolean());
        Assert.Equal(inFolder, off.GetProperty("roms")[0].GetString());
        Assert.Contains("openInRomTrace", new TestAgent(_folders).AskAndFail("list_roms")); // no folder, and no switch on

        Switch(on: true);

        JsonElement on = new TestAgent(_folders).Ask("list_roms").GetProperty("openInRomTrace"); // still no folder
        Assert.True(on.GetProperty("available").GetBoolean());
        Assert.Equal(_openRom, TextIn(on, "path"));
    }

    [Fact]
    public void OpenRom_WantsOneOfAPathAndOpenInRomTrace()
    {
        string path = _folders.WriteRom("copy.bin");
        using RomToolCaller tools = Tools();

        foreach (object arguments in new object[] { new { }, new { path, openInRomTrace = true }, new { openInRomTrace = false }, new { openInRomTrace = "yes" } })
        {
            Assert.Contains("openInRomTrace", Assert.Throws<ToolException>(() => tools.Call("open_rom", arguments)).Message);
        }
        Assert.Equal("rom-1", TextIn(tools.Call("open_rom", new { path, openInRomTrace = false }), "romId"));
    }

    [Fact]
    public async Task WithNoAnswerToAChange_ItsSaidNotToBeKnown_AndTheIdIsEnded()
    {
        // Only says which ROM it has and answers the first request, then never again.
        using var pipe = new NamedPipeServerStream(_folders.LinkName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        Task serving = Task.Run(async () =>
        {
            await pipe.WaitForConnectionAsync();
            await pipe.WriteAsync("{\"link\":1,\"version\":\"1\",\"rom\":{\"name\":\"a\",\"path\":\"a\",\"idInRom\":\"a\"}}\n"u8.ToArray());
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            await reader.ReadLineAsync();
            await pipe.WriteAsync("{\"answer\":{\"path\":\"a\"}}\n"u8.ToArray());
            await reader.ReadLineAsync();
        });
        using var tools = new RomToolCaller(_folders, waits: new LinkWaits { Connect = LongWait, Answer = TimeSpan.FromMilliseconds(500) });
        tools.Call("open_rom", InRomTrace);

        Assert.Contains("It isn't known whether this was done", Assert.Throws<ToolException>(() => tools.Call("change_table", SetTo("rom-1", 1))).Message);

        Assert.Contains("rom-1 can't be used any more", Assert.Throws<ToolException>(() => tools.Call("change_table", SetTo("rom-1", 1))).Message);
        await serving.WaitAsync(LongWait);
    }

    [Fact]
    public void TheLogTools_AnswerTheSame_WithAndWithoutTheLink()
    {
        _folders.WriteLog();
        var agent = new TestAgent(_folders);
        string without = agent.Ask("list_logs").GetRawText();

        Switch(on: true);

        Assert.Equal(without, agent.Then("open_rom", InRomTrace).Ask("list_logs").GetRawText());
    }
}
