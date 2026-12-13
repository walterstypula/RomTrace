using System.Buffers.Binary;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Comparing the made-up ROM with a changed copy of itself, and copying tables across.
/// </summary>
/// <remarks>
/// Sample Timing is 3 × 2: loads 0.50, 1.00, 1.50 across, 1000 and 2000 rpm down, and cells
/// 0, 5, 10 then 15, 20, 25 degrees. Sample Limit is a row of two, with fixed labels Low and High.
/// </remarks>
public sealed class CompareAndCopyTests : IDisposable
{
    private readonly TestRom _testRom = new();

    public void Dispose() => _testRom.Dispose();

    private RomImage Mine() => _testRom.Open();

    // The made-up ROM with some changes, as the ROM to compare with.
    private ComparedRom Other(Action<byte[]> change)
    {
        byte[] bytes = TestRom.Bytes();
        change(bytes);
        return new ComparedRom(_testRom.Open(bytes), "other.bin", "TEST0001", "a car");
    }

    // The made-up ROM, with one of its tables replaced, as the ROM to compare with.
    private ComparedRom OtherWith(Func<RomImage, TableDefinition> replacement)
    {
        RomImage original = _testRom.Open();
        TableDefinition table = replacement(original);
        var tables = original.Tables.Select(t => t.Name == table.Name ? table : t).ToList();
        return new ComparedRom(new ThirtyTwoBitRom("other.bin", TestRom.Bytes(), tables), "other.bin", "TEST0001", "a car");
    }

    private static List<string> Shown(RomImage rom, TableDefinition table) =>
        rom.ReadAllValues(table.Cells!).Select(table.Cells!.Scaling.Show).ToList();

    private static TableDefinition Timing(RomImage rom) => rom.FindTable("Sample Timing")!;

    private static TableDefinition Timing(ComparedRom other) => other.FindTable("Sample Timing")!;

