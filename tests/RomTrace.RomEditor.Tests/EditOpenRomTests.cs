using System.Reflection;
using RomTrace.Definitions.Json;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Other code editing and saving the ROM that's open on the ROM tab, between the user's own
/// changes. Here it's "Ann" or "Bob".
/// </summary>
/// <remarks>
/// Sample Timing's cells are 0, 5, 10, 15, 20 and 25 degrees.
/// </remarks>
public sealed class EditOpenRomTests : IDisposable
{
    private const string Timing = "Sample Timing";
    private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(5);

    private readonly TestRom _testRom = new();
    private readonly FakeFileDialogs _dialogs = new();
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public EditOpenRomTests()
    {
        _testRom.Write("test.bin");
        _testRom.Write("other.bin");
        _session = new RomSession(() => _testRom.DefinitionFolder, [new JsonDefinitionFormat()], _dialogs);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private string PathOf(string name) => Path.Combine(_testRom.Folder, name);

    private Task OpenRomAsync(string name = "test.bin") => _session.RunAsync(new RomCommand("rom.open", File: PathOf(name)));

    private Task UserSetsAsync(int index, string value) =>
        _session.RunAsync(new RomCommand("rom.set", Table: Timing, Part: "cells", Indexes: [index], Value: value, RomNumber: LastState.RomNumber));

    private Task UndoAsync() => _session.RunAsync(new RomCommand("rom.undo"));

    private Task RedoAsync() => _session.RunAsync(new RomCommand("rom.redo"));

    // Sets one of Sample Timing's cells in the open ROM, as this person.
    private Task<bool> SetsAsync(string? who, int index, double value) =>
        _session.EditOpenRomAsync(_session.OpenRomNumber, who, ShortWait, rom =>
        {
            SetCell(rom, index, value);
            return new RomEdit<bool>(true, Timing, $"{who} changed {Timing}.");
        });

    private static void SetCell(RomToEdit rom, int index, double value) =>
        ValueEditor.Set(rom.Rom, rom.Rom.FindTable(Timing)!.Cells!, [index], value, tableName: Timing);

    private Task<RomToEdit> LookAsync() =>
        _session.EditOpenRomAsync(_session.OpenRomNumber, null, ShortWait, rom => new RomEdit<RomToEdit>(rom));

    private void AssertFirstCells(string first, string second)
    {
        Assert.Equal(first, LastTable.Cells[0]);
        Assert.Equal(second, LastTable.Cells[1]);
    }

    private void AssertChangedBy(params (int Index, string Name)[] expected) =>
        Assert.Equal(expected.Select(change => new NamedChange("cells", change.Index, change.Name)), LastTable.ChangedBy);

    [Fact]
    public async Task AChange_OpensItsTable_NamesWhoMadeIt_AndShowsItsStatus()
    {
        await OpenRomAsync();
        Assert.Equal(0, LastState.ChangesByOthers);

        await SetsAsync("Ann", index: 1, value: 8);

        Assert.Equal([Timing], LastState.OpenTables);
        Assert.Equal(Timing, LastState.OpenTable);
        Assert.Equal("Ann changed Sample Timing.", LastState.Status);
        Assert.Equal(1, LastState.ChangesByOthers);
        Assert.True(LastState.CanUndo);
        Assert.True(LastState.Rom!.Unsaved);
        AssertFirstCells("0.0", "8.0");
        AssertChangedBy((1, "Ann"));
        Assert.Equal(1, Assert.Single(LastTable.Changed).Index);
    }

    [Fact]
    public async Task AChange_OpensAClosedTableAgain_AndBringsOneBehindToTheFront()
    {
        await OpenRomAsync();
        await SetsAsync("Ann", index: 0, value: 1);
        await _session.RunAsync(new RomCommand("rom.closeTable", Table: Timing));
        Assert.Empty(LastState.OpenTables);

        await SetsAsync("Ann", index: 0, value: 2);
        Assert.Equal(Timing, LastState.OpenTable);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Row"));
        await SetsAsync("Ann", index: 0, value: 3);
        Assert.Equal(Timing, LastState.OpenTable);
        Assert.Equal([Timing, "Sample Row"], LastState.OpenTables);
    }

    [Fact]
    public async Task AChangedAxisValue_IsNamedOnThatAxis()
    {
        await OpenRomAsync();

        await _session.EditOpenRomAsync(1, "Ann", ShortWait, rom =>
        {
            ValueEditor.Set(rom.Rom, rom.Rom.FindTable(Timing)!.XAxis!.Values!, [0], 0.6, tableName: Timing);
            return new RomEdit<bool>(true, Timing);
        });

        Assert.Equal([new NamedChange("x", 0, "Ann")], LastTable.ChangedBy);
    }

    [Fact]
    public async Task AChangeWithNoName_AndTheUsersOwn_HaveNone()
    {
        await OpenRomAsync();

        await SetsAsync(null, index: 0, value: 1);
        await UserSetsAsync(1, "6");

        AssertFirstCells("1.0", "6.0");
        AssertChangedBy();
        Assert.Equal(1, LastState.ChangesByOthers); // only the first wasn't the user's
    }

    [Fact]
    public async Task UndoAndRedo_WithSeveralPeoplesChangesMixed_GiveEachCellItsNameBack()
    {
        await OpenRomAsync();
        await SetsAsync("Ann", index: 0, value: 1);
        await UserSetsAsync(0, "2");                // the same cell, now the user's
        await SetsAsync("Bob", index: 1, value: 6);
        await SetsAsync("Ann", index: 1, value: 7); // the same cell, now Ann's
        AssertFirstCells("2.0", "7.0");
        AssertChangedBy((1, "Ann"));

        await UndoAsync();
        AssertFirstCells("2.0", "6.0");
        AssertChangedBy((1, "Bob"));
        Assert.Equal("Undid the change to Sample Timing.", LastState.Status);
        await UndoAsync();
        AssertFirstCells("2.0", "5.0");
        AssertChangedBy();
        await UndoAsync();
        AssertFirstCells("1.0", "5.0");
        AssertChangedBy((0, "Ann"));
        await UndoAsync();
        AssertFirstCells("0.0", "5.0");
        AssertChangedBy();

        await RedoAsync();
        AssertFirstCells("1.0", "5.0");
        AssertChangedBy((0, "Ann"));
        await RedoAsync();
        AssertFirstCells("2.0", "5.0");
        AssertChangedBy();
        await RedoAsync();
        AssertFirstCells("2.0", "6.0");
        AssertChangedBy((1, "Bob"));
        await RedoAsync();
        AssertFirstCells("2.0", "7.0");
        AssertChangedBy((1, "Ann"));
        Assert.False(LastState.CanRedo);
    }

    [Fact]
    public async Task Saving_KeepsTheNames_AndALaterUndoPutsThemBack()
    {
        await OpenRomAsync();
        await SetsAsync("Ann", index: 0, value: 1);

        await _session.RunAsync(new RomCommand("rom.saveAs", File: PathOf("saved.bin")));
        Assert.Empty(LastTable.Changed);
        Assert.False(LastState.CanUndo);
        AssertChangedBy((0, "Ann"));

        await UserSetsAsync(0, "2");
        AssertChangedBy();
        await UndoAsync();
        AssertChangedBy((0, "Ann"));
    }

    [Fact]
    public async Task AnotherRom_HasNoNames_AndTheCountGoesOn()
    {
        await OpenRomAsync();
        await SetsAsync("Ann", index: 0, value: 1);

        await OpenRomAsync("other.bin");
        await _session.RunAsync(new RomCommand("rom.openTable", Table: Timing));

        AssertChangedBy();
        Assert.Equal(1, LastState.ChangesByOthers);
    }

    [Fact]
    public async Task TheWork_GetsTheRomAsItIsNow_AndWhatIsKnownAboutItsFile()
    {
        await OpenRomAsync();
        await UserSetsAsync(0, "3");

        RomToEdit opened = await LookAsync();
        Assert.Equal(3, opened.Rom.ReadValue(opened.Rom.FindTable(Timing)!.Cells!, 0));
        Assert.Equal(PathOf("test.bin"), opened.Path);
        Assert.Equal(File.GetLastWriteTimeUtc(opened.Path), opened.LastWrittenUtc);
        Assert.Equal(1024, opened.FileSize);
        Assert.Equal("TEST0001", opened.Found.RomId.XmlId);

        await _session.RunAsync(new RomCommand("rom.saveAs", File: PathOf("saved.bin")));
        RomToEdit saved = await LookAsync();
        Assert.Equal(PathOf("saved.bin"), saved.Path);
        Assert.Equal(File.GetLastWriteTimeUtc(saved.Path), saved.LastWrittenUtc);
        Assert.Equal(ChecksumStatus.Good, saved.Checksums.Status);
    }

    [Fact]
    public async Task ChecksumsWrongOnOpening_AreStillGivenAsWrongAfterASave_ThoughTheRomPanelSaysGood()
    {
        byte[] bytes = TestRom.Bytes();
        bytes[0x50]++; // in the first checksum's range
        _testRom.Write("test.bin", bytes);
        await OpenRomAsync();

        await _session.RunAsync(new RomCommand("rom.saveAs", File: PathOf("saved.bin")));

        Assert.Equal(PathOf("saved.bin"), LastState.Rom!.Path);
        Assert.Contains("good", LastState.Rom.Checksums);
        Assert.Equal(ChecksumStatus.Wrong, (await LookAsync()).Checksums.Status);
    }

    [Fact]
    public async Task WorkThatChangesNothing_SendsNothing()
    {
        await OpenRomAsync();
        _sent.Clear();

        double value = await _session.EditOpenRomAsync(1, "Ann", ShortWait, rom =>
            new RomEdit<double>(rom.Rom.ReadValue(rom.Rom.FindTable(Timing)!.Cells!, 1), Timing, "Not shown."));

        Assert.Equal(5, value);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task WorkThatFailsAfterItsChange_IsTakenBack_AndTheUsersNextChangeIsTheirOwn()
    {
        await OpenRomAsync();
        await UserSetsAsync(1, "6");

        await Assert.ThrowsAsync<InvalidDataException>(() => _session.EditOpenRomAsync<bool>(1, "Ann", ShortWait, rom =>
        {
            SetCell(rom, 0, 1);
            throw new InvalidDataException("made up");
        }));

        Assert.True(LastState.CanUndo); // the user's own change
        Assert.False(LastState.CanRedo);
        Assert.Equal(0, LastState.ChangesByOthers);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: Timing));
        AssertFirstCells("0.0", "6.0");
        AssertChangedBy();

        await UserSetsAsync(0, "2");
        AssertChangedBy();
    }

