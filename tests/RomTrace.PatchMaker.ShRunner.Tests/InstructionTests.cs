namespace RomTrace.PatchMaker.ShRunner.Tests;

/// <summary>
/// Each instruction, against results worked out by hand from the instruction set.
/// </summary>
public class InstructionTests
{
    private const uint Ram = PretendProgram.Ram;

    // All of these use R1 and change R2, or only use R2.
    [Theory]
    // comparing: is R2 ... R1
    [InlineData("3210", 5u, 5u, false, 5u, true)]                                  // cmp/eq
    [InlineData("3210", 5u, 6u, true, 6u, false)]
    [InlineData("3212", 5u, 0xFFFFFFFFu, false, 0xFFFFFFFFu, true)]                // cmp/hs: no signs
    [InlineData("3212", 0xFFFFFFFFu, 5u, true, 5u, false)]
    [InlineData("3212", 5u, 5u, false, 5u, true)]
    [InlineData("3213", 5u, 0xFFFFFFFFu, true, 0xFFFFFFFFu, false)]                // cmp/ge: -1 and 5
    [InlineData("3213", 0xFFFFFFFFu, 5u, false, 5u, true)]
    [InlineData("3213", 5u, 5u, false, 5u, true)]
    [InlineData("3216", 5u, 0xFFFFFFFFu, false, 0xFFFFFFFFu, true)]                // cmp/hi
    [InlineData("3216", 5u, 5u, true, 5u, false)]
    [InlineData("3217", 0xFFFFFFFFu, 0u, false, 0u, true)]                         // cmp/gt: 0 and -1
    [InlineData("3217", 0u, 0xFFFFFFFFu, true, 0xFFFFFFFFu, false)]
    [InlineData("3217", 5u, 5u, true, 5u, false)]
    [InlineData("221C", 0x11223344u, 0x55663377u, false, 0x55663377u, true)]       // cmp/str: 33 is in both
    [InlineData("221C", 0x11223344u, 0x44332211u, true, 0x44332211u, false)]       // the same bytes, in other places
    [InlineData("2218", 0xF0u, 0x0Fu, false, 0x0Fu, true)]                         // tst
    [InlineData("2218", 0xF1u, 0x0Fu, true, 0x0Fu, false)]
    [InlineData("4211", 0u, 0u, false, 0u, true)]                                  // cmp/pz
    [InlineData("4211", 0u, 0x80000000u, true, 0x80000000u, false)]
    [InlineData("4215", 0u, 0u, true, 0u, false)]                                  // cmp/pl
    [InlineData("4215", 0u, 1u, false, 1u, true)]
    [InlineData("4215", 0u, 0x80000000u, true, 0x80000000u, false)]
    // adding and taking off. The plain ones leave T alone
    [InlineData("321C", 0xFFFFFFFFu, 2u, false, 1u, false)]                        // add
    [InlineData("3218", 3u, 10u, true, 7u, true)]                                  // sub
    [InlineData("321E", 0xFFFFFFFFu, 0u, true, 0u, true)]                          // addc
    [InlineData("321E", 1u, 2u, true, 4u, false)]
    [InlineData("321A", 1u, 0u, false, 0xFFFFFFFFu, true)]                         // subc
    [InlineData("321A", 1u, 5u, true, 3u, false)]
    [InlineData("321A", 0xFFFFFFFFu, 0xFFFFFFFFu, true, 0xFFFFFFFFu, true)]
    [InlineData("321F", 1u, 0x7FFFFFFFu, false, 0x80000000u, true)]                // addv
    [InlineData("321F", 0xFFFFFFFFu, 1u, true, 0u, false)]
    [InlineData("321B", 1u, 0x80000000u, false, 0x7FFFFFFFu, true)]                // subv
    [InlineData("321B", 1u, 5u, true, 4u, false)]
    [InlineData("7280", 0u, 0x81u, false, 1u, false)]                              // add #-128
    [InlineData("4210", 0u, 1u, false, 0u, true)]                                  // dt
    [InlineData("4210", 0u, 0u, true, 0xFFFFFFFFu, false)]
    [InlineData("621B", 1u, 0u, false, 0xFFFFFFFFu, false)]                        // neg
    [InlineData("621A", 1u, 0u, false, 0xFFFFFFFFu, true)]                         // negc
    [InlineData("621A", 0u, 9u, true, 0xFFFFFFFFu, true)]
    [InlineData("621A", 0u, 9u, false, 0u, false)]
    // bits
    [InlineData("2219", 0xF0F0u, 0xFF00u, false, 0xF000u, false)]                  // and
    [InlineData("221A", 0xF0F0u, 0xFF00u, false, 0x0FF0u, false)]                  // xor
    [InlineData("221B", 0xF0F0u, 0xFF00u, false, 0xFFF0u, false)]                  // or
    [InlineData("6217", 0x0Fu, 0u, false, 0xFFFFFFF0u, false)]                     // not
    [InlineData("4200", 0u, 0x80000001u, false, 2u, true)]                         // shll
    [InlineData("4220", 0u, 0x40000000u, true, 0x80000000u, false)]                // shal
    [InlineData("4201", 0u, 0x80000001u, false, 0x40000000u, true)]                // shlr
    [InlineData("4221", 0u, 0x80000001u, false, 0xC0000000u, true)]                // shar keeps the sign
    [InlineData("4204", 0u, 0x80000001u, false, 3u, true)]                         // rotl
    [InlineData("4205", 0u, 1u, false, 0x80000000u, true)]                         // rotr
    [InlineData("4224", 0u, 0x80000000u, false, 0u, true)]                         // rotcl goes through T
    [InlineData("4224", 0u, 1u, true, 3u, false)]
    [InlineData("4225", 0u, 1u, false, 0u, true)]                                  // rotcr
    [InlineData("4225", 0u, 2u, true, 0x80000001u, false)]
    [InlineData("4208", 0u, 0x40000001u, true, 4u, true)]                          // shll2
    [InlineData("4218", 0u, 0x01000001u, true, 0x100u, true)]                      // shll8
    [InlineData("4228", 0u, 0x00010001u, true, 0x10000u, true)]                    // shll16
    [InlineData("4209", 0u, 0x80000003u, false, 0x20000000u, false)]               // shlr2
    [InlineData("4219", 0u, 0x800000FFu, false, 0x00800000u, false)]               // shlr8
    [InlineData("4229", 0u, 0x8000FFFFu, false, 0x00008000u, false)]               // shlr16
    // moving
    [InlineData("6213", 0x12345678u, 0u, false, 0x12345678u, false)]               // mov
    [InlineData("E280", 0u, 0u, false, 0xFFFFFF80u, false)]                        // mov #-128
    [InlineData("6218", 0x11223344u, 0u, false, 0x11224433u, false)]               // swap.b
    [InlineData("6219", 0x11223344u, 0u, false, 0x33441122u, false)]               // swap.w
    [InlineData("221D", 0x11112222u, 0x33334444u, false, 0x22223333u, false)]      // xtrct
    [InlineData("621C", 0x12345680u, 0u, false, 0x80u, false)]                     // extu.b
    [InlineData("621D", 0x12348000u, 0u, false, 0x8000u, false)]                   // extu.w
    [InlineData("621E", 0x12345680u, 0u, false, 0xFFFFFF80u, false)]               // exts.b
    [InlineData("621F", 0x12348000u, 0u, false, 0xFFFF8000u, false)]               // exts.w
    // T and nothing
    [InlineData("0229", 0u, 9u, true, 1u, true)]                                   // movt
    [InlineData("0229", 0u, 9u, false, 0u, false)]
    [InlineData("0008", 0u, 9u, true, 9u, false)]                                  // clrt
    [InlineData("0018", 0u, 9u, false, 9u, true)]                                  // sett
    [InlineData("0009", 0u, 9u, true, 9u, true)]                                   // nop
    public void WithTwoRegisters(string instruction, uint r1, uint r2, bool t, uint expectedR2, bool expectedT)
    {
        var program = new PretendProgram(instruction);
        program.Cpu.R[1] = r1;
        program.Cpu.R[2] = r2;
        program.Cpu.SR = t ? 1u : 0;

        program.Run();

        Assert.Equal((expectedR2, expectedT), (program.Cpu.R[2], program.Cpu.T));
        Assert.Equal(r1, program.Cpu.R[1]);
    }

