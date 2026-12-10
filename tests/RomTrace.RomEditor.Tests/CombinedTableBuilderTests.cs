using Microsoft.Extensions.Logging;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// What the builder for combined tables does on the ROM tab: checking a recipe, saving it to the
/// user's file, removing it, and listing the recipes whose base the ROM hasn't got. Each test
/// has a recipe file of its own, in a temporary folder.
/// </summary>
/// <remarks>
/// Sample Timing is 0, 5, 10 and 15, 20, 25. Sample Advance gives 1, 1.5, 2 and 3, 3.5, 4 at
/// those cells, on axes of the same names. Sample Row goes by Gear, which Sample Timing hasn't got.
/// </remarks>
public sealed class CombinedTableBuilderTests : IDisposable
{
    private const string RecipesJson = """
        {
          "formatVersion": 2,
          "stacks": [
            { "name": "Sample Total", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "addTimes", "times": "IAM" } ] },
            { "name": "No Base", "base": ["Nope"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] }
          ]
        }
        """;

    private const string Version1Recipes = """
        { "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] } ] }
        """;

    private readonly TestRom _testRom = new();
    private readonly string _romPath;
    private readonly string _recipesPath;
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public CombinedTableBuilderTests()
    {
        _romPath = _testRom.Write("test.bin");
        _recipesPath = Path.Combine(_testRom.Folder, Recipes.FileName);
        File.WriteAllText(_recipesPath, RecipesJson);
        _session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: _recipesPath);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private RomCombinedCheckMessage LastCheck => _sent.OfType<RomCombinedCheckMessage>().Last();

    private RomErrorMessage? LastError => _sent.OfType<RomErrorMessage>().LastOrDefault();

    private string BackupFile => _recipesPath + ".bak";

    private static RecipeInfo Recipe(string name, string baseTable, params RecipePartInfo[] parts) => new(name, [baseTable], parts);

    private static RecipePartInfo Part(string table, string way, string? times = null) => new([table], way, times);

    // Sample Timing with Sample Advance added: 1, 6.5, 12 and 18, 23.5, 29.
    private static RecipeInfo SamplePlus(string name = "Sample Plus") => Recipe(name, "Sample Timing", Part("Sample Advance", "add"));

    private Task OpenRomAsync() => _session.RunAsync(new RomCommand("rom.open", File: _romPath));

    private Task CheckAsync(RecipeInfo recipe, string? oldName = null, string? checkId = "check 1") =>
        _session.RunAsync(new RomCommand("rom.checkCombined", Recipe: recipe, OldName: oldName, CheckId: checkId));

    private Task SaveAsync(RecipeInfo recipe, string? oldName = null) =>
        _session.RunAsync(new RomCommand("rom.saveCombined", Recipe: recipe, OldName: oldName));

    private Task RemoveAsync(string table) => _session.RunAsync(new RomCommand("rom.removeCombined", Table: table));

    // The names of the user's own recipes in the file, in its order.
    private List<string> NamesInFile() => Recipes.ReadFile(_recipesPath).Recipes.Select(recipe => recipe.Name).ToList();

    private RomTableInfo? Listed(string name) => LastState.Tables.SingleOrDefault(table => table.Combined && table.Name == name);

    // ---- Checking ----

