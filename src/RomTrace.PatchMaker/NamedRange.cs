using RomTrace.PatchRecord;

namespace RomTrace.PatchMaker;

/// <summary>
/// A piece of the ROM and what it is, to name it to the user. The addresses are longs, so a
/// nonsense one from a file can't wrap round to a small number.
/// </summary>
internal sealed record NamedRange(string Name, long Start, long End)
{
    /// <summary>
    /// The 4 bytes of a pointer.
    /// </summary>
    public static NamedRange OfPointer(string name, uint address) => new(name, address, (long)address + 4);

    public static NamedRange Of(string name, MemoryRange range) => new(name, range.Start, range.End);

    /// <summary>
    /// Throws if two of the pieces share a byte: changing one would break the other.
    /// </summary>
    /// <exception cref="FormatException">two of them overlap; the message names both</exception>
    public static void CheckNoneOverlap(IEnumerable<NamedRange> ranges)
    {
        NamedRange? before = null;
        foreach (NamedRange range in ranges.OrderBy(range => range.Start))
        {
            if (before is not null && range.Start < before.End)
            {
                throw new FormatException($"{before.Name} and {range.Name} overlap at {HexText.Show(range.Start)}.");
            }
            before = range;
        }
    }
}
