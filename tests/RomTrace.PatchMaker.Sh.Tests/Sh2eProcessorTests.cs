namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// The bytes expected here were worked out by hand, from the instructions beside them, and not
/// with the code they test.
/// </summary>
public class Sh2eProcessorTests
{
    // Made-up descriptions: the cells of the first are at 5020, of the second at 5000.
    private const string OneAxis = "0006 0800 00005100 00005020 3F000000 00000000";
    private const string TwoAxis = "0005 0003 00005100 00005120 00005000 04000000 3F000000 C1A00000";

    private readonly Sh2eProcessor processor = new();

    [Fact]
    public void StartUpRoutine_IsExactlyThis()
    {
        var places = new StartUpPlaces(OldFunction: 0x00002000, TableCount: 0x00008112, Tables: 0x00008138,
            MarkerInRom: 0x00008078, MarkerInRam: 0xFFFF8004);

        byte[] routine = processor.MakeStartUpRoutine(0x8004, places);

        string expected = Hex("""
            4F22        ; 00 sts.l PR,@-R15
            D00E        ; 02 mov.l 3C,R0          the old function: 04 + 0E*4
            400B        ; 04 jsr @R0
            0009        ; 06 nop
            D10D        ; 08 mov.l 40,R1          where the number of tables is: 0C + 0D*4
            6111        ; 0A mov.w @R1,R1
            611D        ; 0C extu.w R1,R1
            D20D        ; 0E mov.l 44,R2          the list of tables: 10 + 0D*4
            6326        ; 10 mov.l @R2+,R3        next table
            6426        ; 12 mov.l @R2+,R4
            6526        ; 14 mov.l @R2+,R5
            7204        ; 16 add #4,R2
            6034        ; 18 mov.b @R3+,R0        next byte
            2400        ; 1A mov.b R0,@R4
            7401        ; 1C add #1,R4
            4510        ; 1E dt R5
            8BFA        ; 20 bf 18                24 - 6*2
            4110        ; 22 dt R1
            8BF4        ; 24 bf 10                28 - 0C*2
            D108        ; 26 mov.l 48,R1          the marker in the ROM: 28 + 8*4
            D208        ; 28 mov.l 4C,R2          the marker in RAM: 2C + 8*4
            E304        ; 2A mov #4,R3
            6016        ; 2C mov.l @R1+,R0        next 4 bytes
            2202        ; 2E mov.l R0,@R2
            7204        ; 30 add #4,R2
            4310        ; 32 dt R3
            8BFA        ; 34 bf 2C                38 - 6*2
            4F26        ; 36 lds.l @R15+,PR
            000B        ; 38 rts
            0009        ; 3A nop
            00002000    ; 3C
            00008112    ; 40
            00008138    ; 44
            00008078    ; 48
            FFFF8004    ; 4C
            """);
        Assert.Equal(expected, Convert.ToHexString(routine));
        Assert.Equal(processor.StartUpRoutineLength, routine.Length);
    }

    [Fact]
    public void Jump_At2PastAMultipleOf4_Is10Bytes()
    {
        string expected = Hex("""
            D001        ; 3002 mov.l 3008,R0      3004 + 1*4
            402B        ; 3004 jmp @R0
            0009        ; 3006 nop
            00008054    ; 3008
            """);
        Assert.Equal(expected, Convert.ToHexString(processor.MakeJump(0x3002, 0x8054)));
    }

    [Fact]
    public void Jump_AtAMultipleOf4_Is12Bytes()
    {
        string expected = Hex("""
            D001        ; 3000 mov.l 3008,R0      3004 + 1*4
            402B        ; 3002 jmp @R0
            0009        ; 3004 nop
            0009        ; 3006 nop                so the address is on a multiple of 4
            00008054    ; 3008
            """);
        Assert.Equal(expected, Convert.ToHexString(processor.MakeJump(0x3000, 0x8054)));
    }

