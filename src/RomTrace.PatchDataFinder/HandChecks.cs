using RomTrace.PatchRecord;

namespace RomTrace.PatchDataFinder;

/// <summary>
/// What the user has to check by hand before a ROM patched from a draft is flashed: nothing here
/// can prove any of it.
/// </summary>
internal static class HandChecks
{
    /// <param name="draft">one with nothing missing</param>
    public static List<string> For(Draft draft, byte[] rom, string romId)
    {
        var checks = new List<string>
        {
            $"Free RAM, {RangeText(draft.FreeRam!)}: this is a guess. Log it on the unpatched car, in all kinds of driving. If it ever changes, pick another part.",
            $"Free ROM, {RangeText(draft.FreeRom!)}: it's empty, but make sure that your flash tool doesn't use it, and that no checksum you don't know about covers it.",
            $"Start-up function, {draft.StartUpPointer!.Holds:X}: found by how it starts, which doesn't prove what it does. Read its code. It has to clear all of the free RAM, and nothing may clear that again later. The stack can't be in what it clears. It has to be given nothing when it's called, and nothing may use what it returns.",
            $"Block write function, {draft.BlockWrite!.Address:X}: found by how it starts, which doesn't prove what it does. Read its code. It has to be the one that writes a block to RAM over SSM, take nothing from the stack, be short, and never wait for an interrupt. Between bytes it has to put back the interrupt mask it found, not a fixed one. Nothing may jump into its first {draft.BlockWrite.Holds.Length} bytes, which are replaced.",
            "Interrupts: no code that reads a live 4-byte value may run on a level 15 interrupt, which the patch can't hold off.",
            "The tables: check that each is the one its name says, and that none is a fuel cut, rev limit, boost limit, knock detection or throttle table. The program mustn't use a table's values in another way, or read anything else through the same pointers.",
        };
        string romIdCheck = $"ROM ID {romId}: check it against what the ECU gives on connecting.";
        if (rom.AsSpan().IndexOf(Convert.FromHexString(romId)) < 0)
        {
            romIdCheck += " It isn't in this ROM, though it usually is.";
        }
        checks.Add(romIdCheck);
        foreach (TableWithoutPartner table in draft.Tables.WithoutPartner)
        {
            checks.Add($"{table.Name}: it isn't picked, as the table that goes with it, {table.Partner}, isn't in the draft. The engine may use that one at times, with the ROM's values.");
        }
        checks.Add("The way back: have a sure way to flash the old ROM if the car won't start, and try it first.");
        return checks;
    }

    /// <summary>
    /// The first and last address, like "6000 to DFFF".
    /// </summary>
    public static string RangeText(MemoryRange range) => $"{range.Start:X} to {range.End - 1:X}";
}
