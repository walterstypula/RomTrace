using RomTrace.PatchMaker.Sh;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// The real processor, with something changed in the machine code it makes.
/// </summary>
internal sealed class ChangedProcessor : IPatchProcessor
{
    private readonly Sh2eProcessor _real = new();

    public Func<byte[], byte[]> ChangeStartUp { get; init; } = code => code;
    public Func<byte[], byte[]> ChangeBlockWrite { get; init; } = code => code;

    public string Name => _real.Name;
    public uint RamStart => _real.RamStart;
    public uint RamEnd => _real.RamEnd;
    public int StartUpRoutineLength => _real.StartUpRoutineLength;
    public byte[] MakeStartUpRoutine(uint address, StartUpPlaces places) => ChangeStartUp(_real.MakeStartUpRoutine(address, places));
    public string? WhyNotReplaceable(ExpectedBytes start) => _real.WhyNotReplaceable(start);
    public byte[] MakeJump(uint address, uint target) => _real.MakeJump(address, target);
    public byte[] MakeBlockWriteRoutine(uint address, ExpectedBytes replaced) => ChangeBlockWrite(_real.MakeBlockWriteRoutine(address, replaced));
    public int DescriptionLength(TablePointerKind kind) => _real.DescriptionLength(kind);
    public string? WhyNotItsDescription(byte[] description, TablePointerKind kind, PatchableTable table) => _real.WhyNotItsDescription(description, kind, table);
    public byte[] MoveCells(byte[] description, TablePointerKind kind, uint newCells) => _real.MoveCells(description, kind, newCells);
}