    [Fact]
    public async Task AnotherRomNumber_IsRefused_ForEditingAndSaving()
    {
        await Assert.ThrowsAsync<RomEditRefusedException>(() => SetsAsync("Ann", index: 0, value: 1)); // none open
        await OpenRomAsync();
        await OpenRomAsync("other.bin");
        _sent.Clear();
        bool ran = false;

        await Assert.ThrowsAsync<RomEditRefusedException>(() => _session.EditOpenRomAsync(1, "Ann", ShortWait, _ => new RomEdit<bool>(ran = true)));
        await Assert.ThrowsAsync<RomEditRefusedException>(() => _session.SaveOpenRomAsync(1, ShortWait, _ =>
        {
            ran = true;
            return new RomSave(PathOf("saved.bin"));
        }));

        Assert.False(ran);
        Assert.Empty(_sent);
        Assert.False(File.Exists(PathOf("saved.bin")));
        await SetsAsync("Ann", index: 0, value: 1); // the session was let go each time
    }

    [Fact]
    public async Task WhileAWindowIsOpen_EditingAndSavingAreRefused_AndNothingHappensLater()
    {
        await OpenRomAsync();
        await SetsAsync("Ann", index: 0, value: 1);
        bool ran = false;

        using var userPicks = new ManualResetEventSlim();
        _dialogs.UserPicks = userPicks;
        Task opening = Task.Run(() => _session.RunAsync(new RomCommand("rom.open")));
        try
        {
            Assert.True(_dialogs.OpenWindowShowing.Wait(LongWait));
            var refused = await Assert.ThrowsAsync<RomEditRefusedException>(() =>
                _session.EditOpenRomAsync(1, "Ann", ShortWait, _ => new RomEdit<bool>(ran = true)));
            Assert.StartsWith("RomTrace is busy, nothing was changed", refused.Message);
            await Assert.ThrowsAsync<RomEditRefusedException>(() => _session.SaveOpenRomAsync(1, ShortWait, _ => new RomSave(PathOf("saved.bin"))));
        }
        finally
        {
            userPicks.Set();
            await opening;
        }

        await LookAsync();
        Assert.False(ran);
        Assert.False(File.Exists(PathOf("saved.bin")));
        Assert.Equal(1, LastState.ChangesByOthers);
    }

