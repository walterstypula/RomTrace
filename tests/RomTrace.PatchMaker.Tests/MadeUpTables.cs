using RomTrace.RomEditor;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// The tables of the made-up ROM as its definition gives them.
/// </summary>
internal static class MadeUpTables
{
    public static List<TableDefinition> Defined() =>
    [
        Defined(MadeUpRom.Timing, 0x5000, 15, "uint8"),
        Defined(MadeUpRom.TimingB, 0x5010, 15, "uint8"),
        Defined(MadeUpRom.Fuel, 0x5020, 6, "uint16"),
        Defined(MadeUpRom.Idle, 0x5030, 1, "float"),
    ];

    public static TableDefinition Defined(string name, int address, int count, string storage) => new()
    {
        Name = name,
        Category = "Test",
        Kind = TableKind.Table2D,
        SizeX = count,
        Cells = new StoredValues(address, count, StorageType.Parse(storage, "big"), null!),
    };
}
