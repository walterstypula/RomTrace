using System.Buffers.Binary;

namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// Functions like an ECU has, made up, for a patch to be tried with.
/// </summary>
internal static class MadeUpFunctions
{
    public const int RamClearingFunctionLength = 0x38;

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
        var function = new byte[RamClearingFunctionLength];
        code.CopyTo(function, 0);
        BinaryPrimitives.WriteUInt32BigEndian(function.AsSpan(0x30), clearFrom);
        BinaryPrimitives.WriteUInt32BigEndian(function.AsSpan(0x34), clearLength);
        return function;
    }
}