    [Theory]
    [InlineData("88FE", 0xFFFFFFFEu, 0xFFFFFFFEu, true)]   // cmp/eq: the number has a sign
    [InlineData("88FE", 0xFEu, 0xFEu, false)]
    [InlineData("C80F", 0xF0u, 0xF0u, true)]               // tst: the numbers of these have none
    [InlineData("C8F0", 0xF0u, 0xF0u, false)]
    [InlineData("C9F0", 0xFFFFFFFFu, 0xF0u, false)]        // and
    [InlineData("CAF0", 0xFFFFFFFFu, 0xFFFFFF0Fu, false)]  // xor
    [InlineData("CBF0", 1u, 0xF1u, false)]                 // or
    public void WithR0AndANumber(string instruction, uint r0, uint expectedR0, bool expectedT)
    {
        var program = new PretendProgram(instruction);
        program.Cpu.R[0] = r0;

        program.Run();

        Assert.Equal((expectedR0, expectedT), (program.Cpu.R[0], program.Cpu.T));
    }

    [Theory]
    [InlineData("0217", 0xFFFFFFFFu, 2u, 0x77u, 0xFFFFFFFEu)]                  // mul.l leaves MACH alone
    [InlineData("221E", 0x1FFFFu, 0x2FFFFu, 0x77u, 0xFFFE0001u)]               // mulu.w: FFFF times FFFF
    [InlineData("221F", 0x1FFFFu, 0x20002u, 0x77u, 0xFFFFFFFEu)]               // muls.w: -1 times 2
    [InlineData("3215", 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFEu, 1u)]            // dmulu.l
    [InlineData("321D", 0xFFFFFFFFu, 2u, 0xFFFFFFFFu, 0xFFFFFFFEu)]            // dmuls.l: -1 times 2
    [InlineData("0028", 1u, 1u, 0u, 0u)]                                       // clrmac
    public void Multiplying(string instruction, uint r1, uint r2, uint expectedHigh, uint expectedLow)
    {
        var program = new PretendProgram(instruction);
        program.Cpu.R[1] = r1;
        program.Cpu.R[2] = r2;
        program.Cpu.MACH = 0x77;
        program.Cpu.MACL = 0x88;

        program.Run();

        Assert.Equal((expectedHigh, expectedLow), (program.Cpu.MACH, program.Cpu.MACL));
    }

