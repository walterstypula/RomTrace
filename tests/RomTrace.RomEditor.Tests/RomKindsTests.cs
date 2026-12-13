namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Which class a ROM gets for its kind of ECU, and that its copy is of the same kind.
/// </summary>
public sealed class RomKindsTests
{
    // A module that makes the checksum table be looked for in a 32-bit ROM's bytes.
    private const string ChecksumModule = "subarudbw";

    private static RomImage Create(EcuKind kind) => RomImage.Create("test.bin", TestRom.Bytes(), [], kind, ChecksumModule);

    [Fact]
    public void A16BitEcu_GetsA16BitRom()
    {
        RomImage rom = Create(EcuKind.SixteenBit);

        Assert.IsType<SixteenBitRom>(rom);
        Assert.Equal(EcuKind.SixteenBit, rom.EcuKind);
    }

    [Theory]
    [InlineData(EcuKind.ThirtyTwoBit)]
    [InlineData(EcuKind.Unknown)]
    public void A32BitEcu_OrOneThatCantBeTold_GetsA32BitRom_WithItsChecksumTableFound(EcuKind kind)
    {
        ThirtyTwoBitRom rom = Assert.IsType<ThirtyTwoBitRom>(Create(kind));

        Assert.Equal(kind, rom.EcuKind);
        Assert.Equal(0x300, rom.FoundChecksumTableInUse!.SwitchAddress);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("madesum")]
    public void WithoutSubarusChecksumModule_TheTableIsntLookedFor(string? checksumModule)
    {
        RomImage rom = RomImage.Create("test.bin", TestRom.Bytes(), [], EcuKind.ThirtyTwoBit, checksumModule);

        // Null, not empty: the message says something else when it was looked for and not found.
        Assert.Null(Assert.IsType<ThirtyTwoBitRom>(rom).FoundChecksumTables);
    }

    [Theory]
    [InlineData(EcuKind.SixteenBit)]
    [InlineData(EcuKind.ThirtyTwoBit)]
    [InlineData(EcuKind.Unknown)]
    public void ACopy_IsOfTheSameKind(EcuKind kind)
    {
        RomImage rom = Create(kind);

        RomImage copy = rom.CopyAsItIsNow();

        Assert.Equal(rom.GetType(), copy.GetType());
        Assert.Equal(kind, copy.EcuKind);
        Assert.Equal(rom.CheckChecksums(), copy.CheckChecksums());
    }

    [Fact]
    public void A16BitEcusRom_CantBeMadeA32BitOne()
    {
        Assert.Throws<ArgumentException>(() => new ThirtyTwoBitRom("test.bin", TestRom.Bytes(), [], EcuKind.SixteenBit));
    }
}
