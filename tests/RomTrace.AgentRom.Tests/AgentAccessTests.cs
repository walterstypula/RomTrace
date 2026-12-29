using System.Text.Json;
using System.Text.Json.Nodes;
using RomTrace.Definitions.Json;
using RomTrace.RomEditor;
using RomTrace.RomEditor.Tests;

namespace RomTrace.AgentRom.Tests;

/// <summary>
/// The switch that lets an AI agent work on the ROM open in RomTrace, and what the agent can do
/// there while it's on.
/// </summary>
/// <remarks>
/// The agent's changes here are the real ones, with all their checks. Sample Timing's cells are
/// 0, 5, 10, 15, 20 and 25 degrees, and it has a max of 30.
/// </remarks>
public sealed class AgentAccessTests : IDisposable
{
    private const string Timing = "Sample Timing";
    private const string SampleSwitch = "sample switch";
    private const string UsersOwnWarning = "Some of the changes are the user's own, not the agent's.";
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(5);

    private readonly TestRom _testRom = new();
    private readonly FakeFileDialogs _dialogs = new();
    private readonly RomSession _session;
    private readonly AgentAccess _access;
    private readonly List<RomMessage> _sent = [];
    private int _timesChanged;

    public AgentAccessTests()
    {
        GiveTimingAMaxOf30();
        _testRom.Write("test.bin");
        _testRom.Write("other.bin");
        // The limits are ignored for the user's changes throughout: never for the agent's.
        _session = new RomSession(() => _testRom.DefinitionFolder, [new JsonDefinitionFormat()], _dialogs,
            ignoreDefinitionLimits: () => true);
        _session.Send += _sent.Add;
        _access = new AgentAccess(_session, longestWait: TimeSpan.FromMilliseconds(50));
        _access.Changed += () => _timesChanged++;
    }

    public void Dispose() => _testRom.Dispose();

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private string PathOf(string name) => Path.Combine(_testRom.Folder, name);

    private void GiveTimingAMaxOf30()
    {
        string path = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string json = File.ReadAllText(path);
        const string scaling = "\"units\": \"degrees\", \"expression\": \"(x*.5)-10\"";
        Assert.Contains(scaling, json);
        File.WriteAllText(path, json.Replace(scaling, scaling + ", \"min\": 0, \"max\": 30"));
    }

    private Task OpenRomAsync(string name = "test.bin") => _session.RunAsync(new RomCommand("rom.open", File: PathOf(name)));

    private void Switch(bool on) => _access.Run(new AgentCommand("agent.allow", LastState.RomNumber, on));

    // Opens the ROM with the switch on, and gives back the switch's number.
    private async Task<int> OpenRomForAgentAsync()
    {
        await OpenRomAsync();
        Switch(on: true);
        return _access.SwitchNumber!.Value;
    }

    private Task UserSetsAsync(int index, string value) =>
        _session.RunAsync(new RomCommand("rom.set", Table: Timing, Part: "cells", Indexes: [index], Value: value, RomNumber: LastState.RomNumber));

    private Task UserTurnsSampleSwitchOffAsync() =>
        _session.RunAsync(new RomCommand("rom.setSwitch", Table: SampleSwitch, State: "off", RomNumber: LastState.RomNumber));

    private Task<JsonObject> AgentListsChangesAsync(int switchNumber) =>
        _access.RunAsync(switchNumber, draft => TableChanger.ListChanges(draft, Arguments([])));

    private static ToolArguments Arguments(JsonObject arguments) => new(JsonSerializer.SerializeToElement(arguments));

    // The agent sets one of Sample Timing's cells, across its first row. x counts from 1.
    private Task<JsonObject> AgentSetsAsync(int switchNumber, int x, double value) =>
        _access.RunAsync(switchNumber, draft => AgentSets(draft, x, value));

    private static JsonObject AgentSets(RomDraft draft, int x, double value) =>
        TableChanger.ChangeTable(draft, Arguments(new JsonObject
        {
            ["table"] = Timing,
            ["part"] = "cells",
            ["way"] = "set",
            ["amount"] = value,
            ["range"] = new JsonObject { ["fromX"] = x, ["toX"] = x, ["fromY"] = 1, ["toY"] = 1 },
        }));

    private Task<JsonObject> AgentSavesAsync(int switchNumber, string fileName) =>
        _access.SaveAsync(switchNumber, Arguments(new JsonObject { ["fileName"] = fileName }));

    private void AssertFirstCells(string first, string second)
    {
        Assert.Equal(first, LastTable.Cells[0]);
        Assert.Equal(second, LastTable.Cells[1]);
    }