    [Fact]
    public async Task Checking_AGoodRecipe_HasNoProblems_AndAPreview_AndSaysWhatItsPartFollows()
    {
        await OpenRomAsync();

        await CheckAsync(SamplePlus());

        RomCombinedCheckMessage check = LastCheck;
        Assert.Equal("check 1", check.CheckId);
        Assert.Empty(check.Problems);
        Assert.Equal([new CheckedPartInfo("Sample Advance", "degrees", "Engine Speed and Engine Load, like the base")], check.Parts);
        Assert.Empty(check.TypedValues);
        Assert.NotNull(check.Preview);
        Assert.Equal("Sample Plus", check.Preview.Name);
        Assert.True(check.Preview.Combined);
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "23.5", "29.0"], check.Preview.Cells);
    }

    [Fact]
    public async Task Checking_APartWithAnAxisTheBaseHasntGot_SaysItsTypedIn_AndGivesItsBox()
    {
        await OpenRomAsync();

        await CheckAsync(Recipe("By Gear", "Sample Timing", Part("Sample Row", "add")));

        Assert.Equal("Gear, typed in", LastCheck.Parts.Single().Follows);
        Assert.Equal([new TypedValueInfo("axis:name:Gear:gear", "Gear", "gear", "Gear", 1, null, null)], LastCheck.TypedValues);
    }

    [Fact]
    public async Task Checking_APartTimesAValue_SaysTheValueIsTypedIn()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        await OpenRomAsync();

        await CheckAsync(Recipe("With IAM", "Sample Timing", Part("Sample Advance", "addTimes", "IAM")));

        Assert.Equal("Engine Speed and Engine Load, like the base; IAM, typed in", LastCheck.Parts.Single().Follows);
        Assert.Equal("value:IAM", LastCheck.TypedValues.Single().Key);
    }

    [Fact]
    public async Task Checking_APartOfOneValue_SaysItsTheSameForEveryCell()
    {
        await OpenRomAsync();

        await CheckAsync(Recipe("Scaled", "Sample Timing", Part("Sample Scalar", "percent")));

        Assert.Equal([new CheckedPartInfo("Sample Scalar", "ratio", "One value for every cell")], LastCheck.Parts);
    }

    [Fact]
    public async Task Checking_ChangesNothing()
    {
        await OpenRomAsync();
        string statusBefore = LastState.Status;
        int sentBefore = _sent.Count;

        await CheckAsync(SamplePlus());

        Assert.Equal(RecipesJson, File.ReadAllText(_recipesPath));
        Assert.Equal(statusBefore, LastState.Status);
        Assert.Null(Listed("Sample Plus"));
        Assert.Null(LastState.OpenTable);
        Assert.DoesNotContain(_sent.Skip(sentBefore), message => message is RomTableMessage);
    }

    [Fact]
    public async Task Checking_WithNoName_SaysSo_AndGivesNoPreview_ButStillWhatThePartFollows()
    {
        await OpenRomAsync();

        await CheckAsync(SamplePlus(name: "  "));

        Assert.Equal(["Give it a name."], LastCheck.Problems);
        Assert.Null(LastCheck.Preview);
        Assert.Equal("Engine Speed and Engine Load, like the base", LastCheck.Parts.Single().Follows);
    }

    [Fact]
    public async Task Checking_WithNoTablesPicked_SaysWhatsNeeded()
    {
        await OpenRomAsync();

        await CheckAsync(new RecipeInfo("Empty", [], []));

        Assert.Equal(["Pick the first table.", "Add a table to combine with it."], LastCheck.Problems);
        Assert.Empty(LastCheck.Parts);
        Assert.Null(LastCheck.Preview);
    }

    [Fact]
    public async Task Checking_AddTimesWithNoValueName_SaysItNeedsOne()
    {
        await OpenRomAsync();

        await CheckAsync(Recipe("No Value", "Sample Timing", Part("Sample Advance", "addTimes", " ")));

        Assert.Equal(["Add × a value needs the value's name."], LastCheck.Problems);
    }

    [Fact]
    public async Task Checking_APartWithNoTableOrWay_SaysSo()
    {
        await OpenRomAsync();

        await CheckAsync(Recipe("Half Done", "Sample Timing", new RecipePartInfo([], "add", null), Part("Sample Row", "divide")));

        Assert.Equal(["Pick a table for each part.", "Pick how each table is used: add, add × a value, add as a percentage or multiply by."],
            LastCheck.Problems);
    }

    [Theory]
    [InlineData("sample total", null, "Another combined table is called Sample Total.")]
    [InlineData("Total Timing Cruise", null, "Another combined table is called Total Timing Cruise.")]
    [InlineData("Sample Total", "No Base", "Another combined table is called Sample Total.")]
    public async Task Checking_ANameAnotherCombinedTableHas_IsAProblem(string name, string? oldName, string expected)
    {
        await OpenRomAsync();

        await CheckAsync(SamplePlus(name), oldName);

        Assert.Equal([expected], LastCheck.Problems);
    }

    [Fact]
    public async Task Checking_ACombinedTableUnderItsOwnName_InOtherCapitals_IsFine()
    {
        await OpenRomAsync();

        await CheckAsync(SamplePlus("SAMPLE TOTAL"), oldName: "Sample Total");

        Assert.Empty(LastCheck.Problems);
    }

    [Theory]
    [InlineData("Nope", "Sample Advance", "This ROM hasn't got Nope.")]
    [InlineData("Sample Timing", "Nope", "This ROM hasn't got Nope.")]
    [InlineData("Sample Timing", "Sample Timing", "Sample Timing is picked twice.")]
    public async Task Checking_ARecipeThisRomCantWorkOut_SaysWhy(string baseTable, string part, string expected)
    {
        await OpenRomAsync();

        await CheckAsync(Recipe("Total", baseTable, Part(part, "add")));

        Assert.Equal([expected], LastCheck.Problems);
        Assert.Null(LastCheck.Preview);
    }

    [Fact]
    public async Task Checking_ANameOfOneOfTheRomsOwnTables_IsAProblem()
    {
        await OpenRomAsync();

        await CheckAsync(SamplePlus("Sample Limit"));

        Assert.Equal(["The ROM has a table of its own called Sample Limit."], LastCheck.Problems);
        // The rest can still be seen while the name is put right.
        Assert.Equal("Engine Speed and Engine Load, like the base", LastCheck.Parts.Single().Follows);
        Assert.Null(LastCheck.Preview);
    }

    [Fact]
    public async Task ARecipeInTheFile_NamedLikeOneOfTheRomsOwnTables_IsListedFaded_SoTheRomsOwnTableIsTheOneOpened()
    {
        File.WriteAllText(_recipesPath, RecipesJson.Replace("\"Sample Total\"", "\"sample limit\""));
        await OpenRomAsync();

        RomTableInfo faded = Listed("sample limit")!;
        Assert.Equal("The ROM has a table of its own called sample limit.", faded.Unavailable);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Limit"));
        Assert.False(LastTable.Combined);
    }

    [Fact]
    public async Task Checking_WithNoRomOpen_AnswersTheCheck_WithoutTellingEveryPage()
    {
        string statusBefore = _sent.OfType<RomStateMessage>().LastOrDefault()?.Status ?? "Pick a ROM to open.";

        await CheckAsync(SamplePlus());

        Assert.Null(LastError);
        Assert.Equal("check 1", LastCheck.CheckId);
        Assert.Equal(["Open a ROM first."], LastCheck.Problems);
        Assert.Null(LastCheck.Preview);
        Assert.Equal(statusBefore, LastState.Status);
    }

    [Fact]
    public async Task Checking_WithNoRecipe_AnswersTheCheck()
    {
        await OpenRomAsync();

        await _session.RunAsync(new RomCommand("rom.checkCombined", CheckId: "check 2"));

        Assert.Null(LastError);
        Assert.Equal("check 2", LastCheck.CheckId);
        Assert.Equal(["The command has no recipe."], LastCheck.Problems);
    }

    [Fact]
    public async Task ThePreview_IsReadOnly_AndAChangeSentFromItChangesNothing()
    {
        await OpenRomAsync();
        await CheckAsync(SamplePlus("Sample Total"), oldName: "Sample Total");
        RomTableMessage preview = LastCheck.Preview!;

        Assert.False(preview.Editable);
        Assert.Null(preview.CombinedNumber);
        Assert.False(preview.X!.Editable);
        Assert.False(preview.Y!.Editable);

        await _session.RunAsync(new RomCommand("rom.set", Table: preview.Name, Part: "cells", Indexes: [0], Value: "10",
            CombinedNumber: preview.CombinedNumber, RomNumber: preview.RomNumber));

        Assert.Equal("The command has no combinedNumber.", LastError!.Text);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Theory]
    // Written as escapes, so none is hidden in this file: \t is a tab, \n a line break,
    // \u202E a mark that turns text right to left, and \u200B a space with no width.
    [InlineData("Tab\tIn It")]
    [InlineData("Line\nBreak")]
    [InlineData("Right\u202Eto left")]
    [InlineData("Zero\u200Bwidth")]
    public async Task Checking_ANameWithCharactersThatCantBeSeen_IsRefused(string name)
    {
        await OpenRomAsync();

        await CheckAsync(SamplePlus(name));

        Assert.Equal(["The name has characters in it that can't be seen, like a tab or a line break. Take them out."], LastCheck.Problems);
    }

    [Fact]
    public async Task Checking_ANameOfOnlyCharactersThatCantBeSeen_NeedsAName()
    {
        await OpenRomAsync();

        // A tab, a space with no width and a line break, and nothing else.
        await CheckAsync(SamplePlus("\t\u200B\n"));

        Assert.Equal(["Give it a name."], LastCheck.Problems);
    }

    [Fact]
    public async Task Checking_AValueNameWithCharactersThatCantBeSeen_IsRefused()
    {
        await OpenRomAsync();

        // \u200B is a space with no width.
        await CheckAsync(Recipe("Hidden", "Sample Timing", Part("Sample Advance", "addTimes", "I\u200BAM")));
        Assert.Equal(["The value's name has characters in it that can't be seen, like a tab or a line break. Take them out."], LastCheck.Problems);

        await CheckAsync(Recipe("Hidden", "Sample Timing", Part("Sample Advance", "addTimes", "\u200B")));
        Assert.Equal(["Add × a value needs the value's name."], LastCheck.Problems);
    }

    [Fact]
    public async Task Checking_TheLimits()
    {
        await OpenRomAsync();

        await CheckAsync(SamplePlus(new string('N', 100)));
        Assert.Empty(LastCheck.Problems);

        await CheckAsync(SamplePlus(new string('N', 101)));
        Assert.Equal(["The name can be up to 100 characters long."], LastCheck.Problems);

        RecipePartInfo[] tooManyParts = Enumerable.Repeat(Part("Sample Advance", "add"), 21).ToArray();
        await CheckAsync(Recipe("Many", "Sample Timing", tooManyParts));
        Assert.Equal(["Up to 20 tables can be combined with the first one."], LastCheck.Problems);

        List<string> manyNames = Enumerable.Range(1, 20).Select(i => $"Name {i}").ToList();
        manyNames[19] = "Sample Advance";
        await CheckAsync(new RecipeInfo("Twenty Names", ["Sample Timing"], [new RecipePartInfo(manyNames, "add", null)]));
        Assert.Empty(LastCheck.Problems);

        manyNames.Add("Name 21");
        await CheckAsync(new RecipeInfo("Too Many Names", ["Sample Timing"], [new RecipePartInfo(manyNames, "add", null)]));
        Assert.Equal(["Each table can have up to 20 names to try."], LastCheck.Problems);

        await CheckAsync(new RecipeInfo("Too Many Base Names", manyNames, [Part("Sample Advance", "add")]));
        Assert.Equal(["Each table can have up to 20 names to try."], LastCheck.Problems);
    }

    [Fact]
    public void ARecipeWithEverythingLeftOut_IsCheckedWithoutFailing()
    {
        RomImage rom = _testRom.Open();

        // From the page's JSON, anything can be missing, whatever the types say.
        List<string> problems = CombinedTableBuilder.Problems(rom, new RecipeInfo(null!, null!, null!), null, [], out CombinedTable? combined);

        Assert.Equal(["Give it a name.", "Pick the first table.", "Add a table to combine with it."], problems);
        Assert.Null(combined);
    }

    [Fact]
    public void ARomWithOnlySwitches_HasNothingToCombine()
    {
        var onlySwitch = new TableDefinition { Name = "Only Switch", Category = "Switches", Kind = TableKind.Switch, SwitchAddress = 0x1A0, SwitchSize = 2 };
        var rom = new RomImage("switches.bin", TestRom.Bytes(), [onlySwitch, TestRom.ChecksumTable]);

        List<string> problems = CombinedTableBuilder.Problems(rom, SamplePlus(), null, [], out _);

        Assert.Equal(["There's nothing to combine: none of this ROM's tables has values to work with."], problems);
    }

    // ---- The recipes whose base the ROM hasn't got ----

    [Fact]
    public async Task TheState_ListsTheRecipesWhoseBaseTheRomHasntGot_WithWhy()
    {
        var beforeAnyRom = new List<RomMessage>();
        _session.SendLastState(beforeAnyRom.Add);
        Assert.Empty(beforeAnyRom.OfType<RomStateMessage>().Single().OtherRecipes);

        await OpenRomAsync();

        List<OtherRecipeInfo> others = LastState.OtherRecipes.ToList();
        Assert.Equal(["Total Timing Cruise", "Total Timing Non-Cruise", "No Base"], others.Select(other => other.Name));
        OtherRecipeInfo noBase = others[2];
        Assert.Equal("This ROM hasn't got Nope.", noBase.Reason);
        Assert.Equal("own", noBase.RecipeKind);
        Assert.Equal(["Nope"], noBase.Recipe.Base);
        Assert.Equal("builtIn", others[0].RecipeKind);
        Assert.Equal("This ROM hasn't got Base Timing Primary Cruise.", others[0].Reason);
        Assert.DoesNotContain(others, other => other.Name == "Sample Total");
    }

    // ---- Saving ----

    [Fact]
    public async Task Saving_ANewOne_WritesItToTheFile_AndShowsIt()
    {
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        int numberBefore = LastTable.CombinedNumber!.Value;

        await SaveAsync(SamplePlus());

        Assert.Null(LastError);
        Assert.Equal("Saved Sample Plus.", LastState.Status);
        Assert.Equal(["Sample Total", "No Base", "Sample Plus"], NamesInFile());
        Assert.NotNull(Listed("Sample Plus"));
        Assert.Equal("own", Listed("Sample Plus")!.RecipeKind);
        Assert.Equal("Sample Plus", LastState.OpenTable);
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "23.5", "29.0"], LastTable.Cells);
        Assert.True(LastTable.CombinedNumber > numberBefore);
    }

    [Fact]
    public async Task Saving_WritesFormatVersion2_WithTimesOnlyForAddTimes()
    {
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        string json = File.ReadAllText(_recipesPath);
        Assert.Contains("\"formatVersion\": 2", json);
        Assert.Equal(1, CountOf(json, "\"times\""));
        Assert.False(File.Exists(_recipesPath + ".tmp"));
    }

    private static int CountOf(string text, string part) => text.Split(part).Length - 1;

    [Fact]
    public async Task Saving_KeepsEveryNameToTry_InItsOrder()
    {
        await OpenRomAsync();
        var recipe = new RecipeInfo("Many Names", ["Other Base Name", "Sample Timing"],
            [new RecipePartInfo(["Other Advance Name", "Sample Advance"], "add", null)]);

        await SaveAsync(recipe);

        Recipe saved = Recipes.ReadFile(_recipesPath).Recipes.Last();
        Assert.Equal(["Other Base Name", "Sample Timing"], saved.Base);
        Assert.Equal(["Other Advance Name", "Sample Advance"], saved.Parts.Single().Tables);
    }

    [Fact]
    public async Task Saving_WithAProblem_IsRefusedWithTheFirstOne_AndTheFileIsLeftAsItWas()
    {
        await OpenRomAsync();

        await SaveAsync(Recipe("", "Sample Timing", Part("Nope", "add")));

        Assert.Equal("Couldn't save the combined table", LastError!.Title);
        Assert.Equal("Give it a name.", LastError.Text);
        Assert.Equal(RecipesJson, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task Saving_WithNoFileForRecipes_IsRefused()
    {
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats);
        var sent = new List<RomMessage>();
        session.Send += sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: _romPath));

        await session.RunAsync(new RomCommand("rom.saveCombined", Recipe: SamplePlus()));
        await session.RunAsync(new RomCommand("rom.removeCombined", Table: "Total Timing Cruise"));

        List<RomErrorMessage> errors = sent.OfType<RomErrorMessage>().ToList();
        Assert.Equal(2, errors.Count);
        Assert.All(errors, error => Assert.Equal("RomTrace has no folder to keep combined tables in, so it couldn't be saved.", error.Text));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "formatVersion": 3, "stacks": [] }""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] } ] }""")]
    public async Task AFileThatCantBeRead_IsNeverSavedOver(string contents)
    {
        await OpenRomAsync();
        File.WriteAllText(_recipesPath, contents);

        await SaveAsync(SamplePlus());
        await RemoveAsync("Sample Total");

        List<RomErrorMessage> errors = _sent.OfType<RomErrorMessage>().ToList();
        Assert.Equal(2, errors.Count);
        Assert.All(errors, error => Assert.StartsWith("Your combined tables couldn't be read, so the file was left as it is:", error.Text));
        Assert.Equal(contents, File.ReadAllText(_recipesPath));
        Assert.False(File.Exists(BackupFile));
    }

    [Fact]
    public async Task SavingOverAVersion1File_KeepsACopyOfIt_AndWritesItWithParts()
    {
        File.WriteAllText(_recipesPath, Version1Recipes);
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        Assert.Equal(Version1Recipes, File.ReadAllText(BackupFile));
        RecipesFile file = Recipes.ReadFile(_recipesPath);
        Assert.Equal(2, file.FormatVersion);
        Assert.Equal(["Sample Total", "Sample Plus"], file.Recipes.Select(recipe => recipe.Name));
        RecipePart advance = file.Recipes[0].Parts.Single();
        Assert.Equal(PartWay.AddTimes, advance.Way);
        Assert.Equal("IAM", advance.Times);
        Assert.DoesNotContain("\"advance\"", File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task ACopyThatsThereAlready_IsKept_AndTheNewOneGoesUnderTheNextFreeName()
    {
        File.WriteAllText(_recipesPath, Version1Recipes);
        File.WriteAllText(BackupFile, "the first copy");
        File.WriteAllText(_recipesPath + ".2.bak", "the second copy");
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        Assert.Null(LastError);
        Assert.Equal("the first copy", File.ReadAllText(BackupFile));
        Assert.Equal("the second copy", File.ReadAllText(_recipesPath + ".2.bak"));
        Assert.Equal(Version1Recipes, File.ReadAllText(_recipesPath + ".3.bak"));
        Assert.Equal(["Sample Total", "Sample Plus"], NamesInFile());
    }

    [Fact]
    public async Task AVersion2File_GetsNoCopy()
    {
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        Assert.False(File.Exists(BackupFile));
    }

    [Fact]
    public async Task WhenTheCopyCantBeMade_NothingIsSaved()
    {
        File.WriteAllText(_recipesPath, Version1Recipes);
        // A folder where the copy would go, so it can't be written.
        Directory.CreateDirectory(BackupFile);
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        Assert.Equal("Couldn't keep a copy of table-stacks.json as table-stacks.json.bak, so nothing was saved.", LastError!.Text);
        Assert.Equal(Version1Recipes, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task Saving_WhenThereIsNoFileYet_MakesIt()
    {
        File.Delete(_recipesPath);
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        Assert.Equal(["Sample Plus"], NamesInFile());
        Assert.False(File.Exists(BackupFile));
    }

    [Fact]
    public async Task Saving_KeepsWhatWasWrittenByHandSinceTheRomWasOpened()
    {
        await OpenRomAsync();
        File.WriteAllText(_recipesPath, RecipesJson.Replace("""{ "name": "No Base",""", """{ "name": "By Hand", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] }, { "name": "No Base","""));

        await SaveAsync(SamplePlus());

        Assert.Equal(["Sample Total", "By Hand", "No Base", "Sample Plus"], NamesInFile());
        Assert.NotNull(Listed("By Hand"));
    }

    [Fact]
    public async Task Saving_UnderANameTakenSinceTheLastCheck_IsRefused()
    {
        await OpenRomAsync();
        await CheckAsync(SamplePlus("Taken"));
        Assert.Empty(LastCheck.Problems);
        string byHand = RecipesJson.Replace("\"No Base\"", "\"Taken\"");
        File.WriteAllText(_recipesPath, byHand);

        await SaveAsync(SamplePlus("Taken"));

        Assert.Equal("Another combined table is called Taken.", LastError!.Text);
        Assert.Equal(byHand, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task SavingOneOfTheUsersOwn_UnderANewName_RenamesIt_InItsPlace()
    {
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        await SaveAsync(SamplePlus("Renamed Total"), oldName: "Sample Total");

        Assert.Equal(["Renamed Total", "No Base"], NamesInFile());
        Assert.Null(Listed("Sample Total"));
        Assert.NotNull(Listed("Renamed Total"));
        Assert.Equal("Renamed Total", LastState.OpenTable);
    }

    [Fact]
    public async Task SavingOneUnderItsOwnName_InOtherCapitals_ChangesIt_AndAddsNoOther()
    {
        await OpenRomAsync();

        await SaveAsync(SamplePlus("SAMPLE TOTAL"), oldName: "sample total");

        Assert.Equal(["SAMPLE TOTAL", "No Base"], NamesInFile());
        Assert.Equal("add", Listed("SAMPLE TOTAL")!.Recipe!.Parts.Single().Way);
    }

    [Fact]
    public async Task SavingABuiltInOne_UnderItsOwnName_SavesTheUsersCopy_UsedInsteadOfIt()
    {
        await OpenRomAsync();

        await SaveAsync(Recipe("Total Timing Cruise", "Sample Timing", Part("Sample Advance", "addTimes", "IAM")), oldName: "Total Timing Cruise");

        Assert.Null(LastError);
        Assert.Equal("Saved your own copy of Total Timing Cruise. It's used instead of the built-in one.", LastState.Status);
        Assert.Equal("changedBuiltIn", Listed("Total Timing Cruise")!.RecipeKind);
        Assert.DoesNotContain(LastState.OtherRecipes, other => other.Name == "Total Timing Cruise");
        Assert.Equal(["Sample Total", "No Base", "Total Timing Cruise"], NamesInFile());
    }

    [Fact]
    public async Task SavingABuiltInOne_UnderANewName_MakesANewOne_AndLeavesTheBuiltInOne()
    {
        await OpenRomAsync();

        await SaveAsync(Recipe("My Timing", "Sample Timing", Part("Sample Advance", "addTimes", "IAM")), oldName: "Total Timing Cruise");

        Assert.Equal("Saved My Timing. Total Timing Cruise is still there as it was.", LastState.Status);
        Assert.Equal(["Sample Total", "No Base", "My Timing"], NamesInFile());
        Assert.Equal("own", Listed("My Timing")!.RecipeKind);
        Assert.Equal("builtIn", LastState.OtherRecipes.Single(other => other.Name == "Total Timing Cruise").RecipeKind);
    }

    [Fact]
    public async Task SavingTheUsersCopyOfABuiltInOne_UnderANewName_KeepsTheCopy()
    {
        await OpenRomAsync();
        await SaveAsync(Recipe("Total Timing Cruise", "Sample Timing", Part("Sample Advance", "addTimes", "IAM")), oldName: "Total Timing Cruise");

        await SaveAsync(SamplePlus("Copy Renamed"), oldName: "Total Timing Cruise");

        Assert.Equal(["Sample Total", "No Base", "Total Timing Cruise", "Copy Renamed"], NamesInFile());
        Assert.Equal("changedBuiltIn", Listed("Total Timing Cruise")!.RecipeKind);
    }

    [Fact]
    public async Task Saving_ToAnOldNameThatsGone_SavesItAsANewOne()
    {
        await OpenRomAsync();

        await SaveAsync(SamplePlus(), oldName: "Gone Since");

        Assert.Equal(["Sample Total", "No Base", "Sample Plus"], NamesInFile());
    }

    // ---- Removing ----

    [Fact]
    public async Task Removing_OneOfTheUsersOwn_TakesItOutOfTheFileAndTheList_AndNeverChangesTheRom()
    {
        byte[] romBefore = File.ReadAllBytes(_romPath);
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        await RemoveAsync("sample total");

        Assert.Null(LastError);
        Assert.Equal("Removed Sample Total. The ROM wasn't changed.", LastState.Status);
        Assert.Equal(["No Base"], NamesInFile());
        Assert.Null(Listed("Sample Total"));
        Assert.Null(LastState.OpenTable);
        Assert.False(LastState.Rom!.Unsaved);
        Assert.Equal(romBefore, File.ReadAllBytes(_romPath));
    }

    [Fact]
    public async Task Removing_TheUsersCopyOfABuiltInOne_BringsTheBuiltInOneBack()
    {
        await OpenRomAsync();
        await SaveAsync(Recipe("Total Timing Cruise", "Sample Timing", Part("Sample Advance", "addTimes", "IAM")), oldName: "Total Timing Cruise");

        await RemoveAsync("Total Timing Cruise");

        Assert.Equal("Removed your copy of Total Timing Cruise, so the built-in one is back. The ROM wasn't changed.", LastState.Status);
        Assert.Equal(["Sample Total", "No Base"], NamesInFile());
        Assert.Equal("builtIn", LastState.OtherRecipes.Single(other => other.Name == "Total Timing Cruise").RecipeKind);
    }

    [Fact]
    public async Task Removing_ABuiltInOne_IsRefused()
    {
        await OpenRomAsync();

        await RemoveAsync("Total Timing Cruise");

        Assert.Equal("Couldn't remove the combined table", LastError!.Title);
        Assert.Equal("Total Timing Cruise is built into RomTrace, so it can't be removed.", LastError.Text);
        Assert.Equal(RecipesJson, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task Removing_OneThatIsntThere_IsRefused()
    {
        await OpenRomAsync();

        await RemoveAsync("Nothing Like It");

        Assert.Equal("There's no combined table called \"Nothing Like It\".", LastError!.Text);
        Assert.Equal(RecipesJson, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task RemovingFromAVersion1File_KeepsACopyOfIt()
    {
        File.WriteAllText(_recipesPath, Version1Recipes);
        await OpenRomAsync();

        await RemoveAsync("Sample Total");

        Assert.Equal(Version1Recipes, File.ReadAllText(BackupFile));
        Assert.Empty(NamesInFile());
    }

    [Fact]
    public async Task Removing_WithNoRomOpen_TakesItOutOfTheFile_AndTheNextRomDoesntHaveIt()
    {
        await RemoveAsync("Sample Total");

        Assert.Null(LastError);
        Assert.Equal("Removed Sample Total. The ROM wasn't changed.", LastState.Status);
        Assert.Empty(LastState.OtherRecipes);
        Assert.Equal(["No Base"], NamesInFile());

        await OpenRomAsync();
        Assert.Null(Listed("Sample Total"));
        Assert.Contains(LastState.OtherRecipes, other => other.Name == "No Base");
    }

    [Fact]
    public async Task Removing_AnotherOne_LeavesTheOpenCombinedTableOpen()
    {
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        await RemoveAsync("No Base");

        Assert.Null(LastError);
        Assert.Equal("Sample Total", LastState.OpenTable);
        Assert.Equal("Sample Total", LastTable.Name);
        Assert.DoesNotContain(LastState.OtherRecipes, other => other.Name == "No Base");
    }

    [Fact]
    public async Task Removing_EveryOneOfTheName_WrittenTwiceByHandInOtherCapitals()
    {
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [
              { "name": "Twice", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] },
              { "name": "Kept", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] },
              { "name": "TWICE", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "multiply" } ] } ] }
            """);
        await OpenRomAsync();

        await RemoveAsync("twice");

        Assert.Null(LastError);
        Assert.Equal(["Kept"], NamesInFile());
        Assert.DoesNotContain(LastState.Tables, table => table.Combined && string.Equals(table.Name, "twice", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Saving: more ----

    [Fact]
    public async Task Saving_WithNoRomOpen_IsRefused_AndTheFileIsLeftAsItWas()
    {
        await SaveAsync(SamplePlus());

        Assert.Equal("Couldn't save the combined table", LastError!.Title);
        Assert.Equal("Open a ROM first.", LastError.Text);
        Assert.Equal(RecipesJson, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task Saving_TrimsTheName()
    {
        await OpenRomAsync();

        await SaveAsync(SamplePlus("  Spaced Out  "));

        Assert.Null(LastError);
        Assert.Equal(["Sample Total", "No Base", "Spaced Out"], NamesInFile());
        Assert.Equal("Spaced Out", LastState.OpenTable);
    }

    [Fact]
    public async Task Saving_ANameWithOddCharacters_ReadsBackTheSame()
    {
        await OpenRomAsync();
        const string odd = "Fuel \"Trim\" + 5% & <Ünïcödé> °C / Ölkühler's";

        await SaveAsync(SamplePlus(odd));

        Assert.Null(LastError);
        Assert.Equal(["Sample Total", "No Base", odd], NamesInFile());
        Assert.NotNull(Listed(odd));
        // Written as typed, apart from the quotes JSON must escape, so it reads well by hand.
        Assert.Contains("Fuel \\\"Trim\\\" + 5% & <Ünïcödé> °C / Ölkühler's", File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task Saving_KeepsOnlyTableNames_NothingAboutTheRom()
    {
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        string json = File.ReadAllText(_recipesPath);
        Assert.DoesNotContain("TEST0001", json);
        Assert.DoesNotContain("test.bin", json);
        Assert.DoesNotContain(_testRom.Folder.Replace("\\", "\\\\"), json);
    }

    [Fact]
    public async Task SavingAndRemoving_AmongManyRecipes_KeepsTheFilesOrder()
    {
        var recipes = new List<string>();
        for (int i = 1; i <= 100; i++)
        {
            recipes.Add($$"""{ "name": "Mine {{i}}", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] }""");
        }
        File.WriteAllText(_recipesPath, $$"""{ "formatVersion": 2, "stacks": [ {{string.Join(",\n", recipes)}} ] }""");
        await OpenRomAsync();

        await SaveAsync(SamplePlus("Mine 10 Renamed"), oldName: "Mine 10");
        await RemoveAsync("Mine 50");

        Assert.Null(LastError);
        List<string> names = NamesInFile();
        Assert.Equal(99, names.Count);
        Assert.Equal("Mine 10 Renamed", names[9]);
        Assert.Equal("Mine 49", names[48]);
        Assert.Equal("Mine 51", names[49]);
        Assert.Equal("Mine 100", names[98]);
    }

    [Fact]
    public async Task SavingOneWrittenTwiceByHandInOtherCapitals_LeavesOneOfIt_InTheFirstOnesPlace()
    {
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [
              { "name": "Twice", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] },
              { "name": "Kept", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] },
              { "name": "TWICE", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "multiply" } ] } ] }
            """);
        await OpenRomAsync();

        await SaveAsync(SamplePlus("Twice"), oldName: "TWICE");

        Assert.Null(LastError);
        Assert.Equal(["Twice", "Kept"], NamesInFile());
        Assert.Equal("add", Listed("Twice")!.Recipe!.Parts.Single().Way);
    }

    // ---- The file's versions and its copy ----

    [Fact]
    public async Task AVersion1File_IsCopiedOnce_AndTheCopyIsntChangedByLaterSaves()
    {
        File.WriteAllText(_recipesPath, Version1Recipes);
        await OpenRomAsync();

        await SaveAsync(SamplePlus("First"));
        await SaveAsync(SamplePlus("Second"));
        await RemoveAsync("First");

        Assert.Null(LastError);
        Assert.Equal(Version1Recipes, File.ReadAllText(BackupFile));
        Assert.Equal(["Sample Total", "Second"], NamesInFile());
        Assert.Equal(2, Recipes.ReadFile(_recipesPath).FormatVersion);

        // A version 1 file written by hand again later doesn't replace the first copy.
        string laterByHand = Version1Recipes.Replace("Sample Total", "Later Total");
        File.WriteAllText(_recipesPath, laterByHand);
        await SaveAsync(SamplePlus("Third"));

        Assert.Null(LastError);
        Assert.Equal(Version1Recipes, File.ReadAllText(BackupFile));
        Assert.Equal(laterByHand, File.ReadAllText(_recipesPath + ".2.bak"));
        Assert.False(File.Exists(_recipesPath + ".3.bak"));
        Assert.Equal(["Later Total", "Third"], NamesInFile());
    }

    [Fact]
    public async Task AVersion1File_IsntCopied_WhenTheSaveIsRefused()
    {
        File.WriteAllText(_recipesPath, Version1Recipes);
        await OpenRomAsync();

        await SaveAsync(SamplePlus(""));
        await RemoveAsync("Total Timing Cruise");

        Assert.Equal(2, _sent.OfType<RomErrorMessage>().Count());
        Assert.False(File.Exists(BackupFile));
        Assert.Equal(Version1Recipes, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task AVersion2FileWithAnOldRecipe_IsWrittenWithParts_AndGetsNoCopy()
    {
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [
              { "name": "Old Way", "base": ["Sample Timing"], "advance": ["Sample Advance"] },
              { "name": "New Way", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] } ] }
            """);
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        Assert.Null(LastError);
        Assert.False(File.Exists(BackupFile));
        string json = File.ReadAllText(_recipesPath);
        Assert.DoesNotContain("\"advance\"", json);
        RecipesFile file = Recipes.ReadFile(_recipesPath);
        Assert.Equal(["Old Way", "New Way", "Sample Plus"], file.Recipes.Select(recipe => recipe.Name));
        Assert.Equal(["Sample Advance"], file.Recipes[0].Parts.Single().Tables);
        Assert.Equal(PartWay.AddTimes, file.Recipes[0].Parts.Single().Way);
        Assert.Equal("IAM", file.Recipes[0].Parts.Single().Times);
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "Both", "base": ["Sample Timing"], "advance": ["Sample Advance"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] } ] }""")]
    [InlineData("""{ "stacks": [ { "name": "Both", "base": ["Sample Timing"], "advance": ["Sample Advance"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] } ] }""")]
    [InlineData("""{ "formatVersion": 99, "stacks": [ { "name": "From Later", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] } ] }""")]
    public async Task MoreFilesThatCantBeRead_AreNeverSavedOver_NorCopied(string contents)
    {
        File.WriteAllText(_recipesPath, contents);
        await OpenRomAsync();
        // Only the built-in ones are there, and the status says why.
        Assert.Contains("Your own combined tables couldn't be read", LastState.Status);

        await SaveAsync(SamplePlus());
        await RemoveAsync("Sample Total");

        List<RomErrorMessage> errors = _sent.OfType<RomErrorMessage>().ToList();
        Assert.Equal(2, errors.Count);
        Assert.All(errors, error => Assert.StartsWith("Your combined tables couldn't be read, so the file was left as it is:", error.Text));
        Assert.Equal(contents, File.ReadAllText(_recipesPath));
        Assert.False(File.Exists(BackupFile));
        Assert.False(File.Exists(_recipesPath + ".tmp"));
    }

    // ---- Names, ignoring capitals ----

    [Fact]
    public async Task Renaming_WithTheOldNameInOtherCapitals_RenamesIt_InItsPlace()
    {
        await OpenRomAsync();

        await SaveAsync(SamplePlus("Renamed Total"), oldName: "SAMPLE TOTAL");

        Assert.Null(LastError);
        Assert.Equal(["Renamed Total", "No Base"], NamesInFile());
    }

    [Fact]
    public async Task Renaming_ToABuiltInOnesName_InOtherCapitals_IsRefused()
    {
        await OpenRomAsync();

        await SaveAsync(SamplePlus("total timing CRUISE"), oldName: "Sample Total");

        Assert.Equal("Another combined table is called Total Timing Cruise.", LastError!.Text);
        Assert.Equal(RecipesJson, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task SavingABuiltInOne_UnderItsOwnNameInOtherCapitals_SavesTheUsersCopy_WhichCanBeRemovedByAnyCapitals()
    {
        await OpenRomAsync();

        await SaveAsync(Recipe("TOTAL TIMING CRUISE", "Sample Timing", Part("Sample Advance", "addTimes", "IAM")), oldName: "total timing cruise");

        Assert.Null(LastError);
        Assert.Equal("Saved your own copy of TOTAL TIMING CRUISE. It's used instead of the built-in one.", LastState.Status);
        Assert.Equal(["Sample Total", "No Base", "TOTAL TIMING CRUISE"], NamesInFile());
        Assert.Single(LastState.Tables, table => table.Combined && string.Equals(table.Name, "Total Timing Cruise", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(LastState.OtherRecipes, other => string.Equals(other.Name, "Total Timing Cruise", StringComparison.OrdinalIgnoreCase));

        await RemoveAsync("Total Timing Cruise");

        Assert.Null(LastError);
        Assert.Equal(["Sample Total", "No Base"], NamesInFile());
        Assert.Equal("builtIn", LastState.OtherRecipes.Single(other => other.Name == "Total Timing Cruise").RecipeKind);
    }

    // ---- An old name that's gone ----

    [Fact]
    public async Task Saving_UnderAnOldNameRemovedInAnotherTab_SavesItAgain_AtTheEnd()
    {
        await OpenRomAsync();
        await CheckAsync(SamplePlus("Sample Total"), oldName: "Sample Total");
        Assert.Empty(LastCheck.Problems);
        await RemoveAsync("Sample Total"); // in another tab

        await SaveAsync(SamplePlus("Sample Total"), oldName: "Sample Total");

        Assert.Null(LastError);
        Assert.Equal(["No Base", "Sample Total"], NamesInFile());
        Assert.Equal("add", Listed("Sample Total")!.Recipe!.Parts.Single().Way);
    }

    [Fact]
    public async Task Saving_UnderAnOldNameRenamedInAnotherTab_ToANameTakenSince_IsRefused()
    {
        await OpenRomAsync();
        await SaveAsync(SamplePlus("Renamed Elsewhere"), oldName: "Sample Total"); // in another tab

        await SaveAsync(SamplePlus("Renamed Elsewhere"), oldName: "Sample Total");

        Assert.Equal("Another combined table is called Renamed Elsewhere.", LastError!.Text);
        Assert.Equal(["Renamed Elsewhere", "No Base"], NamesInFile());
    }

    // ---- The number typed against ----

    [Fact]
    public async Task Saving_MakesAChangeTypedBeforeIt_Refused()
    {
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        int numberBefore = LastTable.CombinedNumber!.Value;

        await SaveAsync(SamplePlus("Sample Total"), oldName: "Sample Total");
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0], Value: "10", CombinedNumber: numberBefore));

        Assert.Equal("A combined table's recipe or typed values changed after this was sent, so nothing was changed.", LastError!.Text);
        Assert.False(LastState.Rom!.Unsaved);

        // Typed against the number it's shown with now, it's taken.
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0], Value: "10", CombinedNumber: LastTable.CombinedNumber));
        Assert.Single(_sent.OfType<RomErrorMessage>());
        Assert.Equal("10.0", LastTable.Cells[0]);
    }

    [Fact]
    public async Task Removing_MakesAChangeTypedBeforeIt_Refused()
    {
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        int numberBefore = LastTable.CombinedNumber!.Value;

        await RemoveAsync("No Base");
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0], Value: "10", CombinedNumber: numberBefore));

        Assert.Equal("A combined table's recipe or typed values changed after this was sent, so nothing was changed.", LastError!.Text);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task CheckingOrARefusedSaveOrRemove_LeavesTheNumberAsItWas()
    {
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        int numberBefore = LastTable.CombinedNumber!.Value;

        await CheckAsync(SamplePlus());
        await SaveAsync(SamplePlus(""));
        await RemoveAsync("Total Timing Cruise");
        Assert.Equal(2, _sent.OfType<RomErrorMessage>().Count());

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0], Value: "10", CombinedNumber: numberBefore));

        Assert.Equal(2, _sent.OfType<RomErrorMessage>().Count());
        Assert.True(LastState.Rom!.Unsaved);
    }

    // ---- The IAM on a 16-bit ECU ----

    [Fact]
    public async Task OnA16BitEcu_TheCheckGivesTheIamOnItsScale_AndThePreviewUsesTheShare()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 8));

        await CheckAsync(Recipe("With IAM", "Sample Timing", Part("Sample Advance", "addTimes", "IAM")));

        TypedValueInfo iam = LastCheck.TypedValues.Single();
        Assert.Equal(8, iam.Value);
        Assert.Equal(16, iam.Max);
        // Half of the advance: 1, 1.5, 2 and 3, 3.5, 4 halved, added to 0, 5, 10 and 15, 20, 25.
        AssertCloseTo([0.5, 5.75, 11, 16.5, 21.75, 27], LastCheck.Preview!.CellValues);
    }

    [Fact]
    public async Task OnA16BitEcu_AfterASave_TheIamIsStillTheOneTyped_OnItsScale()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 8));

        await SaveAsync(Recipe("With IAM", "Sample Timing", Part("Sample Advance", "addTimes", "IAM")));

        Assert.Null(LastError);
        Assert.Equal("With IAM", LastTable.Name);
        TypedValueInfo iam = LastTable.TypedValues!.Single();
        Assert.Equal(8, iam.Value);
        Assert.Equal(0, iam.Min);
        Assert.Equal(16, iam.Max);
        AssertCloseTo([0.5, 5.75, 11, 16.5, 21.75, 27], LastTable.CellValues);

        // And typing a total works back through the share, not the 8 typed.
        await _session.RunAsync(new RomCommand("rom.set", Table: "With IAM", Part: "cells", Indexes: [0], Value: "10", CombinedNumber: LastTable.CombinedNumber));
        Assert.Null(LastError);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("9.5", LastTable.Cells[0]);
    }

    private static void AssertCloseTo(double[] expected, IReadOnlyList<double?> values)
    {
        Assert.Equal(expected.Length, values.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], values[i]!.Value, 6);
        }
    }

    // ---- Built-in ones on ROMs whose definitions name their tables another way ----

    // The sample definitions with some tables called something else, like a real definition
    // might call them. The names are the built-in recipes' names to try; the tables are made up.
    private void WriteDefinitionsCalling(params (string From, string To)[] renames)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: null);
        string path = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string json = File.ReadAllText(path);
        foreach ((string from, string to) in renames)
        {
            json = json.Replace($"\"{from}\"", $"\"{to}\"");
        }
        File.WriteAllText(path, json);
    }

    [Fact]
    public async Task ABuiltInOneSavedAsTheUsersCopy_KeepsItsOtherNames_SoItStillWorksOnARomWithTheOtherName()
    {
        WriteDefinitionsCalling(("Sample Timing", "Base Timing Primary Cruise"), ("Sample Advance", "Knock Correction Advance Max Primary Cruise (IAM)"));
        await OpenRomAsync();
        RomTableInfo builtIn = Listed("Total Timing Cruise")!;
        Assert.Null(builtIn.Unavailable);
        Assert.Equal(["Knock Correction Advance Max Cruise", "Knock Correction Advance Max Primary Cruise (IAM)"], builtIn.Recipe!.Parts.Single().Tables);

        // Saved as the builder would send it back, with every name to try.
        await SaveAsync(builtIn.Recipe, oldName: "Total Timing Cruise");

        Assert.Null(LastError);
        Recipe copy = Recipes.ReadFile(_recipesPath).Recipes.Single(recipe => recipe.Name == "Total Timing Cruise");
        Assert.Equal(["Base Timing Primary Cruise"], copy.Base);
        Assert.Equal(["Knock Correction Advance Max Cruise", "Knock Correction Advance Max Primary Cruise (IAM)"], copy.Parts.Single().Tables);

        // A ROM whose definition has the other name for the advance.
        WriteDefinitionsCalling(("Sample Timing", "Base Timing Primary Cruise"), ("Sample Advance", "Knock Correction Advance Max Cruise"));
        await OpenRomAsync();

        RomTableInfo onTheOtherRom = Listed("Total Timing Cruise")!;
        Assert.Null(onTheOtherRom.Unavailable);
        Assert.Equal("changedBuiltIn", onTheOtherRom.RecipeKind);
    }

    [Fact]
    public async Task RemovingTheOpenCopyOfABuiltInOne_ThatThisRomCantWorkOut_ClosesIt_AndSaysWhy()
    {
        // The ROM has the built-in one's base, but none of its advance tables, so it's faded.
        WriteDefinitionsCalling(("Sample Timing", "Base Timing Primary Cruise"));
        await OpenRomAsync();
        Assert.NotNull(Listed("Total Timing Cruise")!.Unavailable);
        await SaveAsync(Recipe("Total Timing Cruise", "Base Timing Primary Cruise", Part("Sample Advance", "addTimes", "IAM")), oldName: "Total Timing Cruise");
        Assert.Equal("Total Timing Cruise", LastState.OpenTable);

        await RemoveAsync("Total Timing Cruise");

        Assert.Null(LastError);
        Assert.Null(LastState.OpenTable);
        string reason = Listed("Total Timing Cruise")!.Unavailable!;
        Assert.StartsWith("Removed your copy of Total Timing Cruise, so the built-in one is back.", LastState.Status);
        // The open table was closed, as the built-in one can't be worked out here: the status
        // must say why.
        Assert.Contains(reason, LastState.Status);
    }

    // The sample definitions with the built-in Total Timing Cruise's tables, so it works out.
    private void WriteDefinitionsWithTheBuiltInsTables() =>
        WriteDefinitionsCalling(("Sample Timing", "Base Timing Primary Cruise"), ("Sample Advance", "Knock Correction Advance Max Cruise"));

    private static RecipeInfo CruiseCopy(string name) =>
        Recipe(name, "Base Timing Primary Cruise", Part("Knock Correction Advance Max Cruise", "addTimes", "IAM"));

    [Fact]
    public async Task RemovingTheOpenCopyOfABuiltInOne_InOtherCapitals_ShowsTheBuiltInOne_UnderItsOwnName()
    {
        WriteDefinitionsWithTheBuiltInsTables();
        await OpenRomAsync();
        await SaveAsync(CruiseCopy("TOTAL TIMING CRUISE"), oldName: "Total Timing Cruise");
        Assert.Equal("TOTAL TIMING CRUISE", LastState.OpenTable);

        await RemoveAsync("TOTAL TIMING CRUISE");

        Assert.Null(LastError);
        Assert.Equal("Total Timing Cruise", LastState.OpenTable);
        Assert.Equal("Total Timing Cruise", LastTable.Name);
        Assert.Equal("builtIn", LastTable.RecipeKind);
    }

    [Fact]
    public async Task ReadingTheRecipesAgain_KeepsTheOpenTable_UnderTheNameItHasNow()
    {
        WriteDefinitionsWithTheBuiltInsTables();
        await OpenRomAsync();
        await SaveAsync(CruiseCopy("TOTAL TIMING CRUISE"), oldName: "Total Timing Cruise");
        File.WriteAllText(_recipesPath, RecipesJson); // the copy taken out by hand

        await _session.ReadRecipesAgainAsync();

        Assert.Equal("Total Timing Cruise", LastState.OpenTable);
        Assert.Equal("Total Timing Cruise", LastTable.Name);
    }

    [Fact]
    public async Task ANameWrittenByHandWithSpacesAround_IsTrimmed_AndCanBeChangedAndRemoved()
    {
        File.WriteAllText(_recipesPath, RecipesJson.Replace("\"Sample Total\"", "\" Spaced \""));
        await OpenRomAsync();
        Assert.NotNull(Listed("Spaced"));

        await SaveAsync(SamplePlus("Spaced"), oldName: "Spaced");
        Assert.Null(LastError);
        Assert.Equal(["Spaced", "No Base"], NamesInFile());
        Assert.Equal("add", Listed("Spaced")!.Recipe!.Parts.Single().Way);

        File.WriteAllText(_recipesPath, RecipesJson.Replace("\"Sample Total\"", "\" Spaced \""));
        await RemoveAsync("Spaced");
        Assert.Null(LastError);
        Assert.Equal(["No Base"], NamesInFile());
    }

    [Fact]
    public async Task Saving_WhenTheFolderForRecipesIsntThereYet_MakesIt()
    {
        string recipesPath = Path.Combine(_testRom.Folder, "not made yet", Recipes.FileName);
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: recipesPath);
        var sent = new List<RomMessage>();
        session.Send += sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: _romPath));

        await session.RunAsync(new RomCommand("rom.saveCombined", Recipe: SamplePlus()));

        Assert.Empty(sent.OfType<RomErrorMessage>());
        Assert.Equal(["Sample Plus"], Recipes.ReadFile(recipesPath).Recipes.Select(recipe => recipe.Name));
    }

    [Fact]
    public async Task AFileThatCantBeOpened_ForAnyReasonButNotBeingThere_IsntSavedOver()
    {
        // A folder in the file's place can't be read as a file.
        File.Delete(_recipesPath);
        Directory.CreateDirectory(_recipesPath);
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        Assert.Equal("Your combined tables couldn't be read from table-stacks.json, so the file was left as it is.", LastError!.Text);
        Assert.True(Directory.Exists(_recipesPath));
        Assert.False(File.Exists(_recipesPath + ".tmp"));
    }

    [Fact]
    public async Task Removing_KeepsWhatWasWrittenByHandSinceTheRomWasOpened()
    {
        await OpenRomAsync();
        File.WriteAllText(_recipesPath, RecipesJson.Replace("""{ "name": "No Base",""", """{ "name": "By Hand", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] }, { "name": "No Base","""));

        await RemoveAsync("Sample Total");

        Assert.Null(LastError);
        Assert.Equal(["By Hand", "No Base"], NamesInFile());
        Assert.NotNull(Listed("By Hand"));
    }

    // ---- After the review: the limits at their edges ----

    [Fact]
    public async Task Checking_ExactlyTwentyParts_IsntOverTheLimit()
    {
        await OpenRomAsync();
        RecipePartInfo[] twentyParts = Enumerable.Repeat(Part("Sample Advance", "add"), 20).ToArray();

        await CheckAsync(Recipe("Twenty", "Sample Timing", twentyParts));

        // The same table twenty times is a problem of its own, but not the limit's.
        Assert.DoesNotContain("Up to 20 tables can be combined with the first one.", LastCheck.Problems);
        Assert.Equal(["Sample Advance is picked twice."], LastCheck.Problems);
    }

    [Fact]
    public async Task Saving_AtEveryLimit_IsTaken_AndReadsBack()
    {
        await OpenRomAsync();
        string longestName = new string('N', 100);
        List<string> twentyBaseNames = Enumerable.Range(1, 19).Select(i => $"Base Name {i}").Append("Sample Timing").ToList();
        List<string> twentyPartNames = Enumerable.Range(1, 19).Select(i => $"Part Name {i}").Append("Sample Advance").ToList();

        // Spaces around the name don't count towards its length.
        await SaveAsync(new RecipeInfo($"  {longestName}  ", twentyBaseNames, [new RecipePartInfo(twentyPartNames, "add", null)]));

        Assert.Null(LastError);
        Recipe saved = Recipes.ReadFile(_recipesPath).Recipes.Last();
        Assert.Equal(longestName, saved.Name);
        Assert.Equal(twentyBaseNames, saved.Base);
        Assert.Equal(twentyPartNames, saved.Parts.Single().Tables);
    }

    [Fact]
    public async Task Saving_OverALimit_IsRefused_AndTheFileIsLeftAsItWas()
    {
        await OpenRomAsync();
        List<string> twentyOneNames = Enumerable.Range(1, 20).Select(i => $"Part Name {i}").Append("Sample Advance").ToList();

        await SaveAsync(SamplePlus(new string('N', 101)));
        await SaveAsync(Recipe("Many", "Sample Timing", Enumerable.Repeat(Part("Sample Advance", "add"), 21).ToArray()));
        await SaveAsync(new RecipeInfo("Many Names", ["Sample Timing"], [new RecipePartInfo(twentyOneNames, "add", null)]));

        Assert.Equal(["The name can be up to 100 characters long.", "Up to 20 tables can be combined with the first one.", "Each table can have up to 20 names to try."],
            _sent.OfType<RomErrorMessage>().Select(error => error.Text));
        Assert.Equal(RecipesJson, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task Checking_ANameWithASpaceThatDoesntBreak_IsFine()
    {
        await OpenRomAsync();

        await CheckAsync(SamplePlus("No Break"));

        Assert.Empty(LastCheck.Problems);
    }

    // ---- The file written unescaped ----

    [Fact]
    public async Task TheFile_IsWrittenAsTyped_NotEscaped()
    {
        await OpenRomAsync();
        const string name = "Ölkühler +5% & <Warm> °C, Tuner's \"Own\"";

        await SaveAsync(SamplePlus(name));

        Assert.Null(LastError);
        string json = File.ReadAllText(_recipesPath);
        Assert.Contains("Ölkühler +5% & <Warm> °C, Tuner's \\\"Own\\\"", json);
        Assert.DoesNotContain("\\u", json);
        Assert.Equal(name, Recipes.ReadFile(_recipesPath).Recipes.Last().Name);
    }

    // ---- The copies of a version 1 file ----

    [Fact]
    public async Task ACopyGoesUnderTheFirstFreeName_EvenWithAGapInTheNumbers()
    {
        File.WriteAllText(_recipesPath, Version1Recipes);
        File.WriteAllText(BackupFile, "the first copy");
        File.WriteAllText(_recipesPath + ".3.bak", "the third copy");
        await OpenRomAsync();

        await SaveAsync(SamplePlus());

        Assert.Null(LastError);
        Assert.Equal("the first copy", File.ReadAllText(BackupFile));
        Assert.Equal(Version1Recipes, File.ReadAllText(_recipesPath + ".2.bak"));
        Assert.Equal("the third copy", File.ReadAllText(_recipesPath + ".3.bak"));
        Assert.False(File.Exists(_recipesPath + ".4.bak"));
    }

    // ---- The status after removing ----

    [Fact]
    public async Task Removing_AnotherOne_WhenTheOpenOneCantBeWorkedOutAnyMore_ClosesIt_AndSaysWhy()
    {
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        // Changed by hand since: Sample Total now needs a table this ROM hasn't got.
        File.WriteAllText(_recipesPath, RecipesJson.Replace("""{ "tables": ["Sample Advance"], "way": "addTimes", "times": "IAM" }""", """{ "tables": ["Nope"], "way": "add" }"""));

        await RemoveAsync("No Base");

        Assert.Null(LastError);
        Assert.Null(LastState.OpenTable);
        Assert.Equal("Removed No Base. The ROM wasn't changed. Sample Total was closed, as it can't be worked out on this ROM any more. This ROM hasn't got Nope.",
            LastState.Status);
    }

    // ---- Only the file's name, never the folder it's in ----

    // Opens the ROM, then saves and removes, with a folder in the recipe file's place, which
    // can't be read as a file. Returns what was logged.
    private async Task<LogLines> OpenSaveAndRemove_WithAFolderForTheRecipeFile(List<RomMessage> sent)
    {
        var log = new LogLines();
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, loggerFactory: log, recipesPath: _recipesPath);
        session.Send += sent.Add;
        File.Delete(_recipesPath);
        Directory.CreateDirectory(_recipesPath);

        await session.RunAsync(new RomCommand("rom.open", File: _romPath));
        await session.RunAsync(new RomCommand("rom.saveCombined", Recipe: SamplePlus()));
        await session.RunAsync(new RomCommand("rom.removeCombined", Table: "Sample Total"));
        return log;
    }

    [Fact]
    public async Task ARecipeFileThatCantBeOpened_IsNamedWithoutItsFolder_InTheStatusAndErrors()
    {
        var sent = new List<RomMessage>();

        await OpenSaveAndRemove_WithAFolderForTheRecipeFile(sent);

        List<RomErrorMessage> errors = sent.OfType<RomErrorMessage>().ToList();
        Assert.Equal(2, errors.Count);
        Assert.All(errors, error => Assert.DoesNotContain(_testRom.Folder, error.Text));
        string status = sent.OfType<RomStateMessage>().First(state => state.Rom is not null).Status;
        Assert.Contains("Your own combined tables couldn't be read", status);
        Assert.DoesNotContain(_testRom.Folder, status);
    }

    [Fact]
    public async Task ARecipeFileThatCantBeOpened_IsNamedWithoutItsFolder_InTheLog()
    {
        LogLines log = await OpenSaveAndRemove_WithAFolderForTheRecipeFile([]);

        Assert.NotEmpty(log.Lines);
        Assert.All(log.Lines, line => Assert.DoesNotContain(_recipesPath, line));
    }

    [Fact]
    public async Task Checking_ATableNameOrValueNameTooLong_IsRefused()
    {
        await OpenRomAsync();
        string longName = new('T', 101);

        await CheckAsync(Recipe("Long Base", longName, Part("Sample Advance", "add")));
        Assert.Equal(["A table's name can be up to 100 characters long."], LastCheck.Problems);

        await CheckAsync(new RecipeInfo("Long Part", ["Sample Timing"], [new RecipePartInfo(["Sample Advance", longName], "add", null)]));
        Assert.Equal(["A table's name can be up to 100 characters long."], LastCheck.Problems);

        await CheckAsync(Recipe("Long Value", "Sample Timing", Part("Sample Advance", "addTimes", new string('V', 101))));
        Assert.Equal(["The value's name can be up to 100 characters long."], LastCheck.Problems);

        // A value's name of 100 characters is still fine.
        await CheckAsync(Recipe("Long Value", "Sample Timing", Part("Sample Advance", "addTimes", new string('V', 100))));
        Assert.Empty(LastCheck.Problems);
    }

    [Fact]
    public async Task OnlyNamesGiven_CountTowardsTheNamesToTry()
    {
        await OpenRomAsync();
        // Twenty names and some left empty, as a builder with empty rows might send them.
        List<string> names = Enumerable.Range(1, 19).Select(i => $"Name {i}").ToList();
        names.Add("Sample Advance");
        names.AddRange(["", " ", ""]);
        List<string> baseNames = ["", "Sample Timing", " ", .. Enumerable.Range(1, 19).Select(i => $"Base {i}")];

        await CheckAsync(new RecipeInfo("With Blanks", baseNames, [new RecipePartInfo(names, "add", null)]));

        Assert.Empty(LastCheck.Problems);
    }

    [Fact]
    public async Task Checking_ATableNameOrValueNameOfExactly100Characters_IsFine()
    {
        await OpenRomAsync();
        string longestName = new('T', 100);

        // Spaces around the value's name don't count towards its length.
        await CheckAsync(new RecipeInfo("At The Limit", [longestName, "Sample Timing"],
            [new RecipePartInfo([longestName, "Sample Advance"], "addTimes", $"  {new string('V', 100)}  ")]));

        Assert.Empty(LastCheck.Problems);
    }

    [Fact]
    public async Task Removing_WithSpacesAroundTheName_RemovesIt()
    {
        await OpenRomAsync();

        await RemoveAsync("  Sample Total  ");

        Assert.Null(LastError);
        Assert.Equal("Removed Sample Total. The ROM wasn't changed.", LastState.Status);
        Assert.Equal(["No Base"], NamesInFile());
    }

    [Fact]
    public async Task ACheckThatFails_IsLoggedAsAWarning()
    {
        var log = new LogLines();
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, loggerFactory: log, recipesPath: _recipesPath);

        // No ROM is open, so it can't be checked.
        await session.RunAsync(new RomCommand("rom.checkCombined", Recipe: SamplePlus(), CheckId: "check 1"));

        Assert.Contains(log.Lines, line => line.StartsWith("Warning: Couldn't check a combined table", StringComparison.Ordinal));
    }

    // ---- What the builder page goes by ----

    // The page takes a save as done when the state's open table has the saved name, and the
    // listed recipe has the same names to try, ways and times as it sent. So they must come
    // back as sent.
    [Theory]
    [InlineData("Sent Total", null)]
    [InlineData("SAMPLE TOTAL", "Sample Total")]
    [InlineData("TOTAL TIMING CRUISE", "Total Timing Cruise")]
    public async Task AfterASave_TheOpenTableAndItsListedRecipe_AreAsThePageSentThem(string name, string? oldName)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "SH7058");
        await OpenRomAsync();
        var sent = new RecipeInfo(name, ["Other Base Name", "Sample Timing"],
        [
            new RecipePartInfo(["Other Advance Name", "Sample Advance"], "addTimes", "IAM"),
            new RecipePartInfo(["Sample Scalar"], "percent", null),
        ]);

        await SaveAsync(sent, oldName);

        Assert.Null(LastError);
        Assert.Equal(name, LastState.OpenTable);
        RecipeInfo listed = Listed(name)!.Recipe!;
        Assert.Equal(sent.Base, listed.Base);
        Assert.Equal(sent.Parts.Count, listed.Parts.Count);
        for (int i = 0; i < sent.Parts.Count; i++)
        {
            Assert.Equal(sent.Parts[i].Tables, listed.Parts[i].Tables);
            Assert.Equal(sent.Parts[i].Way, listed.Parts[i].Way);
            Assert.Equal(sent.Parts[i].Times, listed.Parts[i].Times);
        }
    }

    [Fact]
    public async Task ARefusedSave_SendsTheErrorBeforeTheState()
    {
        // The page keeps what was typed when the error comes, and the state after it mustn't
        // be taken for the save having gone through.
        await OpenRomAsync();
        int sentBefore = _sent.Count;

        await SaveAsync(SamplePlus(""));

        List<RomMessage> after = _sent.Skip(sentBefore).ToList();
        int error = after.FindIndex(message => message is RomErrorMessage);
        int state = after.FindLastIndex(message => message is RomStateMessage);
        Assert.True(error >= 0 && state > error);
        Assert.Null(LastState.OpenTable);
    }

    // ---- Saying whether a save or remove worked ----

    // The messages sent from the given one on, by their kinds, in order.
    private List<string> TypesSentSince(int first) => _sent.Skip(first).Select(message => message.Type).ToList();

    private RomCombinedDoneMessage LastDone => _sent.OfType<RomCombinedDoneMessage>().Last();

    [Fact]
    public async Task Saving_SaysItsDone_WithTheRequestId_BeforeTheState()
    {
        await OpenRomAsync();
        int first = _sent.Count;

        await _session.RunAsync(new RomCommand("rom.saveCombined", Recipe: SamplePlus(), RequestId: "save 1"));

        Assert.Equal(new RomCombinedDoneMessage("save 1", null), LastDone);
        // The knock marks for the table it opens come as it's opened, apart from these.
        Assert.Equal(["romCombinedDone", "romState", "romTable"], TypesSentSince(first).Where(type => type != "romKnocks"));
    }

    [Fact]
    public async Task Saving_WithAProblem_SaysWhy_AfterTheErrorAndBeforeTheState()
    {
        await OpenRomAsync();
        int first = _sent.Count;

        await _session.RunAsync(new RomCommand("rom.saveCombined", Recipe: SamplePlus(""), RequestId: "save 2"));

        Assert.Equal(new RomCombinedDoneMessage("save 2", "Give it a name."), LastDone);
        Assert.Equal(["error", "romCombinedDone", "romState"], TypesSentSince(first));
        Assert.Equal("Give it a name.", LastError!.Text);
    }

    [Fact]
    public async Task Saving_ForARomThatsNoLongerOpen_SaysWhy()
    {
        await OpenRomAsync();
        int romNumber = LastState.RomNumber;
        await OpenRomAsync();

        await _session.RunAsync(new RomCommand("rom.saveCombined", Recipe: SamplePlus(), RomNumber: romNumber, RequestId: "save 3"));

        Assert.Equal(new RomCombinedDoneMessage("save 3", "Another ROM was opened after this was sent, so it wasn't done."), LastDone);
        Assert.Equal(RecipesJson, File.ReadAllText(_recipesPath));
    }

    [Fact]
    public async Task Removing_SaysItsDone_WithTheRequestId()
    {
        await OpenRomAsync();
        int first = _sent.Count;

        await _session.RunAsync(new RomCommand("rom.removeCombined", Table: "Sample Total", RequestId: "remove 1"));

        Assert.Equal(new RomCombinedDoneMessage("remove 1", null), LastDone);
        Assert.Equal(["romCombinedDone", "romState"], TypesSentSince(first));
    }

    [Fact]
    public async Task Removing_ABuiltInOne_SaysWhyNot()
    {
        await OpenRomAsync();

        await _session.RunAsync(new RomCommand("rom.removeCombined", Table: "Total Timing Cruise", RequestId: "remove 2"));

        Assert.Equal(new RomCombinedDoneMessage("remove 2", "Total Timing Cruise is built into RomTrace, so it can't be removed."), LastDone);
    }

    [Fact]
    public async Task OtherCommands_SayNothingDone()
    {
        await OpenRomAsync();
        await CheckAsync(SamplePlus());
        await _session.RunAsync(new RomCommand("rom.undo"));

        Assert.Empty(_sent.OfType<RomCombinedDoneMessage>());
    }

    // The page waits for the answer before it closes the builder or says why not, so every way
    // a save or a remove can end must give one, exactly once.

    [Fact]
    public async Task Saving_WithNoRecipe_SaysWhy_Once()
    {
        await OpenRomAsync();
        int first = _sent.Count;

        await _session.RunAsync(new RomCommand("rom.saveCombined", RequestId: "save 4"));

        Assert.Equal(new RomCombinedDoneMessage("save 4", "The command has no recipe."), LastDone);
        Assert.Equal(["error", "romCombinedDone", "romState"], TypesSentSince(first));
    }

    [Fact]
    public async Task SavingAndRemoving_WhenTheFileCantBeRead_SayWhy()
    {
        await OpenRomAsync();
        File.WriteAllText(_recipesPath, "{ not json");

        await _session.RunAsync(new RomCommand("rom.saveCombined", Recipe: SamplePlus(), RequestId: "save 5"));
        RomCombinedDoneMessage saveDone = LastDone;
        await _session.RunAsync(new RomCommand("rom.removeCombined", Table: "Sample Total", RequestId: "remove 3"));

        Assert.Equal("save 5", saveDone.RequestId);
        Assert.StartsWith("Your combined tables couldn't be read, so the file was left as it is:", saveDone.Problem);
        Assert.Equal("remove 3", LastDone.RequestId);
        Assert.StartsWith("Your combined tables couldn't be read, so the file was left as it is:", LastDone.Problem);
        Assert.Equal(2, _sent.OfType<RomCombinedDoneMessage>().Count());
    }

    [Fact]
    public async Task Removing_WithNoRomOpen_SaysItsDone_BeforeTheState()
    {
        int first = _sent.Count;

        await _session.RunAsync(new RomCommand("rom.removeCombined", Table: "Sample Total", RequestId: "remove 4"));

        Assert.Equal(new RomCombinedDoneMessage("remove 4", null), LastDone);
        Assert.Equal(["romCombinedDone", "romState"], TypesSentSince(first));
        Assert.Equal(["No Base"], NamesInFile());
    }

    [Fact]
    public async Task Saving_WhenTheWorkedOutTableIsOpened_SaysItsDoneBeforeTheTableIsShown()
    {
        // The page closes the builder on the answer; the table it saved comes after, opened.
        await OpenRomAsync();
        int first = _sent.Count;

        await _session.RunAsync(new RomCommand("rom.saveCombined", Recipe: SamplePlus(), OldName: null, RomNumber: LastState.RomNumber, RequestId: "save 6"));

        List<RomMessage> after = _sent.Skip(first).ToList();
        int done = after.FindIndex(message => message is RomCombinedDoneMessage);
        int table = after.FindIndex(message => message is RomTableMessage { Name: "Sample Plus" });
        Assert.True(done >= 0 && table > done);
        Assert.Equal("Sample Plus", LastState.OpenTable);
    }

    // Keeps every line logged, with its level and exception, so a test can check what's in them.
    private sealed class LogLines : ILoggerFactory, ILogger
    {
        public List<string> Lines { get; } = [];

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
            lock (Lines)
            {
                // As the log file has it: the exception whole, with any inner one, as ToString gives it.
                Lines.Add($"{logLevel}: {formatter(state, exception)} {exception}");
            }
        }
    }
}
