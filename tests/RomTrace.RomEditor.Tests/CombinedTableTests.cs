namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Combined tables: Sample Timing as the base, with Sample Advance added on top, and the
/// recipes for them in table-stacks.json.
/// </summary>
/// <remarks>
/// Sample Timing's cells are 0, 5, 10 and 15, 20, 25, at loads 0.5, 1.0 and 1.5 and at 1000 and
/// 2000 rpm. Sample Advance is 1, 2 and 3, 4 at loads 0.5 and 1.5, at the same speeds. So at
/// Sample Timing's cells it adds 1, 1.5, 2 and 3, 3.5, 4.
/// </remarks>
public sealed class CombinedTableTests : IDisposable
{
    private readonly TestRom _testRom = new();

    public void Dispose() => _testRom.Dispose();

    private static readonly Recipe SampleRecipe = AdvanceRecipe("Sample Total", "Sample Timing", "Sample Advance");

    // A recipe in the shape of the first table-stacks.json: base + advance × IAM.
    private static Recipe AdvanceRecipe(string name, string baseTable, string advance) =>
        new(name, [baseTable], [new RecipePart([advance], PartWay.AddTimes, Recipes.Iam)]);

    private CombinedTable SampleTotal(RomImage rom) => CombinedTableFinder.FindAll(rom, [SampleRecipe], out _).Single();

    // The typed-in values with the IAM at this share of the advance.
    private static Dictionary<string, double> AtIam(double share) => new() { [TypedValueKeys.Iam] = share };

    // What's added to each cell at this IAM.
    private static List<double> Added(CombinedTable table, RomImage rom, double iam) =>
        table.ShownAs(rom, AtIam(iam)).Select(shown => shown.Added).ToList();

