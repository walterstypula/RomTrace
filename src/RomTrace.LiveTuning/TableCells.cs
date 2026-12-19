using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// The table's cells as the definition describes them under one of its names.
/// </summary>
internal sealed record NamedCells(string Name, StoredValues Values);

/// <summary>
/// What the definition says about a patched table's cells: how big one is, and which values are
/// past its limits.
/// </summary>
/// <remarks>
/// A definition can have the same cells under two names. A value has to be inside the limits of both.
/// </remarks>
internal sealed class TableCells
{
    private readonly IReadOnlyList<NamedCells> _names;

    /// <param name="names">one or more, all with the same cells, of the same size</param>
    public TableCells(IReadOnlyList<NamedCells> names)
    {
        _names = names;
        Size = names[0].Values.Storage.Size;
    }

    /// <summary>
    /// How many bytes one cell takes: 1, 2 or 4.
    /// </summary>
    public int Size { get; }

    /// <summary>
    /// Whether the cell that starts at <paramref name="at"/> has the same bytes in both.
    /// </summary>
    public bool IsSame(byte[] one, byte[] other, int at) =>
        one.AsSpan(at, Size).SequenceEqual(other.AsSpan(at, Size));

    /// <summary>
    /// Whether the cell that starts at <paramref name="at"/> has a value that must never be sent.
    /// </summary>
    /// <remarks>
    /// It can be there although the limits are checked when a value is typed: it was in the ROM
    /// already, or the user chose to ignore the limits.
    /// </remarks>
    public bool IsPastLimits(byte[] inRom, int at)
    {
        foreach (NamedCells named in _names)
        {
            Scaling scaling = named.Values.Scaling;
            double stored = named.Values.Storage.Read(inRom, at);
            // A float that isn't a number, or is infinity, isn't for a running engine, even in a
            // table without limits.
            if (!double.IsFinite(stored) || scaling.IsPastLimits(scaling.ToValue(stored)))
            {
                return true;
            }
        }
        return false;
    }
}