    [Fact]
    public void BlockWriteRoutine_For10BytesReplaced_IsExactlyThis()
    {
        var replaced = new ExpectedBytes(0x3002, Convert.FromHexString("2FE62FD62FC6E500E601"));

        byte[] routine = processor.MakeBlockWriteRoutine(0x8054, replaced);

        string expected = Hex("""
            4F22        ; 00 sts.l PR,@-R15
            4F03        ; 02 stc.l SR,@-R15
            0002        ; 04 stc SR,R0
            CBE0        ; 06 or #E0,R0
            400E        ; 08 ldc R0,SR
            2FE6        ; 0A mov.l R14,@-R15      the replaced instructions
            2FD6        ; 0C mov.l R13,@-R15
            2FC6        ; 0E mov.l R12,@-R15
            E500        ; 10 mov #0,R5
            E601        ; 12 mov #1,R6
            D003        ; 14 mov.l 24,R0          18 + 3*4
            400B        ; 16 jsr @R0
            0009        ; 18 nop
            4F07        ; 1A ldc.l @R15+,SR
            4F26        ; 1C lds.l @R15+,PR
            000B        ; 1E rts
            0009        ; 20 nop
            0009        ; 22 nop                  so the address is on a multiple of 4
            0000300C    ; 24 the rest of the function: 3002 + 0A
            """);
        Assert.Equal(expected, Convert.ToHexString(routine));
    }

    [Fact]
    public void BlockWriteRoutine_For12BytesReplaced_IsExactlyThis()
    {
        var replaced = new ExpectedBytes(0x3000, Convert.FromHexString("2FE62FD62FC62FB6E500E601"));

        byte[] routine = processor.MakeBlockWriteRoutine(0x8054, replaced);

        string expected = Hex("""
            4F22        ; 00 sts.l PR,@-R15
            4F03        ; 02 stc.l SR,@-R15
            0002        ; 04 stc SR,R0
            CBE0        ; 06 or #E0,R0
            400E        ; 08 ldc R0,SR
            2FE6        ; 0A mov.l R14,@-R15      the replaced instructions
            2FD6        ; 0C mov.l R13,@-R15
            2FC6        ; 0E mov.l R12,@-R15
            2FB6        ; 10 mov.l R11,@-R15
            E500        ; 12 mov #0,R5
            E601        ; 14 mov #1,R6
            D003        ; 16 mov.l 24,R0          18 + 3*4
            400B        ; 18 jsr @R0
            0009        ; 1A nop
            4F07        ; 1C ldc.l @R15+,SR
            4F26        ; 1E lds.l @R15+,PR
            000B        ; 20 rts
            0009        ; 22 nop
            0000300C    ; 24 the rest of the function: 3000 + 0C
            """);
        Assert.Equal(expected, Convert.ToHexString(routine));
    }

    [Theory]
    [InlineData(0x3002, "2FE62FD62FC6E500E601")]
    [InlineData(0x3000, "2FE62FD62FC62F16E1FFEE80")]
    [InlineData(0x3002, "2F462FD62FC6E500E601")]
    public void WhyNotReplaceable_SaysNothing_WhenItIs(uint address, string holds)
    {
        Assert.Null(processor.WhyNotReplaceable(new ExpectedBytes(address, Convert.FromHexString(holds))));
    }

    [Theory]
    [InlineData(0x3002, "2FE62FD62FC6E500")]            // too few bytes
    [InlineData(0x3002, "2FE62FD62FC62FB6E500E601")]    // 12 where a jump takes 10
    [InlineData(0x3000, "2FE62FD62FC6E500E601")]        // 10 where a jump takes 12
    [InlineData(0x3002, "2FE62FD62FC6E500E6")]          // half an instruction
    public void WhyNotReplaceable_RefusesAnotherLengthThanTheJumps(uint address, string holds)
    {
        Assert.Contains("a jump at", processor.WhyNotReplaceable(new ExpectedBytes(address, Convert.FromHexString(holds))));
    }

    [Fact]
    public void WhyNotReplaceable_RefusesAnOddAddress()
    {
        Assert.Contains("3001, an odd address", processor.WhyNotReplaceable(new ExpectedBytes(0x3001, new byte[10])));
    }

