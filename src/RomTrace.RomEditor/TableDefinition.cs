namespace RomTrace.RomEditor;

public enum TableKind
{
    /// <summary>A grid of values, with an axis across the top and one down the side.</summary>
    Table3D,

    /// <summary>A single row of values (sometimes just one value), with at most one axis.</summary>
    Table2D,

    /// <summary>A setting that's one of a few named states, like "on" and "off".</summary>
    Switch,
}

/// <summary>
/// Numbers stored one after another in the ROM, all of the same type: a table's cells, or an axis.
/// </summary>
/// <param name="Address">where the first number is in the .bin file</param>
/// <param name="Count">how many numbers there are</param>
public sealed record StoredValues(int Address, int Count, StorageType Storage, Scaling Scaling)
{
    public int AddressOf(int index) => Address + index * Storage.Size;

    /// <summary>
    /// How many bytes the numbers take.
    /// </summary>
    public int ByteCount => Count * Storage.Size;

    /// <summary>
    /// Just past the last byte. It's a long, so a definition's address near the top of the
    /// int range can't wrap round to a small number and look as if it's inside the file.
    /// </summary>
    public long End => (long)Address + ByteCount;
}

/// <summary>
/// A table's axis. Most are numbers stored in the ROM (<see cref="Values"/>); a "static" axis
/// has fixed labels from the definition instead (<see cref="Labels"/>).
/// </summary>
/// <param name="LogParam">the logger parameter that has the same value, e.g. "P8" for engine speed</param>
public sealed record Axis(string Name, string? LogParam, string Units, StoredValues? Values, IReadOnlyList<string>? Labels);

/// <summary>
/// One state a switch can be in, and the bytes the ROM has for it.
/// </summary>
public sealed record SwitchState(string Name, byte[] Data);

/// <summary>
/// A table in one particular ROM, ready to read: where it is, how big, and how its numbers are stored.
/// </summary>
/// <remarks>
/// Cells go row by row: cell (x, y) is <see cref="Cells"/> number y * <see cref="SizeX"/> + x.
/// A 2D table is a single row, with its axis (if it has one) across the top.
/// </remarks>
public sealed record TableDefinition
{
    public required string Name { get; init; }
    public required string Category { get; init; }
    public required TableKind Kind { get; init; }
    public string Description { get; init; } = "";

    /// <summary>
    /// The logger parameter that has the same value as the cells, if there is one.
    /// </summary>
    public string? LogParam { get; init; }

    public int SizeX { get; init; } = 1;
    public int SizeY { get; init; } = 1;

    /// <summary>
    /// The cells. Null for a switch.
    /// </summary>
    public StoredValues? Cells { get; init; }

    public Axis? XAxis { get; init; }
    public Axis? YAxis { get; init; }

    /// <summary>
    /// A switch's bytes: where they are and how many. Zero for other tables.
    /// </summary>
    public int SwitchAddress { get; init; }
    public int SwitchSize { get; init; }

    public IReadOnlyList<SwitchState> States { get; init; } = [];

    /// <summary>
    /// The table that holds the ROM's checksums. It's fixed when the ROM is saved, never edited by hand.
    /// </summary>
    public bool IsChecksum => IsChecksumName(Name);

    /// <summary>
    /// Whether a table with this name holds the ROM's checksums.
    /// </summary>
    public static bool IsChecksumName(string name) => name.StartsWith("Checksum Fix", StringComparison.OrdinalIgnoreCase);
}
