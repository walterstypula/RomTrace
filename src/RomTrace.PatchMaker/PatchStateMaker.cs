using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker;

/// <summary>
/// A copy of what has to be known about the open ROM, to work on while the user goes on editing it.
/// </summary>
/// <param name="InternalId">the ID text in the ROM</param>
/// <param name="Tables">the tables of its definition</param>
/// <param name="ChecksumsAsOpened">what they were like when it was opened, whatever was saved since</param>
/// <param name="ChecksumsNow">what they're like with every edit since</param>
internal sealed record RomSnapshot(
    int Number, string InternalId, byte[] Bytes, IReadOnlyList<TableDefinition> Tables, ChecksumReport ChecksumsAsOpened, ChecksumReport ChecksumsNow);

/// <summary>
/// Puts together what the page is told about a ROM's patch.
/// </summary>
internal static class PatchStateMaker
{
    public static PatchStateMessage NoRom { get; } = new(0, "", false, 0, [], [], "", []);

    /// <summary>
    /// Looks at a ROM and its data file.
    /// </summary>
    public static PatchStateMessage Describe(RomSnapshot rom, RomPatcher patcher)
    {
        FoundPatchRecord found = PatchRecordFinder.Find(rom.Bytes);
        PatchData? data = null;
        string problem;
        try
        {
            data = patcher.ReadData(rom.InternalId);
            problem = patcher.WhyNotMake(rom.Bytes, data, rom.ChecksumsAsOpened);
        }
        catch (PatchRefusedException ex)
        {
            problem = ex.Message;
        }

        // A patch that can't be trusted is what the user has to know first.
        if (found.Status != PatchRecordStatus.None && found.Patch is null)
        {
            problem = found.Problem;
        }
        return new PatchStateMessage(
            rom.Number,
            problem,
            HasPatch: found.Patch is not null,
            data is null ? 0 : RamForTables(data),
            data is null ? [] : DescribeTables(data, rom.Tables, found.Patch),
            found.Patch is null ? [] : Changes(found.Patch, data, rom.Tables),
            ChecksumText(rom.ChecksumsNow),
            data is null ? [] : data.ToCheck);
    }

    private static long RamForTables(PatchData data) =>
        Math.Max(0, new PatchRoom("RAM", data.FreeRam).Left - PatchMarker.Size);

    private static List<PatchTableInfo> DescribeTables(PatchData data, IReadOnlyList<TableDefinition> defined, RomPatch? patch)
    {
        var tables = new List<PatchTableInfo>();
        foreach (TableChoice choice in TableChoices.Make(data, defined, patch))
        {
            PatchableTable table = choice.Table;
            long bytes = ((long)table.Length + 3) / 4 * 4; // a copy takes whole groups of 4 bytes
            tables.Add(new PatchTableInfo(table.Name, table.Group, choice.Picked, bytes, choice.GoesWith, choice.Problem));
        }
        return tables;
    }

    private static List<string> Changes(RomPatch patch, PatchData? data, IReadOnlyList<TableDefinition> defined)
    {
        var changes = new List<string>();
        foreach (PatchedTable table in patch.Tables)
        {
            changes.Add($"{NameOf(table, data, defined)} is read from RAM at {HexText.Show(table.RamAddress)} ({table.Length} bytes).");
        }
        foreach (ChangedPointer pointer in patch.Pointers)
        {
            changes.Add($"{WhatIsAt(pointer.Address, data)} at {HexText.Show(pointer.Address)} was {pointer.Before:X8} and is now {pointer.Now:X8}.");
        }
        changes.Add($"The ROM from {HexText.Show(patch.RomSpace.Start)} to {HexText.Show(patch.RomSpace.End - 1)} was empty and holds the patch ({patch.RomSpace.Length} bytes).");
        changes.Add($"The RAM from {HexText.Show(patch.Ram.Start)} to {HexText.Show(patch.Ram.End - 1)} is used by the patch ({patch.Ram.Length} bytes).");
        return changes;
    }

    // The patch's record has no names. Without a data file, the definition may still have one.
    private static string NameOf(PatchedTable patched, PatchData? data, IReadOnlyList<TableDefinition> defined)
    {
        string? name = data?.Tables.FirstOrDefault(table => table.Cells == patched.RomAddress)?.Name
            ?? defined.FirstOrDefault(table => table.Cells?.Address == patched.RomAddress)?.Name;
        return name is null ? $"The table at {HexText.Show(patched.RomAddress)}" : $"\"{name}\"";
    }

    private static string WhatIsAt(uint address, PatchData? data)
    {
        if (data is null)
        {
            return "The pointer";
        }
        if (address == data.StartUpPointer.Address)
        {
            return "The start-up pointer";
        }
        if (address + 4L > data.BlockWrite.Address && address < data.BlockWrite.End)
        {
            return "The block write function";
        }
        foreach (PatchableTable table in data.Tables)
        {
            if (table.Pointers.Any(pointer => pointer.Address == address))
            {
                return $"The pointer of \"{table.Name}\"";
            }
        }
        return "The pointer";
    }

    // Wrong ones are fixed on saving too: an edit to what they cover makes them wrong until then.
    private static string ChecksumText(ChecksumReport checksums) =>
        checksums.Status is ChecksumStatus.Good or ChecksumStatus.Wrong ? "RomTrace fixes the checksums when the ROM is saved." : checksums.Text;
}
