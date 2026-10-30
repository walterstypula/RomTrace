namespace SsmLogger.RomEditor.Tests;

public sealed class TableResolverTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly ResolvedTables _resolved;
    private readonly RomImage _rom;

    public TableResolverTests()
    {
        byte[] bytes = TestRom.Bytes();
        FoundDefinition found = new RomDefinitionFinder().Find(_testRom.DefinitionFolder, bytes);
        _resolved = TableResolver.Resolve(found.Chain, bytes.Length);
        _rom = new RomImage("test.bin", bytes, _resolved.Tables);
    }

    public void Dispose() => _testRom.Dispose();

    private TableDefinition Table(string name) => _rom.FindTable(name) ?? throw new InvalidOperationException($"No table {name}");

    private List<string> Values(StoredValues values) =>
        Enumerable.Range(0, values.Count).Select(i => values.Scaling.Show(_rom.ReadValue(values, i))).ToList();

    [Fact]
    public void Resolve_KeepsOnlyTablesTheRomHasAnAddressFor()
    {
        Assert.Equal(
            ["Sample Timing", "Sample Limit", "Sample Row", "sample switch", "Sample Read Only", "Checksum Fix", "Sample Scalar"],
            _resolved.Tables.Select(t => t.Name));
        Assert.Null(_rom.FindTable("Not In This Rom"));
    }

    [Fact]
    public void Resolve_SaysWhichTablesWereLeftOut_AndWhy()
    {
        Assert.Equal(
            [
                "Bad Table: SsmLogger can't show a table of type \"1D\".",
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
    public void Table2D_WithAStaticAxis_IsAColumnWithLabels()
    {
        TableDefinition limit = Table("Sample Limit");

        Assert.Equal(TableKind.Table2D, limit.Kind);
        Assert.Equal((1, 2), (limit.SizeX, limit.SizeY));
        Assert.Equal(["-5.0", "120.0"], Values(limit.Cells!));
        Assert.Equal(["Low", "High"], limit.YAxis!.Labels);
        Assert.Null(limit.YAxis.Values);
        Assert.Null(limit.XAxis);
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
        Axis axis = resolved.Tables.Single().YAxis!;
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

        Axis axis = TableResolver.Resolve([rom], fileLength: 16).Tables.Single().YAxis!;

        Assert.Equal(["1st", "2nd"], axis.Labels);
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

    // A 2D table two values long, with an X axis that says it has this many values.
    private static DefinitionRom RomWithAxisElements(int elements) => new()
    {
        Tables =
        [
            new DefinitionTable
            {
                Type = "2D",
                Name = "Row",
                StorageAddress = "0",
                SizeX = 2,
                Tables = [new DefinitionTable { Type = "X Axis", Name = "Load", StorageAddress = "8", Elements = elements }],
            },
        ],
    };

    [Fact]
    public void ATableWithoutAToByteFormula_CantBeConvertedBack()
    {
        Assert.False(Table("Sample Read Only").Cells!.Scaling.CanConvertBack);
    }
}
