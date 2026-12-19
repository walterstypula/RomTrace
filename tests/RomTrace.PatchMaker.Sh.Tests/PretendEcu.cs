using System.Buffers.Binary;

namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// What the pretend processor runs in: a made-up 64 KB ROM, some RAM and a stack, with the
/// registers set to numbers that show if a routine changes one.
/// </summary>
internal static class PretendEcu
{
    public const uint StackTop = 0xFFFFFF00;

    /// <summary>Where a routine returns to. Nothing is there: the run stops before it.</summary>
    public const uint Caller = 0x0F00;

    private const uint StackStart = 0xFFFFF000;
    private const int StackLength = 0x1000;
    private const byte StackFill = 0x99;

    public static PretendSh2e Make(byte[] rom, uint ramStart, int ramLength, byte ramFill)
    {
        var processor = new PretendSh2e();
        processor.AddMemory(0, rom, canBeWritten: false);
        processor.AddMemory(ramStart, Enumerable.Repeat(ramFill, ramLength).ToArray(), canBeWritten: true);
        processor.AddMemory(StackStart, Enumerable.Repeat(StackFill, StackLength).ToArray(), canBeWritten: true);
        processor.R[15] = StackTop;
        processor.PR = Caller;
        return processor;
    }

    /// <summary>A number for each of R8 to R14, to see if one changes.</summary>
    public static uint Sentinel(int register) => 0xC0DE0000u + (uint)register;

    public static void SetSavedRegisters(PretendSh2e processor)
    {
        for (int register = 8; register <= 14; register++)
        {
            processor.R[register] = Sentinel(register);
        }
    }

    public static void Put(byte[] rom, uint address, string hex) =>
        Convert.FromHexString(hex.Replace(" ", "")).CopyTo(rom, (int)address);

    public static void Put(byte[] rom, uint address, byte[] bytes) => bytes.CopyTo(rom, (int)address);

    /// <summary>
    /// A made-up function like the ECU's own that the start-up routine calls first: it clears the
    /// RAM from <paramref name="clearFrom"/>, then fills R0 to R7 with junk, which a function may do.
    /// It has to be at a multiple of 4. Written by hand: each line is one instruction.
    /// </summary>
    public static byte[] RamClearingFunction(uint clearFrom, uint clearLength)
    {
        byte[] code = Convert.FromHexString((
            "D00B" +  // mov.l @(2030),R0   where to clear from
            "D10C" +  // mov.l @(2034),R1   how many bytes
            "E200" +  // mov #0,R2
            "2020" +  // mov.b R2,@R0       the loop
            "7001" +  // add #1,R0
            "4110" +  // dt R1
            "8BFB" +  // bf the loop
            "E0F1" + "E1F2" + "E2F3" + "E3F4" + "E4F5" + "E5F6" + "E6F7" + "E7F8" + // junk in R0 to R7
            "000B" +  // rts
            "0009")); // nop
        var function = new byte[0x38];
        code.CopyTo(function, 0);
        BinaryPrimitives.WriteUInt32BigEndian(function.AsSpan(0x30), clearFrom);
        BinaryPrimitives.WriteUInt32BigEndian(function.AsSpan(0x34), clearLength);
        return function;
    }

    public const int RamClearingFunctionLength = 0x38;
}
