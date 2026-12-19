using System.Buffers.Binary;
using RomTrace.PatchRecord;

namespace RomTrace.PatchMaker;

/// <summary>
/// Takes a patch out of a ROM again, going by the record it left there.
/// </summary>
internal static class PatchRemover
{
    /// <summary>
    /// What empty flash memory holds.
    /// </summary>
    public const byte EmptyByte = 0xFF;

    /// <summary>
    /// A copy of the ROM as it would be without its patch, or just a copy if it has none. The
    /// tables' values stay as they are.
    /// </summary>
    /// <exception cref="PatchRefusedException">it has a patch, but the record can't be trusted</exception>
    public static byte[] WithoutPatch(byte[] rom)
    {
        FoundPatchRecord found = PatchRecordFinder.Find(rom);
        if (found.Status != PatchRecordStatus.None && found.Patch is null)
        {
            throw new PatchRefusedException(found.Problem);
        }

        byte[] without = [.. rom];
        if (found.Patch is not null)
        {
            TakeOut(found.Patch, without);
        }
        return without;
    }

    // The record was checked when it was read, so all of this is inside the ROM.
    private static void TakeOut(RomPatch patch, byte[] rom)
    {
        rom.AsSpan((int)patch.RomSpace.Start, (int)patch.RomSpace.Length).Fill(EmptyByte);
        foreach (ChangedPointer pointer in patch.Pointers)
        {
            BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan((int)pointer.Address), pointer.Before);
        }
    }
}