    // The numbers are in RAM. SR 2 is the S bit, which keeps the sum within a limit.
    [Theory]
    [InlineData("021F", "00000003", "FFFFFFFE", 0u, 0u, 5u, 0xFFFFFFFFu, 0xFFFFFFFFu)]                 // mac.l: 3 times -2, and 5
    [InlineData("021F", "00000001", "00000001", 0u, 0x7FFFu, 0xFFFFFFFFu, 0x8000u, 0u)]
    [InlineData("021F", "00000001", "00000001", 2u, 0x7FFFu, 0xFFFFFFFFu, 0x7FFFu, 0xFFFFFFFFu)]       // the highest of 48 bits
    [InlineData("021F", "00000001", "FFFFFFFF", 2u, 0xFFFF8000u, 0u, 0xFFFF8000u, 0u)]                 // the lowest
    [InlineData("021F", "00000002", "00000003", 2u, 0u, 1u, 0u, 7u)]
    [InlineData("421F", "0003", "FFFE", 0u, 0u, 5u, 0xFFFFFFFFu, 0xFFFFFFFFu)]                         // mac.w
    [InlineData("421F", "0001", "0001", 0u, 0u, 0xFFFFFFFFu, 1u, 0u)]
    [InlineData("421F", "0001", "0001", 2u, 0u, 0x7FFFFFFFu, 1u, 0x7FFFFFFFu)]                         // the highest of 32 bits
    [InlineData("421F", "0001", "FFFF", 2u, 0u, 0x80000000u, 1u, 0x80000000u)]                         // the lowest
    [InlineData("421F", "0002", "0003", 2u, 0u, 1u, 0u, 7u)]
    public void MultiplyingAndAdding(string instruction, string first, string second, uint sr, uint high, uint low, uint expectedHigh, uint expectedLow)
    {
        var program = new PretendProgram(instruction);
        int size = first.Length / 2;
        program.Memory.Write(Ram, size, Convert.ToUInt32(first, 16), false);
        program.Memory.Write(Ram + 8, size, Convert.ToUInt32(second, 16), false);
        program.Cpu.R[1] = Ram;
        program.Cpu.R[2] = Ram + 8;
        program.Cpu.SR = sr;
        program.Cpu.MACH = high;
        program.Cpu.MACL = low;

        program.Run();

        Assert.Equal((expectedHigh, expectedLow), (program.Cpu.MACH, program.Cpu.MACL));
        Assert.Equal((Ram + (uint)size, Ram + 8 + (uint)size), (program.Cpu.R[1], program.Cpu.R[2]));
    }