    [Fact]
    public async Task AChange_IsMarkedAsTheAgents_AndTheStatusNamesTheTable()
    {
        int number = await OpenRomForAgentAsync();

        await AgentSetsAsync(number, x: 2, value: 8);

        Assert.Equal(Timing, LastState.OpenTable);
        Assert.Equal("The AI agent changed Sample Timing.", LastState.Status);
        AssertFirstCells("0.0", "8.0");
        Assert.Equal([new NamedChange("cells", 1, "the AI agent")], LastTable.ChangedBy);
    }

    [Fact]
    public async Task TheAgent_ReadsTheUsersChanges()
    {
        int number = await OpenRomForAgentAsync();
        await UserSetsAsync(0, "3");
        _sent.Clear();

        double value = await _access.RunAsync(number, draft => draft.Rom.ReadValue(draft.Rom.FindTable(Timing)!.Cells!, 0));

        Assert.Equal(3, value);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task TheLimitsAreKept_ThoughTheUserIgnoresThem()
    {
        int number = await OpenRomForAgentAsync();
        await UserSetsAsync(1, "40");

        JsonObject answer = await AgentSetsAsync(number, x: 1, value: 40);

        Assert.Equal(1, (int)answer["keptToALimit"]!);
        AssertFirstCells("30.0", "40.0"); // the user's went past the max, the agent's stopped at it
    }

    [Fact]
    public async Task AChangeThatsRefused_ChangesNothing_AndSendsNothing()
    {
        int number = await OpenRomForAgentAsync();
        _sent.Clear();

        await Assert.ThrowsAsync<ToolException>(() => AgentSetsAsync(number, x: 9, value: 1));

        Assert.Empty(_sent);
        Assert.False(await _access.RunAsync(number, draft => draft.Rom.HasUnsavedChanges));
    }

    [Fact]
    public async Task TheSwitch_IsOffUntilTurnedOn_AndOffAgainForAnotherRom()
    {
        await OpenRomAsync();
        Assert.False(_access.State.Allowed);
        Assert.Null(_access.SwitchNumber);

        Switch(on: true);
        Assert.Equal(new AgentStateMessage(true, 1, null), _access.State);
        Assert.Equal(1, _timesChanged);
        int number = _access.SwitchNumber!.Value;

        await OpenRomAsync("other.bin");
        Assert.False(_access.State.Allowed);
        Assert.Equal(2, _timesChanged);
        var refused = await Assert.ThrowsAsync<ToolException>(() => AgentSetsAsync(number, x: 1, value: 1));
        Assert.StartsWith("Another ROM has been opened in RomTrace", refused.Message);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task AnOldNumber_IsRefused_OnceItsOnForAnotherRom()
    {
        int oldNumber = await OpenRomForAgentAsync();
        int newNumber;
        await OpenRomAsync("other.bin");
        Switch(on: true);
        newNumber = _access.SwitchNumber!.Value;

        var refused = await Assert.ThrowsAsync<ToolException>(() => AgentSetsAsync(oldNumber, x: 1, value: 1));
        Assert.Contains("turned off and on again", refused.Message);
        await Assert.ThrowsAsync<ToolException>(() => AgentSavesAsync(oldNumber, "saved.bin"));
        Assert.False(LastState.Rom!.Unsaved);

        await AgentSetsAsync(newNumber, x: 1, value: 1);
        AssertFirstCells("1.0", "5.0");
    }

    [Fact]
    public async Task TurnedOff_TheNextIsRefused_AndWhatWasChangedStays()
    {
        int number = await OpenRomForAgentAsync();
        await AgentSetsAsync(number, x: 1, value: 1);

        Switch(on: false);

        // No reason for the page: the user did it themself.
        Assert.Equal(new AgentStateMessage(false, 1, null), _access.State);
        var refused = await Assert.ThrowsAsync<ToolException>(() => AgentSetsAsync(number, x: 1, value: 2));
        Assert.Contains("is off in RomTrace", refused.Message);
        Assert.True(LastState.CanUndo);
        AssertFirstCells("1.0", "5.0");
    }

    [Fact]
    public async Task TurnedOffWithAReason_TellsThePageAndTheAgentWhy()
    {
        int number = await OpenRomForAgentAsync();

        _access.TurnOff("The page was closed.");
        _access.TurnOff("A later reason."); // off already, so this isn't why

        Assert.Equal(new AgentStateMessage(false, 1, "The page was closed."), _access.State);
        Assert.Equal(2, _timesChanged); // on, then off once
        var refused = await Assert.ThrowsAsync<ToolException>(() => AgentSetsAsync(number, x: 1, value: 1));
        Assert.StartsWith("The page was closed.", refused.Message);
    }

    [Fact]
    public async Task TurnedOnTwice_KeepsItsNumber()
    {
        int number = await OpenRomForAgentAsync();

        Switch(on: true);

        Assert.Equal(number, _access.SwitchNumber);
        Assert.Equal(1, _timesChanged);
    }

    [Fact]
    public async Task TurningItOn_NeedsTheOpenRom()
    {
        Assert.Throws<InvalidOperationException>(() => _access.Run(new AgentCommand("agent.allow", RomNumber: 0, On: true)));
        await OpenRomAsync();
        await OpenRomAsync("other.bin");

        Assert.Throws<InvalidOperationException>(() => _access.Run(new AgentCommand("agent.allow", RomNumber: 1, On: true)));
        Assert.Throws<ArgumentException>(() => _access.Run(new AgentCommand("agent.allow", On: true)));
        Assert.Throws<ArgumentException>(() => _access.Run(new AgentCommand("agent.allow", RomNumber: 2)));
        Assert.Throws<ArgumentException>(() => _access.Run(new AgentCommand("agent.other", RomNumber: 2, On: true)));

        Assert.False(_access.State.Allowed);
        Assert.Equal(0, _timesChanged);
    }

    [Fact]
    public async Task WhileAWindowIsOpen_AChangeIsRefused_AndTurningOffDoesntWait()
    {
        int number = await OpenRomForAgentAsync();

        using var userPicks = new ManualResetEventSlim();
        _dialogs.UserPicks = userPicks;
        Task opening = Task.Run(() => _session.RunAsync(new RomCommand("rom.open")));
        try
        {
            Assert.True(_dialogs.OpenWindowShowing.Wait(LongWait));
            var refused = await Assert.ThrowsAsync<ToolException>(() => AgentSetsAsync(number, x: 1, value: 1));
            Assert.StartsWith("RomTrace is busy, nothing was changed", refused.Message);

            await Task.Run(() => Switch(on: false)).WaitAsync(LongWait);
            Assert.False(_access.State.Allowed);
        }
        finally
        {
            userPicks.Set();
            await opening; // cancelled, so the same ROM is still open
        }

        Assert.False(_access.State.Allowed);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task TurnedOff_WhileAChangeWaits_ThatChangeIsRefused()
    {
        await OpenRomAsync();
        var patient = new AgentAccess(_session, longestWait: LongWait);
        patient.Run(new AgentCommand("agent.allow", 1, true));
        int number = patient.SwitchNumber!.Value;

        using var userPicks = new ManualResetEventSlim();
        _dialogs.UserPicks = userPicks;
        Task opening = Task.Run(() => _session.RunAsync(new RomCommand("rom.open")));
        Task<JsonObject> waiting;
        try
        {
            Assert.True(_dialogs.OpenWindowShowing.Wait(LongWait));
            waiting = patient.RunAsync(number, draft => AgentSets(draft, x: 1, value: 1));
            patient.TurnOff("Off while it waited.");
        }
        finally
        {
            userPicks.Set();
            await opening;
        }

        var refused = await Assert.ThrowsAsync<ToolException>(() => waiting);
        Assert.StartsWith("Off while it waited.", refused.Message);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task TurnedOff_WhileAChangeIsRunning_ThatChangeFinishes()
    {
        int number = await OpenRomForAgentAsync();

        await _access.RunAsync(number, draft =>
        {
            Assert.True(Task.Run(() => Switch(on: false)).Wait(LongWait));
            return AgentSets(draft, x: 1, value: 1);
        });

        AssertFirstCells("1.0", "5.0");
        Assert.False(_access.State.Allowed);
    }

    [Fact]
    public async Task AHandlerOfChanged_CanWaitForTheRom_WhenAnotherIsOpened()
    {
        await OpenRomForAgentAsync();
        bool gotTheRom = false;
        _access.Changed += () => gotTheRom = _session.EditOpenRomAsync(2, null, LongWait, _ => new RomEdit<bool>(true)).GetAwaiter().GetResult();

        await OpenRomAsync("other.bin").WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(gotTheRom);
    }

    [Fact]
    public async Task SaveAsByTheUser_KeepsTheSwitchOn()
    {
        int number = await OpenRomForAgentAsync();
        await UserSetsAsync(0, "1");

        await _session.RunAsync(new RomCommand("rom.saveAs", File: PathOf("saved.bin")));

        Assert.Equal(number, _access.SwitchNumber);
        Assert.Equal(1, _timesChanged);
        await AgentSetsAsync(number, x: 2, value: 6);
        AssertFirstCells("1.0", "6.0");
    }

    [Fact]
    public async Task TheAgentSaves_AsANewFileBesideTheRom_AndGoesOnWithIt()
    {
        int number = await OpenRomForAgentAsync();
        byte[] original = File.ReadAllBytes(PathOf("test.bin"));
        await AgentSetsAsync(number, x: 1, value: 1);
        await UserSetsAsync(1, "6");

        JsonObject answer = await AgentSavesAsync(number, "stage 1.bin");

        Assert.Equal(PathOf("stage 1.bin"), (string?)answer["savedAs"]);
        Assert.Equal(2, (int)answer["changesInRom"]!);
        Assert.True((bool)answer["checksumsFixed"]!);
        Assert.False(answer.ContainsKey("closed"));
        Assert.Equal(UsersOwnWarning, (string?)Assert.Single(answer["warnings"]!.AsArray()));
        Assert.Equal($"The AI agent saved this ROM as stage 1.bin. {answer["checksums"]}", LastState.Status);
        Assert.Equal(PathOf("stage 1.bin"), LastState.Rom!.Path);
        Assert.False(LastState.Rom.Unsaved);
        Assert.Equal(original, File.ReadAllBytes(PathOf("test.bin")));

        string list = File.ReadAllText(PathOf("stage 1.changes.txt"));
        Assert.Contains("x 1, y 1: 0 -> 1, by the AI agent" + Environment.NewLine, list);
        Assert.Contains("x 2, y 1: 5 -> 6" + Environment.NewLine, list);
        Assert.StartsWith("Changes made to the ROM open in RomTrace, saved by an AI agent.", list);

        Assert.Equal(number, _access.SwitchNumber); // the same ROM, so it's still on
        await AgentSetsAsync(number, x: 1, value: 2);
        AssertFirstCells("2.0", "6.0");
    }

    [Fact]
    public async Task ASwitchTheUserChanged_IsListedAndCounted_AndCanBeSavedOnItsOwn()
    {
        int number = await OpenRomForAgentAsync();
        await UserTurnsSampleSwitchOffAsync();

        JsonObject changes = await AgentListsChangesAsync(number);
        Assert.Equal(1, (int)changes["changesInRom"]!);
        Assert.Equal("sample switch: switch changed, now off", (string?)Assert.Single(changes["changes"]!.AsArray()));

        JsonObject answer = await AgentSavesAsync(number, "saved.bin");

        Assert.Equal(1, (int)answer["changesInRom"]!);
        Assert.Equal(UsersOwnWarning, (string?)Assert.Single(answer["warnings"]!.AsArray()));
        Assert.Contains("sample switch: switch changed, now off", File.ReadAllLines(PathOf("saved.changes.txt")));
        Assert.Equal(0, File.ReadAllBytes(PathOf("saved.bin"))[0x1A1]);
    }

    [Fact]
    public async Task ASwitchTheUserChanged_IsListedBesideTheAgentsChange_AsTheUsersOwn()
    {
        int number = await OpenRomForAgentAsync();
        await UserTurnsSampleSwitchOffAsync();

        JsonObject changed = await AgentSetsAsync(number, x: 1, value: 1);
        JsonObject answer = await AgentSavesAsync(number, "saved.bin");

        Assert.Equal(2, (int)changed["changesInRom"]!);
        Assert.Equal(2, (int)answer["changesInRom"]!);
        Assert.Equal(UsersOwnWarning, (string?)Assert.Single(answer["warnings"]!.AsArray()));
        string[] list = File.ReadAllLines(PathOf("saved.changes.txt"));
        Assert.Contains("  x 1, y 1: 0 -> 1, by the AI agent", list);
        Assert.Contains("sample switch: switch changed, now off", list);
    }

    [Fact]
    public async Task OnlyTheAgentsChanges_AreSavedWithoutSayingSomeAreTheUsers()
    {
        int number = await OpenRomForAgentAsync();
        await AgentSetsAsync(number, x: 1, value: 1);

        JsonObject answer = await AgentSavesAsync(number, "saved.bin");

        Assert.False(answer.ContainsKey("warnings"));
        Assert.DoesNotContain("switch changed", File.ReadAllText(PathOf("saved.changes.txt")));
    }

    [Fact]
    public async Task AChangeOutsideTheTables_IsListedAndCountedOnce_AndCanBeSavedOnItsOwn()
    {
        const string BytesChanged = "Outside the tables and switches: 2 bytes changed";
        int number = await OpenRomForAgentAsync();
        await _session.EditOpenRomAsync(LastState.RomNumber, changedBy: null, LongWait, open =>
        {
            // The last two bytes, which no table or switch uses.
            int address = open.Rom.Length - 2;
            byte[] before = open.Rom.ReadBytes(address, 2);
            byte[] after = before.Select(value => (byte)(value ^ 0xFF)).ToArray();
            open.Rom.Apply([new ByteEdit(address, before, after)], "live tuning patch");
            return new RomEdit<bool>(true, Status: "Changed.");
        });

        JsonObject changes = await AgentListsChangesAsync(number);
        JsonObject answer = await AgentSavesAsync(number, "saved.bin");

        Assert.Equal(1, (int)changes["changesInRom"]!);
        Assert.Equal(BytesChanged, (string?)Assert.Single(changes["changes"]!.AsArray()));
        Assert.Equal(1, (int)answer["changesInRom"]!);
        Assert.Equal(UsersOwnWarning, (string?)Assert.Single(answer["warnings"]!.AsArray()));
        Assert.Contains(BytesChanged, File.ReadAllLines(PathOf("saved.changes.txt")));
    }

    [Fact]
    public async Task AChangedSwitch_InNoneOfItsStates_IsSaidToBe()
    {
        // Sample Row's first two cells are now the switch's two bytes.
        string path = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string json = File.ReadAllText(path);
        Assert.Contains("\"storageAddress\": \"1C0\"", json);
        File.WriteAllText(path, json.Replace("\"storageAddress\": \"1C0\"", "\"storageAddress\": \"1A0\""));
        int number = await OpenRomForAgentAsync();
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Row", Part: "cells", Indexes: [0], Value: "5", RomNumber: 1));

        JsonObject answer = await AgentSavesAsync(number, "saved.bin");

        Assert.Equal(1, (int)answer["changesInRom"]!); // the same byte, so it's one change
        string[] list = File.ReadAllLines(PathOf("saved.changes.txt"));
        Assert.Contains("  x 1, y 1: 0 -> 5", list);
        Assert.Contains("sample switch: switch changed, now in none of the states its definition gives", list);
    }

    [Theory]
    [InlineData("other.bin")]               // there already
    [InlineData("..\\outside.bin")]
    [InlineData("../outside.bin")]
    [InlineData("settings.json")]
    public async Task ANameItCantSaveAs_IsRefused_AndTheChangesStay(string fileName)
    {
        int number = await OpenRomForAgentAsync();
        await AgentSetsAsync(number, x: 1, value: 1);
        string[] before = Directory.GetFiles(_testRom.Folder);
        byte[] other = File.ReadAllBytes(PathOf("other.bin"));

        await Assert.ThrowsAsync<ToolException>(() => AgentSavesAsync(number, fileName));

        Assert.Equal(before, Directory.GetFiles(_testRom.Folder));
        Assert.Equal(other, File.ReadAllBytes(PathOf("other.bin")));
        Assert.True(await _access.RunAsync(number, draft => draft.Rom.HasUnsavedChanges));
    }

    [Fact]
    public async Task ARomWhoseChecksumsWereWrong_IsntSaved_EvenAfterTheUserSavedIt()
    {
        byte[] bytes = TestRom.Bytes();
        bytes[0x50]++; // in the first checksum's range
        _testRom.Write("test.bin", bytes);
        int number = await OpenRomForAgentAsync();
        await _session.RunAsync(new RomCommand("rom.saveAs", File: PathOf("by user.bin")));
        Assert.Equal(PathOf("by user.bin"), LastState.Rom!.Path);
        await AgentSetsAsync(number, x: 1, value: 1);

        var refused = await Assert.ThrowsAsync<ToolException>(() => AgentSavesAsync(number, "saved.bin"));

        Assert.Contains("checksums were wrong when it was opened", refused.Message);
        Assert.False(File.Exists(PathOf("saved.bin")));
    }

    [Fact]
    public async Task NothingIsSaved_WhenTheSwitchIsOff_OrNothingWasChanged()
    {
        int number = await OpenRomForAgentAsync();
        var nothing = await Assert.ThrowsAsync<ToolException>(() => AgentSavesAsync(number, "saved.bin"));
        Assert.StartsWith("Nothing has been changed", nothing.Message);

        await AgentSetsAsync(number, x: 1, value: 1);
        Switch(on: false);
        await Assert.ThrowsAsync<ToolException>(() => AgentSavesAsync(number, "saved.bin"));

        Assert.False(File.Exists(PathOf("saved.bin")));
    }
}
