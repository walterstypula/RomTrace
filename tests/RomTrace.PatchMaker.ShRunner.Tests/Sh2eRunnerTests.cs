namespace RomTrace.PatchMaker.ShRunner.Tests;

public class Sh2eRunnerTests
{
    private const uint Function = 0x100;

    private readonly Sh2eRunner runner = new();

    private RomRun Run(string instructions, int seed = 1)
    {
        var rom = new byte[0x200];
        Convert.FromHexString(instructions.Replace(" ", "")).CopyTo(rom, (int)Function);
        return runner.Run(rom, Function, new byte[runner.RamLength], seed, mostSteps: 1000);
    }

    [Fact]
    public void AFunctionThatComesBack_HasNoProblem()
    {
        RomRun run = Run("000B E042"); // rts; mov #0x42,R0

        Assert.Null(run.Problem);
        Assert.Equal(0x42u, run.Answer);
        Assert.Equal(1, run.InterruptLevel);
        Assert.Empty(run.Writes);
    }

    [Fact]
    public void AFunctionThatLeavesR0AsItWas_HasNoAnswer()
    {
        Assert.Null(Run("000B 0009").Answer);
    }

    [Theory]
    [InlineData("000B E801", "R8 not as it was")]
    [InlineData("000B EE01", "R14 not as it was")]
    [InlineData("000B 7FFC", "the stack not as it was")]
    [InlineData("000B F000", "F000 at 102 isn't known")]
    [InlineData("AFFE 0009", "still running after 1000")]
    public void WhatWentWrong_IsTold(string instructions, string expected)
    {
        Assert.Contains(expected, Run(instructions).Problem);
    }

    [Fact]
    public void WhatWasWritten_IsInTheResult_AndNotInWhatWasGiven()
    {
        // mov.l @(C),R0; the way back on the stack; mov.b R1,@R0; off the stack; rts; nop
        byte[] rom = Convert.FromHexString("D0024F2220104F26000B0009FFFF0004");
        byte[] romBefore = [.. rom];
        var ram = new byte[runner.RamLength];

        RomRun run = runner.Run(rom, 0, ram, seed: 1, mostSteps: 100);

        Assert.Null(run.Problem);
        RomWrite write = Assert.Single(run.Writes); // not the stack
        Assert.Equal((0xFFFF0004u, 1, false), (write.Address, write.Size, write.InterruptsHeldOff));
        Assert.Equal(write.Value, run.Ram[4]);
        Assert.NotEqual(0u, write.Value);
        Assert.Equal(new byte[runner.RamLength], ram);
        Assert.Equal(romBefore, rom);
    }

    [Theory]
    [InlineData("E1D0", false)]   // level 13
    [InlineData("E1E0", true)]    // 14
    [InlineData("E1F0", true)]    // 15
    public void AWriteSaysWhetherInterruptsWereHeldOff(string setR1, bool expected)
    {
        // mov #level,R1; ldc R1,SR; mov #-128,R2; mov.b R1,@R2, which is a chip register; rts; nop
        RomRun run = Run(setR1 + "410E E280 2210 000B 0009");

        Assert.Null(run.Problem);
        Assert.Equal(expected, Assert.Single(run.Writes).InterruptsHeldOff);
    }

    [Theory]
    [InlineData("60F2 000B 0009", true)]         // mov.l @R15,R0: what the caller put there last
    [InlineData("1F01 000B 0009", true)]         // mov.l R0,@(4,R15)
    [InlineData("2F06 60F6 000B 0009", false)]   // its own: on the stack and off again
    public void UsingTheCallersStack_IsTold(string instructions, bool expected)
    {
        RomRun run = Run(instructions);

        Assert.Equal(expected, run.UsedCallersStack);
        Assert.Equal(expected ? "It used its caller's stack." : null, run.Problem);
    }

    [Fact]
    public void TheOtherRegisters_AreInTheResult()
    {
        IReadOnlyList<RomRegister> untouched = Run("000B 0009").OtherRegisters;
        IReadOnlyList<RomRegister> changed = Run("E105 411E 412E 000B 0009").OtherRegisters; // 5 to both

        Assert.Equal(["GBR", "VBR"], untouched.Select(register => register.Name));
        Assert.All(untouched, register => Assert.NotEqual(0u, register.Value));
        Assert.Equal([new RomRegister("GBR", 5), new RomRegister("VBR", 5)], changed);
    }

    [Fact]
    public void TheSeedChoosesTheRegisters_AndTheSameOneGivesTheSame()
    {
        const string answerWithR9 = "000B 6093"; // rts; mov R9,R0

        Assert.Equal(Run(answerWithR9, seed: 5).Answer, Run(answerWithR9, seed: 5).Answer);
        Assert.NotEqual(Run(answerWithR9, seed: 5).Answer, Run(answerWithR9, seed: 6).Answer);
    }
}
