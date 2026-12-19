namespace RomTrace.PatchMaker.ShRunner.Tests;

public class EcuMemoryTests
{
    private const uint DmaSource = 0xFFFFECC0;
    private const uint DmaDestination = 0xFFFFECC4;
    private const uint DmaCount = 0xFFFFECC8;
    private const uint DmaControl = 0xFFFFECCC;

    private readonly EcuMemory memory = new(new byte[0x100], new byte[EcuMemory.RamLength]);

    [Theory]
    [InlineData(0xFFFFE000u)]
    [InlineData(0xFFFFFFFCu)]
    [InlineData(0xFFFEF000u)]   // some chips have registers below the RAM
    [InlineData(0xFFF00000u)]
    public void AChipRegister_Holds0_AndThenWhatWasWritten(uint address)
    {
        Assert.Equal(0u, memory.Read32(address));

        memory.Write(address, 4, 0x12345678, true);

        Assert.Equal(0x12345678u, memory.Read32(address));
        Assert.Equal(0x5678, memory.Read16(address + 2));
        Assert.Equal(0x34, memory.Read8(address + 1));
        Assert.Equal([new RomWrite(address, 4, 0x12345678, true)], memory.Writes);
    }

    [Fact]
    public void TheRamGoesUpToTheRegisters()
    {
        var ram = new byte[EcuMemory.RamLength];
        var withRam = new EcuMemory([], ram);

        withRam.Write(0xFFFF0000, 2, 0x12345, false);
        withRam.Write(0xFFFFDFFF, 1, 0x167, false);

        Assert.Equal([0x23, 0x45], ram[..2]);
        Assert.Equal(0x67, ram[^1]);
        // Only the bytes that were written count.
        Assert.Equal([new RomWrite(0xFFFF0000, 2, 0x2345, false), new RomWrite(0xFFFFDFFF, 1, 0x67, false)], withRam.Writes);
    }

    [Fact]
    public void WhatGoesOnTheStack_IsKept_ButIsntOneOfTheWrites()
    {
        memory.Write(EcuMemory.StackTop - 4, 4, 0x12345678, false);

        Assert.Equal(0x12345678u, memory.Read32(EcuMemory.StackTop - 4));
        Assert.Empty(memory.Writes);
    }

    [Fact]
    public void TheKnownDmaCopy_FillsTheRam_AndSaysItsDone()
    {
        memory.Write(0xFFFF0000, 4, 0xCAFEF00D, false);
        memory.Write(0xFFFF001C, 4, 0x11111111, false);
        SetUpDma(destination: 0xFFFF0010, count: 3);

        memory.Write(DmaControl, 4, 0x00000128, true); // not started yet
        Assert.Equal(0u, memory.Read32(0xFFFF0010));
        memory.Write(DmaControl, 4, 0x0C000129, true);

        Assert.Equal(0xCAFEF00Du, memory.Read32(0xFFFF0010));
        Assert.Equal(0xCAFEF00Du, memory.Read32(0xFFFF0018));
        Assert.Equal(0x11111111u, memory.Read32(0xFFFF001C)); // after the last
        Assert.Equal(0x0C00012Bu, memory.Read32(DmaControl)); // bit 1 is "done"
        Assert.Equal(0u, memory.Read32(DmaCount));
        Assert.Equal(new RomWrite(0xFFFF0018, 4, 0xCAFEF00D, true), memory.Writes[^1]); // part of what the program wrote
    }

    [Theory]
    [InlineData(0x00000121u)]
    [InlineData(0x00000001u)]
    [InlineData(0x00001129u)]
    public void AnyOtherDmaCopy_EndsTheRun(uint control)
    {
        SetUpDma(destination: 0xFFFF0010, count: 3);

        var ex = Assert.Throws<RunProblemException>(() => memory.Write(DmaControl, 4, control, false));

        Assert.Contains($"of a kind that isn't known, with {control:X8}", ex.Message);
    }

    [Fact]
    public void ADmaCopyPastTheRam_EndsTheRun()
    {
        SetUpDma(destination: 0xFFFFDFFC, count: 2);

        var ex = Assert.Throws<RunProblemException>(() => memory.Write(DmaControl, 4, 0x129, false));

        Assert.Contains("to FFFFE000, which isn't RAM", ex.Message);
    }

    private void SetUpDma(uint destination, uint count)
    {
        memory.Write(DmaSource, 4, 0xFFFF0000, false);
        memory.Write(DmaDestination, 4, destination, false);
        memory.Write(DmaCount, 4, count, false);
    }
}
