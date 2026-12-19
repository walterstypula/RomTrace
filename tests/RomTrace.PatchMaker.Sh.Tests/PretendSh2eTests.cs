namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// The pretend processor has to be strict, or the tests that use it prove nothing.
/// </summary>
public class PretendSh2eTests
{
    private const uint Start = 0x100;
    private const uint Stop = 0x800;

    // Runs the instructions (hex) from 0x100 until the processor goes back to 0x800.
    private static PretendSh2e Run(string instructions, Action<PretendSh2e>? setUp = null, int mostSteps = 1000)
    {
        var rom = new byte[0x1000];
        PretendEcu.Put(rom, Start, instructions);
        var cpu = new PretendSh2e();
        cpu.AddMemory(0, rom, canBeWritten: false);
        cpu.AddMemory(0xFFFF0000, new byte[0x100], canBeWritten: true);
        cpu.PC = Start;
        cpu.PR = Stop;
        setUp?.Invoke(cpu);
        cpu.RunUntil(Stop, mostSteps);
        return cpu;
    }

    private static string Reason(string instructions, int mostSteps = 1000) =>
        Assert.Throws<PretendFaultException>(() => Run(instructions, mostSteps: mostSteps)).Message;

    [Fact]
    public void TheInstructionAfterAJump_RunsBeforeTheJumpGoes()
    {
        // mov #5,R1; rts; mov #7,R2 (the delay slot); mov #9,R3 (never)
        PretendSh2e cpu = Run("E105 000B E207 E309");

        Assert.Equal(5u, cpu.R[1]);
        Assert.Equal(7u, cpu.R[2]);
        Assert.Equal(0u, cpu.R[3]);
    }

    [Fact]
    public void ASmallNumberIsSignExtended()
    {
        PretendSh2e cpu = Run("E1FE 7102 E2FF E37F 000B 0009");

        Assert.Equal(0u, cpu.R[1]);                // -2 + 2
        Assert.Equal(0xFFFFFFFFu, cpu.R[2]);
        Assert.Equal(0x7Fu, cpu.R[3]);
    }

    [Fact]
    public void ReadingAByteOrAWordWithTheTopBitSet_GivesANegativeNumber()
    {
        // 0x100 mov.l @(0x10C),R0   0x102 mov.b @R0,R2   0x104 mov.w @R0,R3   0x106 rts   0x108 nop
        var rom = new byte[0x1000];
        PretendEcu.Put(rom, Start, "D002 6200 6301 000B 0009 0009 00000400");
        PretendEcu.Put(rom, 0x400, "80FF");
        var cpu = new PretendSh2e();
        cpu.AddMemory(0, rom, canBeWritten: false);
        cpu.PC = Start;
        cpu.PR = Stop;

        cpu.RunUntil(Stop);

        Assert.Equal(0xFFFFFF80u, cpu.R[2]);
        Assert.Equal(0xFFFF80FFu, cpu.R[3]);
    }

    [Fact]
    public void DtSetsTheTBitOnlyAtZero_AndBfBranchesWhenItIsClear()
    {
        // R1 = 3, then a loop that counts R2 up and R1 down.
        PretendSh2e cpu = Run("E103 7201 4110 8BFC 000B 0009");

        Assert.Equal(3u, cpu.R[2]);
        Assert.Equal(0u, cpu.R[1]);
        Assert.True(cpu.T);
    }

    [Fact]
    public void ThePcRelativeLoad_ReadsFrom4PastTheInstructionRoundedDownTo4()
    {
        // At 0x102: 0x106 rounded down is 0x104, and 2 longs on is 0x10C.
        PretendSh2e cpu = Run("0009 D102 000B 0009 0009 0009 CAFEF00D");

        Assert.Equal(0xCAFEF00Du, cpu.R[1]);
    }

    [Fact]
    public void AnOddOrUnalignedAccess_StopsTheProcessor()
    {
        Assert.Contains("4-byte access", Reason("E101 2112"));        // mov.l R1,@R1: address 1
        Assert.Contains("2-byte access", Reason("E101 6111"));        // mov.w @R1,R1: address 1
        Assert.Contains("4-byte access", Reason("E102 6112"));        // mov.l @R1,R1: address 2
        Assert.Contains("odd address", Reason("E001 400B 0009"));     // jsr @R0, where R0 is 1
    }

    [Fact]
    public void AWriteToRom_AndAnAccessWhereThereIsNoMemory_StopTheProcessor()
    {
        Assert.Contains("write to ROM", Reason("E140 2110"));                 // mov.b R1,@R1
        Assert.Contains("no memory", Reason("D001 6002 000B 0009 A0000000")); // mov.l @(0x108),R0; mov.l @R0,R0
    }

    [Fact]
    public void AnUnknownInstruction_StopsTheProcessor()
    {
        Assert.Contains("Unknown instruction FFFF", Reason("FFFF"));
        Assert.Contains("Unknown instruction 0001", Reason("0001"));
        Assert.Contains("Unknown instruction 8800", Reason("8800")); // cmp/eq, which no routine uses
    }

    [Fact]
    public void ARunThatNeverStops_IsStopped()
    {
        Assert.Contains("Still running after 50 steps", Reason("8BFE", mostSteps: 50)); // bf to itself, with T clear
    }
}
