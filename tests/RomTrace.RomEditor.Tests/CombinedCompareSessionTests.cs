namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Comparing combined tables on the ROM tab, with another ROM opened to compare with.
/// </summary>
/// <remarks>
/// "Sample Total" is Sample Timing + Sample Advance × IAM: totals of 1, 6.5, 12 and 18, 23.5,
/// 29. "Plus" is Sample Timing + Sample Scalar (3.25), or Sample Row read at a gear on a ROM
/// without Sample Scalar.
/// </remarks>
public sealed class CombinedCompareSessionTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public CombinedCompareSessionTests()
    {
        _testRom.Write("test.bin");
        string recipesPath = Path.Combine(_testRom.Folder, Recipes.FileName);
        File.WriteAllText(recipesPath, """
            { "stacks": [
              { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] },
              { "name": "Plus", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Scalar", "Sample Row"], "way": "add" } ] }
            ] }
            """);
        _session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: recipesPath);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private RomErrorMessage? LastError => _sent.OfType<RomErrorMessage>().LastOrDefault();

    private RomTableInfo InTheList(string name) => LastState.Tables.Single(t => t.Name == name);

    private async Task OpenAsync(string table)
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: table));
    }

    private async Task CompareWithAsync(byte[] bytes)
    {
        _testRom.Write("other.bin", bytes);
        await _session.RunAsync(new RomCommand("rom.openCompare", File: Path.Combine(_testRom.Folder, "other.bin")));
    }

    // A ROM to compare with, TEST0002, which has only Sample Timing and Sample Row: no Sample
    // Advance and no Sample Scalar.
    private async Task CompareWithOneWithFewerTablesAsync()
    {
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "other.json"), """
            { "formatVersion": 1, "roms": [ {
              "base": "TESTMID",
              "romId": { "xmlId": "TEST0002", "internalIdAddress": "10", "internalIdString": "TEST0002" },
              "tables": [
                { "name": "Sample Timing", "storageAddress": "100",
                  "tables": [ { "type": "X Axis", "storageAddress": "0xE0" }, { "type": "Y Axis", "storageAddress": "f0" } ] },
                { "name": "Sample Row", "storageAddress": "1C0", "tables": [ { "type": "X Axis", "storageAddress": "1C8" } ] }
              ] } ] }
            """);
        await CompareWithAsync(TestRom.BytesWithId("TEST0002"));
    }

    [Fact]
    public async Task WithNothingToCompareWith_ACombinedTableIsntCompared()
    {
        await OpenAsync("Sample Total");

        Assert.Null(InTheList("Sample Total").Compare);
        Assert.Null(InTheList("Sample Total").CompareProblem);
        Assert.Null(LastTable.Compare);
        Assert.Null(LastTable.CompareProblem);
    }

    [Fact]
    public async Task ComparedWithTheSameRom_ItsTheSame_AndTheirTableIsSent()
    {
        await OpenAsync("Sample Total");

        await CompareWithAsync(TestRom.Bytes());

        Assert.Null(LastError);
        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Null(InTheList("Sample Total").CompareProblem);
        Assert.Equal("Sample Total", LastTable.Name);
        CompareTableInfo compare = LastTable.Compare!;
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "23.5", "29.0"], compare.Cells);
        Assert.Empty(compare.Different);
        Assert.Null(compare.CombinedFrom);
        Assert.Null(LastTable.CompareProblem);
    }

    [Fact]
    public async Task ComparedWithAChangedAdvance_ItDiffers()
    {
        await OpenAsync("Sample Total");
        byte[] bytes = TestRom.Bytes();
        bytes[0x2D3] = 20; // Sample Advance's last cell: 4 to 5 degrees

        await CompareWithAsync(bytes);

        Assert.Equal("differs", InTheList("Sample Total").Compare);
        Assert.Equal([new DifferentValue("cells", 4, "24.0"), new DifferentValue("cells", 5, "30.0")], LastTable.Compare!.Different);
    }

    [Fact]
    public async Task TypingTheIam_WorksOutBothAtIt()
    {
        await OpenAsync("Sample Total");
        byte[] bytes = TestRom.Bytes();
        bytes[0x2D3] = 20;
        await CompareWithAsync(bytes);

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 0));

        // With none of the advance, only the bases are left, and they're the same.
        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Equal("25.0", LastTable.Compare!.Cells[5]);
        Assert.Empty(LastTable.Compare.Different);
    }

    [Fact]
    public async Task ACombinedTableTheOtherRomCantWorkOut_IsMissing_WithWhy()
    {
        await OpenAsync("Sample Total");

        await CompareWithOneWithFewerTablesAsync();

        Assert.Null(LastError);
        Assert.Equal("missing", InTheList("Sample Total").Compare);
        Assert.Equal("other.bin can't work this out. It hasn't got Sample Advance.", InTheList("Sample Total").CompareProblem);
        Assert.Null(LastTable.Compare);
        Assert.Equal("other.bin can't work this out. It hasn't got Sample Advance.", LastTable.CompareProblem);
    }

    [Fact]
    public async Task ABoxOnlyTheOtherRomNeeds_IsShown_AndCanBeTypedInto()
    {
        await OpenAsync("Plus");
        await CompareWithOneWithFewerTablesAsync();

        // Here Plus adds Sample Scalar; there, Sample Row, read at a gear typed in.
        Assert.Equal([new TypedValueInfo("axis:name:Gear:gear", "Gear", "gear", "Gear", 1, null, null)], LastTable.TypedValues);
        Assert.Null(LastTable.ShownAt);
        Assert.Equal("Sample Timing and Sample Row", LastTable.Compare!.CombinedFrom);
        Assert.Equal(["1.0", "6.0", "11.0", "16.0", "21.0", "26.0"], LastTable.Compare.Cells);

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "axis:name:Gear:gear", Amount: 3));

        Assert.Null(LastError);
        Assert.Equal(["3.0", "8.0", "13.0", "18.0", "23.0", "28.0"], LastTable.Compare!.Cells);
        Assert.Equal(3, LastTable.TypedValues!.Single().Value);
    }

    [Fact]
    public async Task ABoxOnlyTheOtherRomNeeds_SaysWhenItsPastTheEndOfItsAxis()
    {
        await OpenAsync("Plus");
        await CompareWithOneWithFewerTablesAsync();

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "axis:name:Gear:gear", Amount: 5));

        Assert.Equal("Combined tables are worked out with Gear 5 gear. That's past the end of Sample Row's Gear axis (1 to 3), so the value at its end is used.",
            LastState.Status);
    }

    [Fact]
    public async Task ABoxBothRomsNeed_SaysWhenItsPastTheEndOfOnlyTheOtherRomsAxis()
    {
        File.WriteAllText(Path.Combine(_testRom.Folder, Recipes.FileName), """
            { "formatVersion": 2, "stacks": [
              { "name": "By Gear", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] }
            ] }
            """);
        await OpenAsync("By Gear");
        byte[] bytes = TestRom.Bytes();
        bytes[0x1CA] = 25; // the other ROM's last gear: 3 to 2.5
        await CompareWithAsync(bytes);

        // Gear 3 is this ROM's last, but past the other ROM's.
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "axis:name:Gear:gear", Amount: 3));

        Assert.Null(LastError);
        Assert.Equal("Combined tables are worked out with Gear 3 gear. That's past the end of Sample Row's Gear axis (1 to 2.5), so the value at its end is used.",
            LastState.Status);
    }

    [Fact]
    public async Task ABoxOnlyTheOtherRomNeeds_IsRefused_OnceItsClosed()
    {
        await OpenAsync("Plus");
        await CompareWithOneWithFewerTablesAsync();
        await _session.RunAsync(new RomCommand("rom.closeCompare"));

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "axis:name:Gear:gear", Amount: 3));

        Assert.Equal("None of this ROM's combined tables has a value called \"axis:name:Gear:gear\".", LastError?.Text);
    }

    [Theory]
    [InlineData("68HC16Y5", "SH7058", 8)]
    [InlineData("SH7058", "68HC16Y5", 0.5)]
    public async Task A16BitRomAndA32BitRom_AreWorkedOutAtTheSameShareOfTheIam(
        string myMemModel, string theirMemModel, double typedHere)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: myMemModel);
        _testRom.WriteDefinitions("other.json", romMemModel: theirMemModel, id: "TEST0002");
        await OpenAsync("Sample Total");
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: typedHere));
        byte[] theirs = TestRom.BytesWithId("TEST0002");

        await CompareWithAsync(theirs);

        // Half the advance on both: 8 of 16 is the same share as 0.5 of 1.
        Assert.Null(LastError);
        Assert.Equal(typedHere, LastTable.TypedValues!.Single(v => v.Key == TypedValueKeys.Iam).Value);
        Assert.NotEqual(LastState.Rom!.EcuKind, LastState.Compare!.EcuKind);
        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Equal(["0.5", "5.8", "11.0", "16.5", "21.8", "27.0"], LastTable.Compare!.Cells);
        Assert.Empty(LastTable.Compare.Different);

        // Typing it again on this ROM's scale, after a change in their advance, shows it.
        theirs[0x2D3] = 20;
        await CompareWithAsync(theirs);
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: typedHere));
        Assert.Equal("differs", InTheList("Sample Total").Compare);
        Assert.Equal("27.5", LastTable.Compare!.Cells[5]); // 25 + 5 x 0.5, theirs, against 27.0 here
        Assert.Equal("27.0", LastTable.Cells[5]);
    }

    [Fact]
    public async Task A16BitRomCompared_ShowsTheirScaleOnlyOnTheirOwnRom_NotInTheirCells()
    {
        // The IAM of 16 on a 16-bit ROM is all of the advance, the same as 1 on a 32-bit one.
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        _testRom.WriteDefinitions("other.json", romMemModel: "SH7058", id: "TEST0002");
        await OpenAsync("Sample Total");
        await CompareWithAsync(TestRom.BytesWithId("TEST0002"));

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 16));

        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "23.5", "29.0"], LastTable.Compare!.Cells);
        Assert.Equal(16, LastTable.TypedValues!.Single(v => v.Key == TypedValueKeys.Iam).Value);
    }

    [Fact]
    public async Task ARecipeAddedWhileComparing_IsComparedAtOnce()
    {
        await OpenAsync("Sample Total");
        await CompareWithAsync(TestRom.Bytes());
        File.WriteAllText(Path.Combine(_testRom.Folder, Recipes.FileName), """
            { "formatVersion": 2, "stacks": [
              { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] },
              { "name": "More", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Scalar"], "way": "add" } ] }
            ] }
            """);

        await _session.ReadRecipesAgainAsync();

        Assert.Null(LastError);
        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Equal("same", InTheList("More").Compare);
    }

    [Fact]
    public async Task ARecipeChangedWhileComparing_IsWorkedOutAgainForTheOtherRom()
    {
        await OpenAsync("Sample Total");
        await CompareWithOneWithFewerTablesAsync();
        Assert.Equal("missing", InTheList("Sample Total").Compare);

        // Now it needs only tables the other ROM has.
        File.WriteAllText(Path.Combine(_testRom.Folder, Recipes.FileName), """
            { "formatVersion": 2, "stacks": [
              { "name": "Sample Total", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] }
            ] }
            """);
        await _session.ReadRecipesAgainAsync();

        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Null(InTheList("Sample Total").CompareProblem);

        // And back to one it can't.
        File.WriteAllText(Path.Combine(_testRom.Folder, Recipes.FileName), """
            { "formatVersion": 2, "stacks": [
              { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] }
            ] }
            """);
        await _session.ReadRecipesAgainAsync();

        Assert.Equal("missing", InTheList("Sample Total").Compare);
        Assert.NotNull(InTheList("Sample Total").CompareProblem);
    }

    [Fact]
    public async Task ARecipeTakenOutWhileComparing_LeavesNothingOfItsComparison()
    {
        await OpenAsync("Plus");
        await CompareWithAsync(TestRom.Bytes());
        File.WriteAllText(Path.Combine(_testRom.Folder, Recipes.FileName), """{ "formatVersion": 2, "stacks": [] }""");

        await _session.ReadRecipesAgainAsync();

        Assert.DoesNotContain(LastState.Tables, t => t.Name == "Plus");
        Assert.DoesNotContain(LastState.Tables, t => t.Compare is not null && t.Combined);
        Assert.NotNull(LastState.Compare);
    }

    [Fact]
    public async Task ClosingTheCompare_TakesTheMarksOffCombinedTables()
    {
        await OpenAsync("Sample Total");
        byte[] bytes = TestRom.Bytes();
        bytes[0x2D3] = 20;
        await CompareWithAsync(bytes);
        Assert.Equal("differs", InTheList("Sample Total").Compare);

        await _session.RunAsync(new RomCommand("rom.closeCompare"));

        Assert.Null(LastState.Compare);
        Assert.All(LastState.Tables, t => Assert.Null(t.Compare));
        Assert.All(LastState.Tables, t => Assert.Null(t.CompareProblem));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        Assert.Null(LastTable.Compare);
        Assert.Null(LastTable.CompareProblem);
    }

    [Fact]
    public async Task ReadingRecipesAgain_AfterTheCompareIsClosed_Works()
    {
        await OpenAsync("Sample Total");
        await CompareWithAsync(TestRom.Bytes());
        await _session.RunAsync(new RomCommand("rom.closeCompare"));

        await _session.ReadRecipesAgainAsync();

        Assert.Null(LastError);
        Assert.Null(InTheList("Sample Total").Compare);
    }

    [Fact]
    public async Task ComparingWithAnotherRomInstead_ReplacesTheEarlierOnesCombinedTables()
    {
        await OpenAsync("Sample Total");
        await CompareWithOneWithFewerTablesAsync();
        Assert.Equal("missing", InTheList("Sample Total").Compare);

        await CompareWithAsync(TestRom.Bytes());

        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Null(InTheList("Sample Total").CompareProblem);
        Assert.Null(LastTable.CompareProblem);
    }

    [Fact]
    public async Task ClosingTheCompare_RemovesTheirOwnBox_AndOpeningThisRomAgainDoesntBringItBack()
    {
        await OpenAsync("Plus");
        await CompareWithOneWithFewerTablesAsync();
        Assert.Single(LastTable.TypedValues!);

        await _session.RunAsync(new RomCommand("rom.closeCompare"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Plus"));

        Assert.Empty(LastTable.TypedValues ?? []);
    }

    [Fact]
    public async Task ACombinedTableThisRomCantWorkOut_IsntCompared()
    {
        // A recipe whose part this ROM hasn't got, so it's listed but can't be worked out.
        string recipesPath = Path.Combine(_testRom.Folder, "other-stacks.json");
        File.WriteAllText(recipesPath, """
            { "stacks": [ { "name": "Nope Total", "base": ["Sample Timing"], "parts": [ { "tables": ["Nope"], "way": "add" } ] } ] }
            """);
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: recipesPath);
        var sent = new List<RomMessage>();
        session.Send += sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        _testRom.Write("other.bin");
        await session.RunAsync(new RomCommand("rom.openCompare", File: Path.Combine(_testRom.Folder, "other.bin")));

        RomTableInfo nope = sent.OfType<RomStateMessage>().Last().Tables.Single(t => t.Name == "Nope Total");
        Assert.NotNull(nope.Unavailable);
        Assert.Null(nope.Compare);
        Assert.Null(nope.CompareProblem);
    }
}
