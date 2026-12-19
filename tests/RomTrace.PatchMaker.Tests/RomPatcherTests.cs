using RomTrace.PatchMaker.Sh;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker.Tests;

public sealed class RomPatcherTests : IDisposable
{
    private static readonly ChecksumReport GoodChecksums = new(ChecksumStatus.Good, "Good.");

    private readonly string folder = Directory.CreateTempSubdirectory("romtrace-patcher-").FullName;
    private readonly RomPatcher patcher;

    public RomPatcherTests()
    {
        patcher = new RomPatcher(folder, [new Sh2eProcessor()]);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    // Where everything goes was worked out by hand. The free ROM starts at 8002, so the first
    // thing is at 8004; the free RAM starts at FFFF8002, so the marker is at FFFF8004.
    [Fact]
    public void Make_PutsEverythingInItsPlace()
    {
        byte[] rom = Make(MadeUpRom.Make(), MadeUpRom.All);

        AssertHas(rom, 0x1000, "00008004");                         // the start-up pointer goes to the start-up routine
        AssertHas(rom, 0x3002, "D001 402B 0009 00008054");          // the jump to the block write routine
        AssertHas(rom, 0x8004, "4F22 D00E 400B 0009");              // the start-up routine: 50 bytes (hex)
        AssertHas(rom, 0x8040, "00002000 000080EA 00008110 0000807C FFFF8004"); // its addresses
        AssertHas(rom, 0x8054, "4F22 4F03 0002 CBE0 400E 2FE6 2FD6 2FC6 E500 E601 D003"); // the block write routine: 28 (hex)
        AssertHas(rom, 0x8078, "0000300C");                         // its way to the rest of the function

        AssertHas(rom, 0x1100, "0000808C 000080A8 000080C4");       // the pointers to the description copies
        AssertHas(rom, 0x110C, "FFFF8040 FFFF8040");                // the pointers straight to the one cell
        AssertHas(rom, 0x808C, "0005 0003 00005100 00005110 FFFF8014 04000000 3F000000 C1A00000");
        AssertHas(rom, 0x80A8, "0005 0003 00005100 00005110 FFFF8024 04000000 3F000000 C1A00000");
        AssertHas(rom, 0x80C4, "0006 0800 00005120 FFFF8034 3A000000 00000000");

        FoundPatchRecord found = PatchRecordFinder.Find(rom);
        RomPatch patch = found.Patch!;
        Assert.Equal(0x80D8, found.Address);
        Assert.Equal("0102030405", patch.RomId);
        Assert.Equal(new MemoryRange(0xFFFF8004, 0x40), patch.Ram);
        Assert.Equal(
            [
                new PatchedTable(0x5000, 0xFFFF8014, 15, 1),
                new PatchedTable(0x5010, 0xFFFF8024, 15, 1),
                new PatchedTable(0x5020, 0xFFFF8034, 12, 2),
                new PatchedTable(0x5030, 0xFFFF8040, 4, 4),
            ],
            patch.Tables);
        Assert.Contains(new ChangedPointer(0x1000, 0x2000, 0x8004), patch.Pointers);
        // The jump is in three groups of 4 bytes, the first with two bytes before it.
        Assert.Contains(new ChangedPointer(0x3000, 0x55552FE6, 0x5555D001), patch.Pointers);
        Assert.Contains(new ChangedPointer(0x3004, 0x2FD62FC6, 0x402B0009), patch.Pointers);
        Assert.Contains(new ChangedPointer(0x3008, 0xE500E601, 0x00008054), patch.Pointers);
        Assert.Equal(9, patch.Pointers.Count);

        Assert.Equal(PatchMarker.AtKeyOn(patch).ToBytes(), rom.AsSpan(0x807C, 16).ToArray());
        AssertHas(rom, 0x80D8 + 18, "0004");                        // what the start-up routine reads first
        AssertHas(rom, 0x80D8 + 56, "00005000 FFFF8014 0000000F");
    }

    [Fact]
    public void Make_ChangesNothingElse()
    {
        byte[] before = MadeUpRom.Make();
        byte[] after = Make(before, MadeUpRom.All);

        RomPatch patch = PatchRecordFinder.Find(after).Patch!;
        for (int at = 0; at < before.Length; at++)
        {
            bool mayChange = at >= patch.RomSpace.Start && at < patch.RomSpace.End
                || patch.Pointers.Any(pointer => at >= pointer.Address && at < pointer.Address + 4);
            Assert.True(mayChange || before[at] == after[at], $"The byte at {at:X} was changed.");
        }
        Assert.Equal(0x8004u, patch.RomSpace.Start);
        Assert.Equal(MadeUpRom.Make(), before); // the ROM it was given is never touched
    }

    [Fact]
    public void Make_OnlyForThePickedTables()
    {
        byte[] rom = Make(MadeUpRom.Make(), [MadeUpRom.Idle]);

        Assert.Equal([new PatchedTable(0x5030, 0xFFFF8014, 4, 4)], PatchRecordFinder.Find(rom).Patch!.Tables);
        AssertHas(rom, 0x1100, "00004000 0000401C 00004040 FFFF8014 FFFF8014");
    }

    [Fact]
    public void Make_WithTheBlockWriteFunctionOnAMultipleOf4()
    {
        byte[] rom = MadeUpRom.Make();
        MadeUpRom.Put(rom, 0x3000, "2FE6 2FD6 2FC6 2FB6 E500 E601");
        PatchData data = Data("\"address\": \"3002\", \"holds\": \"2FE62FD62FC6E500E601\"",
            "\"address\": \"3000\", \"holds\": \"2FE62FD62FC62FB6E500E601\"");

        byte[] patched = Make(rom, [MadeUpRom.Idle], data);

        AssertHas(patched, 0x3000, "D001 402B 0009 0009 00008054");
        Assert.Equal(rom, RomPatcher.TakeOut(patched));
    }

    [Fact]
    public void Make_WhenTwoPointersShareADescription()
    {
        byte[] rom = MadeUpRom.Make();
        MadeUpRom.Put(rom, 0x1114, "00004040");
        PatchData data = Data("{ \"address\": \"1108\", \"holds\": \"00004040\", \"kind\": \"oneAxis\" }",
            "{ \"address\": \"1108\", \"holds\": \"00004040\", \"kind\": \"oneAxis\" }, { \"address\": \"1114\", \"holds\": \"00004040\", \"kind\": \"oneAxis\" }");

        byte[] patched = Make(rom, [MadeUpRom.Fuel], data);

        AssertHas(patched, 0x1108, "0000808C");
        AssertHas(patched, 0x1114, "000080A0");
        Assert.Equal(rom, RomPatcher.TakeOut(patched));
    }

    [Fact]
    public void EachPatch_HasItsOwnNumber()
    {
        uint first = PatchRecordFinder.Find(Make(MadeUpRom.Make(), MadeUpRom.All)).Patch!.PatchNumber;
        uint second = PatchRecordFinder.Find(Make(MadeUpRom.Make(), MadeUpRom.All)).Patch!.PatchNumber;
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void TakeOut_GivesTheSameRomAsBefore()
    {
        Assert.Equal(MadeUpRom.Make(), RomPatcher.TakeOut(Make(MadeUpRom.Make(), MadeUpRom.All)));
    }

    [Fact]
    public void ChangingTheChoice_KeepsTheEditedValues_AndLeavesNothingOfTheOldPatch()
    {
        byte[] patched = Make(MadeUpRom.Make(), MadeUpRom.All);
        patched[MadeUpRom.TimingAt] = 99;

        byte[] again = Make(patched, [MadeUpRom.Fuel]);

        Assert.Equal([0x5020u], PatchRecordFinder.Find(again).Patch!.Tables.Select(table => table.RomAddress));
        byte[] expected = MadeUpRom.Make();
        expected[MadeUpRom.TimingAt] = 99;
        Assert.Equal(expected, RomPatcher.TakeOut(again));
    }

    // Each row changes the ROM in one place, and says what the refusal has to name.
    [Theory]
    [InlineData(0x1003, "04", "start-up pointer at 1000 holds 00002004")]
    [InlineData(0x300B, "02", "block write function at 3002")]
    [InlineData(0x1107, "1D", "pointer of \"Test Timing B\" at 1104")]
    [InlineData(0x1110, "00005034", "pointer of \"Test Idle/Cruise (Warm)\" at 1110")]
    [InlineData(0x4000, "0004", "4 cells across and 3 down")]
    [InlineData(0x4002, "0005", "5 cells across and 5 down")]
    [InlineData(0x400C, "00005004", "says the cells are at 5004")]
    [InlineData(0x4040, "0007", "7 cells in one row")]
    [InlineData(0x8002, "00", "isn't free at 8002")]
    [InlineData(0xBFFF, "FE", "isn't free at BFFF")]
    public void Make_RefusesARomThatIsDifferent(int address, string bytes, string named)
    {
        byte[] rom = MadeUpRom.Make();
        MadeUpRom.Put(rom, address, bytes);
        Assert.Contains(named, WhyRefused(rom, [MadeUpRom.Fuel]));
    }

    // Each row changes the data file in one place so it can't be right for this ROM.
    [Theory]
    [InlineData("\"holds\": \"00002000\"", "\"holds\": \"00002001\"", "start-up function is at 2001, an odd address")]
    [InlineData("\"holds\": \"00002000\"", "\"holds\": \"00010000\"", "start-up function is at 10000, past the end")]
    [InlineData("\"holds\": \"00002000\"", "\"holds\": \"FFFFFFFE\"", "start-up function is at FFFFFFFE, past the end")]
    [InlineData("\"holds\": \"00002000\"", "\"holds\": \"00009000\"", "the start-up function overlap")]
    [InlineData("\"address\": \"1000\"", "\"address\": \"FFFFFFFC\"", "start-up pointer is at FFFFFFFC, past the end")]
    [InlineData("\"address\": \"3002\"", "\"address\": \"FFFE\"", "block write function is at FFFC, past the end")]
    [InlineData("\"address\": \"3002\"", "\"address\": \"3003\"", "odd address")]
    [InlineData("\"length\": \"3FFE\"", "\"length\": \"FFFE\"", "free ROM is at 8002, past the end")]
    [InlineData("\"length\": \"3FFE\"", "\"length\": \"FFFFFFFF\"", "free ROM is at 8002, past the end")]
    [InlineData("\"holds\": \"00004000\"", "\"holds\": \"0000FFF0\"", "description of \"Test Timing\" is at FFF0, past the end")]
    [InlineData("\"holds\": \"00004000\"", "\"holds\": \"0000400C\"", "overlap")]
    [InlineData("\"holds\": \"0000401C\"", "\"holds\": \"00004022\"", "isn't a multiple of 4", 0x1104, "00004022")]
    [InlineData("\"holds\": \"00005030\", \"kind\": \"value\" },", "\"holds\": \"00005034\", \"kind\": \"value\" },", "doesn't go to its cells", 0x110C, "00005034")]
    [InlineData("\"cells\": \"5030\"", "\"cells\": \"FFFFFFFC\"", "past the end")]
    [InlineData("\"start\": \"FFFF8002\"", "\"start\": \"FFFFD003\"", "free RAM isn't between FFFF0000 and FFFFDFFF")] // one byte too far
    [InlineData("\"processor\": \"SH-2E\"", "\"processor\": \"SH-9\"", "processor \"SH-9\"")]
    [InlineData("2FE62FD62FC6E500E601", "2FE62FD62FC6E5004F22", "4F22", 0x3002, "2FE62FD62FC6E5004F22")]
    [InlineData("2FE62FD62FC6E500E601", "2FE62FD62FC6E500", "takes 10")]
    public void Make_RefusesADataFileThatDoesntFitTheRom(string good, string bad, string named, int address = 0, string bytes = "")
    {
        byte[] rom = MadeUpRom.Make();
        MadeUpRom.Put(rom, address, bytes);
        string why = WhyRefused(rom, [MadeUpRom.Fuel], Data(good, bad));
        Assert.True(why.Contains(named), why);
    }

    [Theory]
    [InlineData("\"length\": \"0FFE\"", "\"length\": \"0041\"", "free RAM")] // FFFF8004 to FFFF8043 is needed
    [InlineData("\"length\": \"0FFE\"", "\"length\": \"0001\"", "free RAM")]
    [InlineData("\"length\": \"3FFE\"", "\"length\": \"0100\"", "free ROM")]
    [InlineData("\"length\": \"3FFE\"", "\"length\": \"0001\"", "free ROM")]
    public void Make_RefusesWhatDoesntFit(string good, string bad, string named)
    {
        Assert.Contains($"isn't enough {named}", WhyRefused(MadeUpRom.Make(), MadeUpRom.All, Data(good, bad)));
    }

    [Fact]
    public void Make_FillsTheRamToTheLastByte()
    {
        byte[] rom = Make(MadeUpRom.Make(), MadeUpRom.All, Data("\"length\": \"0FFE\"", "\"length\": \"0042\""));
        Assert.Equal(4, PatchRecordFinder.Find(rom).Patch!.Tables.Count);
    }

    [Fact]
    public void Make_RefusesAChoiceThatCantBe()
    {
        byte[] rom = MadeUpRom.Make();
        Assert.Contains("No tables are picked", WhyRefused(rom, []));
        Assert.Contains("\"Nothing\" isn't in the patch data file", WhyRefused(rom, [MadeUpRom.Fuel, "Nothing"]));
        // Only one of the two names the other, but it goes both ways.
        Assert.Contains("together with \"Test Timing B\"", WhyRefused(rom, [MadeUpRom.Timing]));
        Assert.Contains("together with \"Test Timing\"", WhyRefused(rom, [MadeUpRom.TimingB]));
    }

    [Fact]
    public void Make_RefusesARomWithWrongChecksums()
    {
        var wrong = new ChecksumReport(ChecksumStatus.Wrong, "Checksum 3 is wrong.");
        var ex = Assert.Throws<PatchRefusedException>(() => patcher.Make(MadeUpRom.Make(), Data(), wrong, Defined(), MadeUpRom.All));
        Assert.Contains("Checksum 3 is wrong", ex.Message);
    }

    [Fact]
    public void ADamagedOrDoubledPatch_IsRefused_ForMakingAndTakingOut()
    {
        byte[] damaged = Make(MadeUpRom.Make(), MadeUpRom.All);
        damaged[0x80D8 + 40] ^= 1;
        Assert.Contains("damaged", WhyRefused(damaged, MadeUpRom.All));
        Assert.Contains("damaged", Assert.Throws<PatchRefusedException>(() => RomPatcher.TakeOut(damaged)).Message);

        byte[] doubled = Make(MadeUpRom.Make(), MadeUpRom.All);
        doubled.AsSpan(0x80D8, 0x200).CopyTo(doubled.AsSpan(0xA000));
        Assert.Contains("more than one", WhyRefused(doubled, MadeUpRom.All));
        Assert.Contains("more than one", Assert.Throws<PatchRefusedException>(() => RomPatcher.TakeOut(doubled)).Message);
    }

    // The record is in good order, but it says the patch also changed a place the data file
    // doesn't name.
    [Fact]
    public void APatchThatChangedAnotherPlace_CantBeChanged_ButCanBeTakenOut()
    {
        byte[] rom = Make(MadeUpRom.Make(), MadeUpRom.All);
        RomPatch patch = PatchRecordFinder.Find(rom).Patch!;
        PutRecord(rom, patch with { Pointers = [.. patch.Pointers, new ChangedPointer(0x6000, Before: 0x12345678, Now: 0x55555555)] });

        string why = WhyRefused(rom, [MadeUpRom.Fuel]);
        Assert.Contains("at 6000", why);
        Assert.Contains("take that patch out first", why);

        AssertHas(RomPatcher.TakeOut(rom), 0x6000, "12345678");
    }

    [Fact]
    public void APatchThatFilledMoreThanTheFreeRom_CantBeChanged()
    {
        byte[] rom = Make(MadeUpRom.Make(), MadeUpRom.All);
        RomPatch patch = PatchRecordFinder.Find(rom).Patch!;
        PutRecord(rom, patch with { RomSpace = new MemoryRange(0x7FF0, (uint)(patch.RomSpace.End - 0x7FF0)) });

        Assert.Contains("at 7FF0", WhyRefused(rom, [MadeUpRom.Fuel]));
    }

    [Fact]
    public void Make_RefusesAStartUpRoutineLongerThanItsRoom()
    {
        var wrong = new RomPatcher(folder, [new LongRoutineProcessor()]);
        var ex = Assert.Throws<PatchRefusedException>(() => wrong.Make(MadeUpRom.Make(), Data(), GoodChecksums, Defined(), MadeUpRom.All));
        Assert.Contains("longer than the room", ex.Message);
    }

    [Fact]
    public void TakeOut_RefusesARomWithoutAPatch()
    {
        Assert.Throws<PatchRefusedException>(() => RomPatcher.TakeOut(MadeUpRom.Make()));
    }

    [Theory]
    [InlineData(0x5000, 5, "uint8")]    // fewer cells
    [InlineData(0x5001, 15, "uint8")]   // another place
    [InlineData(0x5000, 15, "uint16")]  // bigger cells
    public void ATableTheDefinitionDoesntHave_CantBePicked_AndNeitherCanWhatItGoesWith(int address, int count, string storage)
    {
        List<TableDefinition> defined = Defined();
        defined[0] = Defined(MadeUpRom.Timing, address, count, storage);

        List<TableChoice> choices = TableChoices.Make(Data(), defined, patch: null);

        Assert.Equal(MadeUpRom.All, choices.Select(choice => choice.Table.Name)); // in the file's order
        Assert.Contains("\"Test Timing\"", choices[0].Problem);
        Assert.Contains("\"Test Timing\"", choices[1].Problem);
        Assert.False(choices[0].Picked || choices[1].Picked);
        Assert.Equal("", choices[2].Problem);
        Assert.Throws<PatchRefusedException>(() => TableChoices.Pick(choices, [MadeUpRom.Timing, MadeUpRom.TimingB]));
    }

    [Fact]
    public void TablesThatGoTogetherByWayOfAnother_AreOneGroup()
    {
        PatchData data = Data("\"name\": \"Test Fuel\",", "\"name\": \"Test Fuel\", \"goesWith\": [\"Test Timing B\"],");

        List<TableChoice> choices = TableChoices.Make(data, Defined(), patch: null);

        Assert.Equal([MadeUpRom.TimingB, MadeUpRom.Fuel], choices[0].GoesWith);
        Assert.Equal(2, choices[2].GoesWith.Count);
        Assert.True(choices[2].Picked); // as the others are
        Assert.Empty(choices[3].GoesWith);
    }

    // Writes another record over the one that's there, with the space it says it has made to fit.
    private static void PutRecord(byte[] rom, RomPatch patch)
    {
        int at = PatchRecordFinder.Find(rom).Address!.Value;
        uint end = (uint)(at + PatchRecordWriter.Write(patch).Length);
        patch = patch with { RomSpace = new MemoryRange(patch.RomSpace.Start, end - patch.RomSpace.Start) };
        PatchRecordWriter.Write(patch).CopyTo(rom, at);
        Assert.NotNull(PatchRecordFinder.Find(rom).Patch);
    }

    private byte[] Make(byte[] rom, IReadOnlyList<string> tables, PatchData? data = null) =>
        patcher.Make(rom, data ?? Data(), GoodChecksums, Defined(), tables);

    private string WhyRefused(byte[] rom, IReadOnlyList<string> tables, PatchData? data = null)
    {
        byte[] before = [.. rom];
        string message = Assert.Throws<PatchRefusedException>(() => Make(rom, tables, data)).Message;
        Assert.Equal(before, rom);
        return message;
    }

    // The good data file, with one thing in it changed.
    private PatchData Data(string good = "", string bad = "")
    {
        Assert.Contains(good, PatchDataText.Good);
        string text = good == "" ? PatchDataText.Good : PatchDataText.Good.Replace(good, bad);
        File.WriteAllText(Path.Combine(folder, "MADEUP01.json"), text);
        return patcher.ReadData("MADEUP01");
    }

    private static List<TableDefinition> Defined() =>
    [
        Defined(MadeUpRom.Timing, 0x5000, 15, "uint8"),
        Defined(MadeUpRom.TimingB, 0x5010, 15, "uint8"),
        Defined(MadeUpRom.Fuel, 0x5020, 6, "uint16"),
        Defined(MadeUpRom.Idle, 0x5030, 1, "float"),
    ];

    private static TableDefinition Defined(string name, int address, int count, string storage) => new()
    {
        Name = name,
        Category = "Test",
        Kind = TableKind.Table2D,
        SizeX = count,
        Cells = new StoredValues(address, count, StorageType.Parse(storage, "big"), null!),
    };

    // The real one, but its start-up routine is 4 bytes longer than it says.
    private sealed class LongRoutineProcessor : IPatchProcessor
    {
        private readonly Sh2eProcessor _real = new();

        public string Name => _real.Name;
        public uint RamStart => _real.RamStart;
        public uint RamEnd => _real.RamEnd;
        public int StartUpRoutineLength => _real.StartUpRoutineLength;
        public byte[] MakeStartUpRoutine(uint address, StartUpPlaces places) => [.. _real.MakeStartUpRoutine(address, places), 0, 9, 0, 9];
        public string? WhyNotReplaceable(ExpectedBytes start) => _real.WhyNotReplaceable(start);
        public byte[] MakeJump(uint address, uint target) => _real.MakeJump(address, target);
        public byte[] MakeBlockWriteRoutine(uint address, ExpectedBytes replaced) => _real.MakeBlockWriteRoutine(address, replaced);
        public int DescriptionLength(TablePointerKind kind) => _real.DescriptionLength(kind);
        public string? WhyNotItsDescription(byte[] description, TablePointerKind kind, PatchableTable table) => _real.WhyNotItsDescription(description, kind, table);
        public byte[] MoveCells(byte[] description, TablePointerKind kind, uint newCells) => _real.MoveCells(description, kind, newCells);
    }

    private static void AssertHas(byte[] rom, int address, string hex)
    {
        string expected = hex.Replace(" ", "");
        Assert.Equal(expected, Convert.ToHexString(rom.AsSpan(address, expected.Length / 2)));
    }
}
