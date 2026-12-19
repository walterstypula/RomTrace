namespace RomTrace.PatchMaker.ShRunner;

/// <summary>
/// The part of the chip that copies memory by itself while the program goes on (DMA). The ECU's
/// start-up uses it to fill its RAM: it sets it going, then waits for the bit that says it's done.
/// </summary>
/// <remarks>
/// Where these registers are, and what the numbers in them mean, was worked out from how a program
/// uses them. It wasn't checked against the chip's manual. So only the one kind of copy that was
/// seen is done, any other ends the run, and nothing should depend on how much of the RAM it filled.
/// </remarks>
internal static class DmaUnit
{
    private const uint SourceAt = 0xFFFFECC0;
    private const uint DestinationAt = 0xFFFFECC4;
    private const uint CountAt = 0xFFFFECC8;   // how many times 4 bytes
    private const uint ControlAt = 0xFFFFECCC;

    private const uint StartBit = 1;
    private const uint DoneBit = 2;

    // In the low half of the control register: 4 bytes at a time, always from the same place, to
    // RAM going up. The top half only says what the copy waits for, which doesn't matter here.
    private const uint KnownCopy = 0x0129;

    /// <summary>
    /// Whether a write to a chip register may start a copy.
    /// </summary>
    public static bool IsStartedBy(uint address) => address >= ControlAt && address < ControlAt + 4;

    /// <summary>
    /// Does the whole copy at once, if the control register now says to.
    /// </summary>
    public static void Run(EcuMemory memory, bool interruptsHeldOff)
    {
        uint control = memory.Read32(ControlAt);
        if ((control & StartBit) == 0)
        {
            return;
        }
        if ((control & 0xFFFF) != KnownCopy)
        {
            throw new RunProblemException($"It started a DMA copy of a kind that isn't known, with {control:X8} at {ControlAt:X}.");
        }

        uint value = memory.Read32(memory.Read32(SourceAt));
        uint destination = memory.Read32(DestinationAt);
        uint count = memory.Read32(CountAt);
        for (uint i = 0; i < count; i++)
        {
            if (!EcuMemory.IsRam(destination))
            {
                throw new RunProblemException($"It started a DMA copy to {destination:X}, which isn't RAM.");
            }
            memory.Write(destination, 4, value, interruptsHeldOff);
            destination += 4;
        }

        memory.WriteRegister(DestinationAt, 4, destination);
        memory.WriteRegister(CountAt, 4, 0);
        memory.WriteRegister(ControlAt, 4, control | DoneBit);
    }
}
