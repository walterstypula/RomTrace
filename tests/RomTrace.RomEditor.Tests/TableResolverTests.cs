using System.Text.Json;

namespace RomTrace.RomEditor.Tests;

public sealed class TableResolverTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly ResolvedTables _resolved;
    private readonly RomImage _rom;

    public TableResolverTests()
    {
        byte[] bytes = TestRom.Bytes();
        FoundDefinition found = new RomDefinitionFinder(TestRom.DefinitionFormats).Find(_testRom.DefinitionFolder, bytes);
        _resolved = TableResolver.Resolve(found.Chain, bytes.Length);
        _rom = new ThirtyTwoBitRom("test.bin", bytes, _resolved.Tables);
    }

    public void Dispose() => _testRom.Dispose();

    private TableDefinition Table(string name) => _rom.FindTable(name) ?? throw new InvalidOperationException($"No table {name}");

    private List<string> Values(StoredValues values) =>
        Enumerable.Range(0, values.Count).Select(i => values.Scaling.Show(_rom.ReadValue(values, i))).ToList();

    [Fact]
    public void Resolve_KeepsOnlyTablesTheRomHasAnAddressFor()
    {
        Assert.Equal(
            ["Sample Timing", "Sample Advance", "Sample Limit", "Sample Row", "sample switch", "Sample Read Only", "Checksum Fix", "Sample Scalar"],
            _resolved.Tables.Select(t => t.Name));
        Assert.Null(_rom.FindTable("Not In This Rom"));
    }

    [Fact]
    public void Resolve_SaysWhichTablesWereLeftOut_AndWhy()
    {
        Assert.Equal(
            [
                "Bad Table: RomTrace can't show a table of type \"4D\".",
                "Bad Formula: Expected a number at position 2 in \"x*y\".",
                "Past The End: it would run past the end of the file.",
            ],
            _resolved.LeftOut);
    }

    [Fact]
    public void Table3D_ReadsRowByRow_WithItsAxes()
    {
        TableDefinition timing = Table("Sample Timing");

        Assert.Equal(TableKind.Table3D, timing.Kind);
        Assert.Equal("Timing", timing.Category);
        Assert.Equal("Made-up timing.", timing.Description);
        Assert.Equal((3, 2), (timing.SizeX, timing.SizeY));
        Assert.Equal(["0.0", "5.0", "10.0", "15.0", "20.0", "25.0"], Values(timing.Cells!));
        Assert.Equal("degrees", timing.Cells!.Scaling.Units);

        Assert.Equal("Engine Load", timing.XAxis!.Name);
        Assert.Equal("P1", timing.XAxis.LogParam);
        Assert.Equal(["0.50", "1.00", "1.50"], Values(timing.XAxis.Values!));

        Assert.Equal("Engine Speed", timing.YAxis!.Name);
        Assert.Equal("rpm", timing.YAxis.Units);
        Assert.Equal(["1000", "2000"], Values(timing.YAxis.Values!));
    }

    [Fact]
    public void Table2D_WithAStaticYAxis_IsStillARow_WithItsLabelsAcrossTheTop()
    {
        TableDefinition limit = Table("Sample Limit");

        Assert.Equal(TableKind.Table2D, limit.Kind);
        Assert.Equal((2, 1), (limit.SizeX, limit.SizeY));
        Assert.Equal(["-5.0", "120.0"], Values(limit.Cells!));
        Assert.Equal(["Low", "High"], limit.XAxis!.Labels);
        Assert.Null(limit.XAxis.Values);
        Assert.Null(limit.YAxis);
    }

    [Fact]
    public void Table2D_WithAnXAxis_IsARow()
    {
        TableDefinition row = Table("Sample Row");

        Assert.Equal((3, 1), (row.SizeX, row.SizeY));
        Assert.Equal(["1", "2", "3"], Values(row.Cells!));
        Assert.Equal(["1", "2", "3"], Values(row.XAxis!.Values!));
        Assert.Equal("Other", row.Category); // the definition has none
    }

    [Fact]
    public void AChain_LaysEachRomOverItsBase()
    {
        // The middle ROM changes the description and adds a table of its own.
        Assert.Equal("Changed in the middle.", Table("Sample Limit").Description);
        TableDefinition scalar = Table("Sample Scalar");
        Assert.Equal(["3.25"], Values(scalar.Cells!));
        Assert.Equal("float", scalar.Cells!.Storage.Name);
    }

    [Fact]
    public void Switch_HasItsStates_AndKnowsWhichOneItsIn()
    {
        TableDefinition sampleSwitch = Table("sample switch"); // the ROM writes the name in lower case, and its spelling wins

        Assert.Equal(TableKind.Switch, sampleSwitch.Kind);
        Assert.Equal(["on", "off"], sampleSwitch.States.Select(s => s.Name));
        Assert.Equal((0x1A0, 2), (sampleSwitch.SwitchAddress, sampleSwitch.SwitchSize));
        Assert.Equal("on", _rom.SwitchState(sampleSwitch));
        Assert.False(sampleSwitch.IsChecksum);
        Assert.True(Table("Checksum Fix").IsChecksum);
    }

    [Fact]
    public void ASwitchStateLongerThanItsSize_CountsAllItsBytes()
    {
        var rom = new DefinitionRom
        {
            Tables =
            [
                new DefinitionTable
                {
                    Type = "Switch",
                    Name = "Long Switch",
                    StorageAddress = "0",
                    SizeY = 2,
                    States = [new DefinitionState { Name = "on", Data = "01 02 03 04" }],
                },
            ],
        };

        Assert.Equal(4, TableResolver.Resolve([rom], fileLength: 16).Tables.Single().SwitchSize);

        // So a file too short for all four bytes leaves it out.
        Assert.Empty(TableResolver.Resolve([rom], fileLength: 3).Tables);
    }

    [Fact]
    public void AChecksumTable_KeepsTheSizeItsGiven_EvenIfItsStateIsLonger()
    {
        var rom = new DefinitionRom
        {
            Tables =
            [
                new DefinitionTable
                {
                    Type = "Switch",
                    Name = "Checksum Fix",
                    StorageAddress = "0",
                    SizeY = 12,
                    States = [new DefinitionState { Name = "on", Data = string.Join(" ", Enumerable.Repeat("00", 24)) }],
                },
            ],
        };

        Assert.Equal(12, TableResolver.Resolve([rom], fileLength: 64).Tables.Single().SwitchSize);
    }

    [Fact]
    public void AStaticAxis_WithAFormulaThatCantBeRead_IsStillShown()
    {
        var rom = new DefinitionRom
        {
            Tables =
            [
                new DefinitionTable
                {
                    Type = "2D",
                    Name = "Labelled",
                    StorageAddress = "0",
                    SizeY = 2,
                    Tables =
                    [
                        new DefinitionTable
                        {
                            Type = "Static Y Axis",
                            Name = "Gear",
                            Data = ["1st", "2nd"],
                            Scalings = [new DefinitionScaling { Units = "gear", Expression = "x*y" }],
                        },
                    ],
                },
            ],
        };

        ResolvedTables resolved = TableResolver.Resolve([rom], fileLength: 16);

        Assert.Empty(resolved.LeftOut);
        Axis axis = resolved.Tables.Single().XAxis!;
        Assert.Equal("gear", axis.Units);
        Assert.Equal(["1st", "2nd"], axis.Labels);
    }

    [Fact]
    public void AStaticAxis_WithMoreLabelsThanTheTableHas_KeepsOnlyTheTablesOnes()
    {
        var rom = new DefinitionRom
        {
            Tables =
            [
                new DefinitionTable
                {
                    Type = "2D",
                    Name = "Labelled",
                    StorageAddress = "0",
                    SizeY = 2,
                    Tables = [new DefinitionTable { Type = "Static Y Axis", Name = "Gear", Data = ["1st", "2nd", "3rd"] }],
                },
            ],
        };

        Axis axis = TableResolver.Resolve([rom], fileLength: 16).Tables.Single().XAxis!;

        Assert.Equal(["1st", "2nd"], axis.Labels);
    }

    [Fact]
    public void ATableAtAnAddressNearTheTopOfTheIntRange_IsLeftOut_RatherThanWrappingRound()
    {
        // Worked out as an int, the end of each would wrap round to a negative number and
        // look as if it were inside the file.
        var rom = new DefinitionRom
        {
            Tables =
            [
                new DefinitionTable
                {
                    Type = "2D",
                    Name = "Far Row",
                    StorageAddress = "0x7FFFFFF0",
                    StorageType = "uint16",
                    SizeY = 16,
                    Scalings = [new DefinitionScaling { Units = "made", Expression = "x", ToByte = "x" }],
                },
                new DefinitionTable
                {
                    Type = "Switch",
                    Name = "Far Switch",
                    StorageAddress = "0x7FFFFFFE",
                    SizeY = 4,
                    States = [new DefinitionState { Name = "on", Data = "01 02 03 04" }],
                },
            ],
        };

        ResolvedTables resolved = TableResolver.Resolve([rom], fileLength: 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal(
            ["Far Row: it would run past the end of the file.", "Far Switch: it would run past the end of the file."],
            resolved.LeftOut);
    }

    // A made-up ROM with one row of two values, whose scaling has these limits.
    private static DefinitionRom RomWithScalingLimits(double? min, double? max) => new()
    {
        Tables =
        [
            new DefinitionTable
            {
                Type = "2D",
                Name = "Limited",
                StorageAddress = "0",
                SizeY = 2,
                Scalings = [new DefinitionScaling { Units = "kPa", Expression = "x", ToByte = "x", Min = min, Max = max }],
            },
        ],
    };

    [Fact]
    public void AScalingsMinAndMax_GoWithTheTable()
    {
        ResolvedTables resolved = TableResolver.Resolve([RomWithScalingLimits(min: -5, max: 120)], fileLength: 16);

        Scaling scaling = resolved.Tables.Single().Cells!.Scaling;
        Assert.Equal(-5, scaling.Min);
        Assert.Equal(120, scaling.Max);
    }

    [Fact]
    public void AScalingWhoseMinIsMoreThanItsMax_LeavesTheTableOut()
    {
        ResolvedTables resolved = TableResolver.Resolve([RomWithScalingLimits(min: 10, max: 2)], fileLength: 16);

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Limited: its scaling's min (10) is more than its max (2)."], resolved.LeftOut);
    }

    [Theory]
    [InlineData(double.NaN, null, "Limited: its scaling's min (NaN) isn't a number RomTrace can keep to.")]
    [InlineData(null, double.PositiveInfinity, "Limited: its scaling's max (Infinity) isn't a number RomTrace can keep to.")]
    [InlineData(double.NegativeInfinity, 5.0, "Limited: its scaling's min (-Infinity) isn't a number RomTrace can keep to.")]
    public void AScalingWhoseMinOrMaxIsntAFiniteNumber_LeavesTheTableOut(double? min, double? max, string why)
    {
        ResolvedTables resolved = TableResolver.Resolve([RomWithScalingLimits(min, max)], fileLength: 16);

        Assert.Empty(resolved.Tables);
        Assert.Equal([why], resolved.LeftOut);
    }

    [Fact]
    public void AnAxisWhoseElementsDontMatchTheTable_LeavesTheTableOut()
    {
        ResolvedTables resolved = TableResolver.Resolve([RomWithAxisElements(3)], fileLength: 16);

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Row: its axis \"Load\" has 3 values, but the table has 2 that way."], resolved.LeftOut);
    }

    [Fact]
    public void AnAxisWhoseElementsMatchTheTable_IsRead()
    {
        ResolvedTables resolved = TableResolver.Resolve([RomWithAxisElements(2)], fileLength: 16);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(2, resolved.Tables.Single().XAxis!.Values!.Count);
    }

    [Fact]
    public void Table2D_WithAYAxis_IsStillARow_WithItsAxisAcrossTheTop()
    {
        TableDefinition row = TableResolver.Resolve([RomWithAxisElements(2, axisType: "Y Axis")], fileLength: 16).Tables.Single();

        Assert.Equal((2, 1), (row.SizeX, row.SizeY));
        Assert.Equal(8, row.XAxis!.Values!.Address);
        Assert.Equal(2, row.XAxis.Values.Count);
        Assert.Null(row.YAxis);
    }

    [Fact]
    public void Table2D_WithNoAxis_IsARow()
    {
        var rom = new DefinitionRom
        {
            Tables = [new DefinitionTable { Type = "2D", Name = "Plain", StorageAddress = "0", SizeY = 4 }],
        };

        TableDefinition plain = TableResolver.Resolve([rom], fileLength: 16).Tables.Single();

        Assert.Equal((4, 1), (plain.SizeX, plain.SizeY));
        Assert.Null(plain.XAxis);
        Assert.Null(plain.YAxis);
    }

    // A 2D table two values long, with an axis (an X axis unless it says otherwise) that says it
    // has this many values.
    private static DefinitionRom RomWithAxisElements(int elements, string axisType = "X Axis") => new()
    {
        Tables =
        [
            new DefinitionTable
            {
                Type = "2D",
                Name = "Row",
                StorageAddress = "0",
                SizeX = 2,
                Tables = [new DefinitionTable { Type = axisType, Name = "Load", StorageAddress = "8", Elements = elements }],
            },
        ],
    };

    [Fact]
    public void ATableWithoutAToByteFormula_CantBeConvertedBack()
    {
        Assert.False(Table("Sample Read Only").Cells!.Scaling.CanConvertBack);
    }

    // A 2D table two values long at address 0, with an X axis at 8 called "Load".
    private static DefinitionTable RowWithAnAxis(string name, string? problem = null, string? axisProblem = null) => new()
    {
        Type = "2D",
        Name = name,
        StorageAddress = "0",
        SizeX = 2,
        Problem = problem,
        Tables = [new DefinitionTable { Type = "X Axis", Name = "Load", StorageAddress = "8", Problem = axisProblem }],
    };

    [Fact]
    public void ATableWithAProblem_IsLeftOut_WithItsReason_AndTheOthersAreKept()
    {
        var rom = new DefinitionRom
        {
            Tables = [RowWithAnAxis("Broken", problem: "it has swapxy=\"true\", which RomTrace can't show yet."), RowWithAnAxis("Fine")],
        };

        ResolvedTables resolved = TableResolver.Resolve([rom], fileLength: 16);

        Assert.Equal(["Fine"], resolved.Tables.Select(table => table.Name));
        Assert.Equal(["Broken: it has swapxy=\"true\", which RomTrace can't show yet."], resolved.LeftOut);
    }

    [Fact]
    public void AnAxisWithAProblem_LeavesItsTableOut_NamingTheAxis()
    {
        var rom = new DefinitionRom { Tables = [RowWithAnAxis("Row", axisProblem: "line 9 of made.xml: elements=\"x\" isn't a whole number.")] };

        ResolvedTables resolved = TableResolver.Resolve([rom], fileLength: 16);

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Row: its axis \"Load\": line 9 of made.xml: elements=\"x\" isn't a whole number."], resolved.LeftOut);
    }

    [Fact]
    public void ASwitchWithAProblem_IsLeftOut_WithItsReason()
    {
        var rom = new DefinitionRom
        {
            Tables =
            [
                new DefinitionTable
                {
                    Type = "Switch",
                    Name = "Made Switch",
                    StorageAddress = "0",
                    SizeY = 1,
                    States = [new DefinitionState { Name = "on", Data = "01" }],
                    Problem = "it has flipx=\"1\", which RomTrace can't show yet.",
                },
            ],
        };

        ResolvedTables resolved = TableResolver.Resolve([rom], fileLength: 16);

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Made Switch: it has flipx=\"1\", which RomTrace can't show yet."], resolved.LeftOut);
    }

    [Fact]
    public void ABasesTableProblem_IsKept_WhenTheRomGivesOnlyAnAddress()
    {
        var baseRom = new DefinitionRom { Tables = [RowWithAnAxis("Row", problem: "a made-up problem.") with { StorageAddress = null }] };
        var rom = new DefinitionRom
        {
            Base = "MADEBASE",
            Tables = [new DefinitionTable { Name = "Row", StorageAddress = "0" }],
        };

        ResolvedTables resolved = TableResolver.Resolve([rom, baseRom], fileLength: 16);

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Row: a made-up problem."], resolved.LeftOut);
    }

    [Fact]
    public void ABasesAxisProblem_IsKept_WhenTheRomGivesOnlyTheAxisAddress()
    {
        // The ROM's axis has no name of its own; the base's name is the one shown.
        var baseRom = new DefinitionRom { Tables = [RowWithAnAxis("Row", axisProblem: "a made-up problem.") with { StorageAddress = null }] };
        var rom = new DefinitionRom
        {
            Base = "MADEBASE",
            Tables =
            [
                new DefinitionTable
                {
                    Name = "Row",
                    StorageAddress = "0",
                    Tables = [new DefinitionTable { Type = "X Axis", StorageAddress = "8" }],
                },
            ],
        };

        ResolvedTables resolved = TableResolver.Resolve([rom, baseRom], fileLength: 16);

        Assert.Equal(["Row: its axis \"Load\": a made-up problem."], resolved.LeftOut);
    }

    [Fact]
    public void ARomsAxisProblem_OverACleanBaseAxis_LeavesTheTableOut()
    {
        var baseRom = new DefinitionRom { Tables = [RowWithAnAxis("Row") with { StorageAddress = null }] };
        var rom = new DefinitionRom
        {
            Base = "MADEBASE",
            Tables =
            [
                new DefinitionTable
                {
                    Name = "Row",
                    StorageAddress = "0",
                    Tables = [new DefinitionTable { Type = "X Axis", StorageAddress = "8", Problem = "a made-up problem." }],
                },
            ],
        };

        ResolvedTables resolved = TableResolver.Resolve([rom, baseRom], fileLength: 16);

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Row: its axis \"Load\": a made-up problem."], resolved.LeftOut);
    }

    [Fact]
    public void ARomsTableProblem_IsKept_OverABaseWithout()
    {
        var baseRom = new DefinitionRom { Tables = [RowWithAnAxis("Row") with { StorageAddress = null }] };
        var rom = new DefinitionRom
        {
            Base = "MADEBASE",
            Tables = [new DefinitionTable { Name = "Row", StorageAddress = "0", Problem = "a made-up problem." }],
        };

        ResolvedTables resolved = TableResolver.Resolve([rom, baseRom], fileLength: 16);

        Assert.Equal(["Row: a made-up problem."], resolved.LeftOut);
    }

    [Fact]
    public void ABasesTableWithAProblem_ThatTheRomHasNoAddressFor_IsntListed()
    {
        // The ROM doesn't have the table, so what's wrong with it doesn't matter.
        var baseRom = new DefinitionRom
        {
            Tables = [RowWithAnAxis("Not In This Rom", problem: "a made-up problem.") with { StorageAddress = null }, RowWithAnAxis("Row") with { StorageAddress = null }],
        };
        var rom = new DefinitionRom
        {
            Base = "MADEBASE",
            Tables = [new DefinitionTable { Name = "Row", StorageAddress = "0" }],
        };

        ResolvedTables resolved = TableResolver.Resolve([rom, baseRom], fileLength: 16);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(["Row"], resolved.Tables.Select(table => table.Name));
    }

    [Fact]
    public void AProblem_IsNeverWrittenToOrReadFromJson()
    {
        // Written without its reason, a table with a problem would open from the JSON as if
        // nothing were wrong; and a JSON file never says a table has one.
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        string written = JsonSerializer.Serialize(new DefinitionTable { Name = "Row", Problem = "a made-up problem." }, options);
        DefinitionTable? read = JsonSerializer.Deserialize<DefinitionTable>("""{ "name": "Row", "problem": "a made-up problem." }""", options);

        Assert.DoesNotContain("\"problem\"", written);
        Assert.Null(read!.Problem);
    }

    private static ResolvedTables ResolveJson(string tableJson)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        DefinitionRom rom = JsonSerializer.Deserialize<DefinitionRom>("{ \"tables\": [ " + tableJson + " ] }", options)!;
        return TableResolver.Resolve([rom], fileLength: 16);
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"sizeX\": 1")]
    [InlineData(", \"sizeY\": 1")]
    [InlineData(", \"sizeX\": 1, \"sizeY\": 1")]
    public void AJson1DTable_WithNoSizeOrASizeOfOne_IsOneValue(string size)
    {
        ResolvedTables resolved = ResolveJson("{ \"type\": \"1D\", \"name\": \"Made One\", \"storageAddress\": \"4\", \"storageType\": \"uint8\"" + size + " }");

        TableDefinition one = resolved.Tables.Single();
        Assert.Empty(resolved.LeftOut);
        Assert.Equal((1, 1), (one.SizeX, one.SizeY));
        Assert.Equal(1, one.Cells!.Count);
        Assert.Null(one.XAxis);
        Assert.Null(one.YAxis);
    }

    [Theory]
    [InlineData(", \"sizeX\": 2")]
    [InlineData(", \"sizeY\": 4")]
    [InlineData(", \"tables\": [ { \"type\": \"X Axis\", \"storageAddress\": \"8\", \"elements\": 1 } ]")]
    public void AJson1DTable_WithMoreThanOneValue_OrAnAxis_IsLeftOut(string extra)
    {
        ResolvedTables resolved = ResolveJson("{ \"type\": \"1D\", \"name\": \"Made One\", \"storageAddress\": \"4\", \"storageType\": \"uint8\"" + extra + " }");

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Made One: it's a 1D table with more than one value, an axis or switch states, which RomTrace can't show yet."], resolved.LeftOut);
    }

    private IReadOnlyList<DefinitionRom> SampleChain() =>
        new RomDefinitionFinder(TestRom.DefinitionFormats).Find(_testRom.DefinitionFolder, TestRom.Bytes()).Chain;

    [Fact]
    public void Fold_GivesOneRomWithNoBase_HoldingTheTablesThatOpen()
    {
        IReadOnlyList<DefinitionRom> chain = SampleChain();

        FoldedDefinition folded = TableResolver.Fold(chain);

        Assert.Null(folded.Rom.Base);
        Assert.Equal("TEST0001", folded.Rom.RomId!.XmlId);
        // A table past the end of this .bin file is kept: another dump of the ROM may be whole.
        // A base's table this ROM gives no address for isn't in it.
        Assert.Equal(
            ["Sample Timing", "Sample Advance", "Sample Limit", "Sample Row", "sample switch", "Sample Read Only", "Checksum Fix", "Past The End", "Sample Scalar"],
            folded.Rom.Tables.Select(table => table.Name));
        Assert.Equal(
            [
                "Bad Table: RomTrace can't show a table of type \"4D\".",
                "Bad Formula: Expected a number at position 2 in \"x*y\".",
            ],
            folded.LeftOut);
    }

    [Fact]
    public void Fold_ThenResolve_GivesTheSameTables_AsResolvingTheChain()
    {
        IReadOnlyList<DefinitionRom> chain = SampleChain();
        int fileLength = TestRom.Bytes().Length;

        ResolvedTables fromChain = TableResolver.Resolve(chain, fileLength);
        ResolvedTables fromFolded = TableResolver.Resolve([TableResolver.Fold(chain).Rom], fileLength);

        Assert.Equal(fromChain.Tables.Select(table => table.Name), fromFolded.Tables.Select(table => table.Name));
        Assert.Equal(["Past The End: it would run past the end of the file."], fromFolded.LeftOut);
    }

    [Fact]
    public void Fold_LeavesOutTablesWithAProblem_OrWithAnAxisThatHasOne()
    {
        var baseRom = new DefinitionRom
        {
            Tables =
            [
                RowWithAnAxis("Swapped", problem: "a made-up problem.") with { StorageAddress = null },
                RowWithAnAxis("Odd Axis", axisProblem: "another made-up problem.") with { StorageAddress = null },
                RowWithAnAxis("Fine") with { StorageAddress = null },
            ],
        };
        var rom = new DefinitionRom
        {
            Base = "MADEBASE",
            Tables =
            [
                new DefinitionTable { Name = "Swapped", StorageAddress = "0" },
                new DefinitionTable { Name = "Odd Axis", StorageAddress = "0" },
                new DefinitionTable { Name = "Fine", StorageAddress = "0" },
            ],
        };

        FoldedDefinition folded = TableResolver.Fold([rom, baseRom]);

        Assert.Equal(["Fine"], folded.Rom.Tables.Select(table => table.Name));
        Assert.Equal(["Swapped: a made-up problem.", "Odd Axis: its axis \"Load\": another made-up problem."], folded.LeftOut);
    }

    [Fact]
    public void Fold_CopiesTheProcessorAndChecksumCode_FromTheFirstRomInTheChainThatGivesThem()
    {
        var baseRom = new DefinitionRom { RomId = new DefinitionRomId { XmlId = "MADEBASE", MemModel = "SH7058", ChecksumModule = "madesum" } };
        var middle = new DefinitionRom { Base = "MADEBASE", RomId = new DefinitionRomId { XmlId = "MADEMID", MemModel = "SH7055" } };
        var rom = new DefinitionRom { Base = "MADEMID", RomId = new DefinitionRomId { XmlId = "MADE0001", Year = "99" } };

        FoldedDefinition folded = TableResolver.Fold([rom, middle, baseRom]);

        Assert.Equal(new DefinitionRomId { XmlId = "MADE0001", Year = "99", MemModel = "SH7055", ChecksumModule = "madesum" }, folded.Rom.RomId);
    }

    [Fact]
    public void Fold_CopiesTheFileSize_FromTheFirstRomInTheChainThatGivesIt_AndTrimsTheId()
    {
        var baseRom = new DefinitionRom { RomId = new DefinitionRomId { XmlId = "MADEBASE", FileSize = "1kb" } };
        var middle = new DefinitionRom { Base = "MADEBASE", RomId = new DefinitionRomId { XmlId = "MADEMID", FileSize = " " } };
        var rom = new DefinitionRom { Base = "MADEMID", RomId = new DefinitionRomId { XmlId = " MADE0001 " } };

        FoldedDefinition folded = TableResolver.Fold([rom, middle, baseRom]);

        Assert.Equal(new DefinitionRomId { XmlId = "MADE0001", FileSize = "1kb" }, folded.Rom.RomId);
    }

    [Fact]
    public void Fold_KeepsTheRomsOwnFileSize_OverItsBases()
    {
        var baseRom = new DefinitionRom { RomId = new DefinitionRomId { XmlId = "MADEBASE", FileSize = "1kb" } };
        var rom = new DefinitionRom { Base = "MADEBASE", RomId = new DefinitionRomId { XmlId = "MADE0001", FileSize = "2kb" } };

        FoldedDefinition folded = TableResolver.Fold([rom, baseRom]);

        Assert.Equal("2kb", folded.Rom.RomId!.FileSize);
    }

    // A scaling whose numbers are all fine, to change one of them in each test.
    private static readonly DefinitionScaling FineScaling = new()
    {
        Expression = "x",
        ToByte = "x",
        Min = 0,
        Max = 100,
        FineIncrement = 1,
        CoarseIncrement = 10,
    };

    public static TheoryData<DefinitionScaling> ScalingsWithANumberThatIsntFinite() => new()
    {
        FineScaling with { Min = double.NegativeInfinity },
        FineScaling with { Max = double.PositiveInfinity },
        FineScaling with { Max = double.NaN },
        FineScaling with { FineIncrement = double.PositiveInfinity },
        FineScaling with { CoarseIncrement = double.NaN },
    };

    [Theory]
    [MemberData(nameof(ScalingsWithANumberThatIsntFinite))]
    public void Fold_LeavesOutATable_WithANumberThatIsntFinite_InItsSecondScaling(DefinitionScaling secondScaling)
    {
        // Opening the ROM checks only the first scaling, so the second is where this would
        // otherwise get through.
        var rom = new DefinitionRom
        {
            Tables =
            [
                RowWithAnAxis("Not Finite") with { Scalings = [FineScaling, secondScaling] },
                RowWithAnAxis("Fine") with { Scalings = [FineScaling, FineScaling] },
            ],
        };

        FoldedDefinition folded = TableResolver.Fold([rom]);

        Assert.Equal(["Fine"], folded.Rom.Tables.Select(table => table.Name));
        Assert.Equal(["Not Finite: one of its scalings has a limit or step that isn't a number RomTrace can use."], folded.LeftOut);
    }

    [Fact]
    public void Fold_LeavesOutATable_WhoseAxisHasANumberThatIsntFinite()
    {
        DefinitionTable table = RowWithAnAxis("Not Finite");
        DefinitionTable axis = table.Tables![0] with { Scalings = [FineScaling with { FineIncrement = double.PositiveInfinity }] };
        var rom = new DefinitionRom { Tables = [table with { Tables = [axis] }] };

        FoldedDefinition folded = TableResolver.Fold([rom]);

        Assert.Empty(folded.Rom.Tables);
        Assert.Equal(["Not Finite: its axis \"Load\": one of its scalings has a limit or step that isn't a number RomTrace can use."], folded.LeftOut);
    }
}