    [Fact]
    public async Task SavingTheOpenRom_DoesWhatSaveAsDoes()
    {
        await OpenRomAsync();
        await SetsAsync("Ann", index: 0, value: 1);

        SavedRom saved = await _session.SaveOpenRomAsync(1, ShortWait, rom =>
        {
            Assert.True(rom.Rom.HasUnsavedChanges); // it can still see what will be saved
            return new RomSave(PathOf("by code.bin"));
        });

        Assert.Equal(PathOf("by code.bin"), saved.Path);
        Assert.Equal(ChecksumStatus.Good, saved.Checksums.Status);
        Assert.Equal(saved.Path, LastState.Rom!.Path);
        Assert.Equal(saved.Checksums.Text, LastState.Rom.Checksums);
        Assert.StartsWith("Saved by code.bin.", LastState.Status);
        Assert.False(LastState.Rom.Unsaved);
        Assert.False(LastState.CanUndo);
        Assert.Equal(1, LastState.RomNumber);
        Assert.Equal(2, LastState.ChangesByOthers);
        AssertChangedBy((0, "Ann"));

        // The user's own Save As, of the same change, writes the same file.
        await OpenRomAsync();
        await UserSetsAsync(0, "1");
        await _session.RunAsync(new RomCommand("rom.saveAs", File: PathOf("by user.bin")));
        Assert.Equal(File.ReadAllBytes(PathOf("by user.bin")), File.ReadAllBytes(saved.Path));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("16-bit", ", but its checksums were NOT fixed")]
    public async Task SavingTheOpenRom_ShowsItsOwnStatus_AndAlwaysWhatWasDoneAboutTheChecksums(string? ecu, string notFixed)
    {
        if (ecu == "16-bit")
        {
            _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        }
        await OpenRomAsync();
        await SetsAsync("Ann", index: 0, value: 1);

        SavedRom saved = await _session.SaveOpenRomAsync(1, ShortWait, _ => new RomSave(PathOf("tuned.bin"), "Ann saved the ROM as tuned.bin"));

        Assert.Equal($"Ann saved the ROM as tuned.bin{notFixed}. {saved.Checksums.Text}", LastState.Status);
    }

