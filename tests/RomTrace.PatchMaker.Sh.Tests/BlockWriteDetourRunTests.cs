namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// The jump that replaces the start of the ECU's block write function, and the routine it goes
/// to, run on a pretend processor with a made-up function.
/// </summary>
public class BlockWriteDetourRunTests
{
    private const uint RoutineAt = 0x8054;
    private const uint RamStart = 0xFFFF8000;
    private const uint LogAt = RamStart + 0x100;
    private const uint LogNumberAt = 0x3100; // the function's number, after its code
    private const uint ResultOfTheFunction = 0x42;

    // What the function writes in the log, one 4-byte number each, in this order.
    private const int LogHasR15At = 14;
    private const int LogHasStatusAt = 15;
    private const int LogHasWayBackAt = 16;

    private readonly Sh2eProcessor processor = new();

    [Theory]
    [InlineData(0x000u, 0x0E0u)]   // all interrupts allowed: all but the most urgent are held back
    [InlineData(0x0E0u, 0x0E0u)]   // already 14
    [InlineData(0x0F0u, 0x0F0u)]   // 15 stays 15: the mask is never lowered
    [InlineData(0x050u, 0x0F0u)]   // 5 only goes up
    [InlineData(0x001u, 0x0E1u)]   // the T bit is kept
    [InlineData(0x101u, 0x1E1u)]   // so are the other bits
    public void TheRestOfTheFunction_RunsWithTheMaskRaised_AndTheStatusComesBack(uint statusBefore, uint statusInside)
    {
        // As the real function of an ECU: three registers saved at its start, then work, then back.
        PretendEcu ecu = RunDetour(0x3002, "2FE62FD62FC6E500E601", statusBefore, out uint[] log, out _);

        Assert.Equal(statusInside, log[LogHasStatusAt]);
        // Everything the function wrote, while it ran, was written with the mask raised.
        IEnumerable<RomWrite> byFunction = ecu.Writes.Where(write => write.Address >= LogAt && write.Address < LogAt + 0x100);
        Assert.Equal(17, byFunction.Count());
        Assert.All(byFunction, write => Assert.True(write.InterruptsHeldOff));

        Assert.Equal(statusBefore, ecu.Cpu.SR);
    }

    [Fact]
    public void TheFunctionsResult_AndTheWayBackAndTheStack_ComeBackAsTheyWere()
    {
        PretendEcu ecu = RunDetour(0x3002, "2FE62FD62FC6E500E601", 0x0E1, out uint[] log, out _);

        Assert.Equal(ResultOfTheFunction, ecu.Cpu.R[0]);
        Assert.Equal(PretendEcu.Caller, ecu.Cpu.PR);
        Assert.Equal(PretendEcu.StackTop, ecu.Cpu.R[15]);
        // The routine puts the old way back and the old status on the stack. There is nothing above
        // it, so a write there would have ended the run.
        Assert.Equal(PretendEcu.Caller, ecu.LongAt(PretendEcu.StackTop - 4));
        Assert.Equal(0x0E1u, ecu.LongAt(PretendEcu.StackTop - 8));
        // The function's own way back, as it saw it, was inside the routine.
        Assert.InRange(log[LogHasWayBackAt], RoutineAt, RoutineAt + 0x30);
        // The function saw the stack with the routine's two numbers and its own three.
        Assert.Equal(PretendEcu.StackTop - 8 - 12, log[LogHasR15At]);
    }

    [Fact]
    public void TheArgumentsInR1ToR14_ReachTheFunction_ExceptWhatTheMovedInstructionsSet()
    {
        PretendEcu ecu = RunDetour(0x3002, "2FE62FD62FC6E500E601", 0x000, out uint[] log, out uint[] before);

        for (int register = 1; register <= 14; register++)
        {
            uint expected = register switch
            {
                5 => 0u,   // the moved mov #0,R5
                6 => 1u,   // the moved mov #1,R6
                _ => before[register],
            };
            Assert.True(expected == log[register - 1], $"The function saw R{register} as {log[register - 1]:X8}, not {expected:X8}.");
            // The function put back the registers it pushed, so these are right at the end too.
            Assert.True(expected == ecu.Cpu.R[register], $"R{register} is {ecu.Cpu.R[register]:X8} at the end, not {expected:X8}.");
        }
    }

    [Fact]
    public void TheMovedInstructions_TakeEffect_AndSignsAreKept()
    {
        // mov #-1,R5 and mov #127,R6 and a register pushed that the function takes off again.
        PretendEcu ecu = RunDetour(0x3002, "2F462FD62FC6E5FFE67F", 0x000, out uint[] log, out uint[] before);

        Assert.Equal(0xFFFFFFFFu, log[4]);
        Assert.Equal(0x7Fu, log[5]);
        Assert.Equal(before[4], log[3]); // R4 was pushed, not changed
        Assert.Equal(PretendEcu.StackTop - 8 - 12, log[LogHasR15At]);
        Assert.Equal(PretendEcu.StackTop, ecu.Cpu.R[15]);
    }

