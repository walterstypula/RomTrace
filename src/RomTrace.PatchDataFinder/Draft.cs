using RomTrace.PatchMaker;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchDataFinder;

/// <summary>
/// What was found in a ROM for its patch data file. What's null wasn't found, and the file can't
/// be written without it.
/// </summary>
public sealed record Draft(
    ExpectedPointer? StartUpPointer,
    ExpectedBytes? BlockWrite,
    bool KnowsStack,
    MemoryRange? FreeRam,
    MemoryRange? FreeRom,
    FoundTables Tables)
{
    public static Draft Make(Rom rom, IReadOnlyList<TableDefinition> defined)
    {
        ExpectedPointer? startUp = FunctionFinder.FindStartUpPointer(rom);
        return new Draft(
            startUp,
            FunctionFinder.FindBlockWrite(rom),
            FreeSpaceFinder.KnowsStack(rom),
            startUp is null ? null : FreeSpaceFinder.FindRam(rom, startUp.Holds),
            FreeSpaceFinder.FindRom(rom),
            TableFinder.Find(rom, defined));
    }

    /// <summary>
    /// What's missing, for the user. Empty if the file can be written.
    /// </summary>
    public List<string> Missing()
    {
        var missing = new List<string>();
        if (StartUpPointer is null)
        {
            missing.Add("the function that clears the RAM at start-up, or the one pointer to it");
        }
        else if (!KnowsStack)
        {
            missing.Add("where the stack starts, so free RAM can't be kept away from it. It's in the ECU's boot program, which this file hasn't got: use a full read of the ECU");
        }
        else if (FreeRam is null)
        {
            missing.Add("free RAM: a long enough part that's cleared at start-up and not used");
        }
        if (BlockWrite is null)
        {
            missing.Add("the function that writes a block to RAM over SSM");
        }
        if (FreeRom is null)
        {
            missing.Add("free ROM: a long enough part that's all FF");
        }
        if (Tables.Tables.Count == 0)
        {
            missing.Add("any table that can be tuned live");
        }
        return missing;
    }
}