    [Fact]
    public async Task SavingTheOpenRom_NeverOverwritesAFile_AndKeepsTheChangesIfItFails()
    {
        await OpenRomAsync();
        await SetsAsync("Ann", index: 0, value: 1);
        byte[] before = File.ReadAllBytes(PathOf("other.bin"));

        await Assert.ThrowsAsync<IOException>(() => _session.SaveOpenRomAsync(1, ShortWait, _ => new RomSave(PathOf("other.bin"))));
        await Assert.ThrowsAsync<InvalidDataException>(() => _session.SaveOpenRomAsync(1, ShortWait, _ => throw new InvalidDataException("made up")));

        Assert.Equal(before, File.ReadAllBytes(PathOf("other.bin")));
        RomToEdit rom = await LookAsync();
        Assert.Equal(PathOf("test.bin"), rom.Path);
        Assert.True(rom.Rom.HasUnsavedChanges);
        Assert.True(rom.Rom.CanUndo);
    }

    [Fact]
    public async Task RomOpened_IsRaisedForEachRom_ButNotForSavingOrAFailedOpen()
    {
        var opened = new List<int>();
        _session.RomOpened += opened.Add;
        Assert.Equal(0, _session.OpenRomNumber);

        await OpenRomAsync();
        await SetsAsync("Ann", index: 0, value: 1);
        await _session.RunAsync(new RomCommand("rom.saveAs", File: PathOf("saved.bin")));
        await SetsAsync("Ann", index: 0, value: 2);
        await _session.SaveOpenRomAsync(1, ShortWait, _ => new RomSave(PathOf("saved 2.bin")));
        await OpenRomAsync("not there.bin");
        Assert.Equal([1], opened);

        await OpenRomAsync("other.bin");
        Assert.Equal([1, 2], opened);
        Assert.Equal(2, _session.OpenRomNumber);
    }

    [Fact]
    public async Task AHandlerOfRomOpened_CanWaitForTheRom_OrFail_WithoutHoldingItUp()
    {
        bool gotTheRom = false;
        _session.RomOpened += number =>
        {
            gotTheRom = _session.EditOpenRomAsync(number, null, LongWait, _ => new RomEdit<bool>(true)).GetAwaiter().GetResult();
            throw new InvalidOperationException("made up");
        };

        await OpenRomAsync().WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(gotTheRom);
        await SetsAsync("Ann", index: 0, value: 1);
        Assert.Equal(1, LastState.ChangesByOthers);
    }

    // The ROM editor has a general way in for other code, and mustn't know who uses it.
    [Fact]
    public void NothingInTheRomEditor_IsNamedAfterAnAgent()
    {
        const BindingFlags everyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var names = new List<string>();
        foreach (Type type in typeof(RomSession).Assembly.GetTypes())
        {
            names.Add(type.FullName!);
            foreach (MemberInfo member in type.GetMembers(everyMember))
            {
                names.Add($"{type.FullName}.{member.Name}");
            }
        }

        Assert.Contains("RomTrace.RomEditor.RomSession._changesByOthers", names); // private ones are looked at too
        Assert.DoesNotContain(names, name => name.Contains("Agent", StringComparison.OrdinalIgnoreCase));
    }
}
