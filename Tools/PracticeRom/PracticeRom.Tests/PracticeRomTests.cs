using RomTrace.Core;
using RomTrace.Definitions.Json;
using RomTrace.PatchMaker;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace PracticeRom.Tests;

/// <summary>
/// The practice ROM and its definition, opened with the ROM editor's own code.
/// </summary>
public sealed class PracticeRomTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("PracticeRomTests").FullName;
    private readonly byte[] rom = RomBuilder.Build(patchNumber: 0x12345678);

    public PracticeRomTests()
    {
        File.WriteAllBytes(Path.Combine(folder, Program.RomName), rom);
        File.WriteAllText(Path.Combine(folder, Program.DefinitionName), DefinitionText.Make());
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private RomImage Open()
    {
        FoundDefinition found = new RomDefinitionFinder([new JsonDefinitionFormat()]).Find(folder, rom);
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, rom.Length);
        Assert.Empty(resolved.LeftOut);
        return RomImage.Create(Program.RomName, rom, resolved.Tables, found.EcuKind, found.ChecksumModule);
    }

    private RomPatch Patch()
    {
        FoundPatchRecord found = PatchRecordFinder.Find(rom);
        Assert.Equal("", found.Problem);
        return found.Patch!;
    }

    [Fact]
    public async Task TheRomEditor_OpensIt()
    {
        var session = new RomSession(() => folder, [new JsonDefinitionFormat()]);
        var sent = new List<RomMessage>();
        session.Send += sent.Add;

        await session.RunAsync(new RomCommand("rom.open", File: Path.Combine(folder, Program.RomName)));

        string status = sent.OfType<RomStateMessage>().Last().Status;
        Assert.StartsWith($"Opened {Program.RomName}: Practice ROM, 4 tables.", status);
        Assert.DoesNotContain("may not be the ROM", status);
    }

    [Fact]
    public void ItsTables_HaveTheirValues()
    {
        RomImage image = Open();

        AssertTable(image, "Practice Timing", valueSize: 1, bytes: 15, first: 20, last: 15);
        AssertTable(image, "Practice Fuel", valueSize: 2, bytes: 24, first: 14.7, last: 11);
        AssertTable(image, "Practice Boost", valueSize: 4, bytes: 32, first: 2, last: 12);
        AssertTable(image, "Practice Idle", valueSize: 1, bytes: 4, first: 1500, last: 800);
    }

    private static void AssertTable(RomImage image, string name, int valueSize, int bytes, double first, double last)
    {
        StoredValues cells = image.FindTable(name)!.Cells!;
        List<double> values = image.ReadAllValues(cells);
        Assert.Equal(valueSize, cells.Storage.Size);
        Assert.Equal(bytes, cells.ByteCount);
        Assert.Equal(first, values[0], precision: 3);
        Assert.Equal(last, values[^1], precision: 3);
    }

    // A value past its own limits could never be sent to the car.
    [Fact]
    public void EveryValue_IsWithinItsLimits()
    {
        RomImage image = Open();
        foreach (TableDefinition table in image.Tables)
        {
            foreach (double value in image.ReadAllValues(table.Cells!))
            {
                Assert.InRange(value, table.Cells!.Scaling.Min!.Value, table.Cells.Scaling.Max!.Value);
            }
        }
    }

    [Fact]
    public void ItsAxes_GoUp()
    {
        RomImage image = Open();
        foreach (TableDefinition table in image.Tables)
        {
            foreach (Axis? axis in (Axis?[])[table.XAxis, table.YAxis])
            {
                if (axis is not null)
                {
                    List<double> values = image.ReadAllValues(axis.Values!);
                    Assert.Equal(values.Distinct().Order(), values);
                }
            }
        }
    }

    // A table is matched to the definition's by its cells' address and length.
    [Fact]
    public void ThePatch_CoversEveryTableButIdle()
    {
        RomPatch patch = Patch();
        RomImage image = Open();

        Assert.Equal(0x12345678u, patch.PatchNumber);
        Assert.Equal(3, patch.Tables.Count);
        Assert.Equal(3, patch.Pointers.Count);
        foreach (TableDefinition table in image.Tables)
        {
            StoredValues cells = table.Cells!;
            bool patched = patch.Tables.Any(p =>
                p.RomAddress == cells.Address && p.Length == cells.ByteCount && p.ValueSize == cells.Storage.Size);
            Assert.Equal(table.Name != "Practice Idle", patched);
        }
    }

    // Emptying the ROM space the patch filled must take the whole record away and nothing else.
    [Fact]
    public void ThePatchsRomSpace_IsJustItsRecord()
    {
        RomPatch patch = Patch();

        rom.AsSpan((int)patch.RomSpace.Start, (int)patch.RomSpace.Length).Fill(0xFF);

        Assert.Equal(PatchRecordStatus.None, PatchRecordFinder.Find(rom).Status);
        Assert.All(rom[0x8000..], b => Assert.Equal(0xFF, b));
    }

    // Every table can be in it, also the one the first patch leaves out.
    [Fact]
    public async Task ThePatch_CanBeTakenOut_AndMadeAgain()
    {
        File.WriteAllText(Path.Combine(folder, Program.PatchDataName), PatchDataText.Make());
        string[] tables = ["Practice Timing", "Practice Fuel", "Practice Boost", "Practice Idle"];
        var session = new RomSession(() => folder, [new JsonDefinitionFormat()]);
        var patch = new OpenRomPatch(session, new RomPatcher(folder, [new Sh2eProcessor()], [new Sh2eRunner()]));
        await session.RunAsync(new RomCommand("rom.open", File: Path.Combine(folder, Program.RomName)));
        int romNumber = session.OpenRomNumber;

        await patch.LookAsync(new PatchCommand("patch.look", romNumber));
        Assert.Equal("", patch.State.Problem);
        Assert.Equal(tables, patch.State.Tables.Select(table => table.Name));
        Assert.Equal([true, true, true, false], patch.State.Tables.Select(table => table.Picked));
        Assert.All(patch.State.Tables, table => Assert.Equal("", table.Problem));

        await patch.TakeOutAsync(new PatchCommand("patch.takeOut", romNumber));
        await patch.LookAsync(new PatchCommand("patch.look", romNumber));
        Assert.Equal("", patch.State.Problem);
        Assert.False(patch.State.HasPatch);

        await patch.MakeAsync(new PatchCommand("patch.make", romNumber, tables));
        await patch.LookAsync(new PatchCommand("patch.look", romNumber));
        Assert.True(patch.State.HasPatch);
        Assert.All(patch.State.Tables, table => Assert.True(table.Picked));
    }

    // The simulator is the "car" the practice ROM is in.
    [Fact]
    public void ItsRomId_IsTheSimulators()
    {
        using var simulator = new SimulatedEcuConnection();

        Assert.Equal(simulator.ReadEcuInfo().RomId, Patch().RomId);
    }
}
