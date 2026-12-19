using RomTrace.RomEditor;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// Which of the definition's tables count as covered by the patch. One that can't be compared
/// safely doesn't, and is then never sent.
/// </summary>
public sealed class CoveredTablesTests
{
    private const int PastThreeBytes = 0x1000000; // an address that can't be sent to the ECU

    // The patch says this table is 8 values of 4 bytes.
    private static TableDefinition Boost(string name, string storage, int count, int axisAt = PatchedRom.AxisAt) => new()
    {
        Name = name,
        Category = "Test",
        Kind = TableKind.Table2D,
        SizeY = count,
        Cells = new StoredValues(PatchedRom.BoostAt, count, StorageType.Parse(storage, "big"), Scaling.Raw),
        YAxis = new Axis("Axis", null, "", new StoredValues(axisAt, 4, StorageType.Parse("uint8", "big"), Scaling.Raw), null),
    };

    private static IEnumerable<string> CoveredNames(byte[] rom, params TableDefinition[] tables)
    {
        var tuner = new LiveTuner(new TestClock());
        tuner.LookAtRom(1, RomImage.Create("test.bin", rom, tables, EcuKind.SixteenBit, null));
        Assert.Equal("ok", tuner.State.Patch);
        return tuner.State.Tables.Select(table => table.Name);
    }

    [Fact]
    public void ATableWithThePatchsValueSize_IsCovered()
    {
        Assert.Equal(["One", "Two"], CoveredNames(PatchedRom.Make(), Boost("One", "float", 8), Boost("Two", "uint32", 8)));
    }

    [Fact]
    public void ATableWithAnotherValueSize_IsntCovered()
    {
        Assert.Empty(CoveredNames(PatchedRom.Make(), Boost("One", "uint16", 16)));
    }

    [Fact]
    public void ATableWithAnotherValueSizeUnderOneOfItsNames_IsntCovered()
    {
        Assert.Empty(CoveredNames(PatchedRom.Make(), Boost("One", "float", 8), Boost("Two", "uint16", 16)));
    }

    [Fact]
    public void ATableWhoseAxisTheEcuCantBeAskedFor_IsntCovered()
    {
        var rom = new byte[PastThreeBytes + 16];
        PatchedRom.Make().CopyTo(rom, 0);

        Assert.Equal(["One"], CoveredNames(rom, Boost("One", "float", 8, axisAt: PastThreeBytes - 4)));
        Assert.Empty(CoveredNames(rom, Boost("One", "float", 8, axisAt: PastThreeBytes - 3)));
    }

    [Fact]
    public void AnAddressThatWouldComeOutAsAnother_IsRefused()
    {
        Assert.Equal(0xFFFFFF, EcuMemory.AddressToSend(0x00FFFFFF));
        Assert.Equal(0, EcuMemory.AddressToSend(0xFF000000));
        Assert.Throws<ArgumentOutOfRangeException>(() => EcuMemory.AddressToSend(0x01000000));
        Assert.Throws<ArgumentOutOfRangeException>(() => EcuMemory.AddressToSend(0xFEFFFFFF));
    }
}