    [Theory]
    [InlineData(1000000007u, 13u)]
    [InlineData(0xFFFFFFFFu, 1u)]
    [InlineData(0xFFFFFFFFu, 0x80000001u)]
    [InlineData(5u, 7u)]
    [InlineData(0u, 3u)]
    public void Dividing_WithoutSigns(uint number, uint by)
    {
        // div0u, then for each bit: rotcl R2, div1 R1,R3. The last rotcl R2 puts the last bit in.
        string steps = string.Concat(Enumerable.Repeat("42243314", 32));
        var program = new PretendProgram("0019" + steps + "4224");
        program.Cpu.R[1] = by;
        program.Cpu.R[2] = number;
        program.Cpu.SR = 0x301; // div0u clears what an earlier division left

        program.Run();

        Assert.Equal(number / by, program.Cpu.R[2]);
    }

    [Theory]
    [InlineData(100, 7)]
    [InlineData(-100, 7)]
    [InlineData(100, -7)]
    [InlineData(-100, -7)]
    [InlineData(-98, 7)]
    public void Dividing_WithSigns(int number, int by)
    {
        // The usual way: the number's sign goes in all of R0, then div0s, 32 steps, and 1 is added
        // to a negative answer.
        string steps = string.Concat(Enumerable.Repeat("42243014", 32));
        var program = new PretendProgram("6323 4324 300A E300 323A 2017" + steps + "4224 323E");
        program.Cpu.R[1] = (uint)by;
        program.Cpu.R[2] = (uint)number;

        program.Run();

        Assert.Equal(number / by, (int)program.Cpu.R[2]);
    }

    // R0 is 20, R1 has the value, R2 is 10 into the RAM, and GBR 40.
    [Theory]
    [InlineData("2210", 0x10u, 1, 0x84u, 0x10u)]           // mov.b R1,@R2
    [InlineData("2211", 0x10u, 2, 0x3384u, 0x10u)]
    [InlineData("2212", 0x10u, 4, 0x11223384u, 0x10u)]
    [InlineData("2214", 0x0Fu, 1, 0x84u, 0x0Fu)]           // mov.b R1,@-R2
    [InlineData("2215", 0x0Eu, 2, 0x3384u, 0x0Eu)]
    [InlineData("2216", 0x0Cu, 4, 0x11223384u, 0x0Cu)]
    [InlineData("0214", 0x30u, 1, 0x84u, 0x10u)]           // mov.b R1,@(R0,R2)
    [InlineData("0215", 0x30u, 2, 0x3384u, 0x10u)]
    [InlineData("0216", 0x30u, 4, 0x11223384u, 0x10u)]
    [InlineData("1213", 0x1Cu, 4, 0x11223384u, 0x10u)]     // mov.l R1,@(12,R2)
    [InlineData("8023", 0x13u, 1, 0x20u, 0x10u)]           // mov.b R0,@(3,R2)
    [InlineData("8123", 0x16u, 2, 0x20u, 0x10u)]
    [InlineData("C003", 0x43u, 1, 0x20u, 0x10u)]           // mov.b R0,@(3,GBR)
    [InlineData("C103", 0x46u, 2, 0x20u, 0x10u)]
    [InlineData("C203", 0x4Cu, 4, 0x20u, 0x10u)]
    public void Writing(string instruction, uint expectedAt, int size, uint value, uint expectedR2)
    {
        var program = new PretendProgram(instruction);
        program.Cpu.R[0] = 0x20;
        program.Cpu.R[1] = 0x11223384;
        program.Cpu.R[2] = Ram + 0x10;
        program.Cpu.GBR = Ram + 0x40;

        program.Run();

        Assert.Equal([new RomWrite(Ram + expectedAt, size, value, false)], program.Memory.Writes);
        Assert.Equal(Ram + expectedR2, program.Cpu.R[2]);
    }