    [Fact]
    public void AFunctionAtAMultipleOf4_WithAJumpOf12Bytes_WorksTheSame()
    {
        PretendEcu ecu = RunDetour(0x3000, "2FE62FD62FC62FB6E500E601", 0x0F0, out uint[] log, out _);

        Assert.Equal(0x0F0u, log[LogHasStatusAt]);
        Assert.Equal(PretendEcu.StackTop - 8 - 16, log[LogHasR15At]); // four registers pushed
        Assert.Equal(ResultOfTheFunction, ecu.Cpu.R[0]);
        Assert.Equal(PretendEcu.StackTop, ecu.Cpu.R[15]);
        Assert.Equal(0x0F0u, ecu.Cpu.SR);
        Assert.Equal(PretendEcu.Sentinel(11), ecu.Cpu.R[11]);
    }

    // Puts the jump, the routine and a made-up function in a ROM, and runs it from the function's
    // first byte, as if the ECU called it with these arguments.
    private PretendEcu RunDetour(uint functionAt, string replacedHex, uint statusBefore, out uint[] log, out uint[] argumentsBefore)
    {
        byte[] rom = MakeRom(functionAt, replacedHex, out Dictionary<int, uint> setByReplaced);
        var ecu = new PretendEcu(rom, 0x77);
        for (int register = 1; register <= 7; register++)
        {
            ecu.Cpu.R[register] = 0x11110000u + (uint)register;
        }
        ecu.Cpu.R[0] = 0xDEADBEEF; // the jump uses R0, so the function can't have an argument in it
        ecu.Cpu.SR = statusBefore;
        argumentsBefore = [.. ecu.Cpu.R];

        ecu.Run(functionAt);

        log = new uint[17];
        byte[] logBytes = ecu.RamAt(LogAt, log.Length * 4);
        for (int i = 0; i < log.Length; i++)
        {
            log[i] = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(logBytes.AsSpan(i * 4));
        }
        foreach ((int register, uint value) in setByReplaced)
        {
            argumentsBefore[register] = value; // not an argument: the replaced instructions set it
        }
        return ecu;
    }

    private byte[] MakeRom(uint functionAt, string replacedHex, out Dictionary<int, uint> setByReplaced)
    {
        var rom = new byte[0x10000];
        Array.Fill(rom, (byte)0x55);
        byte[] replaced = Convert.FromHexString(replacedHex);

        // The jump where the start of the function was, and the routine it goes to.
        PretendEcu.Put(rom, functionAt, processor.MakeJump(functionAt, RoutineAt));
        PretendEcu.Put(rom, RoutineAt, processor.MakeBlockWriteRoutine(RoutineAt, new ExpectedBytes(functionAt, replaced)));

        // What the replaced instructions do, read off by hand: a "mov #n,Rn" sets a register, and
        // a "mov.l Rm,@-R15" puts one on the stack, for the function to take off again.
        var pushed = new List<int>();
        setByReplaced = [];
        for (int i = 0; i < replaced.Length; i += 2)
        {
            int instruction = replaced[i] << 8 | replaced[i + 1];
            if ((instruction & 0xFF0F) == 0x2F06)
            {
                pushed.Add(instruction >> 4 & 0xF);
            }
            else if ((instruction & 0xF000) == 0xE000)
            {
                setByReplaced[instruction >> 8 & 0xF] = (uint)(int)(sbyte)(instruction & 0xFF);
            }
        }
        PretendEcu.Put(rom, functionAt + (uint)replaced.Length, FunctionAfterTheStart(functionAt + (uint)replaced.Length, pushed));
        return rom;
    }

    // The rest of a made-up function. It writes what it sees to a log in RAM, takes off what the
    // start put on the stack, and gives 0x42 in R0, which is set in the instruction after the rts.
    private static byte[] FunctionAfterTheStart(uint at, List<int> pushed)
    {
        var code = new List<string>();
        code.Add("D0" + "00");  // mov.l @(disp,PC),R0   the log's address; its distance is put in below
        for (int register = 1; register <= 14; register++)
        {
            code.Add($"20{register:X}2"); // mov.l Rr,@R0
            code.Add("7004");             // add #4,R0
        }
        code.Add("20F2");                 // mov.l R15,@R0     where the stack is
        code.Add("7004");
        code.Add("2F16");                 // mov.l R1,@-R15    R1 is needed for what's next, and put back
        code.Add("0102");                 // stc SR,R1         the status as it is while it runs
        code.Add("2012");
        code.Add("7004");
        code.Add("012A");                 // sts PR,R1         the way back it was given
        code.Add("2012");
        code.Add("7004");
        code.Add("61F6");                 // mov.l @R15+,R1
        foreach (int register in Enumerable.Reverse(pushed))
        {
            code.Add($"6{register:X}F6"); // mov.l @R15+,Rr    what the start put on the stack
        }
        code.Add("000B");                 // rts
        code.Add("E042");                 // mov #0x42,R0      runs before the rts goes

        // The log's address goes after the code, at 0x3100 in the ROM.
        uint base4 = at + 4 & ~3u;
        int disp = (int)((LogNumberAt - base4) / 4);
        code[0] = $"D0{disp:X2}";
        byte[] bytes = new byte[LogNumberAt + 4 - at];
        Convert.FromHexString(string.Concat(code)).CopyTo(bytes, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan((int)(LogNumberAt - at)), LogAt);
        return bytes;
    }
}
