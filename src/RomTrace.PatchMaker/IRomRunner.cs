namespace RomTrace.PatchMaker;

/// <summary>
/// Runs a function of a ROM on a pretend processor, to see what it does. One for each processor.
/// </summary>
public interface IRomRunner
{
    /// <summary>
    /// The processor's name in the data files, like "SH-2E".
    /// </summary>
    string Processor { get; }

    /// <summary>
    /// The address the RAM starts at.
    /// </summary>
    uint RamStart { get; }

    /// <summary>
    /// How many bytes of RAM there are.
    /// </summary>
    int RamLength { get; }

    /// <summary>
    /// Runs one function until it goes back to its caller. The same arguments always give the same
    /// result. It may be called from several threads at once.
    /// </summary>
    /// <param name="rom">the whole ROM. It's never changed</param>
    /// <param name="function">the function's address</param>
    /// <param name="ram">what all of the RAM holds before the run. It's never changed</param>
    /// <param name="seed">chooses what's in the registers the function is given</param>
    /// <param name="mostSteps">how many instructions it may take before it's stopped</param>
    RomRun Run(byte[] rom, uint function, byte[] ram, int seed, int mostSteps);
}

/// <summary>
/// What a function did.
/// </summary>
/// <param name="Problem">
/// What went wrong, as a sentence, or null if it came back to its caller with the stack and the
/// registers that a function must keep as they were. With a problem, the rest is what there was then.
/// </param>
/// <param name="UsedCallersStack">
/// whether it read or wrote what its caller has on the stack. That's always a problem too
/// </param>
/// <param name="Ram">what all of the RAM holds after the run</param>
/// <param name="Answer">what it gave its caller, or null if it left that register as it was</param>
/// <param name="InterruptLevel">how urgent an interrupt had to be at the end: only those above this level get through</param>
/// <param name="OtherRegisters">
/// what the processor's other registers hold at the end, that a function may set for the rest of the
/// program. Always the same ones, in the same order
/// </param>
/// <param name="Writes">every write to the RAM and the chip's registers, in order. Writes to the stack aren't in it</param>
public sealed record RomRun(
    string? Problem,
    bool UsedCallersStack,
    byte[] Ram,
    uint? Answer,
    int InterruptLevel,
    IReadOnlyList<RomRegister> OtherRegisters,
    IReadOnlyList<RomWrite> Writes);

/// <summary>
/// What a register holds.
/// </summary>
/// <param name="Name">its name in the processor's manual</param>
/// <param name="Value">what's in it</param>
public readonly record struct RomRegister(string Name, uint Value);

/// <summary>
/// One write to memory.
/// </summary>
/// <param name="Address">where</param>
/// <param name="Size">how many bytes: 1, 2 or 4</param>
/// <param name="Value">what was written</param>
/// <param name="InterruptsHeldOff">whether almost nothing could interrupt the program at that moment</param>
public readonly record struct RomWrite(uint Address, int Size, uint Value, bool InterruptsHeldOff);
