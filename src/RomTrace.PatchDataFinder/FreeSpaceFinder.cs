using RomTrace.PatchMaker;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchRecord;

namespace RomTrace.PatchDataFinder;

/// <summary>
/// Looks for ROM and RAM the ECU doesn't seem to use. Nothing in a ROM proves that some RAM is
/// free, so what it finds still has to be logged on the car.
/// </summary>
public static class FreeSpaceFinder
{
    private const int RomStep = 0x1000;
    private const int MostRom = 0x8000;
    private const int FewestRom = 0x1000;

    private const int RamStep = 0x10;
    private const int MostRam = 0x1000;
    private const int FewestRam = 0x200;

    // Every byte of RAM before the start-up function runs, so one that's 0 after it was cleared.
    private const byte Junk = 0xA5;

    // Enough for a start-up function that clears all of the RAM a byte at a time.
    private const int MostSteps = 5_000_000;

    // Where the processor gets its first stack address from when it starts.
    private const int StackAddressAt = 4;

    // The stack grows down from there. This much below it is left alone, whatever the rest says.
    private const uint RoomForStack = 0x400;

    /// <summary>
    /// The longest stretch of empty (FF) ROM, or null if there's no long one.
    /// </summary>
    public static MemoryRange? FindRom(Rom rom)
    {
        int bestStart = 0;
        int bestLength = 0;
        int start = 0;
        for (int at = 0; at <= rom.Bytes.Length; at++)
        {
            if (at < rom.Bytes.Length && rom.Bytes[at] == 0xFF)
            {
                continue;
            }
            // A file can have FF at its start where the ECU has its boot program, so that's not free.
            if (start > 0 && at - start > bestLength)
            {
                bestStart = start;
                bestLength = at - start;
            }
            start = at + 1;
        }

        // The last FFs before it can still be part of a table. Starting at a round address leaves
        // some room, and always at least one byte.
        int free = (bestStart / RomStep + 1) * RomStep;
        int length = Math.Min((bestStart + bestLength - free) / RomStep * RomStep, MostRom);
        return length < FewestRom ? null : new MemoryRange((uint)free, (uint)length);
    }

    /// <summary>
    /// RAM that the start-up function clears, that the program holds no address in, and that's away
    /// from the stack. Null if there's none, or if the ROM doesn't say where the stack is.
    /// </summary>
    public static MemoryRange? FindRam(Rom rom, uint startUpFunction)
    {
        var runner = new Sh2eRunner();
        int? stackLimit = StackLimit(rom, runner);
        if (stackLimit is null)
        {
            return null;
        }

        var junk = new byte[runner.RamLength];
        junk.AsSpan().Fill(Junk);
        RomRun run = runner.Run(rom.Bytes, startUpFunction, junk, seed: 1, MostSteps);
        if (run.Problem is not null)
        {
            return null;
        }

        bool[] used = AddressesInProgram(rom, runner);
        int bestEnd = 0;
        int bestLength = 0;
        int length = 0;
        for (int at = 0; at < stackLimit; at++)
        {
            bool free = run.Ram[at] == 0 && !used[at];
            length = free ? length + 1 : 0;
            if (length > bestLength)
            {
                bestLength = length;
                bestEnd = at + 1;
            }
        }

        // The address before the gap can be the start of something long that reaches into it, so
        // only the half furthest from it is taken.
        int take = Math.Min(bestLength / 2, MostRam) / RamStep * RamStep;
        if (take < FewestRam)
        {
            return null;
        }
        int freeEnd = bestEnd / RamStep * RamStep;
        return new MemoryRange(runner.RamStart + (uint)(freeEnd - take), (uint)take);
    }

    /// <summary>
    /// Whether the ROM says where the stack starts. A file without the ECU's boot program doesn't.
    /// </summary>
    public static bool KnowsStack(Rom rom) => StackLimit(rom, new Sh2eRunner()) is not null;

    // How far into the RAM free RAM can go before it's too near the stack.
    private static int? StackLimit(Rom rom, Sh2eRunner runner)
    {
        long offset = (long)rom.Read4Bytes(StackAddressAt) - RoomForStack - runner.RamStart;
        return offset > 0 && offset < runner.RamLength ? (int)offset : null;
    }

    private static bool[] AddressesInProgram(Rom rom, Sh2eRunner runner)
    {
        var used = new bool[runner.RamLength];
        for (int at = 0; at + 4 <= rom.Bytes.Length; at += 4)
        {
            MarkUsed(used, (long)rom.Read4Bytes(at) - runner.RamStart);
        }
        foreach (uint address in rom.AddressesKeptIn2Bytes())
        {
            MarkUsed(used, (long)address - runner.RamStart);
        }
        return used;
    }

    private static void MarkUsed(bool[] used, long offset)
    {
        if (offset >= 0 && offset < used.Length)
        {
            used[offset] = true;
        }
    }
}
