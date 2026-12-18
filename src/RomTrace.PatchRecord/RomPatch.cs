namespace RomTrace.PatchRecord;

/// <summary>
/// What a patch did to a ROM so that some of its tables are read from RAM, as its record says.
/// </summary>
/// <param name="RomId">the 5-byte ROM ID the ECU gives on connecting, as hex, like "0102030405"</param>
/// <param name="PatchNumber">a random number, new each time a patch is made</param>
/// <param name="Ram">the RAM the patch uses: the marker first, then the tables' copies</param>
/// <param name="RomSpace">the part of the ROM the patch filled</param>
/// <param name="Tables">the tables read from RAM</param>
/// <param name="Pointers">the pointers the patch changed</param>
public sealed record RomPatch(
    string RomId,
    uint PatchNumber,
    MemoryRange Ram,
    MemoryRange RomSpace,
    IReadOnlyList<PatchedTable> Tables,
    IReadOnlyList<ChangedPointer> Pointers)
{
    /// <summary>
    /// The version of the record and the marker that this code reads and writes.
    /// </summary>
    public const ushort Version = 1;

    private const int RomIdSize = 5;

    /// <summary>
    /// The ROM ID's 5 bytes.
    /// </summary>
    /// <exception cref="ArgumentException">it isn't 5 bytes of hex</exception>
    internal static byte[] RomIdBytes(string romId)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromHexString(romId);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException($"The ROM ID \"{romId}\" isn't hex.", nameof(romId), ex);
        }
        if (bytes.Length != RomIdSize)
        {
            throw new ArgumentException($"The ROM ID \"{romId}\" isn't {RomIdSize} bytes.", nameof(romId));
        }
        return bytes;
    }
}

/// <summary>
/// A piece of the ROM or of the ECU's RAM.
/// </summary>
/// <param name="Start">the full 32-bit address of its first byte</param>
/// <param name="Length">how many bytes it has</param>
public sealed record MemoryRange(uint Start, uint Length)
{
    /// <summary>
    /// Just past the last byte. It's a long, so a range at the very top of memory can't wrap
    /// round to a small number.
    /// </summary>
    public long End => (long)Start + Length;
}

/// <summary>
/// A table that the patched ECU reads from RAM.
/// </summary>
/// <param name="RomAddress">where its cells are in the ROM</param>
/// <param name="RamAddress">where its copy is, as the ECU's full 32-bit address, like 0xFFFF8010</param>
/// <param name="Length">how many bytes its cells take</param>
/// <param name="ValueSize">how many bytes one value takes: 1, 2 or 4</param>
public sealed record PatchedTable(uint RomAddress, uint RamAddress, uint Length, byte ValueSize)
{
    /// <summary>
    /// How many bytes the copy takes in RAM: whole groups of 4, the last filled out with zeros.
    /// It's a long, so a nonsense length from a damaged file can't wrap round to a small number.
    /// </summary>
    public long LengthInRam => ((long)Length + 3) / 4 * 4;
}

/// <summary>
/// A 4-byte pointer in the ROM that the patch changed.
/// </summary>
/// <param name="Address">where the pointer is in the ROM</param>
/// <param name="Before">what it held before the patch, to take the patch out again</param>
/// <param name="Now">what it holds in the patched ROM</param>
public sealed record ChangedPointer(uint Address, uint Before, uint Now);
