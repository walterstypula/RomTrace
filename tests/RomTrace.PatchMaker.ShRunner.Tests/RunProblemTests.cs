namespace RomTrace.PatchMaker.ShRunner.Tests;

/// <summary>
/// The pretend processor has to be strict, or running something on it proves nothing.
/// </summary>
public class RunProblemTests
{
    private static string Reason(string instructions, uint r1 = 0, int mostSteps = 1000)
    {
        var program = new PretendProgram(instructions);
        program.Cpu.R[1] = r1;
        return Assert.Throws<RunProblemException>(() => program.Run(mostSteps)).Message;
    }

    [Theory]
    [InlineData("2112", 0xFFFF0002u, "4 bytes at FFFF0002")]   // mov.l R1,@R1
    [InlineData("6111", 0xFFFF0001u, "2 bytes at FFFF0001")]   // mov.w @R1,R1
    [InlineData("6112", 0xFFFF0002u, "4 bytes at FFFF0002")]   // mov.l @R1,R1
    [InlineData("6112", 0xFFFFF402u, "4 bytes at FFFFF402")]   // a chip register too
    public void AnAddressThatIsntAMultipleOfTheSize_EndsTheRun(string instruction, uint address, string expected)
    {
        Assert.Contains(expected, Reason(instruction, address));
    }

    [Fact]
    public void AJumpToAnOddAddress_EndsTheRun()
    {
        Assert.Contains("jumped to 201, an odd address", Reason("412B 0009", 0x201)); // jmp @R1
    }

    [Fact]
    public void AWriteToTheRom_EndsTheRun()
    {
        Assert.Contains("wrote to the ROM, at 40", Reason("2110", 0x40)); // mov.b R1,@R1
    }

    [Theory]
    [InlineData(0x1000u)]       // past the end of the ROM
    [InlineData(0xC0000000u)]
    [InlineData(0xFFEFFFFCu)]   // just below the chip's registers
    [InlineData(0xA0005000u)]   // far above the stack
    public void AnAddressWithNothingThere_EndsTheRun(uint address)
    {
        string expected = $"the address {address:X}, where there's nothing";

        Assert.Contains(expected, Reason("6010", address));      // mov.b @R1,R0
        Assert.Contains(expected, Reason("2112", address));      // mov.l R1,@R1
        Assert.Contains(expected, Reason("412B 0009", address)); // jmp @R1
    }

    [Theory]
    [InlineData("0001")]
    [InlineData("001B")]   // sleep
    [InlineData("002B")]   // rte
    [InlineData("C300")]   // trapa
    [InlineData("2213")]
    [InlineData("3211")]
    [InlineData("423E")]
    [InlineData("8200")]
    [InlineData("F210")]   // floating point
    [InlineData("FFFF")]
    public void AnInstructionThatIsntKnown_EndsTheRun(string instruction)
    {
        Assert.Contains($"instruction {instruction} at 100 isn't known", Reason(instruction));
    }

    [Theory]
    [InlineData("A000 A000")]   // a jump
    [InlineData("A000 8B00")]   // also one that has no delay slot itself
    [InlineData("A000 D100")]   // a read from a distance to the instruction
    [InlineData("A000 9100")]
    [InlineData("A000 C700")]
    public void WhatCantBeStraightAfterAJump_EndsTheRun(string instructions)
    {
        Assert.Contains("at 102 can't be straight after a jump", Reason(instructions + "0009 0009"));
    }

    [Theory]
    [InlineData("0008 A000 8900")]   // T is 0: bt
    [InlineData("0008 A000 8D00")]   // bt/s
    [InlineData("0018 A000 8B00")]   // T is 1: bf
    [InlineData("0018 A000 8F00")]   // bf/s
    public void AConditionalJumpStraightAfterAJump_EndsTheRun_AlsoWhenItWouldntJump(string instructions)
    {
        Assert.Contains("at 104 can't be straight after a jump", Reason(instructions + "0009 0009"));
    }

    [Fact]
    public void ARunThatWritesForEver_IsStopped_BeforeItFillsTheMemory()
    {
        // mov.b R1,@R1; bf back to it
        string reason = Reason("2110 8BFD", PretendProgram.Ram, mostSteps: 10_000_000);

        Assert.Contains("wrote to memory more than 1000000 times", reason);
    }

    [Fact]
    public void ARunThatNeverEnds_IsStopped()
    {
        Assert.Contains("still running after 50 instructions, at 100", Reason("8BFE", mostSteps: 50)); // bf to itself
    }
}