    // The RAM holds 80, 81, 82 and so on. R0 is 20, R1 is 10 into the RAM, and GBR 40.
    [Theory]
    [InlineData("6210", 2, 0xFFFFFF90u, 0x10u)]            // mov.b @R1,R2: a byte keeps its sign
    [InlineData("6211", 2, 0xFFFF9091u, 0x10u)]
    [InlineData("6212", 2, 0x90919293u, 0x10u)]
    [InlineData("6214", 2, 0xFFFFFF90u, 0x11u)]            // mov.b @R1+,R2
    [InlineData("6215", 2, 0xFFFF9091u, 0x12u)]
    [InlineData("6216", 2, 0x90919293u, 0x14u)]
    [InlineData("021C", 2, 0xFFFFFFB0u, 0x10u)]            // mov.b @(R0,R1),R2
    [InlineData("021D", 2, 0xFFFFB0B1u, 0x10u)]
    [InlineData("021E", 2, 0xB0B1B2B3u, 0x10u)]
    [InlineData("5213", 2, 0x9C9D9E9Fu, 0x10u)]            // mov.l @(12,R1),R2
    [InlineData("8413", 0, 0xFFFFFF93u, 0x10u)]            // mov.b @(3,R1),R0
    [InlineData("8513", 0, 0xFFFF9697u, 0x10u)]
    [InlineData("C403", 0, 0xFFFFFFC3u, 0x10u)]            // mov.b @(3,GBR),R0
    [InlineData("C503", 0, 0xFFFFC6C7u, 0x10u)]
    [InlineData("C603", 0, 0xCCCDCECFu, 0x10u)]
    public void Reading(string instruction, int register, uint expected, uint expectedR1)
    {
        PretendProgram program = WithCountingRam(instruction).Run();

        Assert.Equal(expected, program.Cpu.R[register]);
        Assert.Equal(Ram + expectedR1, program.Cpu.R[1]);
    }

    [Fact]
    public void ReadingToTheRegisterWithTheAddress_KeepsWhatWasRead()
    {
        PretendProgram program = WithCountingRam("6116").Run(); // mov.l @R1+,R1

        Assert.Equal(0x90919293u, program.Cpu.R[1]);
    }

    // R0 is 20 and GBR 40, so these are for the byte at 60, which holds E0.
    [Theory]
    [InlineData("CC0F", 0xE0, true)]    // tst.b
    [InlineData("CC20", 0xE0, false)]
    [InlineData("CD20", 0x20, false)]   // and.b
    [InlineData("CEFF", 0x1F, false)]   // xor.b
    [InlineData("CF0F", 0xEF, false)]   // or.b
    public void ChangingAByteInMemory(string instruction, byte expected, bool expectedT)
    {
        PretendProgram program = WithCountingRam(instruction).Run();

        Assert.Equal((expected, expectedT), (program.Memory.Read8(Ram + 0x60), program.Cpu.T));
    }

    [Theory]
    [InlineData(0u, 0x80, true)]
    [InlineData(1u, 0x81, false)]
    public void TestAndSet(uint before, byte expected, bool expectedT)
    {
        var program = new PretendProgram("421B"); // tas.b @R2
        program.Memory.Write(Ram, 1, before, false);
        program.Cpu.R[2] = Ram;

        program.Run();

        Assert.Equal((expected, expectedT), (program.Memory.Read8(Ram), program.Cpu.T));
    }