    [Fact]
    public void TheSameRom_HasEveryTableTheSame()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => { });

        foreach (TableDefinition table in mine.Tables)
        {
            string? expected = table.IsChecksum ? null : "same";
            Assert.Equal(expected, other.StatusOf(mine, table));
        }
    }

    [Fact]
    public void AChangedCell_MakesTheTableDiffer_AndIsListed()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => bytes[0x104] = 64); // the middle of the second row: 20 to 22 degrees
        TableDefinition timing = Timing(mine);

        Assert.Equal("differs", other.StatusOf(mine, timing));
        Assert.Equal("same", other.StatusOf(mine, mine.FindTable("Sample Row")!));

        CompareTableInfo info = other.Describe(mine, timing)!;
        Assert.True(info.SameShape);
        Assert.True(info.SameAxes);
        Assert.Equal([new DifferentValue("cells", 4, "22.0")], info.Different);
        Assert.Equal(["0.50", "1.00", "1.50"], info.XLabels);
        Assert.Equal(["1000", "2000"], info.YLabels);
        Assert.Equal("22.0", info.Cells[4]);
    }

    [Fact]
    public void TheOtherTable_HasItsNumbersAndColours_ToDrawLikeTheOpenOne()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => bytes[0x104] = 64);
        TableDefinition timing = Timing(mine);

        CompareTableInfo info = other.Describe(mine, timing)!;

        Assert.Equal(22.0, info.CellValues[4]!.Value, precision: 6);
        Assert.Equal(info.Cells.Count, info.CellColours.Count);
        Assert.Equal(3, info.XColours!.Count);
        Assert.Equal(2, info.YColours!.Count);
    }

    [Fact]
    public void AnAxisWithFixedLabels_HasNoColours()
    {
        RomImage mine = Mine();

        CompareTableInfo info = Other(bytes => { }).Describe(mine, mine.FindTable("Sample Limit")!)!;

        Assert.NotNull(info.XLabels);
        Assert.Empty(info.XColours!);
    }

    [Fact]
    public void ATableStoredAnotherWay_IsTheSame_WhenItShowsTheSame()
    {
        RomImage mine = Mine();
        // The same formula written another way, so the quick check of the bytes is skipped.
        ComparedRom other = OtherWith(rom =>
        {
            TableDefinition timing = Timing(rom);
            return timing with { Cells = timing.Cells! with { Scaling = timing.Cells.Scaling with { Expression = "x*.5-10" } } };
        });

        Assert.Equal("same", other.StatusOf(mine, Timing(mine)));
    }

    [Fact]
    public void ATableTheOtherRomHasnt_IsMissing()
    {
        RomImage mine = Mine();
        var withoutRow = new ThirtyTwoBitRom("other.bin", TestRom.Bytes(), mine.Tables.Where(t => t.Name != "Sample Row").ToList());
        var other = new ComparedRom(withoutRow, "other.bin", "TEST0001", "a car");

        TableDefinition row = mine.FindTable("Sample Row")!;
        Assert.Equal("missing", other.StatusOf(mine, row));
        Assert.Null(other.Describe(mine, row));
    }

    [Fact]
    public void FixedLabels_AreCompared_AndAShortListIsFilledOutWithBlanks()
    {
        RomImage mine = Mine();
        TableDefinition limit = mine.FindTable("Sample Limit")!;
        Assert.Equal("same", Other(bytes => { }).StatusOf(mine, limit));

        ComparedRom other = OtherWith(rom =>
        {
            TableDefinition theirs = rom.FindTable("Sample Limit")!;
            return theirs with { XAxis = theirs.XAxis! with { Labels = ["Low"] } };
        });

        Assert.Equal("differs", other.StatusOf(mine, limit));
        CompareTableInfo info = other.Describe(mine, limit)!;
        Assert.False(info.SameAxes);
        Assert.Equal(["Low", ""], info.XLabels);
    }

    [Fact]
    public void CopySelection_Exactly_CopiesJustThoseCells()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes =>
        {
            bytes[0x100] = 22; // 1 degree
            bytes[0x101] = 32; // 6 degrees
        });

        EditResult result = TableCopier.CopySelection(mine, Timing(mine), "cells", [0], other, Timing(other), interpolate: false);

        Assert.Equal(1, result.Changed);
        Assert.Equal(["1.0", "5.0", "10.0", "15.0", "20.0", "25.0"], Shown(mine, Timing(mine)));
    }

    [Fact]
    public void CopySelection_OntoMyAxes_WorksOutJustThoseCells()
    {
        RomImage mine = Mine();
        // The other ROM's rows are at 1000 and 3000 rpm, so this ROM's 2000 rpm is halfway down.
        ComparedRom other = Other(bytes => BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xF2), 1500));

        TableCopier.CopySelection(mine, Timing(mine), "cells", [3], other, Timing(other), interpolate: true);

        Assert.Equal(["0.0", "5.0", "10.0", "7.5", "20.0", "25.0"], Shown(mine, Timing(mine)));
    }

    [Fact]
    public void CopySelection_OfAnAxis_CopiesItsValues_IfItsTheSameLength()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xE4), 1.25f));

        TableCopier.CopySelection(mine, Timing(mine), "x", [1], other, Timing(other), interpolate: false);
        Assert.Equal(1.25, mine.ReadValue(Timing(mine).XAxis!.Values!, 1));

        TableDefinition shorter = Timing(other) with { XAxis = Timing(other).XAxis! with { Values = Timing(other).XAxis!.Values! with { Count = 2 } } };
        var error = Assert.Throws<InvalidOperationException>(() =>
            TableCopier.CopySelection(mine, Timing(mine), "x", [1], other, shorter, interpolate: false));
        Assert.StartsWith("The axes are different lengths", error.Message);
    }

    [Fact]
    public void CopyTable_Exactly_CopiesTheAxesToo_AsOneStepForUndo()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes =>
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xF2), 1500); // 3000 rpm
            bytes[0x105] = 80; // 30 degrees
        });
        TableDefinition timing = Timing(mine);

        EditResult result = TableCopier.CopyTable(mine, timing, other, Timing(other), interpolate: false);

        Assert.Equal(2, result.Changed);
        Assert.Equal(3000, mine.ReadValue(timing.YAxis!.Values!, 1));
        Assert.Equal("30.0", Shown(mine, timing)[5]);
        Assert.Equal("same", other.StatusOf(mine, timing));

        mine.Undo();
        Assert.Equal(2000, mine.ReadValue(timing.YAxis!.Values!, 1));
        Assert.Equal("25.0", Shown(mine, timing)[5]);
    }

    [Fact]
    public void CopyTable_Exactly_LeavesAxesThatAreTheSame_EvenIfTheyCantBeChanged()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => bytes[0x1B0] = 0x0A); // Low: -5.0 to -24.6 kPa

        // Its axis has fixed labels, which can't be written, and are the same in both.
        TableCopier.CopyTable(mine, mine.FindTable("Sample Limit")!, other, other.FindTable("Sample Limit")!, interpolate: false);

        Assert.Equal("same", other.StatusOf(mine, mine.FindTable("Sample Limit")!));
    }

    [Fact]
    public void CopyTable_Exactly_WhereOneAxisHasFixedLabels_AndTheOtherValues_IsRefused()
    {
        RomImage mine = Mine();
        // The other ROM's Sample Limit has two stored values across the top, not Low and High.
        ComparedRom other = OtherWith(rom =>
        {
            TableDefinition theirs = rom.FindTable("Sample Limit")!;
            StoredValues gears = rom.FindTable("Sample Row")!.XAxis!.Values! with { Count = 2 };
            return theirs with { XAxis = theirs.XAxis! with { Values = gears, Labels = null } };
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            TableCopier.CopyTable(mine, mine.FindTable("Sample Limit")!, other, other.FindTable("Sample Limit")!, interpolate: false));
        Assert.StartsWith("One table has fixed labels along an axis where the other has values", error.Message);
    }

    [Fact]
    public void CopyTable_OntoMyAxes_WorksOutTheValuesBetween()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xF2), 1500));
        TableDefinition timing = Timing(mine);

        TableCopier.CopyTable(mine, timing, other, Timing(other), interpolate: true);

        Assert.Equal(["0.0", "5.0", "10.0", "7.5", "12.5", "17.5"], Shown(mine, timing));
        Assert.Equal(2000, mine.ReadValue(timing.YAxis!.Values!, 1)); // the axis stays as it was
    }

    [Fact]
    public void CopyTable_OntoMyAxes_FromASmallerTable_TakesTheEndValuePastItsEnd()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => { });
        // Two columns wide in the other ROM: loads 0.50 and 1.00, cells 0, 5 then 10, 15.
        TableDefinition theirs = Timing(other);
        TableDefinition narrower = theirs with
        {
            SizeX = 2,
            Cells = theirs.Cells! with { Count = 4 },
            XAxis = theirs.XAxis! with { Values = theirs.XAxis.Values! with { Count = 2 } },
        };

        TableCopier.CopyTable(mine, Timing(mine), other, narrower, interpolate: true);

        // This table's load of 1.50 is past the other's last, 1.00.
        Assert.Equal(["0.0", "5.0", "5.0", "10.0", "15.0", "15.0"], Shown(mine, Timing(mine)));
    }

    [Fact]
    public void CopyTable_OntoMyAxes_WithFixedLabels_GoesByPlace()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(0x1B2), 1000)); // High: 100.0 kPa
        TableDefinition limit = mine.FindTable("Sample Limit")!;

        TableCopier.CopyTable(mine, limit, other, other.FindTable("Sample Limit")!, interpolate: true);

        Assert.Equal(["-5.0", "100.0"], Shown(mine, limit));
    }

    [Fact]
    public void Copy_Exactly_BetweenTablesOfDifferentSizes_IsRefused()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => { });
        TableDefinition narrower = Timing(other) with { SizeX = 2 };

        var error = Assert.Throws<InvalidOperationException>(() =>
            TableCopier.CopyTable(mine, Timing(mine), other, narrower, interpolate: false));
        Assert.StartsWith("The tables are different sizes", error.Message);
    }

    [Fact]
    public void CopyTable_ASwitch_PutsItInTheOtherOnesState()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => bytes[0x1A1] = 0); // off
        TableDefinition sampleSwitch = mine.FindTable("sample switch")!;
        Assert.Equal("differs", other.StatusOf(mine, sampleSwitch));

        TableCopier.CopyTable(mine, sampleSwitch, other, other.FindTable("sample switch")!, interpolate: false);

        Assert.Equal("off", mine.SwitchState(sampleSwitch));
    }

    [Fact]
    public void CopyTable_ASwitchInNoneOfItsStates_IsRefused()
    {
        RomImage mine = Mine();
        ComparedRom other = Other(bytes => bytes[0x1A1] = 7);

        var error = Assert.Throws<InvalidOperationException>(() =>
            TableCopier.CopyTable(mine, mine.FindTable("sample switch")!, other, other.FindTable("sample switch")!, interpolate: false));
        Assert.Contains("match none of its states", error.Message);
    }
}
