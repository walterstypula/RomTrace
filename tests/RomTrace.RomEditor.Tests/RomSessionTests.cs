using RomTrace.Trace;

namespace RomTrace.RomEditor.Tests;

public sealed class RomSessionTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];
    private readonly FakeFileDialogs _dialogs = new();

    public RomSessionTests()
    {
        _testRom.Write("test.bin");
        _session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, _dialogs);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    // The full path of a file in the test's own folder.
    private string RomPath(string name) => Path.Combine(_testRom.Folder, name);

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private RomErrorMessage? LastError => _sent.OfType<RomErrorMessage>().LastOrDefault();

    private async Task OpenTimingAsync()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
    }

    [Fact]
    public void TheState_SaysWhetherRomTraceCanShowTheOpenWindow()
    {
        _session.SendLastState(_sent.Add);
        Assert.True(LastState.CanPickFiles);
        Assert.Null(LastState.Rom);
        Assert.Empty(LastState.Tables);

        var withoutWindows = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats);
        var sent = new List<RomMessage>();
        withoutWindows.SendLastState(sent.Add);
        Assert.False(sent.OfType<RomStateMessage>().Last().CanPickFiles);
    }

    [Fact]
    public async Task Open_WithNoPath_OpensTheRomPickedInTheOpenWindow()
    {
        _dialogs.RomToOpen = RomPath("test.bin");

        await _session.RunAsync(new RomCommand("rom.open"));

        Assert.Equal(RomPath("test.bin"), LastState.Rom!.Path);
        Assert.Null(_dialogs.OpenStartFolder); // nothing was open, so the computer's usual folder
        Assert.Contains(_sent.OfType<RomStateMessage>(), s => s.Busy && s.Status == "Pick a ROM in the Open window.");

        // The next time, it starts in the open ROM's folder.
        await _session.RunAsync(new RomCommand("rom.open"));
        Assert.Equal(_testRom.Folder, _dialogs.OpenStartFolder);
    }

    [Fact]
    public async Task Open_CancellingTheOpenWindow_ChangesNothing()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        string status = LastState.Status;
        _dialogs.RomToOpen = null;

        await _session.RunAsync(new RomCommand("rom.open"));

        Assert.Equal("test.bin", LastState.Rom!.File);
        Assert.Equal(status, LastState.Status);
        Assert.False(LastState.Busy);
        Assert.Null(LastError);
    }

    [Fact]
    public async Task Open_APathInQuotes_Works()
    {
        // As Windows' "Copy as path" gives it.
        await _session.RunAsync(new RomCommand("rom.open", File: $" \"{RomPath("test.bin")}\" "));

        Assert.Equal(RomPath("test.bin"), LastState.Rom!.Path);
    }

    [Fact]
    public async Task Open_ShowsTheRomAndItsTables()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        RomStateMessage state = LastState;
        Assert.Equal(new OpenRomInfo("test.bin", RomPath("test.bin"), RomPath("test-changed.bin"), "TEST0001", "99 XDM Sample Testcar GT MT", "sample.json", "Checksums are good.", Unsaved: false,
            DefinitionFormat: "RomTrace JSON"), state.Rom);
        Assert.Contains(new RomTableInfo("Sample Timing", "Timing", "3D", Modified: false), state.Tables);
        Assert.Contains(new RomTableInfo("sample switch", "Switches", "Switch", Modified: false), state.Tables);
        Assert.False(state.Busy);
        Assert.StartsWith("Opened test.bin: 99 XDM Sample Testcar GT MT, 8 tables. 3 tables in the definition couldn't be used", state.Status);
        Assert.Null(LastError);

        // It said it was busy while it opened.
        Assert.Contains(_sent.OfType<RomStateMessage>(), s => s.Busy && s.Status == "Opening test.bin...");
    }

    [Fact]
    public async Task Open_SaysWhichDefinitionAndFormatWereUsed_AndWhatElseWasFound()
    {
        File.Copy(TestRom.SampleDefinitionsPath, Path.Combine(_testRom.DefinitionFolder, "z.json"));
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "broken.json"), "{ not json");

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        string status = LastState.Status;
        Assert.Contains(" Its definition is sample.json (RomTrace JSON). This ROM is also in z.json, but sample.json was used.", status);
        Assert.Contains(" Passed over 1 definition file that couldn't be read or used: broken.json", status);
    }

    [Fact]
    public async Task Open_WritesEveryUnreadableDefinitionFileToTheLog_WithWhy_WhetherOrNotTheRomIsFound()
    {
        var log = new LogLines();
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, _dialogs, log);
        foreach (string name in new[] { "a.json", "b.json", "c.json", "d.json" })
        {
            File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, name), "{ not json");
        }

        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        // All four are logged, though the status names only three.
        Assert.Equal(4, log.Lines.Count(line => line.Contains("Couldn't read or use the definition file")));
        Assert.Contains(log.Lines, line => line.Contains("Couldn't read or use the definition file d.json: "));

        // When no definition has the ROM, they're still all logged.
        log.Lines.Clear();
        File.Delete(Path.Combine(_testRom.DefinitionFolder, "sample.json"));
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        Assert.Equal(4, log.Lines.Count(line => line.Contains("Couldn't read or use the definition file")));
    }

    [Fact]
    public async Task Open_WithOnlyOneDefinition_StillSaysWhichOneAndItsFormat()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Contains(" Its definition is sample.json (RomTrace JSON).", LastState.Status);
        Assert.DoesNotContain("also in", LastState.Status);
        Assert.DoesNotContain("Passed over", LastState.Status);
    }

    private const string SixteenBitChecksumText = "Like RomRaider, RomTrace doesn't check or fix a 16-bit ECU's checksum. Your flashing tool must.";

    [Fact]
    public async Task Open_A16BitRom_SaysItsChecksumTableIsntUsed_AndSavingSaysTheFlashingToolMustFixIt()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Null(LastError);
        Assert.Equal("16-bit", LastState.Rom!.EcuKind);
        Assert.Equal(SixteenBitChecksumText, LastState.Rom.Checksums);
        // Said straight after what was opened: the table isn't used, and the flashing tool must
        // fix the checksums. Said once only.
        AssertSaidStraightAfterOpening($"Its definition has \"Checksum Fix\", but it isn't used on a 16-bit ECU. {SixteenBitChecksumText}");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(LastState.Status, "isn't used on a 16-bit ECU"));
        // Still in the list, shown read only.
        Assert.Contains(LastState.Tables, t => t.Name == "Checksum Fix");

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "3", RomNumber: 1));
        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("tuned.bin"), RomNumber: 1));

        Assert.Null(LastError);
        Assert.StartsWith($"Saved tuned.bin, but its checksums were NOT fixed. {SixteenBitChecksumText}", LastState.Status);
        Assert.DoesNotContain("Saved tuned.bin. ", LastState.Status);
        Assert.Equal(SixteenBitChecksumText, LastState.Rom!.Checksums);
    }

    [Fact]
    public async Task Open_A32BitRom_ChecksItsChecksums_AsBefore()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Equal("32-bit", LastState.Rom!.EcuKind);
        Assert.Equal("Checksums are good.", LastState.Rom.Checksums);
        Assert.DoesNotContain("16-bit", LastState.Status);
    }

    private const string CheckedAs32BitText = "RomTrace couldn't tell from the definition whether this is a 16-bit or 32-bit ECU, so it checked the checksums as a 32-bit one's.";

    // The test ROM with a byte changed inside the first checksum's range, so its checksums are wrong.
    private void WriteRomWithWrongChecksums()
    {
        byte[] bytes = TestRom.Bytes();
        bytes[0x50] = 1;
        _testRom.Write("test.bin", bytes);
    }

    [Fact]
    public async Task Open_WrongChecksums_WhenTheKindCantBeTold_SaysTheyWereCheckedAs32Bit()
    {
        WriteRomWithWrongChecksums();

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Null(LastState.Rom!.EcuKind);
        Assert.Equal("Checksum 1 in \"Checksum Fix\" is wrong.", LastState.Rom.Checksums);
        Assert.Contains(CheckedAs32BitText, LastState.Status);
    }

    [Fact]
    public async Task Open_WrongChecksums_OnA32BitRom_DoesntSayTheKindCouldntBeTold()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        WriteRomWithWrongChecksums();

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Equal("Checksum 1 in \"Checksum Fix\" is wrong.", LastState.Rom!.Checksums);
        Assert.DoesNotContain(CheckedAs32BitText, LastState.Status);
    }

    [Fact]
    public async Task Open_A16BitRom_WhoseChecksumsWouldBeWrongAs32Bit_DoesntSayTheKindCouldntBeTold()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        WriteRomWithWrongChecksums();

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Equal(SixteenBitChecksumText, LastState.Rom!.Checksums);
        Assert.DoesNotContain(CheckedAs32BitText, LastState.Status);
    }

    [Fact]
    public async Task Open_NoChecksumTable_WhenTheKindCantBeTold_DoesntSayTheyWereCheckedAs32Bit()
    {
        // Nothing was checked, so there's nothing to explain.
        RemoveChecksumTableFromSample();
        WriteRomWithWrongChecksums();

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Null(LastState.Rom!.EcuKind);
        Assert.DoesNotContain(CheckedAs32BitText, LastState.Status);
    }

    [Fact]
    public async Task SaveAs_WhenTheKindCantBeTold_FixesTheChecksums_AndDoesntSayTheyWereCheckedAs32BitAgain()
    {
        WriteRomWithWrongChecksums();
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        Assert.Contains(CheckedAs32BitText, LastState.Status);

        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("fixed.bin"), RomNumber: 1));

        Assert.Null(LastError);
        Assert.Equal("Checksums are good.", LastState.Rom!.Checksums);
        Assert.DoesNotContain(CheckedAs32BitText, LastState.Status);
        Assert.Equal(ChecksumStatus.Good, _testRom.Open(File.ReadAllBytes(RomPath("fixed.bin"))).CheckChecksums().Status);
    }

    [Fact]
    public async Task Open_GoodChecksums_WhenTheKindCantBeTold_SaysNothingAboutTheKind()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.DoesNotContain(CheckedAs32BitText, LastState.Status);
    }

    [Fact]
    public async Task SaveAs_OnA32BitRom_FixesTheChecksumsInTheSavedFile()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "3", RomNumber: 1));

        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("tuned.bin"), RomNumber: 1));

        Assert.Null(LastError);
        Assert.Equal("Checksums are good.", LastState.Rom!.Checksums);
        byte[] saved = File.ReadAllBytes(RomPath("tuned.bin"));
        Assert.Equal(ChecksumStatus.Good, _testRom.Open(saved, EcuKind.ThirtyTwoBit).CheckChecksums().Status);
        // The first checksum's stored number changed with the cell it covers.
        Assert.NotEqual(TestRom.Bytes().AsSpan(0x308, 4).ToArray(), saved.AsSpan(0x308, 4).ToArray());
    }

    [Fact]
    public async Task Open_AFileOfTheWrongSize_SaysSo()
    {
        _testRom.Write("short.bin", TestRom.Bytes()[..900]);

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("short.bin")));

        Assert.EndsWith("This file is 900 bytes, but the definition says 1kb, so it may not be the ROM the definition is for.", LastState.Status);
    }

    [Fact]
    public async Task SaveAs_AFileOfTheWrongSize_SaysSoAgain()
    {
        // Too long, so the checksums can still be fixed. They are, but it may be the wrong ROM.
        _testRom.Write("long.bin", [.. TestRom.Bytes(), .. new byte[100]]);
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("long.bin")));

        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("long-saved")));

        Assert.StartsWith("Saved long-saved.bin.", LastState.Status);
        Assert.EndsWith("This file is 1124 bytes, but the definition says 1kb, so it may not be the ROM the definition is for.", LastState.Status);
    }

    [Fact]
    public async Task Open_AFileTooBigToBeARom_IsRefused()
    {
        using (FileStream big = File.Create(RomPath("big.bin")))
        {
            big.SetLength(RomFiles.MaxRomFileLength + 1);
        }

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("big.bin")));

        Assert.Equal("big.bin is 8 MB, which is too big to be a ROM.", LastError?.Text);
        Assert.Null(LastState.Rom);
    }

    [Fact]
    public async Task OpenTable_SendsItsValues()
    {
        await OpenTimingAsync();

        RomTableMessage table = LastTable;
        Assert.Equal("Sample Timing", LastState.OpenTable);
        Assert.Equal(("3D", 3, 2, "degrees", true), (table.Kind, table.SizeX, table.SizeY, table.Units, table.Editable));
        Assert.Equal(["0.0", "5.0", "10.0", "15.0", "20.0", "25.0"], table.Cells);
        Assert.Equal(("Engine Speed", "rpm", true), (table.Y!.Name, table.Y.Units, table.Y.Editable));
        Assert.Equal(["1000", "2000"], table.Y.Labels);
        Assert.Equal(["0.50", "1.00", "1.50"], table.X!.Labels);
        Assert.Equal((0.2, 2.0), (table.FineIncrement, table.CoarseIncrement));
        Assert.Empty(table.Changed);
        Assert.False(table.Combined); // so the page shows the compare tools, not the typed values
        Assert.Null(table.TypedValues);
        Assert.Null(table.Breakdown);
        Assert.Null(table.CombinedNumber);
    }

    [Fact]
    public async Task OpenTable_ColoursTheCellsAndAxes_FromTheirLowestToTheirHighest()
    {
        await OpenTimingAsync();

        // The cells go 0, 5, 10, 15, 20, 25 degrees: blue, then towards cyan, either side of
        // green, towards red from yellow, and red.
        Assert.Equal(["#60a5fa", "#2ecaf0", "#3adaac", "#90d755", "#faba27", "#f87171"], LastTable.CellColours);
        Assert.Equal(["#60a5fa", "#f87171"], LastTable.Y!.Colours);

        // An axis with fixed labels has none.
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Limit"));
        Assert.Empty(LastTable.X!.Colours);
    }

    [Fact]
    public async Task OpenTable_SaysWhichLoggerParameterEachAxisFollows()
    {
        await OpenTimingAsync();

        Assert.Equal("P1", LastTable.X!.LogParam);
        Assert.Equal("P2", LastTable.Y!.LogParam);

        // An axis that follows nothing says so.
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Row"));
        Assert.Null(LastTable.X!.LogParam);
    }

    [Fact]
    public async Task OpenTable_AStaticAxis_IsntEditable_AndASwitchHasItsStates()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Limit"));
        Assert.Equal(["Low", "High"], LastTable.X!.Labels);
        Assert.False(LastTable.X.Editable);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "sample switch"));
        Assert.Equal(["on", "off"], LastTable.States);
        Assert.Equal("on", LastTable.State);
        Assert.Empty(LastTable.Cells);
        Assert.Empty(LastTable.CellColours);
        Assert.True(LastTable.Editable);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Checksum Fix"));
        Assert.False(LastTable.Editable);
    }

    [Fact]
    public async Task EachEditCommand_ChangesTheCells_AndMarksThemChanged()
    {
        await OpenTimingAsync();

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "2"));
        await _session.RunAsync(new RomCommand("rom.add", Table: "Sample Timing", Part: "cells", Indexes: [1], Amount: 1));
        await _session.RunAsync(new RomCommand("rom.multiply", Table: "Sample Timing", Part: "cells", Indexes: [2], Amount: 1.5));
        await _session.RunAsync(new RomCommand("rom.step", Table: "Sample Timing", Part: "cells", Indexes: [3], Amount: -1, Coarse: true));
        await _session.RunAsync(new RomCommand("rom.paste", Table: "Sample Timing", Part: "cells", Indexes: [4], Rows: [["21", "22"]]));
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "y", Indexes: [1], Value: "2500"));

        Assert.Null(LastError);
        Assert.Equal(["2.0", "6.0", "15.0", "13.0", "21.0", "22.0"], LastTable.Cells);
        Assert.Equal(["1000", "2500"], LastTable.Y!.Labels);
        Assert.Contains(new ChangedValue("cells", 0, "0.0"), LastTable.Changed);
        Assert.Contains(new ChangedValue("y", 1, "2000"), LastTable.Changed);
        Assert.Equal(7, LastTable.Changed.Count);
        Assert.True(LastState.Rom!.Unsaved);
        Assert.True(LastState.Tables.Single(t => t.Name == "Sample Timing").Modified);
        Assert.Equal("Changed 1 value.", LastState.Status);
    }

    [Fact]
    public async Task UndoAndRedo()
    {
        await OpenTimingAsync();
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0, 1], Value: "2"));
        Assert.True(LastState.CanUndo);

        await _session.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal("0.0", LastTable.Cells[0]);
        Assert.False(LastState.CanUndo);
        Assert.True(LastState.CanRedo);
        Assert.False(LastState.Rom!.Unsaved);

        await _session.RunAsync(new RomCommand("rom.redo"));
        Assert.Equal("2.0", LastTable.Cells[0]);
    }

    [Fact]
    public async Task SetSwitch()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "sample switch"));

        await _session.RunAsync(new RomCommand("rom.setSwitch", Table: "sample switch", State: "off"));

        Assert.Equal("off", LastTable.State);
        Assert.True(LastState.Tables.Single(t => t.Name == "sample switch").Modified);
    }

    [Fact]
    public async Task SaveAs_WritesANewFile_AddingBin_AndThatsTheFileFromThenOn()
    {
        await OpenTimingAsync();
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "2"));

        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("tuned")));

        Assert.Null(LastError);
        Assert.True(File.Exists(RomPath("tuned.bin")));
        Assert.Equal("Saved tuned.bin. Checksums are good.", LastState.Status);
        Assert.Equal("tuned.bin", LastState.Rom!.File);
        Assert.Equal(RomPath("tuned.bin"), LastState.Rom.Path);
        Assert.False(LastState.Rom.Unsaved);
        Assert.Empty(LastTable.Changed);
    }

    [Fact]
    public async Task SaveAs_WithNoPath_SavesWhereTheSaveAsWindowSays()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        _dialogs.WhereToSave = RomPath("picked.bin");

        await _session.RunAsync(new RomCommand("rom.saveAs"));

        Assert.Equal(_testRom.Folder, _dialogs.SaveStartFolder);
        Assert.Equal("test-changed.bin", _dialogs.SaveSuggestedName);
        Assert.True(File.Exists(RomPath("picked.bin")));
        Assert.Equal("picked.bin", LastState.Rom!.File);
    }

    [Fact]
    public async Task SaveAs_CancellingTheSaveAsWindow_WritesNothing()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        string status = LastState.Status;
        _dialogs.WhereToSave = null;

        await _session.RunAsync(new RomCommand("rom.saveAs"));

        Assert.Null(LastError);
        Assert.Equal(["test.bin"], Directory.GetFiles(_testRom.Folder).Select(Path.GetFileName));
        Assert.Equal(status, LastState.Status);
        Assert.False(LastState.Busy);
    }

    [Fact]
    public async Task SaveAs_AFileThatsAlreadyThere_IsRefused()
    {
        await SaveAsAndExpectRefusal(RomPath("test.bin"), "There's already a file called test.bin there.");
    }

    [Fact]
    public async Task SaveAs_ANameWithNoFolder_IsRefused()
    {
        await SaveAsAndExpectRefusal("tuned.bin", "isn't a whole path.");
    }

    [Fact]
    public async Task SaveAs_AFolderWithNoFileName_IsRefused()
    {
        await SaveAsAndExpectRefusal(_testRom.Folder + Path.DirectorySeparatorChar, "Type a name for the new file.");
    }

    private async Task SaveAsAndExpectRefusal(string path, string expected)
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await _session.RunAsync(new RomCommand("rom.saveAs", File: path));

        Assert.Equal("Couldn't save the ROM", LastError?.Title);
        Assert.Contains(expected, LastError!.Text);
        Assert.Equal(["test.bin"], Directory.GetFiles(_testRom.Folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Open_ANameWithNoFolder_IsRefused()
    {
        await OpenAndExpectRefusal("test.bin", "isn't a whole path.");
    }

    [Fact]
    public async Task Open_AMissingFile_IsRefused()
    {
        await OpenAndExpectRefusal(RomPath("missing.bin"), "There's no file");
    }

    private async Task OpenAndExpectRefusal(string path, string expected)
    {
        await _session.RunAsync(new RomCommand("rom.open", File: path));

        Assert.Equal("Couldn't open the ROM", LastError?.Title);
        Assert.Contains(expected, LastError!.Text);
        Assert.Null(LastState.Rom);
        Assert.Equal("Couldn't open the ROM.", LastState.Status);
    }

    [Fact]
    public async Task Open_WithNoPath_WhereThereIsNoOpenWindow_SaysSo()
    {
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats);
        var sent = new List<RomMessage>();
        session.Send += sent.Add;

        await session.RunAsync(new RomCommand("rom.open"));

        Assert.Equal("The command has no file.", sent.OfType<RomErrorMessage>().Single().Text);
    }

    [Fact]
    public async Task Open_ARomWithNoDefinition_SaysSo_AndKeepsTheOneThatWasOpen()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        byte[] other = TestRom.Bytes();
        other[0x10] = (byte)'X';
        _testRom.Write("unknown.bin", other);

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("unknown.bin")));

        Assert.Contains("None of the definitions", LastError!.Text);
        Assert.Equal("test.bin", LastState.Rom!.File);
    }

    [Fact]
    public async Task EditCommands_ThatCantWork_GiveAnError()
    {
        await _session.RunAsync(new RomCommand("rom.add", Table: "Sample Timing", Part: "cells", Indexes: [0], Amount: 1));
        Assert.Equal("Open a ROM first.", LastError!.Text);

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "lots"));
        Assert.Equal("\"lots\" isn't a number.", LastError!.Text);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Limit", Part: "x", Indexes: [0], Value: "1"));
        Assert.Equal("That axis has fixed labels, so it can't be changed.", LastError!.Text);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Limit", Part: "y", Indexes: [0], Value: "1"));
        Assert.Equal("This table has no axis there.", LastError!.Text);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [], Value: "1"));
        Assert.Equal("Pick the cells to change first.", LastError!.Text);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Nope", Part: "cells", Indexes: [0], Value: "1"));
        Assert.Equal("This ROM has no table called \"Nope\".", LastError!.Text);

        await _session.RunAsync(new RomCommand("rom.nonsense"));
        Assert.Equal("There's no command called \"rom.nonsense\".", LastError!.Text);
    }

    [Fact]
    public async Task PickFolder_SendsThePickedFolder()
    {
        _dialogs.FolderToPick = @"D:\Picked";

        await _session.RunAsync(new RomCommand("rom.pickFolder", Folder: @"D:\Start", PickId: "pick 1"));

        Assert.Equal(@"D:\Start", _dialogs.FolderStartFolder);
        FolderPickedMessage answer = _sent.OfType<FolderPickedMessage>().Single();
        Assert.Equal(@"D:\Picked", answer.Folder);
        Assert.Equal("pick 1", answer.PickId);
        Assert.False(LastState.Busy);
    }

    [Fact]
    public async Task PickFolder_PutsTheStatusBackAfterwards()
    {
        await OpenTimingAsync();
        string statusBefore = LastState.Status;

        await _session.RunAsync(new RomCommand("rom.pickFolder"));

        Assert.Equal(statusBefore, LastState.Status);
    }

    [Fact]
    public async Task PickFolder_WithoutTheWindow_StillAnswersThePage()
    {
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats);
        var sent = new List<RomMessage>();
        session.Send += sent.Add;

        await session.RunAsync(new RomCommand("rom.pickFolder", PickId: "pick 1"));

        FolderPickedMessage answer = sent.OfType<FolderPickedMessage>().Single();
        Assert.Equal("pick 1", answer.PickId);
        Assert.Null(answer.Folder);
        Assert.Contains(sent.OfType<RomErrorMessage>(), error => error.Title == "Couldn't show the window for picking a folder");
    }

    [Fact]
    public async Task PickFolder_WithNothingToStartFrom_StartsInTheUsualPlace()
    {
        await _session.RunAsync(new RomCommand("rom.pickFolder", Folder: " "));

        Assert.Null(_dialogs.FolderStartFolder);
    }

    [Fact]
    public async Task PickFolder_Cancelled_SendsNoFolder()
    {
        _dialogs.FolderToPick = null;

        await _session.RunAsync(new RomCommand("rom.pickFolder"));

        Assert.Null(_sent.OfType<FolderPickedMessage>().Single().Folder);
        Assert.Null(LastError);
    }

    [Fact]
    public async Task PickFolder_AWindowThatCantBeShown_StillAnswersThePage()
    {
        _dialogs.Failure = new InvalidOperationException("No windows today.");

        await _session.RunAsync(new RomCommand("rom.pickFolder"));

        Assert.Null(_sent.OfType<FolderPickedMessage>().Single().Folder);
        Assert.Equal("Couldn't show the window for picking a folder", LastError!.Title);
    }

    [Fact]
    public async Task AWindowThatCantBeShown_GivesAnError_AndLaterCommandsStillRun()
    {
        _dialogs.Failure = new InvalidOperationException("No windows today.");

        await _session.RunAsync(new RomCommand("rom.open"));
        Assert.Equal("No windows today.", LastError!.Text);
        Assert.False(LastState.Busy);

        // If the first command had kept hold of the session, this one would never finish.
        _dialogs.Failure = null;
        _dialogs.RomToOpen = RomPath("test.bin");
        Task next = _session.RunAsync(new RomCommand("rom.open"));
        Assert.Same(next, await Task.WhenAny(next, Task.Delay(TimeSpan.FromSeconds(5))));
        Assert.Equal("test.bin", LastState.Rom!.File);
    }

    [Fact]
    public async Task ANewPage_GetsTheStateStraightAway_WhileTheOpenWindowIsShowing()
    {
        using var userPicks = new ManualResetEventSlim();
        _dialogs.UserPicks = userPicks;
        _dialogs.RomToOpen = RomPath("test.bin");
        Task opening = Task.Run(() => _session.RunAsync(new RomCommand("rom.open")));
        Assert.True(_dialogs.OpenWindowShowing.Wait(TimeSpan.FromSeconds(5)));
        _sent.Clear();

        // The open command is still running, waiting for the user, but this doesn't wait for it.
        _session.SendLastState(_sent.Add);

        RomStateMessage state = Assert.IsType<RomStateMessage>(Assert.Single(_sent));
        Assert.True(state.Busy);
        Assert.Equal("Pick a ROM in the Open window.", state.Status);

        userPicks.Set();
        await opening;
        Assert.Equal("test.bin", LastState.Rom!.File);
    }

    [Fact]
    public async Task ANewPage_GetsTheOpenTableToo()
    {
        await OpenTimingAsync();
        _sent.Clear();

        _session.SendLastState(_sent.Add);

        Assert.IsType<RomStateMessage>(_sent[0]);
        Assert.Equal("Sample Timing", Assert.IsType<RomTableMessage>(_sent[1]).Name);
    }

    [Fact]
    public async Task ANewPage_GetsTheLastState_WithoutTheOtherPagesGettingItAgain()
    {
        await OpenTimingAsync();
        _sent.Clear(); // what every page gets, through Send
        var newPage = new List<RomMessage>();

        _session.SendLastState(newPage.Add);

        Assert.Equal(["romState", "romTable", "romTrace", "romKnocks"], newPage.Select(message => message.Type));
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task EachRomOpened_GetsTheNextNumber()
    {
        _session.SendLastState(_sent.Add);
        Assert.Equal(0, LastState.RomNumber); // nothing opened yet

        await OpenTimingAsync();
        Assert.Equal(1, LastState.RomNumber);
        Assert.Equal(1, LastTable.RomNumber);

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        Assert.Equal(2, LastState.RomNumber);
    }

    [Fact]
    public async Task AChangeMeantForTheRomThatWasOpenBefore_IsRefused()
    {
        await OpenTimingAsync();
        int firstRom = LastState.RomNumber;
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        string refused = "Another ROM was opened after this was sent, so it wasn't done.";

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "2", RomNumber: firstRom));
        Assert.Equal(refused, LastError?.Text);
        Assert.False(LastState.Rom!.Unsaved);

        // With the open ROM's number, it's made.
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "2", RomNumber: LastState.RomNumber));
        Assert.True(LastState.Rom!.Unsaved);
        _sent.Clear();

        // An undo meant for the first ROM leaves that change alone.
        await _session.RunAsync(new RomCommand("rom.undo", RomNumber: firstRom));
        Assert.Equal(refused, LastError?.Text);
        Assert.True(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task ASaveMeantForTheRomThatWasOpenBefore_WritesNothing()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        int firstRom = LastState.RomNumber;
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("tuned.bin"), RomNumber: firstRom));

        Assert.Equal("Another ROM was opened after this was sent, so it wasn't done.", LastError?.Text);
        Assert.Equal(["test.bin"], Directory.GetFiles(_testRom.Folder).Select(Path.GetFileName));
    }

    // Made-up live values: load and engine speed in the units the sample timing table uses.
    private static List<LiveValue> LiveRow(double load, double speed)
    {
        return
        [
            new LiveValue("P9", "Coolant", "C", "80", 80),
            new LiveValue("P2", "Engine Speed", "rpm", $"{speed}", speed),
            new LiveValue("P1", "Engine Load", "g/rev", $"{load}", load),
        ];
    }

    private RomTraceMessage LastTrace => _sent.OfType<RomTraceMessage>().Last();

    [Fact]
    public async Task ShowLiveValues_SaysWhereTheCarIsInTheOpenTable()
    {
        await OpenTimingAsync();

        _session.ShowLiveValues(LiveRow(load: 1.25, speed: 1750));

        RomTraceMessage trace = LastTrace;
        Assert.Equal("Sample Timing", trace.Table);
        Assert.Equal(LastTable.RomNumber, trace.RomNumber);
        Assert.Equal(new TracePoint(1.5, 0.75, 2, 1), trace.Position);
        Assert.Equal([0, 0, 0, 0, 0, 1], trace.Hits);
        // The axes' values first, then the rest.
        Assert.Equal(["P1", "P2", "P9"], trace.Values.Select(value => value.Id));
    }

    [Fact]
    public async Task ShowLiveValues_AxesWithNoLogParam_FollowTheValuesOfTheirNames_LiveAndReplayed()
    {
        // As some definitions are: the axes have names, but don't say which logger parameter
        // they are.
        string definition = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string text = File.ReadAllText(definition);
        text = text.Replace("\"logParam\": \"P1\",", "").Replace("\"logParam\": \"P2\",", "");
        File.WriteAllText(definition, text);
        await OpenTimingAsync();
        // Values from a log, which named the parameters but didn't know their IDs.
        List<LiveValue> row =
        [
            new LiveValue("", "Coolant", "C", "80", 80),
            new LiveValue("", "engine speed ", "rpm", "1750", 1750),
            new LiveValue("", "Engine Load", "g/rev", "1.25", 1.25),
        ];

        _session.ShowLiveValues(row);
        Assert.Equal(new TracePoint(1.5, 0.75, 2, 1), LastTrace.Position);
        Assert.Equal(["Engine Load", "engine speed ", "Coolant"], LastTrace.Values.Select(value => value.Name));

        _session.UseReplayedLogs([Log("drive.csv", row)]);
        _session.ShowReplayedValues(row);
        Assert.Equal(new TracePoint(1.5, 0.75, 2, 1), LastTrace.Position);
        Assert.Equal([0, 0, 0, 0, 0, 1], LastTrace.Hits);
    }

    [Fact]
    public async Task ShowLiveValues_WithNoTableOpen_OrASwitch_SendsNothing()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        _session.ShowLiveValues(LiveRow(1, 1000));

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Switch"));
        _session.ShowLiveValues(LiveRow(1, 1000));

        Assert.Empty(_sent.OfType<RomTraceMessage>());
    }

    [Fact]
    public async Task TheHeatMap_IsKeptAfterAChange_AndWhileAnotherTableIsInFront_AndStartsAgainOnReset()
    {
        await OpenTimingAsync();
        _session.ShowLiveValues(LiveRow(load: 0.5, speed: 1000));

        await _session.RunAsync(new RomCommand("rom.paste", Table: "Sample Timing", Part: "y", Indexes: [0], Rows: [["1500"], ["2500"]]));
        _session.ShowLiveValues(LiveRow(load: 0.5, speed: 1000));
        Assert.Equal([2, 0, 0, 0, 0, 0], LastTrace.Hits);

        await _session.RunAsync(new RomCommand("rom.resetHeatMap"));
        _session.ShowLiveValues(LiveRow(load: 0.5, speed: 1000));
        Assert.Equal([1, 0, 0, 0, 0, 0], LastTrace.Hits);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Row"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        _session.ShowLiveValues(LiveRow(load: 0.5, speed: 1000));
        Assert.Equal([2, 0, 0, 0, 0, 0], LastTrace.Hits);
    }

    [Fact]
    public async Task ReplayedLogs_FillTheHeatMap_AndTheRowPlayingIsntCountedAgain()
    {
        await OpenTimingAsync();

        _session.UseReplayedLogs([Log("first.csv", LiveRow(load: 0.5, speed: 1000), LiveRow(load: 0.5, speed: 1000)), Log("second.csv", LiveRow(load: 1.5, speed: 2000))]);
        Assert.Equal([2, 0, 0, 0, 0, 1], LastTrace.Hits);

        _session.ShowReplayedValues(LiveRow(load: 0.5, speed: 1000));
        Assert.Equal(new TracePoint(0, 0, 0, 0), LastTrace.Position);
        Assert.Equal([2, 0, 0, 0, 0, 1], LastTrace.Hits);

        // Another table counts the same logs.
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Row"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        _session.ShowReplayedValues(LiveRow(load: 0.5, speed: 1000));
        Assert.Equal([2, 0, 0, 0, 0, 1], LastTrace.Hits);

        // A reset while replaying leaves just the logs again.
        await _session.RunAsync(new RomCommand("rom.resetHeatMap"));
        _session.ShowReplayedValues(LiveRow(load: 0.5, speed: 1000));
        Assert.Equal([2, 0, 0, 0, 0, 1], LastTrace.Hits);

        // Closing the replay starts the heat map again, for live values.
        _session.UseReplayedLogs([]);
        Assert.Equal([0, 0, 0, 0, 0, 0], LastTrace.Hits);
    }

    // A row of live values with the Subaru knock value in it: the knock settings to start with.
    private static List<LiveValue> KnockRow(double load, double speed, double correction)
    {
        List<LiveValue> row = LiveRow(load, speed);
        row.Add(new LiveValue("P20", "Feedback Knock Correction", "degrees", $"{correction}", correction));
        return row;
    }

    // A log of rows, one a second.
    private static LogRows Log(string file, params List<LiveValue>[] rows)
    {
        var times = new List<TimeSpan>();
        for (int i = 0; i < rows.Length; i++)
        {
            times.Add(TimeSpan.FromSeconds(i));
        }
        return new LogRows(file, times, rows);
    }

    private RomKnocksMessage LastKnocks => _sent.OfType<RomKnocksMessage>().Last();

    // A clock the test moves on by hand, in UTC so the times shown don't depend on the computer.
    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [Fact]
    public async Task AKnockHeard_WithNoTableOpen_IsMarkedWhenATableOpens_WithItsValues()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        _session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: 0));
        _session.ShowLiveValues(KnockRow(load: 1.5, speed: 2000, correction: -1.4));

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));

        Assert.Equal("Sample Timing", LastKnocks.Table);
        KnockMark mark = Assert.Single(LastKnocks.Marks);
        Assert.Equal((2, 1), (mark.Column, mark.Row));
        Assert.Equal(1, mark.Count);
        KnockDetail knock = Assert.Single(mark.Latest);
        Assert.NotEmpty(knock.When);
        // The table's axes first, then the knock value; coolant isn't one to show.
        Assert.Equal(["P1", "P2", "P20"], knock.Values.Select(value => value.Id));
    }

    [Fact]
    public async Task ANewKnock_IsSentStraightAway_AndAResetForgetsTheKnocks()
    {
        await OpenTimingAsync();
        _session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: 0));
        Assert.Empty(LastKnocks.Marks);

        _session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: -1.4));
        Assert.Single(LastKnocks.Marks);

        await _session.RunAsync(new RomCommand("rom.resetHeatMap"));
        Assert.Empty(LastKnocks.Marks);
    }

    [Fact]
    public async Task EachKnocksMessage_HasAHigherVersion_SoThePageCanTellTheNewest()
    {
        await OpenTimingAsync();
        long first = LastKnocks.Version;

        await _session.RunAsync(new RomCommand("rom.resetHeatMap"));

        Assert.True(LastKnocks.Version > first);
    }

    [Fact]
    public async Task ACell_CountsEveryKnock_ButDescribesOnlyTheLatestFive_NewestFirst()
    {
        await OpenTimingAsync();
        var rows = new List<List<LiveValue>>();
        for (int i = 0; i < 7; i++)
        {
            rows.Add(KnockRow(load: 0.5, speed: 1000, correction: 0));
            rows.Add(KnockRow(load: 0.5, speed: 1000, correction: -1.4)); // a knock every other second
        }

        _session.UseReplayedLogs([Log("drive.csv", rows.ToArray())]);

        KnockMark mark = Assert.Single(LastKnocks.Marks);
        Assert.Equal(7, mark.Count);
        Assert.Equal(["drive.csv at 0:13", "drive.csv at 0:11", "drive.csv at 0:09", "drive.csv at 0:07", "drive.csv at 0:05"],
            mark.Latest.Select(knock => knock.When));
    }

    [Fact]
    public async Task AKnock_ThatCantBePlacedInTheTable_IsLeftOut()
    {
        await OpenTimingAsync();
        // Engine load, which an axis follows, isn't logged at all.
        List<LiveValue> before = [new LiveValue("P2", "Engine Speed", "rpm", "1000", 1000), new LiveValue("P20", "Feedback Knock Correction", "degrees", "0", 0)];
        List<LiveValue> after = [new LiveValue("P2", "Engine Speed", "rpm", "1000", 1000), new LiveValue("P20", "Feedback Knock Correction", "degrees", "-1.4", -1.4)];

        _session.ShowLiveValues(before);
        _session.ShowLiveValues(after);

        Assert.Empty(LastKnocks.Marks);
    }

    [Fact]
    public async Task ChangingAnAxisValue_MovesTheKnocksToTheirNewCells()
    {
        await OpenTimingAsync();
        _session.ShowLiveValues(KnockRow(load: 1.5, speed: 2000, correction: 0));
        _session.ShowLiveValues(KnockRow(load: 1.5, speed: 2000, correction: -1.4));
        Assert.Equal(2, Assert.Single(LastKnocks.Marks).Column);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "x", Indexes: [2], Value: "2.5"));

        Assert.Equal(1, Assert.Single(LastKnocks.Marks).Column);
    }

    [Fact]
    public async Task KnocksInReplayedLogs_AreShownWhileReplaying_EachLogOnItsOwn()
    {
        await OpenTimingAsync();
        _session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: 0));
        _session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: -1.4)); // a live knock

        _session.UseReplayedLogs([
            Log("first.csv", KnockRow(load: 0.5, speed: 1000, correction: 0), KnockRow(load: 1.5, speed: 2000, correction: -1.4)),
            // Starts pulled: not a knock, though the first log ended with less pulled.
            Log("second.csv", KnockRow(load: 0.5, speed: 1000, correction: -2.8)),
        ]);
        KnockMark replayed = Assert.Single(LastKnocks.Marks);
        Assert.Equal("first.csv at 0:01", Assert.Single(replayed.Latest).When);
        Assert.Equal((2, 1), (replayed.Column, replayed.Row));

        // Closing the replay brings back the knocks heard live.
        _session.UseReplayedLogs([]);
        KnockMark live = Assert.Single(LastKnocks.Marks);
        Assert.Equal((0, 0), (live.Column, live.Row));
    }

    [Fact]
    public async Task LiveKnocks_HeardWhileReplaying_AreShownWhenTheReplayCloses()
    {
        await OpenTimingAsync();
        _session.UseReplayedLogs([Log("quiet.csv", KnockRow(load: 0.5, speed: 1000, correction: 0))]);

        _session.WatchLiveValues(KnockRow(load: 1.5, speed: 2000, correction: 0));
        _session.WatchLiveValues(KnockRow(load: 1.5, speed: 2000, correction: -1.4));
        Assert.Empty(LastKnocks.Marks); // the replay is being shown

        _session.UseReplayedLogs([]);
        KnockMark live = Assert.Single(LastKnocks.Marks);
        Assert.Equal((2, 1), (live.Column, live.Row));
    }

    [Fact]
    public async Task AResetWhileReplaying_KeepsBothTheReplayedAndTheLiveKnocks()
    {
        await OpenTimingAsync();
        _session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: 0));
        _session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: -1.4)); // a live knock
        _session.UseReplayedLogs([Log("first.csv", KnockRow(load: 1.5, speed: 2000, correction: 0), KnockRow(load: 1.5, speed: 2000, correction: -1.4))]);

        await _session.RunAsync(new RomCommand("rom.resetHeatMap"));
        KnockMark replayed = Assert.Single(LastKnocks.Marks);
        Assert.Equal((2, 1), (replayed.Column, replayed.Row));

        _session.UseReplayedLogs([]);
        KnockMark live = Assert.Single(LastKnocks.Marks);
        Assert.Equal((0, 0), (live.Column, live.Row));
    }

    [Fact]
    public async Task ALiveKnock_SaysWhenItWasHeard_AndAGapInTheRows_IsntTakenForAKnock()
    {
        var clock = new TestClock();
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, clock: clock);
        session.Send += _sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));

        session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: 0));
        clock.Now += TimeSpan.FromSeconds(1);
        session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: -1.4));
        KnockMark mark = Assert.Single(LastKnocks.Marks);
        Assert.Equal("10:00:01", Assert.Single(mark.Latest).When);

        // Disconnected for a minute: the first row after isn't compared with the last one before.
        session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: 0));
        clock.Now += TimeSpan.FromMinutes(1);
        session.ShowLiveValues(KnockRow(load: 1.5, speed: 2000, correction: -2.8));

        Assert.Single(LastKnocks.Marks);
    }

    [Fact]
    public async Task WhichValuesAreKnock_ComesFromTheSettings()
    {
        var settings = new KnockSettings { FallingValues = [], RisingValues = ["Test Count"], DetailValues = ["Coolant"] };
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, knockSettings: () => settings);
        session.Send += _sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));

        List<LiveValue> before = KnockRow(load: 0.5, speed: 1000, correction: 0);
        before.Add(new LiveValue("", "Test Count", "", "3", 3));
        List<LiveValue> after = KnockRow(load: 0.5, speed: 1000, correction: -1.4); // not a knock value here
        after.Add(new LiveValue("", "Test Count", "", "4", 4));
        session.ShowLiveValues(before);
        session.ShowLiveValues(after);

        KnockDetail knock = Assert.Single(Assert.Single(LastKnocks.Marks).Latest);
        Assert.Equal(["Engine Load", "Engine Speed", "Coolant", "Test Count"], knock.Values.Select(value => value.Name));
    }

    [Fact]
    public async Task AKnock_ListsTheEcusValueForAnAxis_AndNotADevicesOfTheSameName()
    {
        var settings = new KnockSettings { FallingValues = ["Feedback Knock Correction"], RisingValues = [], DetailValues = [] };
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, knockSettings: () => settings);
        session.Send += _sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        // Its axes have names, but no logger parameters.
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Advance"));
        var deviceLoad = new LiveValue("", "Engine Load", "g/rev", "1.4", 1.4);

        session.ShowLiveValues([deviceLoad, .. KnockRow(load: 0.5, speed: 1000, correction: 0)]);
        session.ShowLiveValues([deviceLoad, .. KnockRow(load: 0.5, speed: 1000, correction: -1.4)]);

        KnockDetail knock = Assert.Single(Assert.Single(LastKnocks.Marks).Latest);
        Assert.Equal(["P1", "P2", "P20"], knock.Values.Select(value => value.Id));
    }

    [Fact]
    public async Task ChangedKnockSettings_AreUsedForTheLogsBeingReplayed()
    {
        var settings = new KnockSettings { FallingValues = [], RisingValues = [], DetailValues = [] };
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, knockSettings: () => settings);
        session.Send += _sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        session.UseReplayedLogs([Log("first.csv", KnockRow(load: 0.5, speed: 1000, correction: 0), KnockRow(load: 0.5, speed: 1000, correction: -1.4))]);
        Assert.Empty(LastKnocks.Marks);

        settings = new KnockSettings { FallingValues = ["Feedback Knock Correction"], RisingValues = [], DetailValues = [] };
        session.KnockSettingsChanged();

        Assert.Single(LastKnocks.Marks);
    }

    [Fact]
    public async Task APageThatConnects_GetsTheKnocksToo()
    {
        await OpenTimingAsync();
        _session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: 0));
        _session.ShowLiveValues(KnockRow(load: 0.5, speed: 1000, correction: -1.4));

        var sentToNewPage = new List<RomMessage>();
        _session.SendLastState(sentToNewPage.Add);

        RomKnocksMessage knocks = Assert.Single(sentToNewPage.OfType<RomKnocksMessage>());
        Assert.Single(knocks.Marks);
    }

    [Fact]
    public async Task TheHeatMap_StartsAgain_WhenTheSameRomIsOpenedAgain()
    {
        await OpenTimingAsync();
        _session.ShowLiveValues(LiveRow(load: 0.5, speed: 1000));

        await OpenTimingAsync();
        _session.ShowLiveValues(LiveRow(load: 0.5, speed: 1000));

        Assert.Equal([1, 0, 0, 0, 0, 0], LastTrace.Hits);
        Assert.Equal(LastTable.RomNumber, LastTrace.RomNumber);
    }

    [Fact]
    public async Task Paste_IntoTheAxisDownTheSide_GoesOneValueAPerRow()
    {
        await OpenTimingAsync();

        await _session.RunAsync(new RomCommand("rom.paste", Table: "Sample Timing", Part: "y", Indexes: [0], Rows: [["1500"], ["2500"]]));

        Assert.Null(LastError);
        Assert.Equal(["1500", "2500"], LastTable.Y!.Labels);
    }

    [Fact]
    public async Task Paste_IntoTheAxisAcrossTheTop_GoesAlongTheRow()
    {
        await OpenTimingAsync();

        await _session.RunAsync(new RomCommand("rom.paste", Table: "Sample Timing", Part: "x", Indexes: [1], Rows: [["1.25", "1.75"]]));

        Assert.Null(LastError);
        Assert.Equal(["0.50", "1.25", "1.75"], LastTable.X!.Labels);
    }

    [Fact]
    public async Task Paste_AColumnIntoTheAxisAcrossTheTop_GoesAlongIt()
    {
        await OpenTimingAsync();

        await _session.RunAsync(new RomCommand("rom.paste", Table: "Sample Timing", Part: "x", Indexes: [1], Rows: [["1.25"], ["1.75"]]));

        Assert.Null(LastError);
        Assert.Equal(["0.50", "1.25", "1.75"], LastTable.X!.Labels);
    }

    [Fact]
    public async Task OpenTable_SendsTheCellsAsNumbersToo_ForTheGraphs()
    {
        await OpenTimingAsync();

        Assert.Equal([0.0, 5, 10, 15, 20, 25], LastTable.CellValues);
    }

    // Opens Sample Timing, and a copy of the ROM with its first cell at 1 degree to compare with.
    private async Task CompareTimingAsync()
    {
        byte[] other = TestRom.Bytes();
        other[0x100] = 22;
        _testRom.Write("other.bin", other);
        await OpenTimingAsync();
        await _session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));
    }

    [Fact]
    public async Task OpenCompare_SaysWhatKindOfEcuEachRomIsFor()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        _testRom.WriteDefinitions("other.json", romMemModel: "68HC16Y5", id: "TEST0002");
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        await OpenTimingAsync();

        await _session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));

        Assert.Null(LastError);
        Assert.Equal("32-bit", LastState.Rom!.EcuKind);
        Assert.Equal("16-bit", LastState.Compare!.EcuKind);
    }

    [Fact]
    public async Task OpenCompare_MarksTheTablesAndValuesThatDiffer()
    {
        await CompareTimingAsync();

        Assert.Null(LastError);
        Assert.Equal(new CompareRomInfo("other.bin", RomPath("other.bin"), "TEST0001", "99 XDM Sample Testcar GT MT", Number: 1), LastState.Compare);
        Assert.Equal("Comparing with other.bin: 99 XDM Sample Testcar GT MT.", LastState.Status);
        Assert.Equal("differs", LastState.Tables.Single(t => t.Name == "Sample Timing").Compare);
        Assert.Equal("same", LastState.Tables.Single(t => t.Name == "Sample Row").Compare);
        Assert.Equal([new DifferentValue("cells", 0, "1.0")], LastTable.Compare!.Different);
        Assert.Equal("test.bin", LastState.Rom!.File); // the open ROM is still the one being edited
    }

    [Fact]
    public async Task CopyFromCompare_CopiesTheSelection_AndCloseCompareStops()
    {
        await CompareTimingAsync();

        await _session.RunAsync(new RomCommand("rom.copyFromCompare", Table: "Sample Timing", Part: "cells", Indexes: [0, 1]));

        Assert.Null(LastError);
        Assert.Equal("From other.bin: Changed 1 value.", LastState.Status);
        Assert.Equal("1.0", LastTable.Cells[0]);
        Assert.Equal("same", LastState.Tables.Single(t => t.Name == "Sample Timing").Compare);
        Assert.Empty(LastTable.Compare!.Different);

        await _session.RunAsync(new RomCommand("rom.closeCompare"));
        Assert.Null(LastState.Compare);
        Assert.Null(LastState.Tables.Single(t => t.Name == "Sample Timing").Compare);
        Assert.Null(LastTable.Compare);
    }

    [Theory]
    [InlineData("rom.copyFromCompare")]
    [InlineData("rom.copyTableFromCompare")]
    public async Task ACopiedValueTheRomCantStore_IsPutDownToTheRom_NotTheDefinitionsLimits(string command)
    {
        // The other ROM's cells are stored x*2, so its last, stored as 70, is 140 degrees. The
        // most this one can store is 117.5. Its definition's max of 30 isn't kept to by a copy.
        _testRom.WriteDefinitions("other.json", romMemModel: null, id: "TEST0002");
        string otherDefinition = Path.Combine(_testRom.DefinitionFolder, "other.json");
        string json = File.ReadAllText(otherDefinition);
        const string TimingFormulas = "\"expression\": \"(x*.5)-10\", \"toByte\": \"(x+10)/.5\"";
        Assert.Contains(TimingFormulas, json);
        File.WriteAllText(otherDefinition, json.Replace(TimingFormulas, "\"expression\": \"x*2\", \"toByte\": \"x/2\""));
        GiveTimingAMaxOf30();
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        await OpenTimingAsync();
        await _session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));

        await _session.RunAsync(new RomCommand(command, Table: "Sample Timing", Part: "cells", Indexes: [5]));

        Assert.Null(LastError);
        Assert.Equal("117.5", LastTable.Cells[5]);
        Assert.Contains("went as far as the ROM can store, and no further.", LastState.Status);
        Assert.DoesNotContain("definition allows", LastState.Status);
    }

    [Fact]
    public async Task ACopiedValueTheRomCantStore_SaysTheSameWhenLimitsAreIgnored()
    {
        _testRom.WriteDefinitions("other.json", romMemModel: null, id: "TEST0002");
        string otherDefinition = Path.Combine(_testRom.DefinitionFolder, "other.json");
        string json = File.ReadAllText(otherDefinition);
        const string TimingFormulas = "\"expression\": \"(x*.5)-10\", \"toByte\": \"(x+10)/.5\"";
        File.WriteAllText(otherDefinition, json.Replace(TimingFormulas, "\"expression\": \"x*2\", \"toByte\": \"x/2\""));
        GiveTimingAMaxOf30();
        _ignoreLimits = true;
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        RomSession session = SessionThatCanIgnoreLimits();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        await session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));

        await session.RunAsync(new RomCommand("rom.copyFromCompare", Table: "Sample Timing", Part: "cells", Indexes: [5]));

        Assert.Null(LastError);
        Assert.Equal("117.5", LastTable.Cells[5]);
        Assert.Contains("went as far as the ROM can store, and no further.", LastState.Status);
        Assert.DoesNotContain("definition allows", LastState.Status);
    }

    [Fact]
    public async Task CopyTableFromCompare_IsOneStepForUndo()
    {
        await CompareTimingAsync();

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Timing"));
        Assert.Equal("1.0", LastTable.Cells[0]);

        await _session.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal("0.0", LastTable.Cells[0]);
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task CopyFromCompare_MeantForAnotherRom_IsRefused()
    {
        await CompareTimingAsync();
        int romNumber = LastState.RomNumber;
        int compareNumber = LastState.Compare!.Number;

        // Another ROM opened to compare with, in another tab.
        await _session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));
        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Timing", RomNumber: romNumber, CompareNumber: compareNumber));
        Assert.Equal("Another ROM was opened to compare with after this was sent, so nothing was copied.", LastError?.Text);

        // Another ROM opened to edit.
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Timing", RomNumber: romNumber, CompareNumber: LastState.Compare!.Number));
        Assert.Equal("Another ROM was opened after this was sent, so it wasn't done.", LastError?.Text);

        Assert.Equal("0.0", (await TimingCellsAsync())[0]);
    }

    // The cells of Sample Timing as the open ROM has them now.
    private async Task<IReadOnlyList<string>> TimingCellsAsync()
    {
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        return LastTable.Cells;
    }

    [Fact]
    public async Task CopyFromCompare_IntoTheChecksums_IsRefused()
    {
        await CompareTimingAsync();

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Checksum Fix"));

        Assert.Equal("The checksums are fixed when the ROM is saved. They aren't copied.", LastError?.Text);
    }

    private const string SixteenBitChecksumRefusal = "The checksum table isn't used on a 16-bit ECU. Your flashing tool must fix the checksum.";

    [Theory]
    [InlineData(null, "The checksums are fixed when the ROM is saved. They aren't copied.")]
    [InlineData("SH7058", "The checksums are fixed when the ROM is saved. They aren't copied.")]
    [InlineData("68HC16Y5", SixteenBitChecksumRefusal)]
    public async Task CopyFromCompare_IntoTheChecksums_IsRefused_SayingWhyForTheKindOfEcu(string? memModel, string expected)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: memModel);
        await CompareTimingAsync();

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Checksum Fix"));

        Assert.Equal(expected, LastError?.Text);
    }

    [Theory]
    [InlineData(null, "The checksums are fixed when the ROM is saved. They aren't changed by hand.")]
    [InlineData("SH7058", "The checksums are fixed when the ROM is saved. They aren't changed by hand.")]
    [InlineData("68HC16Y5", SixteenBitChecksumRefusal)]
    public async Task ChangingTheChecksums_IsRefused_SayingWhyForTheKindOfEcu(string? memModel, string expected)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: memModel);
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Checksum Fix", Part: "cells", Indexes: [0], Value: "1"));
        Assert.Equal(expected, LastError?.Text);

        _sent.Clear();
        await _session.RunAsync(new RomCommand("rom.setSwitch", Table: "Checksum Fix", State: "on"));
        Assert.Equal(expected, LastError?.Text);
    }

    [Fact]
    public async Task CopyFromCompare_WithNothingToCompareWith_SaysSo()
    {
        await OpenTimingAsync();

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Timing"));

        Assert.Equal("Couldn't copy from the other ROM", LastError?.Title);
        Assert.Equal("Open a ROM to compare with first.", LastError?.Text);
    }

    [Fact]
    public async Task Open_A16BitRom_WithNoChecksumTable_NeverSaysItHasNone()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        RemoveChecksumTableFromSample();

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Null(LastError);
        Assert.DoesNotContain(LastState.Tables, t => t.Name == "Checksum Fix");
        Assert.Equal(SixteenBitChecksumText, LastState.Rom!.Checksums);
        Assert.DoesNotContain("no checksum table", LastState.Status);
        Assert.DoesNotContain("isn't used on a 16-bit ECU", LastState.Status); // there's no table to speak of

        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("copy.bin"), RomNumber: 1));

        Assert.Null(LastError);
        Assert.StartsWith($"Saved copy.bin, but its checksums were NOT fixed. {SixteenBitChecksumText}", LastState.Status);
        Assert.DoesNotContain("Saved copy.bin. ", LastState.Status);
        Assert.Equal(TestRom.Bytes(), File.ReadAllBytes(RomPath("copy.bin")));
    }

    private const string NoChecksumTableText =
        "This ROM's definition has no checksum table, so RomTrace didn't check or fix its checksums. Your flashing tool must fix them.";

    [Fact]
    public async Task A32BitRom_WithNoChecksumTable_SaysOnOpeningAndSaving_ThatTheFlashingToolMustFixThem()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        RemoveChecksumTableFromSample();

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Null(LastError);
        Assert.Equal(NoChecksumTableText, LastState.Rom!.Checksums);
        Assert.Contains(NoChecksumTableText, LastState.Status);

        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("copy.bin"), RomNumber: 1));

        Assert.Null(LastError);
        Assert.Equal($"Saved copy.bin, but its checksums were NOT fixed. {NoChecksumTableText}", LastState.Status);
        Assert.Equal(NoChecksumTableText, LastState.Rom!.Checksums);
        // Nothing was guessed at: the bytes are just as they were.
        Assert.Equal(TestRom.Bytes(), File.ReadAllBytes(RomPath("copy.bin")));
    }

    [Fact]
    public async Task A32BitRom_WhoseDefinitionNamesAChecksumModule_SaysTheChecksumsAreLeftToTheFlashingTool()
    {
        // The module is on the base, as some definitions have it, so it's found along the chain.
        _testRom.WriteDefinitions("sample.json", romMemModel: null, baseMemModel: "SH7058");
        RemoveChecksumTableFromSample();
        ReplaceInSample("\"memModel\": \"SH7058\"", "\"memModel\": \"SH7058\", \"checksumModule\": \"madeupsum\"");
        const string leftToTheToolText =
            "This ROM's definition leaves its checksums to the flashing tool (checksum module \"madeupsum\"), so RomTrace didn't check or fix them. Your flashing tool must fix them.";

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Null(LastError);
        Assert.Equal(leftToTheToolText, LastState.Rom!.Checksums);
        Assert.Contains(leftToTheToolText, LastState.Status);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "3", RomNumber: 1));
        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("tuned.bin"), RomNumber: 1));

        Assert.Null(LastError);
        Assert.Equal($"Saved tuned.bin, but its checksums were NOT fixed. {leftToTheToolText}", LastState.Status);
    }

    // The checksum sentence must be the first thing said after what was opened, so it's read.
    private void AssertSaidStraightAfterOpening(string sentence)
    {
        Assert.Matches(@"^Opened test\.bin: [^.]*, \d+ tables\. " + System.Text.RegularExpressions.Regex.Escape(sentence), LastState.Status);
    }

    [Fact]
    public async Task Open_WhenTheChecksumsWontBeFixed_SaysSoFirst()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        RemoveChecksumTableFromSample();
        // Something else to say too, so the checksum sentence has to come before it.
        _testRom.Write("test.bin", [.. TestRom.Bytes(), .. new byte[100]]);

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        AssertSaidStraightAfterOpening(NoChecksumTableText);
        Assert.Contains("may not be the ROM the definition is for", LastState.Status);
    }

    [Fact]
    public async Task Open_A16BitRom_WithNoChecksumTable_SaysFirstThatTheFlashingToolMustFixIt()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        RemoveChecksumTableFromSample();

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        AssertSaidStraightAfterOpening(SixteenBitChecksumText);
    }

    private const string TurnedOffText = "Checksums are turned off in this ROM, so RomTrace leaves them as they are and doesn't fix them.";

    // The test ROM with its first checksum entry covering nothing, which turns the checksums off.
    private void WriteRomWithChecksumsTurnedOff()
    {
        byte[] bytes = TestRom.Bytes();
        Array.Clear(bytes, 0x300, 8);
        bytes[0x308] = 0x5A;
        bytes[0x309] = 0xA5;
        bytes[0x30A] = 0xA5;
        bytes[0x30B] = 0x5A;
        _testRom.Write("test.bin", bytes);
    }

    [Fact]
    public async Task ARomWithItsChecksumsTurnedOff_SaysOnOpeningAndSaving_ThatTheyWerentFixed()
    {
        WriteRomWithChecksumsTurnedOff();

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Equal(TurnedOffText, LastState.Rom!.Checksums);
        AssertSaidStraightAfterOpening(TurnedOffText);

        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("copy.bin"), RomNumber: 1));

        Assert.Null(LastError);
        Assert.Equal($"Saved copy.bin, but its checksums were NOT fixed. {TurnedOffText}", LastState.Status);
    }

    [Fact]
    public async Task Set_WhereNothingStorableIsInsideTheLimits_LeavesTheValue_AndSaysWhy()
    {
        // Limits past anything a float can hold, on a value that isn't a number now (so
        // there's no value of its own to keep to).
        ReplaceInSample("\"units\": \"ratio\"", "\"units\": \"ratio\", \"min\": 1e39, \"max\": 1e40");
        byte[] bytes = TestRom.Bytes();
        byte[] notANumber = [0x7F, 0xC0, 0x00, 0x00];
        notANumber.CopyTo(bytes, 0x1E0);
        _testRom.Write("test.bin", bytes);
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Scalar", Part: "cells", Indexes: [0], Value: "5", RomNumber: 1));

        Assert.Null(LastError);
        Assert.Equal("Nothing changed. 1 value couldn't be kept inside the definition's min and max, so it was left as it was.", LastState.Status);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task Saving_WithTheChecksumsFixed_DoesntSayTheyWerentFixed()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("copy.bin"), RomNumber: 1));

        Assert.Equal("Saved copy.bin. Checksums are good.", LastState.Status);
        Assert.DoesNotContain("NOT fixed", LastState.Status);
    }

    [Fact]
    public async Task A32BitRom_WithAChecksumTable_AndAChecksumModule_StillHasItsChecksumsChecked()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        ReplaceInSample("\"memModel\": \"SH7058\"", "\"memModel\": \"SH7058\", \"checksumModule\": \"madeupsum\"");

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        Assert.Equal("Checksums are good.", LastState.Rom!.Checksums);
        Assert.DoesNotContain("flashing tool", LastState.Status);
    }

    [Fact]
    public async Task A32BitRom_WithNoChecksumTable_SavedAfterAnEdit_ChangesOnlyTheEditedByte()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        RemoveChecksumTableFromSample();

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "3", RomNumber: 1));
        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("edited.bin"), RomNumber: 1));

        Assert.Null(LastError);
        byte[] before = TestRom.Bytes();
        byte[] after = File.ReadAllBytes(RomPath("edited.bin"));
        Assert.Equal(before.Length, after.Length);
        int differing = 0;
        for (int i = 0; i < before.Length; i++)
        {
            if (before[i] != after[i])
            {
                differing++;
            }
        }
        Assert.Equal(1, differing);
    }

    // Changes text in the definitions written as sample.json, which must be there.
    private void ReplaceInSample(string oldText, string newText)
    {
        string path = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string json = File.ReadAllText(path);
        Assert.Contains(oldText, json);
        File.WriteAllText(path, json.Replace(oldText, newText));
    }

    // Takes the ROM's "Checksum Fix" out of the definitions written as sample.json.
    private void RemoveChecksumTableFromSample()
    {
        string path = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string json = File.ReadAllText(path);
        const string checksumTable = "{ \"name\": \"Checksum Fix\", \"storageAddress\": \"300\" },";
        Assert.Contains(checksumTable, json);
        File.WriteAllText(path, json.Replace(checksumTable, ""));
    }

    [Fact]
    public async Task SaveAs_A16BitRomUnchanged_WhoseChecksumTableDoesntAddUp_WritesEveryByteAsItWas()
    {
        // A 16-bit ROM's bytes where a "Checksum Fix" table points needn't add up the 32-bit
        // way. Saving it must neither refuse nor "fix" them.
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        byte[] bytes = TestRom.Bytes();
        bytes[0x308] ^= 0xFF;
        bytes[0x309] ^= 0x5A;
        _testRom.Write("odd.bin", bytes);

        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("odd.bin")));
        Assert.Null(LastError);
        Assert.Equal(SixteenBitChecksumText, LastState.Rom!.Checksums);
        Assert.DoesNotContain("wrong", LastState.Status);

        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("odd-copy.bin"), RomNumber: 1));

        Assert.Null(LastError);
        Assert.Equal(bytes, File.ReadAllBytes(RomPath("odd-copy.bin")));
        Assert.Equal(bytes, File.ReadAllBytes(RomPath("odd.bin")));
    }

    [Fact]
    public async Task ARomWhoseDefinitionDoesntSay_SendsNoEcuKind_ForItOrTheRomComparedWith()
    {
        _testRom.Write("other.bin");

        await OpenTimingAsync();
        await _session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));

        Assert.Null(LastError);
        Assert.Null(LastState.Rom!.EcuKind);
        Assert.Null(LastState.Compare!.EcuKind);
    }

    [Fact]
    public async Task OpenCompare_A32BitRomWithA16BitOne_SaysEachKind()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        _testRom.WriteDefinitions("other.json", romMemModel: "SH7058", id: "TEST0002");
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        await _session.RunAsync(new RomCommand("rom.open", File: RomPath("other.bin")));

        await _session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("test.bin")));

        Assert.Null(LastError);
        Assert.Equal("32-bit", LastState.Rom!.EcuKind);
        Assert.Equal("Checksums are good.", LastState.Rom.Checksums);
        Assert.Equal("16-bit", LastState.Compare!.EcuKind);
    }

    [Fact]
    public async Task CopyingTheChecksums_GivesTheReasonForTheOpenRomsEcu_NotTheComparedOnes()
    {
        // The open ROM is 32-bit; the one compared with is 16-bit.
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        _testRom.WriteDefinitions("other.json", romMemModel: "68HC16Y5", id: "TEST0002");
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        await OpenTimingAsync();
        await _session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));

        await _session.RunAsync(new RomCommand("rom.copyFromCompare", Table: "Checksum Fix", Part: "cells", Indexes: [0]));

        Assert.Equal("The checksums are fixed when the ROM is saved. They aren't copied.", LastError?.Text);
    }

    [Fact]
    public async Task CopyingATable_FromA32BitRom_IntoA16BitOne_AndSaving_ChangesOnlyThatTable()
    {
        // The 32-bit ROM compared with has its checksums fixed the 32-bit way; none of that
        // must reach the 16-bit ROM being saved.
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        _testRom.WriteDefinitions("other.json", romMemModel: "SH7058", id: "TEST0002");
        byte[] other = TestRom.BytesWithId("TEST0002");
        other[0x100] = 22;
        SubaruChecksum.Fix(other, TestRom.ChecksumTable);
        _testRom.Write("other.bin", other);
        await OpenTimingAsync();
        await _session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Timing"));
        Assert.Null(LastError);
        await _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("tuned.bin"), RomNumber: 1));

        Assert.Null(LastError);
        byte[] saved = File.ReadAllBytes(RomPath("tuned.bin"));
        byte[] original = TestRom.Bytes();
        List<int> differences = Enumerable.Range(0, saved.Length).Where(i => saved[i] != original[i]).ToList();
        Assert.Equal([0x100], differences);
        Assert.Equal(SixteenBitChecksumText, LastState.Rom!.Checksums);
    }

    [Fact]
    public async Task Open_ARomRaiderTableWithAProblem_IsCountedInTheStatus_AndTheLogSaysWhich()
    {
        // The only definition is a made-up RomRaider file where every table has trouble.
        File.Delete(Path.Combine(_testRom.DefinitionFolder, "sample.json"));
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "made.xml"), """
            <roms>
              <rom>
                <romid><xmlid>TEST0001</xmlid><internalidaddress>10</internalidaddress><internalidstring>TEST0001</internalidstring></romid>
                <table type="2D" name="Made Odd Size" storageaddress="0" sizey="two" />
                <table type="2D" name="Made Swapped" storageaddress="20" sizey="2" swapxy="true" />
              </rom>
            </roms>
            """);
        var log = new LogLines();
        var session = new RomSession(() => _testRom.DefinitionFolder, [new Definitions.Json.JsonDefinitionFormat(), new Definitions.RomRaider.RomRaiderDefinitionFormat()], _dialogs, log);
        session.Send += _sent.Add;

        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        // Every table is left out, but the ROM still opens.
        Assert.Null(LastError);
        Assert.Empty(LastState.Tables);
        Assert.Contains(", 0 tables.", LastState.Status);
        Assert.Contains(" 2 tables in the definition couldn't be used", LastState.Status);
        Assert.Contains(log.Lines, line => line.Contains("Left out of test.bin: Made Odd Size: line 4 of made.xml: sizey=\"two\" isn't a whole number."));
        Assert.Contains(log.Lines, line => line.Contains("Left out of test.bin: Made Swapped: it has swapxy=\"true\", which RomTrace can't show yet."));
    }

    // ---- Save as JSON ----

    // The formats a session that saves as JSON reads: saving is for a definition that isn't
    // JSON already, so these tests use one in RomRaider's format.
    private static readonly IReadOnlyList<IRomDefinitionFormat> JsonAndRomRaider =
        [new Definitions.Json.JsonDefinitionFormat(), new Definitions.RomRaider.RomRaiderDefinitionFormat()];

    // A session that can save definitions as JSON, as the app's is.
    private RomSession SessionThatSavesJson(LogLines? log = null)
    {
        var session = new RomSession(() => _testRom.DefinitionFolder, JsonAndRomRaider, loggerFactory: log,
            writeDefinitionAsJson: new Definitions.Json.JsonDefinitionFormat().Write);
        session.Send += _sent.Add;
        return session;
    }

    // Puts a made-up RomRaider definition of the test ROM, as "sample.xml", in the JSON
    // sample's place. It has one table that opens, and any others given.
    private void WriteRomRaiderDefinition(string xmlId = "TEST0001", string moreTables = "")
    {
        File.Delete(Path.Combine(_testRom.DefinitionFolder, "sample.json"));
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "sample.xml"), $"""
            <roms>
              <rom>
                <romid>
                  <xmlid>{xmlId}</xmlid>
                  <internalidaddress>10</internalidaddress>
                  <internalidstring>TEST0001</internalidstring>
                </romid>
                <table type="2D" name="Made Value" category="Made" storagetype="uint8" storageaddress="0x4">
                  <scaling units="steps" expression="x" to_byte="x" format="0" />
                </table>
                {moreTables}
              </rom>
            </roms>
            """);
    }

    // A table whose size can't be read, so it can't be used.
    private const string TableThatCantBeUsed = """
        <table type="2D" name="Made Odd Size" storagetype="uint8" storageaddress="0x8" sizey="two" />
        """;

    [Fact]
    public async Task SaveDefinitionAsJson_WritesTheRomsIdDotJson_AndSaysWhere_AndHowToGoBack()
    {
        WriteRomRaiderDefinition();
        RomSession session = SessionThatSavesJson();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        string saved = Path.Combine(_testRom.DefinitionFolder, "TEST0001.json");
        Assert.Null(LastError);
        Assert.True(File.Exists(saved));
        Assert.Equal($"Saved the definition as {saved}. RomTrace uses it for this ROM from the next time it's opened. To go back to the original definition, delete TEST0001.json.",
            LastState.Status);
        Assert.Equal(["sample.xml", "TEST0001.json"], Directory.GetFiles(_testRom.DefinitionFolder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task SaveDefinitionAsJson_WithOneTableLeftOut_SaysSo()
    {
        WriteRomRaiderDefinition(moreTables: TableThatCantBeUsed);
        RomSession session = SessionThatSavesJson();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Null(LastError);
        Assert.EndsWith("delete TEST0001.json. 1 table couldn't be used, so it was left out (RomTrace's own log says which, and why).", LastState.Status);
    }

    [Fact]
    public async Task SaveDefinitionAsJson_LogsFileNames_NeverTheirFolders()
    {
        WriteRomRaiderDefinition(moreTables: TableThatCantBeUsed);
        var log = new LogLines();
        RomSession session = SessionThatSavesJson(log);
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        log.Lines.Clear();

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Contains(log.Lines, line => line.Contains("Saved the definition of TEST0001 from sample.xml (RomRaider) as TEST0001.json"));
        Assert.Contains(log.Lines, line => line.Contains("Left out of TEST0001.json: Made Odd Size: "));
        Assert.All(log.Lines, line => Assert.DoesNotContain(_testRom.Folder, line));
    }

    [Fact]
    public async Task SaveDefinitionAsJson_WhenTheDefinitionIsJsonAlready_SaysSo_AndWritesNothing()
    {
        RomSession session = SessionThatSavesJson();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Equal("Couldn't save the definition as JSON", LastError!.Title);
        Assert.Equal("This ROM's definition is already RomTrace JSON.", LastError.Text);
        Assert.Equal(["sample.json"], Directory.GetFiles(_testRom.DefinitionFolder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task SaveDefinitionAsJson_NeverReplacesAFileThatsThere()
    {
        WriteRomRaiderDefinition();
        string taken = Path.Combine(_testRom.DefinitionFolder, "TEST0001.json");
        RomSession session = SessionThatSavesJson();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        File.WriteAllText(taken, "the user's own");

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Null(LastError);
        Assert.Equal("There's already a TEST0001.json in the ECU definitions folder, so nothing was saved. Move or rename it first to save this one.", LastState.Status);
        Assert.Equal("the user's own", File.ReadAllText(taken));
        Assert.Equal(["sample.xml", "TEST0001.json"], Directory.GetFiles(_testRom.DefinitionFolder).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("TEST 0001")]
    [InlineData("../TEST0001")]
    [InlineData("TEST.0001")]
    [InlineData("NUL")]
    [InlineData("A1234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890")] // 101 characters
    public async Task SaveDefinitionAsJson_RefusesAnIdThatCantBeAFileName(string xmlId)
    {
        WriteRomRaiderDefinition(xmlId);
        RomSession session = SessionThatSavesJson();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Equal("Couldn't save the definition as JSON", LastError!.Title);
        Assert.Contains($"The ROM's ID \"{xmlId}\" can't be used as a file name", LastError.Text);
        Assert.Equal(["sample.xml"], Directory.GetFiles(_testRom.DefinitionFolder).Select(Path.GetFileName));
        Assert.Empty(Directory.GetFiles(_testRom.Folder, "*.json"));
    }

    [Fact]
    public async Task SaveDefinitionAsJson_TakesAnIdOf100Characters()
    {
        string xmlId = new('A', 100);
        WriteRomRaiderDefinition(xmlId);
        RomSession session = SessionThatSavesJson();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Null(LastError);
        Assert.True(File.Exists(Path.Combine(_testRom.DefinitionFolder, xmlId + ".json")));
    }

    [Fact]
    public async Task SaveDefinitionAsJson_WithNoRomOpen_SaysSo()
    {
        RomSession session = SessionThatSavesJson();

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Equal("Open a ROM first.", LastError!.Text);
        Assert.Equal(["sample.json"], Directory.GetFiles(_testRom.DefinitionFolder).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SaveDefinitionAsJson_RefusesAnEmptyId(string xmlId)
    {
        WriteRomRaiderDefinition(xmlId);
        RomSession session = SessionThatSavesJson();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Equal("Couldn't save the definition as JSON", LastError!.Title);
        Assert.Equal(["sample.xml"], Directory.GetFiles(_testRom.DefinitionFolder).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveDefinitionAsJson_WithNoDefinitionsFolder_SaysSo_AndWritesNothing(bool folderNotSet)
    {
        WriteRomRaiderDefinition();
        string folder = _testRom.DefinitionFolder;
        var log = new LogLines();
        var session = new RomSession(() => folder, JsonAndRomRaider, loggerFactory: log,
            writeDefinitionAsJson: new Definitions.Json.JsonDefinitionFormat().Write);
        session.Send += _sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        // The folder goes away, or is cleared in the settings, after the ROM was opened.
        folder = folderNotSet ? "" : Path.Combine(_testRom.Folder, "gone");
        log.Lines.Clear();

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Equal("Couldn't save the definition as JSON", LastError!.Title);
        Assert.Equal($"The ECU definitions folder \"{folder}\" isn't there. Pick it in Settings.", LastError.Text);
        Assert.Equal("Couldn't save the definition as JSON.", LastState.Status);
        // The page names the folder, but the log never holds a full path.
        Assert.Contains(log.Lines, line => line.Contains("the ECU definitions folder isn't there"));
        Assert.All(log.Lines, line => Assert.DoesNotContain(_testRom.Folder, line));
        Assert.Equal(["sample.xml"], Directory.GetFiles(_testRom.DefinitionFolder).Select(Path.GetFileName));
        Assert.False(Directory.Exists(Path.Combine(_testRom.Folder, "gone")));
    }

    [Fact]
    public async Task SaveDefinitionAsJson_WithoutAWriter_SaysSo()
    {
        WriteRomRaiderDefinition();
        var session = new RomSession(() => _testRom.DefinitionFolder, JsonAndRomRaider);
        session.Send += _sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Equal("This RomTrace can't save definitions as JSON.", LastError!.Text);
        Assert.Equal(["sample.xml"], Directory.GetFiles(_testRom.DefinitionFolder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task SaveDefinitionAsJson_ANameThatDiffersOnlyInCapitals_NeverChangesTheUsersFile()
    {
        WriteRomRaiderDefinition();
        RomSession session = SessionThatSavesJson();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        string theirs = Path.Combine(_testRom.DefinitionFolder, "test0001.json");
        File.WriteAllText(theirs, "the user's own");

        await session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Null(LastError);
        Assert.Equal("the user's own", File.ReadAllText(theirs));
        // On Windows and macOS it's the same file, so nothing is saved; on Linux it's another.
        bool sameFile = Directory.GetFiles(_testRom.DefinitionFolder, "*.json").Length == 1;
        Assert.StartsWith(sameFile ? "There's already a TEST0001.json" : "Saved the definition as", LastState.Status);
    }

    // Whether the sessions made by SessionThatCanIgnoreLimits ignore the definition's limits,
    // as the setting would say. A test changes it as the user would in Settings.
    private bool _ignoreLimits;

    // Gives Sample Timing a max of 30 degrees (its cells are 0 to 25).
    private void GiveTimingAMaxOf30() =>
        ReplaceInSample("\"units\": \"degrees\", \"expression\": \"(x*.5)-10\"", "\"units\": \"degrees\", \"expression\": \"(x*.5)-10\", \"min\": 0, \"max\": 30");

    private RomSession SessionThatCanIgnoreLimits(LogLines? log = null)
    {
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, _dialogs, log,
            ignoreDefinitionLimits: () => _ignoreLimits);
        session.Send += _sent.Add;
        return session;
    }

    [Fact]
    public async Task IgnoringLimits_SetPastTheMax_StoresIt_AndTheStatusSaysSo()
    {
        GiveTimingAMaxOf30();
        _ignoreLimits = true;
        RomSession session = SessionThatCanIgnoreLimits();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));

        await session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "40", RomNumber: 1));

        Assert.Null(LastError);
        Assert.Equal("40.0", LastTable.Cells[0]);
        Assert.Equal("Changed 1 value. 1 value is past the definition's min or max.", LastState.Status);

        await session.RunAsync(new RomCommand("rom.add", Table: "Sample Timing", Part: "cells", Indexes: [0, 1, 2], Amount: 1, RomNumber: 1));
        Assert.Equal("Changed 3 values. 1 value is past the definition's min or max.", LastState.Status);

        await session.RunAsync(new RomCommand("rom.add", Table: "Sample Timing", Part: "cells", Indexes: [0, 1], Amount: 30, RomNumber: 1));
        Assert.Equal("Changed 2 values. 2 values are past the definition's min or max.", LastState.Status);
    }

    [Fact]
    public async Task WithoutTheSetting_TheLimitsAreKeptTo()
    {
        GiveTimingAMaxOf30();
        await OpenTimingAsync();

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "40", RomNumber: 1));

        Assert.Equal("30.0", LastTable.Cells[0]);
        Assert.Equal("Changed 1 value. 1 went as far as the ROM can store or the definition allows, and no further.", LastState.Status);
        Assert.False(LastState.Rom!.LimitsIgnored);
        Assert.DoesNotContain("being ignored", LastState.Status);
    }

    [Fact]
    public async Task WithTheSettingOff_TheLimitsAreKeptTo()
    {
        GiveTimingAMaxOf30();
        RomSession session = SessionThatCanIgnoreLimits();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));

        await session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "40", RomNumber: 1));

        Assert.Equal("30.0", LastTable.Cells[0]);
    }

    [Fact]
    public async Task IgnoringLimits_UndoRedoAndSave_KeepTheValuePastTheMax()
    {
        GiveTimingAMaxOf30();
        _ignoreLimits = true;
        RomSession session = SessionThatCanIgnoreLimits();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        await session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "40", RomNumber: 1));

        await session.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal("0.0", LastTable.Cells[0]);
        await session.RunAsync(new RomCommand("rom.redo"));
        Assert.Equal("40.0", LastTable.Cells[0]);

        await session.RunAsync(new RomCommand("rom.saveAs", File: RomPath("past.bin"), RomNumber: 1));
        Assert.Null(LastError);
        Assert.False(LastState.Rom!.Unsaved);

        // The saved file holds the value, whatever the setting is when it's opened again.
        _ignoreLimits = false;
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("past.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("40.0", LastTable.Cells[0]);
    }

    [Fact]
    public async Task TurningTheSettingOff_LeavesValuesPastTheMaxWhereTheyAre()
    {
        GiveTimingAMaxOf30();
        _ignoreLimits = true;
        RomSession session = SessionThatCanIgnoreLimits();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        await session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "40", RomNumber: 1));

        _ignoreLimits = false;
        await session.SettingsChangedAsync();
        Assert.Equal("40.0", LastTable.Cells[0]);

        // A new edit of that cell can't go further out.
        await session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "45", RomNumber: 1));
        Assert.True(double.Parse(LastTable.Cells[0], System.Globalization.CultureInfo.InvariantCulture) <= 40.0);
    }

    [Fact]
    public async Task Open_SaysWhenTheLimitsAreBeingIgnored_InTheDetailsTheStatusAndTheLog()
    {
        var log = new LogLines();
        RomSession session = SessionThatCanIgnoreLimits(log);

        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        Assert.False(LastState.Rom!.LimitsIgnored);
        Assert.DoesNotContain("being ignored", LastState.Status);
        Assert.DoesNotContain(log.Lines, line => line.Contains("min and max"));

        _ignoreLimits = true;
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        Assert.True(LastState.Rom!.LimitsIgnored);
        Assert.Contains(" Its definition is sample.json (RomTrace JSON). The definition's min and max are being ignored (Settings).", LastState.Status);
        Assert.Contains(log.Lines, line => line.Contains("The definition's min and max are ignored for this ROM"));
        // The ROM's file name is kept out of that line.
        Assert.DoesNotContain(log.Lines, line => line.Contains("min and max") && line.Contains("test.bin"));
    }

    [Fact]
    public async Task IgnoringLimits_AValueTooBigToStore_SaysOnlyWhatTheRomCanStore()
    {
        GiveTimingAMaxOf30();
        _ignoreLimits = true;
        RomSession session = SessionThatCanIgnoreLimits();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));

        // One byte holds at most 255, shown as 117.5: the definition's max of 30 isn't what stopped it.
        await session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "1000", RomNumber: 1));

        Assert.Equal("117.5", LastTable.Cells[0]);
        Assert.Equal("Changed 1 value. 1 went as far as the ROM can store, and no further. 1 value is past the definition's min or max.",
            LastState.Status);
    }

    [Fact]
    public async Task SettingsChanged_SendsTheStateAgain_WithTheSettingAsItIsNow()
    {
        GiveTimingAMaxOf30();
        var log = new LogLines();
        RomSession session = SessionThatCanIgnoreLimits(log);
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.False(LastState.Rom!.LimitsIgnored);

        _ignoreLimits = true;
        int statesBefore = _sent.OfType<RomStateMessage>().Count();
        await session.SettingsChangedAsync();

        Assert.Equal(statesBefore + 1, _sent.OfType<RomStateMessage>().Count());
        Assert.True(LastState.Rom!.LimitsIgnored);
        Assert.Equal("The definition's min and max are now ignored (Settings).", LastState.Status);
        Assert.Contains(log.Lines, line => line.Contains("now ignored"));

        // An edit goes by it straight away, with the ROM still open.
        await session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0], Value: "40", RomNumber: 1));
        Assert.Equal("40.0", LastTable.Cells[0]);

        _ignoreLimits = false;
        await session.SettingsChangedAsync();
        Assert.False(LastState.Rom!.LimitsIgnored);
        Assert.Equal("The definition's min and max are kept to again.", LastState.Status);
        Assert.Contains(log.Lines, line => line.Contains("kept to again"));

        // Saving the settings again without changing this doesn't log it again, or change the status.
        await session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [1], Value: "5", RomNumber: 1));
        string statusBefore = LastState.Status;
        int linesBefore = log.Lines.Count;
        await session.SettingsChangedAsync();
        Assert.Equal(linesBefore, log.Lines.Count);
        Assert.Equal(statusBefore, LastState.Status);
    }

    [Fact]
    public async Task SettingsChanged_WithNoRomOpen_StillSendsTheState()
    {
        RomSession session = SessionThatCanIgnoreLimits();

        await session.SettingsChangedAsync();

        Assert.Null(LastState.Rom);
        Assert.Null(LastError);
    }

    [Fact]
    public async Task SettingsChanged_WhenReadingTheSettingFails_WritesToTheLogAndDoesNotThrow()
    {
        var log = new LogLines();
        bool failNow = false;
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, _dialogs, log,
            ignoreDefinitionLimits: () => failNow ? throw new InvalidOperationException("settings gone") : false);
        session.Send += _sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

        failNow = true;
        await session.SettingsChangedAsync();

        Assert.Contains(log.Lines, line => line.Contains("Couldn't follow the changed settings"));
        // The gate was let go: the next command still runs.
        failNow = false;
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Null(LastError);
    }

    [Fact]
    public async Task IgnoringLimits_ACopyFromTheCompareRom_SaysWhatItSaidBefore()
    {
        // The other ROM's first cell is 1.0, past this max of 0.5.
        ReplaceInSample("\"units\": \"degrees\", \"expression\": \"(x*.5)-10\"", "\"units\": \"degrees\", \"expression\": \"(x*.5)-10\", \"max\": 0.5");
        _ignoreLimits = true;
        byte[] other = TestRom.Bytes();
        other[0x100] = 22;
        _testRom.Write("other.bin", other);
        RomSession session = SessionThatCanIgnoreLimits();
        await session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        await session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));

        await session.RunAsync(new RomCommand("rom.copyFromCompare", Table: "Sample Timing", Part: "cells", Indexes: [0, 1]));

        Assert.Null(LastError);
        Assert.Equal("From other.bin: Changed 1 value.", LastState.Status);
        Assert.Equal("1.0", LastTable.Cells[0]);
    }
}
