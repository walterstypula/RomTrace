namespace RomTrace.RomEditor.Tests;

/// <summary>
/// What the ROM tab gets for combined tables: the boxes above the grid, the "Shown at" line, how
/// each cell is made, the i text, the faded entries in the list, and the changed marks.
/// </summary>
/// <remarks>
/// Sample Timing is 0, 5, 10 and 15, 20, 25. Sample Advance gives 1, 1.5, 2 and 3, 3.5, 4 at
/// those cells. Sample Row adds 1, 2 and 3 in gears 1, 2 and 3, and Sample Scalar is 3.25.
/// </remarks>
public sealed class CombinedTableShowingTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly string _recipesPath;
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    private const string RecipesJson = """
        {
          "formatVersion": 2,
          "stacks": [
            { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] },
            { "name": "By Gear", "base": ["Sample Timing"], "parts": [
              { "tables": ["Sample Advance"], "way": "addTimes", "times": "IAM" },
              { "tables": ["Sample Row"], "way": "add" } ] },
            { "name": "Sample Plus", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] },
            { "name": "Sample Percent", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Scalar"], "way": "percent" } ] },
            { "name": "Sample Times", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "multiply" } ] },
            { "name": "Missing Part", "base": ["Sample Timing"], "parts": [ { "tables": ["Nope"], "way": "add" } ] },
            { "name": "No Base", "base": ["Nope"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] },
            { "name": "Sample Limit", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] }
          ]
        }
        """;

    public CombinedTableShowingTests()
    {
        _testRom.Write("test.bin");
        _recipesPath = Path.Combine(_testRom.Folder, Recipes.FileName);
        File.WriteAllText(_recipesPath, RecipesJson);
        _session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: _recipesPath);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private RomErrorMessage? LastError => _sent.OfType<RomErrorMessage>().LastOrDefault();

    private Task OpenRomAsync() => _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

    private async Task OpenAsync(string table, string? memModel = null)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: memModel);
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: table));
    }

    private async Task UseRecipesAsync(params string[] recipes)
    {
        await _testRom.UseRecipesAsync(_session, recipes);
        Assert.Null(LastError);
    }

    private Task RemoveAsync(string table) => _session.RunAsync(new RomCommand("rom.removeCombined", Table: table));

    private Task SetTypedValueAsync(string key, double amount) =>
        _session.RunAsync(new RomCommand("rom.setTypedValue", Key: key, Amount: amount));

    [Fact]
    public async Task TheIamBox_OnA16BitEcu_GoesFrom0To16()
    {
        await OpenAsync("Sample Total", "68HC16Y5");

        Assert.Equal([new TypedValueInfo("value:IAM", "IAM", "", "IAM", 16, 0, 16)], LastTable.TypedValues);
        Assert.Equal("Shown at IAM 16.", LastTable.ShownAt);
    }

    [Fact]
    public async Task TheIamBox_OnA32BitEcu_GoesFrom0To1()
    {
        await OpenAsync("Sample Total", "SH7058");

        Assert.Equal([new TypedValueInfo("value:IAM", "IAM", "", "IAM", 1, 0, 1)], LastTable.TypedValues);
        Assert.Equal("Shown at IAM 1.", LastTable.ShownAt);
    }

    [Fact]
    public async Task TheIamBox_WhenTheKindIsntKnown_SaysItsAShare()
    {
        await OpenAsync("Sample Total");

        Assert.Equal([new TypedValueInfo("value:IAM", "IAM", "", "IAM, as a share of the advance: 1 is all of it", 1, 0, 1)], LastTable.TypedValues);
        Assert.Equal("Shown at IAM 1. RomTrace can't tell from the definition whether this is a 16-bit or 32-bit ECU, so the IAM is a share of the advance: 1 is all of it.",
            LastTable.ShownAt);
    }

    [Fact]
    public async Task ACombinedTableWithNothingTypedIn_HasNoBoxes_AndNoShownAtLine()
    {
        await OpenAsync("Sample Plus");

        Assert.Empty(LastTable.TypedValues!);
        Assert.Null(LastTable.ShownAt);
    }

    [Fact]
    public async Task ATableWithAnIamAndATypedAxis_HasBothBoxes_InTheOrderOfItsParts()
    {
        await OpenAsync("By Gear", "68HC16Y5");

        Assert.Equal(
        [
            new TypedValueInfo("value:IAM", "IAM", "", "IAM", 16, 0, 16),
            new TypedValueInfo("axis:name:Gear:gear", "Gear", "gear", "Gear", 1, null, null),
        ], LastTable.TypedValues);
        Assert.Equal("Shown at IAM 16 and Gear 1 gear.", LastTable.ShownAt);
    }

    [Fact]
    public async Task ShownAt_SaysAPartIsFlatAlongItsTypedAxis_UntilACellOfItIsChanged()
    {
        await OpenAsync("By Gear", "68HC16Y5");
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Row", Part: "cells", Indexes: [0, 1, 2], Value: "0"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "By Gear"));
        Assert.Equal("Shown at IAM 16 and Gear 1 gear. Sample Row is 0 at every Gear, so changing that makes no difference to it.",
            LastTable.ShownAt);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Row", Part: "cells", Indexes: [2], Value: "4"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "By Gear"));

        Assert.Null(LastError);
        Assert.Equal("Shown at IAM 16 and Gear 1 gear.", LastTable.ShownAt);
    }

    [Fact]
    public async Task TheBreakdown_SaysEachPartsShare_WithItsOwnTablesFormat()
    {
        await OpenAsync("Sample Total", "SH7058");

        Assert.Equal("Sample Timing 5.0\n+ Sample Advance 1.50 × IAM 1\n= 6.5", LastTable.Breakdown![1]);
        Assert.Equal(6, LastTable.Breakdown.Count);
    }

    [Fact]
    public async Task TheBreakdown_OnA16BitEcu_ShowsTheIamOnItsScale()
    {
        await OpenAsync("Sample Total", "68HC16Y5");
        Assert.Equal("Sample Timing 5.0\n+ Sample Advance 1.50 × IAM 16\n= 6.5", LastTable.Breakdown![1]);

        await SetTypedValueAsync(TypedValueKeys.Iam, 8);

        Assert.Equal("Sample Timing 5.0\n+ Sample Advance 1.50 × IAM 8\n= 5.8", LastTable.Breakdown![1]);
    }

    [Fact]
    public async Task TheBreakdown_ForEachWay()
    {
        await OpenAsync("Sample Plus");
        Assert.Equal("Sample Timing 5.0\n+ Sample Advance 1.50\n= 6.5", LastTable.Breakdown![1]);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Times"));
        Assert.Equal("Sample Timing 5.0\n× Sample Advance 1.50\n= 7.5", LastTable.Breakdown![1]);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Percent"));
        Assert.Equal("Sample Timing 5.0\n× Sample Scalar +3.25%\n= 5.2", LastTable.Breakdown![1]);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "By Gear"));
        Assert.Equal("Sample Timing 5.0\n+ Sample Advance 1.50 × IAM 1\n+ Sample Row 1\n= 7.5", LastTable.Breakdown![1]);
    }

    [Fact]
    public async Task TheBreakdown_OfANegativePercentage_HasItsMinus()
    {
        await OpenAsync("Sample Percent");
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Scalar", Part: "cells", Indexes: [0], Value: "-1"));

        Assert.Equal("Sample Timing 10.0\n× Sample Scalar -1.00%\n= 9.9", LastTable.Breakdown![2]);
    }

    [Fact]
    public async Task TheDescription_SaysHowItsWorkedOut_AndTheValueOfEachBox()
    {
        await OpenAsync("By Gear", "68HC16Y5");

        Assert.Equal("Sample Timing + Sample Advance × IAM + Sample Row, worked out from left to right. Sample Row is read at Gear 1 gear. "
            + "IAM is 16. Changing a value changes Sample Timing.", LastTable.Description);
    }

    [Fact]
    public async Task TheDescription_WhenTheKindIsntKnown_SaysTheIamIsAShare()
    {
        await OpenAsync("Sample Total");

        Assert.Equal("Sample Timing + Sample Advance × IAM. IAM is 1, as a share of the advance: 1 is all of it. Changing a value changes Sample Timing.",
            LastTable.Description);
    }

    [Fact]
    public async Task TheTableMessage_HasItsRecipe_AndWhereItComesFrom()
    {
        await OpenAsync("Sample Percent");

        Assert.Equal("own", LastTable.RecipeKind);
        Assert.Equal("Sample Percent", LastTable.Recipe!.Name);
        Assert.Equal("percent", LastTable.Recipe.Parts.Single().Way);
        Assert.Null(LastTable.Recipe.Parts.Single().Times);
    }

    [Fact]
    public async Task ABuiltInRecipe_ChangedInTheFile_IsTheUsersCopy()
    {
        File.WriteAllText(_recipesPath, """
            { "stacks": [ { "name": "Total Timing Cruise", "base": ["Sample Timing"], "advance": ["Sample Advance"] } ] }
            """);

        await OpenRomAsync();

        Assert.Equal("changedBuiltIn", LastState.Tables.Single(t => t.Name == "Total Timing Cruise").RecipeKind);
    }

    [Fact]
    public async Task ATypedValuePastTheEndOfItsAxis_UsesTheEndsValue_AndSaysSo()
    {
        await OpenAsync("By Gear", "68HC16Y5");

        await SetTypedValueAsync("axis:name:Gear:gear", 5);

        Assert.Null(LastError);
        Assert.Equal("Combined tables are worked out with Gear 5 gear. That's past the end of Sample Row's Gear axis (1 to 3), so the value at its end is used.",
            LastState.Status);
        Assert.Equal(5, LastTable.TypedValues![1].Value);
        Assert.Equal("Sample Timing 5.0\n+ Sample Advance 1.50 × IAM 16\n+ Sample Row 3\n= 9.5", LastTable.Breakdown![1]);
    }

    [Fact]
    public async Task ATypedValue_StaysForEveryRomOpenedAfter()
    {
        _testRom.WriteDefinitions("other.json", romMemModel: null, id: "TEST0002");
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        await OpenAsync("By Gear");
        await SetTypedValueAsync("axis:name:Gear:gear", 2.5);

        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "other.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "By Gear"));

        Assert.Equal("other.bin", LastState.Rom!.File);
        Assert.Equal(2.5, LastTable.TypedValues![1].Value);
    }

    [Fact]
    public async Task TypingATotal_WithATypedAxisAwayFromItsStart_SetsTheBaseSoTheTotalReadsBackAsTyped()
    {
        // At gear 2.5, Sample Row adds 2.5 to every cell. Cell 1 is 5 + 1.5 + 2.5 = 9, so a
        // total of 12 needs a base of 8.
        await OpenAsync("By Gear");
        await SetTypedValueAsync("axis:name:Gear:gear", 2.5);
        Assert.Equal("9.0", LastTable.Cells[1]);

        await _session.RunAsync(new RomCommand("rom.set", Table: "By Gear", Part: "cells", Indexes: [1], Value: "12",
            CombinedNumber: LastTable.CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("Changed 1 value in Sample Timing, at IAM 1 and Gear 2.5 gear.", LastState.Status);
        Assert.Equal(12, LastTable.CellValues[1]);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("8.0", LastTable.Cells[1]);
    }

    [Fact]
    public async Task TypingATotal_ThroughAMultiplyPartOnATypedAxis_SetsTheBaseSoTheTotalReadsBackAsTyped()
    {
        // Sample Row as a factor: at gear 2.5 it multiplies by 2.5, so a total of 20 in cell 1
        // needs a base of 8.
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Gear Times", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "multiply" } ] } ] }
            """);
        await OpenAsync("Gear Times");
        Assert.Equal(1, LastTable.TypedValues!.Single().Value); // where it multiplies by 1
        await SetTypedValueAsync("axis:name:Gear:gear", 2.5);
        Assert.Equal("12.5", LastTable.Cells[1]);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Gear Times", Part: "cells", Indexes: [1], Value: "20",
            CombinedNumber: LastTable.CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("Changed 1 value in Sample Timing, at Gear 2.5 gear.", LastState.Status);
        Assert.Equal(20, LastTable.CellValues[1]);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("8.0", LastTable.Cells[1]);
    }

    [Fact]
    public async Task TheCombinedNumber_GoesUpWhenATypedValueChanges()
    {
        await OpenAsync("Sample Total");
        int before = LastTable.CombinedNumber!.Value;

        await SetTypedValueAsync(TypedValueKeys.Iam, 0.5);

        Assert.True(LastTable.CombinedNumber > before);
    }

    [Fact]
    public async Task AChangeSentWithAnOldCombinedNumber_IsRefused_AndChangesNothing()
    {
        // As if another tab changed the IAM after this tab's change was sent.
        await OpenAsync("Sample Total");
        int sentWith = LastTable.CombinedNumber!.Value;
        await SetTypedValueAsync(TypedValueKeys.Iam, 0.5);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [1], Value: "10", CombinedNumber: sentWith));

        Assert.Equal("A combined table's recipe or typed values changed after this was sent, so nothing was changed.", LastError?.Text);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task AChangeToACombinedTable_WithNoCombinedNumber_IsRefused()
    {
        await OpenAsync("Sample Total");

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [1], Value: "10"));

        Assert.Equal("The command has no combinedNumber.", LastError?.Text);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task TheList_HasTheOnesThisRomCantWorkOut_FadedAfterTheOthers_WithWhy()
    {
        await OpenRomAsync();

        List<RomTableInfo> combined = LastState.Tables.Where(t => t.Combined).ToList();
        Assert.Equal(["Sample Total", "By Gear", "Sample Plus", "Sample Percent", "Sample Times", "Missing Part", "Sample Limit"],
            combined.Select(t => t.Name));
        Assert.All(combined.Take(5), t => Assert.Null(t.Unavailable));

        RomTableInfo missing = combined.Single(t => t.Name == "Missing Part");
        Assert.Equal("This ROM hasn't got Nope.", missing.Unavailable);
        Assert.Equal(("Combined", "3D", false, "own"), (missing.Category, missing.Kind, missing.Modified, missing.RecipeKind));
        Assert.Equal(["Nope"], missing.Recipe!.Parts.Single().Tables);

        Assert.Equal("The ROM has a table of its own called Sample Limit.", combined.Single(t => t.Name == "Sample Limit").Unavailable);
        // Its base isn't in this ROM, so it's not in the list at all.
        Assert.DoesNotContain(LastState.Tables, t => t.Name == "No Base");
    }

    [Fact]
    public async Task OpeningOneThisRomCantWorkOut_SaysWhy()
    {
        await OpenRomAsync();

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Missing Part"));

        Assert.Equal("Missing Part can't be worked out on this ROM. This ROM hasn't got Nope.", LastError?.Text);
        Assert.Null(LastState.OpenTable);
    }

    [Fact]
    public async Task AFadedOneNamedLikeARomTable_LeavesTheRomTableToOpen()
    {
        await OpenRomAsync();

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Limit"));

        Assert.Null(LastError);
        Assert.False(LastTable.Combined);
        Assert.Equal("Limits", LastTable.Category);
    }

    [Fact]
    public async Task TheOpenCombinedTable_IsClosed_WhenItCantBeWorkedOutAnyMore()
    {
        await OpenAsync("Sample Total");

        await UseRecipesAsync("""{ "name": "Sample Total", "base": ["Sample Timing"], "parts": [ { "tables": ["Nope"], "way": "add" } ] }""");

        Assert.Null(LastState.OpenTable);
        Assert.Equal("Removed Extra. The ROM wasn't changed. Sample Total was closed, as it can't be worked out on this ROM any more. This ROM hasn't got Nope.", LastState.Status);
        Assert.Equal("This ROM hasn't got Nope.", LastState.Tables.Single(t => t.Name == "Sample Total").Unavailable);
    }

    [Fact]
    public async Task TheOpenCombinedTable_IsClosed_WhenItsRecipeHasGone()
    {
        await OpenAsync("Sample Plus");

        await UseRecipesAsync();

        Assert.Null(LastState.OpenTable);
        Assert.Equal("Removed Extra. The ROM wasn't changed. Sample Plus was closed: there's no combined table called that any more.", LastState.Status);
    }

    [Fact]
    public async Task TheOpenCombinedTable_StaysOpen_WhenItCanStillBeWorkedOut_WithANewCombinedNumber()
    {
        await OpenAsync("Sample Total");
        int before = LastTable.CombinedNumber!.Value;

        await RemoveAsync("Sample Plus");

        Assert.Equal("Sample Total", LastState.OpenTable);
        Assert.True(LastTable.CombinedNumber > before);
    }

    [Fact]
    public async Task AChangeToAPart_MarksTheCellsItChanges_WithTheirTotalsFromTheFile()
    {
        // Sample Advance's first cell from 1 to 2 changes the totals at load 0.5 and 1.0, 1000 rpm.
        await OpenAsync("Sample Total");

        await _session.RunAsync(new RomCommand("rom.add", Table: "Sample Advance", Part: "cells", Indexes: [0], Amount: 1));

        Assert.Equal([new ChangedValue("cells", 0, "1.0"), new ChangedValue("cells", 1, "6.5")], LastTable.Changed);
        Assert.Equal(["2.0", "7.0"], LastTable.Cells.Take(2));
    }

    [Fact]
    public async Task AChangeToTheBasesAxis_MarksTheCellsWhosePartValuesMove()
    {
        // The last load from 1.5 to 1.0: there Sample Advance gives 1.5 and 3.5, not 2 and 4.
        await OpenAsync("Sample Total");

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "x", Indexes: [2], Value: "1.0"));

        Assert.Equal([new ChangedValue("cells", 2, "12.0"), new ChangedValue("cells", 5, "29.0"), new ChangedValue("x", 2, "1.50")], LastTable.Changed);
        Assert.Equal(["11.5", "28.5"], [LastTable.Cells[2], LastTable.Cells[5]]);
    }

    [Fact]
    public async Task ChangingATypedValue_MarksNothing()
    {
        await OpenAsync("Sample Total");

        await SetTypedValueAsync(TypedValueKeys.Iam, 0.5);

        Assert.Empty(LastTable.Changed);
    }

    // Two combined tables that both read Sample Row at the gear typed in.
    private const string TwoByGear = """
        { "formatVersion": 2, "stacks": [
          { "name": "By Gear", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] },
          { "name": "Gear Too", "base": ["Sample Timing"], "parts": [
            { "tables": ["Sample Advance"], "way": "add" },
            { "tables": ["Sample Row"], "way": "add" } ] } ] }
        """;

    [Fact]
    public async Task TwoCombinedTablesSharingABox_KeepOneValue_OnceTyped()
    {
        File.WriteAllText(_recipesPath, TwoByGear);
        await OpenAsync("By Gear");

        // Typed with other capitals, as only the key's letters matter.
        await SetTypedValueAsync("AXIS:NAME:gear:GEAR", 2);
        Assert.Null(LastError);
        Assert.Equal("axis:name:Gear:gear", LastTable.TypedValues!.Single().Key);
        Assert.Equal(2, LastTable.TypedValues!.Single().Value);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Gear Too"));
        Assert.Equal(2, LastTable.TypedValues!.Single().Value);
        Assert.Equal("Shown at Gear 2 gear.", LastTable.ShownAt);
        Assert.Equal("Sample Timing 5.0\n+ Sample Advance 1.50\n+ Sample Row 2\n= 8.5", LastTable.Breakdown![1]);
    }

    [Fact]
    public async Task ATypedValuePastTheLowEndOfItsAxis_UsesTheLowEndsValue_AndSaysSo()
    {
        await OpenAsync("By Gear");

        await SetTypedValueAsync("axis:name:Gear:gear", -1);

        Assert.Null(LastError);
        Assert.Equal("Combined tables are worked out with Gear -1 gear. That's past the end of Sample Row's Gear axis (1 to 3), so the value at its end is used.",
            LastState.Status);
        Assert.Equal("Sample Timing 5.0\n+ Sample Advance 1.50 × IAM 1\n+ Sample Row 1\n= 7.5", LastTable.Breakdown![1]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ATypedValueAtTheEndOfItsAxis_IsntPastIt(double gear)
    {
        await OpenAsync("By Gear");

        await SetTypedValueAsync("axis:name:Gear:gear", gear);

        Assert.Equal($"Combined tables are worked out with Gear {gear} gear.", LastState.Status);
    }

    [Fact]
    public async Task APartInTwoCombinedTables_PastTheEndOfItsAxis_IsNamedOnce()
    {
        File.WriteAllText(_recipesPath, TwoByGear);
        await OpenAsync("By Gear");

        await SetTypedValueAsync("axis:name:Gear:gear", 9);

        Assert.Equal("Combined tables are worked out with Gear 9 gear. That's past the end of Sample Row's Gear axis (1 to 3), so the value at its end is used.",
            LastState.Status);
    }

    [Fact]
    public async Task SetTypedValue_SentBeforeAnotherRomWasOpened_IsRefused_AndChangesNothing()
    {
        await OpenAsync("By Gear");
        int romNumber = LastTable.RomNumber;
        await OpenAsync("By Gear"); // as if another tab opened a ROM meanwhile

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "axis:name:Gear:gear", Amount: 3, RomNumber: romNumber));

        Assert.Equal("Another ROM was opened after this was sent, so it wasn't done.", LastError?.Text);
        Assert.Equal(1, LastTable.TypedValues![1].Value);
    }

    [Fact]
    public async Task SetTypedValue_WithTheOpenRomsNumber_IsTaken()
    {
        await OpenAsync("By Gear");

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "axis:name:Gear:gear", Amount: 3, RomNumber: LastTable.RomNumber));

        Assert.Null(LastError);
        Assert.Equal(3, LastTable.TypedValues![1].Value);
    }

    [Fact]
    public async Task SetTypedValue_WithNoKey_IsRefused()
    {
        await OpenAsync("By Gear");

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Amount: 3));

        Assert.Equal("Couldn't change the value", LastError?.Title);
        Assert.Equal("The command has no key.", LastError?.Text);
    }

    [Fact]
    public async Task SetTypedValue_WithNoAmount_IsRefused()
    {
        await OpenAsync("By Gear");

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "axis:name:Gear:gear"));

        Assert.Equal("The command has no amount.", LastError?.Text);
        Assert.Equal(1, LastTable.TypedValues![1].Value);
    }

    [Fact]
    public async Task SetTypedValue_ForAKeyOnlyAFadedOneHas_IsRefused()
    {
        // Missing Part can't be worked out, so its axes have no boxes on this ROM.
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Faded Gear", "base": ["Sample Timing"], "parts": [
              { "tables": ["Sample Row"], "way": "add" }, { "tables": ["Nope"], "way": "add" } ] } ] }
            """);
        await OpenRomAsync();

        await SetTypedValueAsync("axis:name:Gear:gear", 2);

        Assert.Equal("None of this ROM's combined tables has a value called \"axis:name:Gear:gear\".", LastError?.Text);
    }

    [Fact]
    public async Task AChangeSentBeforeTheRecipesWereReadAgain_IsRefused_AndChangesNothing()
    {
        // As if another tab saved a recipe after this tab's change was sent.
        await OpenAsync("Sample Total");
        int sentWith = LastTable.CombinedNumber!.Value;
        await RemoveAsync("Sample Plus");

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [1], Value: "10", CombinedNumber: sentWith));

        Assert.Equal("A combined table's recipe or typed values changed after this was sent, so nothing was changed.", LastError?.Text);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task AChangeSentWithTheCombinedNumberAfterATypedValue_IsTaken()
    {
        await OpenAsync("Sample Total");
        await SetTypedValueAsync(TypedValueKeys.Iam, 0.5);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [1], Value: "10",
            CombinedNumber: LastTable.CombinedNumber));

        Assert.Null(LastError);
        // 10 - 1.5 × 0.5 is 9.25, which the base keeps as 9.5, its nearest.
        Assert.Equal("10.3", LastTable.Cells[1]);
        Assert.True(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task AFadedOne_BecomesUsable_WhenItsRecipeIsFixed_AndCanBeOpened()
    {
        await OpenRomAsync();
        Assert.Equal("This ROM hasn't got Nope.", LastState.Tables.Single(t => t.Combined && t.Name == "Missing Part").Unavailable);

        await UseRecipesAsync("""{ "name": "Missing Part", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] }""");
        RomTableInfo fixedOne = LastState.Tables.Single(t => t.Combined && t.Name == "Missing Part");
        Assert.Null(fixedOne.Unavailable);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Missing Part"));
        Assert.Null(LastError);
        Assert.Equal("Missing Part", LastState.OpenTable);
        Assert.Equal("1.0", LastTable.Cells[0]);
    }

    [Fact]
    public async Task TheBreakdown_WhenTheKindIsntKnown_ShowsTheIamAsAShare()
    {
        await OpenAsync("Sample Total");

        await SetTypedValueAsync(TypedValueKeys.Iam, 0.5);

        Assert.Equal("Sample Timing 5.0\n+ Sample Advance 1.50 × IAM 0.5\n= 5.8", LastTable.Breakdown![1]);
    }

    [Fact]
    public async Task AChangeToAPartsOwnAxis_MarksTheCellsWhosePartValuesMove()
    {
        // Sample Advance's loads from 0.5, 1.5 to 0.5, 1.0: at load 1.0 it gives 2 and 4, not
        // 1.5 and 3.5; at 1.5, past its end, still 2 and 4.
        await OpenAsync("Sample Total");

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Advance", Part: "x", Indexes: [1], Value: "1.0"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        // Only the totals are marked: the axis is the part's, not the combined table's.
        Assert.Equal([new ChangedValue("cells", 1, "6.5"), new ChangedValue("cells", 4, "23.5")], LastTable.Changed);
        Assert.Equal(["7.0", "24.0"], [LastTable.Cells[1], LastTable.Cells[4]]);
        Assert.True(LastState.Tables.Single(t => t.Combined && t.Name == "Sample Total").Modified);
    }

    [Fact]
    public async Task AChangeToATypedPartsAxis_MarksEveryCellItMoves()
    {
        // Gear 1 is read at Sample Row's first label. Once that's 0, gear 1 is half way to
        // gear 2, so the part adds 1.5, not 1, everywhere.
        await OpenAsync("By Gear");

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Row", Part: "x", Indexes: [0], Value: "0"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "By Gear"));

        Assert.Equal(6, LastTable.Changed.Count);
        Assert.Equal(new ChangedValue("cells", 1, "7.5"), LastTable.Changed[1]);
        Assert.Equal("8.0", LastTable.Cells[1]);
    }

    [Fact]
    public async Task AfterUndo_NothingIsMarked()
    {
        await OpenAsync("Sample Total");
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Advance", Part: "x", Indexes: [1], Value: "1.0"));

        await _session.RunAsync(new RomCommand("rom.undo"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        Assert.Empty(LastTable.Changed);
        Assert.False(LastState.Tables.Single(t => t.Combined && t.Name == "Sample Total").Modified);
    }

    [Fact]
    public async Task AfterSaving_TheChangedMarksStartAgain_FromTheSavedFile()
    {
        await OpenAsync("Sample Total");
        await _session.RunAsync(new RomCommand("rom.add", Table: "Sample Advance", Part: "cells", Indexes: [0], Amount: 1));

        await _session.RunAsync(new RomCommand("rom.saveAs", File: Path.Combine(_testRom.Folder, "saved.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        Assert.Null(LastError);
        Assert.Empty(LastTable.Changed);
        Assert.Equal("2.0", LastTable.Cells[0]);
    }
}