    // The path of a table-stacks.json with this text, in the test's own folder.
    private string WriteRecipesFile(string json)
    {
        string path = Path.Combine(_testRom.Folder, Recipes.FileName);
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void AddedValues_AreTheAdvance_AtTheBaseTablesAxisValues_TimesTheIam()
    {
        RomImage rom = _testRom.Open();
        CombinedTable total = SampleTotal(rom);

        Assert.Equal([1, 1.5, 2, 3, 3.5, 4], Added(total, rom, iam: 1));
        Assert.Equal([0.5, 0.75, 1, 1.5, 1.75, 2], Added(total, rom, iam: 0.5));
        Assert.Equal([1, 6.5, 12, 18, 23.5, 29], total.Totals(rom, total.ShownAs(rom, AtIam(1))));
        Assert.All(total.ShownAs(rom, AtIam(1)), shown => Assert.Equal(1, shown.Factor));
    }

    [Fact]
    public void WithNoIamTyped_AllOfTheAdvanceIsAdded()
    {
        RomImage rom = _testRom.Open();
        CombinedTable total = SampleTotal(rom);

        Assert.Equal([1, 1.5, 2, 3, 3.5, 4], total.ShownAs(rom, new Dictionary<string, double>()).Select(shown => shown.Added));
    }

    [Fact]
    public void TheIam_IsFoundIgnoringCapitals()
    {
        RomImage rom = _testRom.Open();
        var recipe = new Recipe("Total", ["Sample Timing"], [new RecipePart(["Sample Advance"], PartWay.AddTimes, "iam")]);
        CombinedTable total = CombinedTableFinder.FindAll(rom, [recipe], out _).Single();

        Assert.Equal([0.5, 0.75, 1, 1.5, 1.75, 2], Added(total, rom, iam: 0.5));
    }

    [Fact]
    public void AnAdvanceTableOneRowTall_GoesByTheBaseAxisThatMeasuresTheSame()
    {
        // A 2D advance by engine speed: Sample Advance's first two cells, 1 and 2, on its speed
        // axis, 1000 and 2000 rpm. Its one axis is across the top, but Sample Timing's speeds
        // are down the side, so each of its rows gets one value all along.
        RomImage withSampleAdvance = _testRom.Open();
        TableDefinition sampleAdvance = withSampleAdvance.FindTable("Sample Advance")!;
        var bySpeed = new TableDefinition
        {
            Name = "Advance By Speed",
            Category = "Timing",
            Kind = TableKind.Table2D,
            SizeX = 2,
            Cells = sampleAdvance.Cells! with { Count = 2 },
            XAxis = sampleAdvance.YAxis,
        };
        var rom = new ThirtyTwoBitRom("test.bin", TestRom.Bytes(), [.. withSampleAdvance.Tables, bySpeed]);

        CombinedTable total = CombinedTableFinder.FindAll(rom, [AdvanceRecipe("Total", "Sample Timing", "Advance By Speed")], out _).Single();

        Assert.Equal([1, 1, 1, 2, 2, 2], Added(total, rom, iam: 1));
    }

    [Fact]
    public void AnAdvanceTableWithItsAxesTheOtherWayRound_IsLinedUpByWhatTheyMeasure()
    {
        // Sample Advance with speed across the top and load down the side. Its cells, 1, 2 and
        // 3, 4, are now 1 at 1000 rpm and load 0.5, 2 at 2000 rpm and load 0.5, and so on.
        RomImage withSampleAdvance = _testRom.Open();
        TableDefinition sampleAdvance = withSampleAdvance.FindTable("Sample Advance")!;
        TableDefinition swapped = sampleAdvance with { Name = "Swapped", XAxis = sampleAdvance.YAxis, YAxis = sampleAdvance.XAxis };
        var rom = new ThirtyTwoBitRom("test.bin", TestRom.Bytes(), [.. withSampleAdvance.Tables, swapped]);

        CombinedTable total = CombinedTableFinder.FindAll(rom, [AdvanceRecipe("Total", "Sample Timing", "Swapped")], out _).Single();

        Assert.Equal([1, 2, 3, 2, 3, 4], Added(total, rom, iam: 1));
    }

    [Fact]
    public void FindAll_UsesTheFirstNameTheRomHas()
    {
        RomImage rom = _testRom.Open();
        var recipe = new Recipe("Sample Total", ["Not In This Rom", "Sample Timing"],
            [new RecipePart(["Nope", "Sample Advance"], PartWay.AddTimes, Recipes.Iam)]);

        CombinedTable total = CombinedTableFinder.FindAll(rom, [recipe], out _).Single();

        Assert.Equal("Sample Timing", total.Base.Name);
        Assert.Equal("Sample Advance", total.Parts.Single().Table.Name);
    }

    [Fact]
    public void FindAll_LeavesOutRecipesItCantMake_AndSaysWhy()
    {
        RomImage rom = _testRom.Open();
        Recipe[] recipes =
        [
            AdvanceRecipe("No Base", "Nope", "Sample Advance"),
            AdvanceRecipe("No Advance", "Sample Timing", "Nope"),
            new("None Of Them", ["Sample Timing"], [new RecipePart(["Nope", "Nor This"], PartWay.Add)]),
            AdvanceRecipe("A Switch", "Sample Timing", "sample switch"),
            AdvanceRecipe("sample LIMIT", "Sample Timing", "Sample Advance"), // the ROM has a table called that, in other capitals
            AdvanceRecipe("Itself", "Sample Timing", "Sample Timing"),
            new("Twice", ["Sample Timing"], [new RecipePart(["Sample Advance"], PartWay.Add), new RecipePart(["Sample Advance"], PartWay.Add)]),
            AdvanceRecipe("Fixed Labels", "Sample Timing", "Sample Limit"),  // its axis has labels that aren't numbers
        ];

        Assert.Empty(CombinedTableFinder.FindAll(rom, recipes, out List<UnavailableCombinedTable> unavailable));

        // Why each can't be worked out. Not for the one whose base the ROM hasn't got: that isn't listed.
        Assert.Equal(
        [
            "No Advance: This ROM hasn't got Nope.",
            "None Of Them: This ROM hasn't got any of Nope, Nor This.",
            "A Switch: sample switch is a switch, so it has no values to work with.",
            "sample LIMIT: The ROM has a table of its own called sample LIMIT.",
            "Itself: Sample Timing is picked twice.",
            "Twice: Sample Advance is picked twice.",
            "Fixed Labels: Sample Limit's Limit axis has labels that aren't numbers, so it can't be lined up or typed in.",
        ], unavailable.Select(u => $"{u.Recipe.Name}: {u.Reason}"));
    }

    [Fact]
    public void ChangingTheTotal_ChangesTheBase_SoTheTotalIsWhatWasAskedFor()
    {
        RomImage rom = _testRom.Open();
        CombinedTable total = SampleTotal(rom);
        List<FactorAndAdded> shownAs = total.ShownAs(rom, AtIam(1));

        // Cell 1 adds 1.5, so a total of 10 needs a base of 8.5.
        ValueEditor.Set(rom, total.Base.Cells!, [1], 10, shownAs);
        Assert.Equal(8.5, rom.ReadValue(total.Base.Cells!, 1));
        Assert.Equal(10, total.Totals(rom, total.ShownAs(rom, AtIam(1)))[1]);

        // Doubling cell 0's total of 1 makes it 2: a base of 1.
        ValueEditor.MultiplyBy(rom, total.Base.Cells!, [0], 2, shownAs);
        Assert.Equal(1, rom.ReadValue(total.Base.Cells!, 0));

        // The advance stays as it was.
        Assert.Equal([1, 2, 3, 4], rom.ReadAllValues(total.Parts.Single().Table.Cells!));
    }

    [Fact]
    public void Formula_SaysHowItsWorkedOut()
    {
        RomImage rom = _testRom.Open();

        Assert.Equal("Sample Timing + Sample Advance × IAM", SampleTotal(rom).Formula);
    }

    [Fact]
    public void Load_WithNoFile_GivesTheBuiltInRecipes()
    {
        Assert.Equal(Recipes.BuiltIn, Recipes.Load(null));
        Assert.Equal(Recipes.BuiltIn, Recipes.Load(Path.Combine(_testRom.Folder, "not-there.json")));
    }

    [Fact]
    public void AnOldFile_AndTheSameRecipeInVersion2_GiveTheSameTotals()
    {
        RomImage rom = _testRom.Open();
        Recipe old = Recipes.Load(WriteRecipesFile("""
            { "stacks": [ { "name": "Made Up Total", "base": ["Sample Timing"], "advance": ["Not Here", "Sample Advance"] } ] }
            """)).Single(s => s.Name == "Made Up Total");
        Recipe version2 = Recipes.Load(WriteRecipesFile("""
            { "formatVersion": 2, "stacks": [ { "name": "Made Up Total", "base": ["Sample Timing"],
              "parts": [ { "tables": ["Not Here", "Sample Advance"], "way": "addTimes", "times": "IAM" } ] } ] }
            """)).Single(s => s.Name == "Made Up Total");

        CombinedTable oldTotal = CombinedTableFinder.FindAll(rom, [old], out _).Single();
        CombinedTable version2Total = CombinedTableFinder.FindAll(rom, [version2], out _).Single();

        foreach (double iam in new[] { 0, 0.3, 1 })
        {
            Assert.Equal(oldTotal.Totals(rom, oldTotal.ShownAs(rom, AtIam(iam))), version2Total.Totals(rom, version2Total.ShownAs(rom, AtIam(iam))));
        }
        Assert.Equal(oldTotal.Formula, version2Total.Formula);
    }

    [Fact]
    public void Load_TwoRecipesInTheFileWhoseNamesDifferOnlyInCapitals_KeepsTheLastOne()
    {
        string path = WriteRecipesFile("""
            {
              "formatVersion": 2,
              "stacks": [
                { "name": "Made Up Total", "base": ["First Base"], "advance": ["Made Up Advance"] },
                { "name": "MADE UP total", "base": ["Second Base"], "advance": ["Made Up Advance"] }
              ]
            }
            """);

        List<Recipe> recipes = Recipes.Load(path);

        Recipe kept = Assert.Single(recipes, s => string.Equals(s.Name, "made up total", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["Second Base"], kept.Base);
    }

    [Fact]
    public void Load_TheWayAndTimes_AreReadWhateverTheirCapitals_AndTimesIsTrimmed()
    {
        string path = WriteRecipesFile("""
            { "formatVersion": 2, "stacks": [ { "name": "Made Up Total", "base": ["B"], "parts": [
              { "tables": ["A"], "way": "ADDTIMES", "times": "  iam " }, { "tables": ["C"], "way": "Percent" } ] } ] }
            """);

        Recipe recipe = Recipes.Load(path).Single(s => s.Name == "Made Up Total");

        Assert.Equal(PartWay.AddTimes, recipe.Parts[0].Way);
        Assert.Equal("iam", recipe.Parts[0].Times);
        Assert.Equal(PartWay.Percent, recipe.Parts[1].Way);
    }

    [Fact]
    public void Load_AnOldFile_ReadsEachAdvanceAsOnePartTimesTheIam()
    {
        string path = WriteRecipesFile("""
            { "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Advance A", "Advance B"] } ] }
            """);

        Recipe recipe = Recipes.Load(path).Single(s => s.Name == "Sample Total");

        Assert.Equal(["Sample Timing"], recipe.Base);
        RecipePart part = Assert.Single(recipe.Parts);
        Assert.Equal(["Advance A", "Advance B"], part.Tables);
        Assert.Equal(PartWay.AddTimes, part.Way);
        Assert.Equal("IAM", part.Times);
    }

    [Fact]
    public void Load_AVersion2File_ReadsItsPartsInOrder()
    {
        string path = WriteRecipesFile("""
            {
              "formatVersion": 2,
              "stacks": [
                {
                  "name": "Made Up Total",
                  "base": ["Made Up Base"],
                  "parts": [
                    { "tables": ["Made Up Advance A", "Made Up Advance B"], "way": "addTimes", "times": "IAM" },
                    { "tables": ["Made Up Comp"], "way": "add" },
                    { "tables": ["Made Up Temp Comp"], "way": "percent" },
                    { "tables": ["Made Up Mult"], "way": "Multiply", "times": "ignored" }
                  ]
                }
              ]
            }
            """);

        Recipe recipe = Recipes.Load(path).Single(s => s.Name == "Made Up Total");

        Assert.Equal(
        [
            new RecipePart(["Made Up Advance A", "Made Up Advance B"], PartWay.AddTimes, "IAM"),
            new RecipePart(["Made Up Comp"], PartWay.Add),
            new RecipePart(["Made Up Temp Comp"], PartWay.Percent),
            new RecipePart(["Made Up Mult"], PartWay.Multiply),
        ], recipe.Parts, new RecipePartComparer());
    }

    [Fact]
    public void Load_AVersion2File_CanHaveOldRecipesAndNewOnes()
    {
        string path = WriteRecipesFile("""
            {
              "formatVersion": 2,
              "stacks": [
                { "name": "Old Kind", "base": ["Made Up Base"], "advance": ["Made Up Advance"] },
                { "name": "New Kind", "base": ["Made Up Base"], "parts": [ { "tables": ["Made Up Comp"], "way": "add" } ] }
              ]
            }
            """);

        List<Recipe> recipes = Recipes.Load(path);

        Assert.Equal(PartWay.AddTimes, recipes.Single(s => s.Name == "Old Kind").Parts.Single().Way);
        Assert.Equal(PartWay.Add, recipes.Single(s => s.Name == "New Kind").Parts.Single().Way);
    }

    [Fact]
    public void Load_ARecipeWithBothAdvanceAndParts_SaysSo()
    {
        string path = WriteRecipesFile("""
            { "formatVersion": 2, "stacks": [ { "name": "Both", "base": ["B"], "advance": ["A"], "parts": [ { "tables": ["C"], "way": "add" } ] } ] }
            """);

        var error = Assert.Throws<InvalidDataException>(() => Recipes.Load(path));
        Assert.Equal($"\"Both\" in {Path.GetFileName(path)} has both \"advance\" and \"parts\". Give it one or the other.", error.Message);
    }

    [Fact]
    public void Load_AFileFromANewerRomTrace_IsntRead()
    {
        string path = WriteRecipesFile("""
            { "formatVersion": 3, "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] } ] }
            """);

        var error = Assert.Throws<InvalidDataException>(() => Recipes.Load(path));
        Assert.Equal($"{Path.GetFileName(path)} was written by a newer RomTrace (format version 3), so only the built-in combined tables are shown.", error.Message);
    }

    [Fact]
    public void Load_AddsTheUsersRecipes_AndOneNamedLikeABuiltInOneIsUsedInstead_IgnoringCapitals()
    {
        string path = WriteRecipesFile("""
            {
              "stacks": [
                { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] },
                { "name": "TOTAL TIMING cruise", "base": ["My Base"], "advance": ["My Advance"] }
              ]
            }
            """);

        List<Recipe> recipes = Recipes.Load(path);

        Assert.Equal(Recipes.BuiltIn.Count + 1, recipes.Count);
        Assert.Equal(["Sample Timing"], recipes.Single(s => s.Name == "Sample Total").Base);
        Assert.DoesNotContain(recipes, s => s.Name == "Total Timing Cruise");
        Assert.Equal(["My Base"], recipes.Single(s => s.Name == "TOTAL TIMING cruise").Base);
    }

    [Fact]
    public void Load_SaysWhereEachRecipeComesFrom()
    {
        // Two in the file replace one built-in one: the last is still the user's copy of it.
        string path = WriteRecipesFile("""
            {
              "stacks": [
                { "name": "Made Up Total", "base": ["Made Up Base"], "advance": ["Made Up Advance"] },
                { "name": "Total Timing Cruise", "base": ["First Copy"], "advance": ["Made Up Advance"] },
                { "name": "TOTAL TIMING cruise", "base": ["Second Copy"], "advance": ["Made Up Advance"] }
              ]
            }
            """);

        List<Recipe> recipes = Recipes.Load(path);

        Assert.Equal(RecipeKind.Own, recipes.Single(s => s.Name == "Made Up Total").Kind);
        Assert.Equal(RecipeKind.ChangedBuiltIn, recipes.Single(s => s.Name == "TOTAL TIMING cruise").Kind);
        Assert.Equal(RecipeKind.BuiltIn, recipes.Single(s => s.Name == "Total Timing Non-Cruise").Kind);
        Assert.Equal("changedBuiltIn", Recipes.KindName(RecipeKind.ChangedBuiltIn));
        Assert.Equal("builtIn", Recipes.KindName(RecipeKind.BuiltIn));
        Assert.Equal("own", Recipes.KindName(RecipeKind.Own));
    }

    [Theory]
    [InlineData("""{ "stacks": [ { "name": "No Advance", "base": ["Sample Timing"] } ] }""")]
    [InlineData("""{ "stacks": [ { "base": ["Sample Timing"], "advance": ["Sample Advance"] } ] }""")]
    [InlineData("""{ "stacks": [ { "name": "Empty Advance", "base": ["Sample Timing"], "advance": [] } ] }""")]
    [InlineData("""{ "stacks": [ null ] }""")]
    [InlineData("""{ "stacks": [""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "No Parts", "base": ["B"], "parts": [] } ] }""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "Null Part", "base": ["B"], "parts": [ null ] } ] }""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "No Tables", "base": ["B"], "parts": [ { "way": "add" } ] } ] }""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "No Way", "base": ["B"], "parts": [ { "tables": ["C"] } ] } ] }""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "Odd Way", "base": ["B"], "parts": [ { "tables": ["C"], "way": "divide" } ] } ] }""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "No Times", "base": ["B"], "parts": [ { "tables": ["C"], "way": "addTimes" } ] } ] }""")]
    [InlineData("""{ "formatVersion": 0, "stacks": [] }""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "Blank Way", "base": ["B"], "parts": [ { "tables": ["C"], "way": " " } ] } ] }""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "Blank Times", "base": ["B"], "parts": [ { "tables": ["C"], "way": "addTimes", "times": "  " } ] } ] }""")]
    [InlineData("""{ "formatVersion": 2, "stacks": [ { "name": "Empty Tables", "base": ["B"], "parts": [ { "tables": [], "way": "add" } ] } ] }""")]
    public void Load_AFileThatIsntRight_SaysSo(string json)
    {
        string path = WriteRecipesFile(json);

        var error = Assert.Throws<InvalidDataException>(() => Recipes.Load(path));
        // Only the file is named, not the folder it's in.
        Assert.Contains(Path.GetFileName(path), error.Message);
        Assert.DoesNotContain(Path.GetDirectoryName(path)!, error.Message);
    }

    // Parts hold lists, which records compare by reference, so their names are compared here.
    private sealed class RecipePartComparer : IEqualityComparer<RecipePart>
    {
        public bool Equals(RecipePart? a, RecipePart? b) =>
            a is not null && b is not null && a.Tables.SequenceEqual(b.Tables) && a.Way == b.Way && a.Times == b.Times;

        public int GetHashCode(RecipePart part) => part.Way.GetHashCode();
    }
}