    // From R1, onto the stack (R2), then 0 from R4, off the stack, and to R3.
    [Theory]
    [InlineData("410E 4203 440E 4207 0302", 0x3F3u)]       // SR has only these bits
    [InlineData("411E 4213 441E 4217 0312", 0xFFFFFFFFu)]  // GBR
    [InlineData("412E 4223 442E 4227 0322", 0xFFFFFFFFu)]  // VBR
    [InlineData("410A 4202 440A 4206 030A", 0xFFFFFFFFu)]  // MACH
    [InlineData("411A 4212 441A 4216 031A", 0xFFFFFFFFu)]  // MACL
    [InlineData("412A 4222 442A 4226 032A", 0xFFFFFFFFu)]  // PR
    public void TheSpecialRegisters(string instructions, uint expected)
    {
        var program = new PretendProgram(instructions);
        program.Cpu.R[1] = 0xFFFFFFFF;
        program.Cpu.R[2] = Ram + 0x10;

        program.Run();

        Assert.Equal(expected, program.Cpu.R[3]);
        Assert.Equal(expected, program.Memory.Read32(Ram + 0x0C));
        Assert.Equal(Ram + 0x10, program.Cpu.R[2]);
    }

    // Each jumps over the third instruction. The second, in the delay slot, still runs.
    [Theory]
    [InlineData("A001", false, false)]   // bra
    [InlineData("B001", false, true)]    // bsr
    [InlineData("0423", false, false)]   // braf R4
    [InlineData("0403", false, true)]    // bsrf R4
    [InlineData("452B", false, false)]   // jmp @R5
    [InlineData("450B", false, true)]    // jsr @R5
    [InlineData("000B", false, false)]   // rts
    [InlineData("8D01", true, false)]    // bt/s
    [InlineData("8F01", false, false)]   // bf/s
    public void AJumpWithADelaySlot_RunsTheInstructionAfterItFirst(string jump, bool t, bool setsTheWayBack)
    {
        PretendProgram program = RunJump(jump, t);

        Assert.Equal([7u, 0u, 7u], program.Cpu.R[1..4]);
        Assert.Equal(setsTheWayBack ? 0x104u : 0x106u, program.Cpu.PR);
    }

    [Theory]
    [InlineData("8901", true)]           // bt
    [InlineData("8B01", false)]          // bf
    public void AJumpWithoutADelaySlot_GoesAtOnce(string jump, bool t)
    {
        Assert.Equal([0u, 0u, 7u], RunJump(jump, t).Cpu.R[1..4]);
    }

    [Theory]
    [InlineData("8901", false)]
    [InlineData("8B01", true)]
    [InlineData("8D01", false)]
    [InlineData("8F01", true)]
    public void AJumpWhoseConditionIsntMet_GoesOn(string jump, bool t)
    {
        Assert.Equal([7u, 7u, 7u], RunJump(jump, t).Cpu.R[1..4]);
    }

    [Fact]
    public void ALoop_JumpsBack()
    {
        // mov #3,R1; add #1,R2; dt R1; bf to the add
        PretendProgram program = new PretendProgram("E103 7201 4110 8BFC").Run();

        Assert.Equal((0u, 3u), (program.Cpu.R[1], program.Cpu.R[2]));
    }

    [Fact]
    public void WhatsReadFromADistanceToTheInstruction_IsCountedFrom4PastIt()
    {
        // At 102 mov.l: 106 rounded down to 104, and 2 times 4 on. At 104 mova: 108, and 4 on.
        // At 106 mov.w: 10A, not rounded, and 2 on. Then bra past the number, which is at 10C.
        PretendProgram program = new PretendProgram("0009 D102 C701 9201 A002 0009 CAFEF00D").Run();

        Assert.Equal(0xCAFEF00Du, program.Cpu.R[1]);
        Assert.Equal(0x10Cu, program.Cpu.R[0]);
        Assert.Equal(0xFFFFCAFEu, program.Cpu.R[2]);
    }

    private static PretendProgram RunJump(string jump, bool t)
    {
        var program = new PretendProgram(jump + "E107 E207 E307"); // mov #7 to R1, R2 and R3
        program.Cpu.R[4] = 2;
        program.Cpu.R[5] = 0x106;
        program.Cpu.PR = 0x106;
        program.Cpu.SR = t ? 1u : 0;
        return program.Run();
    }

    private static PretendProgram WithCountingRam(string instruction)
    {
        var program = new PretendProgram(instruction);
        for (uint i = 0; i < 0x80; i++)
        {
            program.Memory.Write(Ram + i, 1, 0x80 + i, false);
        }
        program.Cpu.R[0] = 0x20;
        program.Cpu.R[1] = Ram + 0x10;
        program.Cpu.GBR = Ram + 0x40;
        return program;
    }
}