    [Theory]
    [InlineData("E000")]    // mov #0,R0            the jump uses R0
    [InlineData("EF00")]    // mov #0,R15           would lose the stack
    [InlineData("2F06")]    // mov.l R0,@-R15       R0 isn't what it was any more
    [InlineData("2FF6")]    // mov.l R15,@-R15      the stack isn't where it was
    [InlineData("4F22")]    // sts.l PR,@-R15       the routine's own call changes PR
    [InlineData("4F12")]    // sts.l MACL,@-R15
    [InlineData("2E46")]    // mov.l R4,@-R14       not on the stack
    [InlineData("2F42")]    // mov.l R4,@R15        writes over the stack
    [InlineData("2F45")]    // mov.w R4,@-R15
    [InlineData("D501")]    // mov.l @(4,PC),R5     reads from another place once it's moved
    [InlineData("9501")]    // mov.w @(2,PC),R5     the same
    [InlineData("C701")]    // mova @(4,PC),R0      the same
    [InlineData("8B00")]    // bf                   the same
    [InlineData("A000")]    // bra                  the same
    [InlineData("B000")]    // bsr                  the same
    [InlineData("410B")]    // jsr @R1
    [InlineData("000B")]    // rts
    [InlineData("7FFC")]    // add #-4,R15
    [InlineData("6543")]    // mov R4,R5            not one of the two kinds allowed
    [InlineData("50F1")]    // mov.l @(4,R15),R0    takes something from the stack
    [InlineData("65F2")]    // mov.l @R15,R5        the same
    [InlineData("0009")]    // nop
    [InlineData("FFFF")]
    public void WhyNotReplaceable_RefusesWhatCantBeMoved_InEveryPlace(string instruction)
    {
        for (int place = 0; place < 5; place++)
        {
            string[] instructions = ["2FE6", "2FD6", "2FC6", "E500", "E601"];
            instructions[place] = instruction;

            string? why = processor.WhyNotReplaceable(new ExpectedBytes(0x3002, Convert.FromHexString(string.Concat(instructions))));

            Assert.Contains($"the instruction {instruction} (at {0x3002 + place * 2:X})", why);
        }
    }

    [Fact]
    public void ADescriptionsCopy_DiffersOnlyInWhereItsCellsAre()
    {
        Assert.Equal(Hex("0006 0800 00005100 FFFF8040 3F000000 00000000"),
            Convert.ToHexString(processor.MoveCells(Convert.FromHexString(Hex(OneAxis)), TablePointerKind.OneAxis, 0xFFFF8040)));
        Assert.Equal(Hex("0005 0003 00005100 00005120 FFFF8010 04000000 3F000000 C1A00000"),
            Convert.ToHexString(processor.MoveCells(Convert.FromHexString(Hex(TwoAxis)), TablePointerKind.TwoAxis, 0xFFFF8010)));
        Assert.Equal(20, processor.DescriptionLength(TablePointerKind.OneAxis));
        Assert.Equal(28, processor.DescriptionLength(TablePointerKind.TwoAxis));
    }

    [Theory]
    [InlineData(OneAxis, TablePointerKind.OneAxis, 0x5020, 1, 6, null)]
    [InlineData(OneAxis, TablePointerKind.OneAxis, 0x5020, 6, 1, null)]
    [InlineData(OneAxis, TablePointerKind.OneAxis, 0x5020, 3, 2, "6 cells in one row")]
    [InlineData(OneAxis, TablePointerKind.OneAxis, 0x5020, 1, 5, "6 cells in one row")]
    [InlineData(OneAxis, TablePointerKind.OneAxis, 0x5021, 1, 6, "at 5020")]
    [InlineData(TwoAxis, TablePointerKind.TwoAxis, 0x5000, 5, 3, null)]
    [InlineData(TwoAxis, TablePointerKind.TwoAxis, 0x5000, 3, 5, "5 cells across and 3 down")]
    [InlineData(TwoAxis, TablePointerKind.TwoAxis, 0x5004, 5, 3, "at 5000")]
    public void ADescription_HasToBeTheTables(string description, TablePointerKind kind, uint cells, int across, int down, string? problem)
    {
        var table = new PatchableTable("Test", "", false, [], cells, across, down, 1, []);

        string? why = processor.WhyNotItsDescription(Convert.FromHexString(Hex(description)), kind, table);

        if (problem is null)
        {
            Assert.Null(why);
        }
        else
        {
            Assert.Contains(problem, why);
        }
    }

    // The hex digits, without the spaces and what's after a ";".
    private static string Hex(string text)
    {
        string hex = "";
        foreach (string line in text.Split('\n'))
        {
            hex += line.Split(';')[0].Replace(" ", "").Trim();
        }
        return hex;
    }
}
