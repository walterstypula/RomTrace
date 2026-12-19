using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;

namespace RomTrace.PatchRecord.Tests;

/// <summary>
/// Writing a patch's record, and finding it again in a ROM that may be any file at all.
/// </summary>
public sealed class PatchRecordTests
{
    private static FoundPatchRecord FindWith(RomPatch patch) => PatchRecordFinder.Find(SamplePatch.RomWith(patch));

    private static void AssertDamaged(FoundPatchRecord found, string why)
    {
        Assert.Equal(PatchRecordStatus.Damaged, found.Status);
        Assert.Null(found.Patch);
        Assert.Contains(why, found.Problem);
    }

    [Fact]
    public void WhatsWritten_ReadsBack()
    {
        FoundPatchRecord found = FindWith(SamplePatch.Patch);

        Assert.Equal(PatchRecordStatus.Ok, found.Status);
        Assert.Equal("", found.Problem);
        Assert.Equal(SamplePatch.RecordAt, found.Address);
        Assert.Equal(SamplePatch.Patch.RomId, found.Patch!.RomId);
        Assert.Equal(SamplePatch.Patch.PatchNumber, found.Patch.PatchNumber);
        Assert.Equal(SamplePatch.Patch.Ram, found.Patch.Ram);
        Assert.Equal(SamplePatch.Patch.RomSpace, found.Patch.RomSpace);
        Assert.Equal(SamplePatch.Patch.Tables, found.Patch.Tables);
        Assert.Equal(SamplePatch.Patch.Pointers, found.Patch.Pointers);
    }

    // The record is in ROMs people keep, so its layout must never change by accident. The bytes
    // are written out here, not worked out from the code's own offsets.
    [Fact]
    public void Write_HasTheAgreedLayout()
    {
        byte[] record = PatchRecordWriter.Write(SamplePatch.Patch);

        string expected =
            "526F6D547261636520706174636800000001000200000078" // text, version, 2 tables, 120 bytes
            + "01A2030405000000CAFE1234"                       // ROM ID, patch number
            + "FFFF800000000028" + "0000080000000100"          // RAM, ROM space
            + "00020000"                                       // 2 pointers
            + "00000100FFFF80100000000F01000000"
            + "00000200FFFF80200000000802000000"
            + "0000030000000100FFFF8010"
            + "0000030400000200FFFF8020";
        Assert.Equal(120, record.Length);
        Assert.Equal(expected, Convert.ToHexString(record[..^8]));
        Assert.Equal(SHA256.HashData(record[..^8])[..8], record[^8..]);
    }

    [Theory]
    [InlineData("01A20304")]
    [InlineData("not hex")]
    public void Write_RefusesABadRomId(string romId)
    {
        Assert.Throws<ArgumentException>(() => PatchRecordWriter.Write(SamplePatch.Patch with { RomId = romId }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(15)]
    [InlineData(4096)]
    public void NoRecord_IsNone(int romSize)
    {
        FoundPatchRecord found = PatchRecordFinder.Find(new byte[romSize]);

        Assert.Equal(PatchRecordStatus.None, found.Status);
        Assert.Null(found.Address);
        Assert.Contains("no RomTrace patch", found.Problem);
    }

    [Fact]
    public void ARecordNotOnAMultipleOf4_IsNotFound()
    {
        byte[] rom = SamplePatch.RomWith(PatchRecordWriter.Write(SamplePatch.Patch), SamplePatch.RecordAt + 2);

        Assert.Equal(PatchRecordStatus.None, PatchRecordFinder.Find(rom).Status);
    }

    [Fact]
    public void ARecordAtTheVeryEnd_IsFound()
    {
        RomPatch patch = SamplePatch.Patch with { RomSpace = new MemoryRange(SamplePatch.RomSize - 120, 120) };
        byte[] record = PatchRecordWriter.Write(patch);
        Assert.Equal(120, record.Length);

        FoundPatchRecord found = PatchRecordFinder.Find(SamplePatch.RomWith(record, SamplePatch.RomSize - 120));

        Assert.Equal(PatchRecordStatus.Ok, found.Status);
    }

    [Fact]
    public void AnyByteChangedAfterTheText_IsDamaged()
    {
        int length = PatchRecordWriter.Write(SamplePatch.Patch).Length;
        for (int i = 16; i < length; i++)
        {
            byte[] rom = SamplePatch.RomWith(SamplePatch.Patch);
            rom[SamplePatch.RecordAt + i] ^= 0x01;

            Assert.Equal(PatchRecordStatus.Damaged, PatchRecordFinder.Find(rom).Status);
        }
    }

    [Fact]
    public void ARomCutOffAnywhereInTheRecord_IsDamaged()
    {
        byte[] rom = SamplePatch.RomWith(SamplePatch.Patch);
        int length = PatchRecordWriter.Write(SamplePatch.Patch).Length;
        for (int kept = 16; kept < length; kept++)
        {
            FoundPatchRecord found = PatchRecordFinder.Find(rom.AsSpan(0, SamplePatch.RecordAt + kept));

            Assert.Equal(PatchRecordStatus.Damaged, found.Status);
        }
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(31u)]
    [InlineData(0x7FFFFFFFu)]
    [InlineData(0xFFFFFFFFu)]
    public void ANonsenseLength_IsDamaged(uint length)
    {
        byte[] record = PatchRecordWriter.Write(SamplePatch.Patch);
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(20), length);

        AssertDamaged(PatchRecordFinder.Find(SamplePatch.RomWith(record)), "its length is wrong");
    }

    // Whole, with a right hash, but too short to hold a version 1 record's count of pointers.
    [Fact]
    public void AVersion1RecordWithNoRoomForItsParts_IsDamaged()
    {
        var record = new byte[32];
        PatchRecordWriter.Write(SamplePatch.Patch).AsSpan(0, 24).CopyTo(record);
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(20), 32);

        AssertDamaged(PatchRecordFinder.Find(SamplePatch.RomWith(SamplePatch.WithRightHash(record))), "its length is wrong");
    }

    [Theory]
    [InlineData(18)] // the number of tables
    [InlineData(52)] // the number of pointers
    public void CountsThatDontFitTheLength_AreDamaged(int countAt)
    {
        byte[] record = PatchRecordWriter.Write(SamplePatch.Patch);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(countAt), ushort.MaxValue);

        AssertDamaged(PatchRecordFinder.Find(SamplePatch.RomWith(SamplePatch.WithRightHash(record))), "doesn't fit its number");
    }

    // A newer version may have anything after the parts every version has.
    [Fact]
    public void AWholeRecordOfANewerVersion_IsNewer()
    {
        var record = new byte[200];
        PatchRecordWriter.Write(SamplePatch.Patch).AsSpan(0, 16).CopyTo(record);
        record.AsSpan(24).Fill(0xEE);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), 2);
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(20), 200);

        FoundPatchRecord found = PatchRecordFinder.Find(SamplePatch.RomWith(SamplePatch.WithRightHash(record)));

        Assert.Equal(PatchRecordStatus.NewerVersion, found.Status);
        Assert.Null(found.Patch);
        Assert.Contains("version 2", found.Problem);
    }

    [Fact]
    public void ANewerVersionWithAWrongHash_IsDamaged()
    {
        byte[] record = PatchRecordWriter.Write(SamplePatch.Patch);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), 2);

        AssertDamaged(PatchRecordFinder.Find(SamplePatch.RomWith(record)), "have changed");
    }

    [Fact]
    public void Version0_IsDamaged()
    {
        byte[] record = PatchRecordWriter.Write(SamplePatch.Patch);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(16), 0);

        AssertDamaged(PatchRecordFinder.Find(SamplePatch.RomWith(SamplePatch.WithRightHash(record))), "no patch version 0");
    }

    [Fact]
    public void TwoRecords_AreRefused()
    {
        byte[] rom = SamplePatch.RomWith(SamplePatch.Patch);
        PatchRecordWriter.Write(SamplePatch.Patch).CopyTo(rom, 0x400);

        FoundPatchRecord found = PatchRecordFinder.Find(rom);

        Assert.Equal(PatchRecordStatus.MoreThanOne, found.Status);
        Assert.Null(found.Patch);
        Assert.Equal(0x400, found.Address);
    }

    // Each copy of the text claims the rest of the file as its record. Working out every one's
    // hash would take hours.
    [Fact]
    public void AFileFullOfRecordStarts_IsQuick()
    {
        var rom = new byte[8 * 1024 * 1024];
        for (int at = 0; at + 32 <= rom.Length; at += 32)
        {
            RecordLayout.Text.CopyTo(rom.AsSpan(at));
            BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(at + 20), (uint)(rom.Length - at));
        }
        Stopwatch clock = Stopwatch.StartNew();

        Assert.Equal(PatchRecordStatus.MoreThanOne, PatchRecordFinder.Find(rom).Status);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"It took {clock.Elapsed}.");
    }

    public static TheoryData<uint, uint, uint, byte, string> BadTables => new()
    {
        // ROM address, RAM address, length, value size, why
        { 0x100, SamplePatch.RamStart + 16, 16, 3, "size" },
        { 0x100, SamplePatch.RamStart + 16, 16, 0, "size" },
        { 0x100, SamplePatch.RamStart + 16, 0, 1, "size" },
        { 0x100, SamplePatch.RamStart + 16, 15, 2, "size" },
        { SamplePatch.RomSize - 4, SamplePatch.RamStart + 16, 5, 1, "past the end of the ROM" },
        { 0xFFFFFFFC, SamplePatch.RamStart + 16, 8, 1, "past the end of the ROM" },
        { 0x100, SamplePatch.RamStart + 16, 0xFFFFFFFF, 1, "past the end of the ROM" },
        { 0x100, SamplePatch.RamStart + 18, 4, 1, "multiple of 4" },
        { 0x100, SamplePatch.RamStart + 12, 4, 1, "outside the patch's RAM" }, // on the marker
        { 0x100, SamplePatch.RamStart - 4, 4, 1, "outside the patch's RAM" },
        { 0x100, SamplePatch.RamStart + 36, 5, 1, "outside the patch's RAM" },
        { 0x100, 0xFFFFFFFC, 8, 1, "outside the patch's RAM" },
    };

    [Theory]
    [MemberData(nameof(BadTables))]
    public void ABadTable_IsDamaged(uint romAddress, uint ramAddress, uint length, byte valueSize, string why)
    {
        var table = new PatchedTable(romAddress, ramAddress, length, valueSize);

        AssertDamaged(FindWith(SamplePatch.Patch with { Tables = [table] }), why);
    }

    // The last cells fit, but the zeros that fill out their group of 4 don't.
    [Fact]
    public void ATableWhoseFillingZerosDontFit_IsDamaged()
    {
        var patch = SamplePatch.Patch with { Ram = new MemoryRange(SamplePatch.RamStart, 31), Tables = [SamplePatch.FirstTable] };

        AssertDamaged(FindWith(patch), "outside the patch's RAM");
    }

    [Theory]
    [InlineData(28u)] // on the first table's last cells, one of them a filling zero
    [InlineData(16u)] // in the same place
    public void OverlappingTables_AreDamaged(uint offset)
    {
        PatchedTable second = SamplePatch.SecondTable with { RamAddress = SamplePatch.RamStart + offset };

        // In either order: they needn't be listed as they are in RAM.
        AssertDamaged(FindWith(SamplePatch.Patch with { Tables = [SamplePatch.FirstTable, second] }), "overlap");
        AssertDamaged(FindWith(SamplePatch.Patch with { Tables = [second, SamplePatch.FirstTable] }), "overlap");
    }

    [Theory]
    [InlineData(0xFFFF8002u, 64u)] // not on a multiple of 4
    [InlineData(0xFFFF8000u, 15u)] // no room for the marker
    [InlineData(0xFFFFFFF0u, 17u)] // past the top of memory
    [InlineData(0xFFFF8000u, 0xFFFFFFFFu)]
    public void NonsenseRam_IsDamaged(uint start, uint length)
    {
        AssertDamaged(FindWith(SamplePatch.Patch with { Ram = new MemoryRange(start, length), Tables = [] }), "RAM");
    }

    [Fact]
    public void RamUpToTheTopOfMemory_IsFine()
    {
        var patch = SamplePatch.Patch with
        {
            Ram = new MemoryRange(0xFFFFFFE0, 32),
            Tables = [SamplePatch.FirstTable with { RamAddress = 0xFFFFFFF0 }],
        };

        Assert.Equal(PatchRecordStatus.Ok, FindWith(patch).Status);
    }

    [Theory]
    [InlineData(0x800u, 0x801u)]
    [InlineData(0xFFFFFFFFu, 0xFFFFFFFFu)]
    public void RomSpacePastTheEnd_IsDamaged(uint start, uint length)
    {
        AssertDamaged(FindWith(SamplePatch.Patch with { RomSpace = new MemoryRange(start, length) }), "ROM space");
    }

    // The record is 120 bytes at 0x800.
    [Theory]
    [InlineData(0x800u, 119u)]
    [InlineData(0x804u, 0x100u)]
    [InlineData(0x900u, 0x100u)]
    [InlineData(0x800u, 0u)]
    public void RomSpaceWithoutTheWholeRecord_IsDamaged(uint start, uint length)
    {
        AssertDamaged(FindWith(SamplePatch.Patch with { RomSpace = new MemoryRange(start, length) }), "doesn't hold the whole record");
    }

    [Fact]
    public void RomSpaceOfJustTheRecord_IsFine()
    {
        Assert.Equal(PatchRecordStatus.Ok, FindWith(SamplePatch.Patch with { RomSpace = new MemoryRange(0x800, 120) }).Status);
    }

    // The ROM space is 0x800 to 0x8FF, with the record in its first 120 bytes.
    [Theory]
    [InlineData(0x7FCu, 5u)]   // runs into its start
    [InlineData(0x810u, 4u)]   // on the record
    [InlineData(0x8FFu, 4u)]   // starts on its last byte
    [InlineData(0x700u, 0x400u)] // all round it
    public void ATableInTheRomSpace_IsDamaged(uint address, uint length)
    {
        var patch = SamplePatch.Patch with
        {
            Ram = new MemoryRange(SamplePatch.RamStart, 0x1000),
            Tables = [SamplePatch.FirstTable with { RomAddress = address, Length = length }],
        };

        AssertDamaged(FindWith(patch), "the ROM space the patch filled");
    }

    [Theory]
    [InlineData(0x7FDu)]
    [InlineData(0x820u)] // on the record
    [InlineData(0x8FFu)]
    public void APointerInTheRomSpace_IsDamaged(uint address)
    {
        AssertDamaged(FindWith(SamplePatch.Patch with { Pointers = [new ChangedPointer(address, 0, 0)] }), "the ROM space the patch filled");
    }

    [Fact]
    public void ThingsRightBesideTheRomSpace_AreFine()
    {
        var patch = SamplePatch.Patch with
        {
            Tables = [SamplePatch.FirstTable with { RomAddress = 0x800 - 15 }],
            Pointers = [new ChangedPointer(0x900, 0, 0)],
        };

        Assert.Equal(PatchRecordStatus.Ok, FindWith(patch).Status);
    }

    // The first table's cells are the 15 bytes from 0x100.
    [Theory]
    [InlineData(0x100u, 15u)] // the same cells
    [InlineData(0x10Eu, 8u)]  // its last one
    [InlineData(0x104u, 4u)]  // inside it
    [InlineData(0x0FCu, 5u)]  // its first one
    public void TablesThatShareRomCells_AreDamaged(uint address, uint length)
    {
        var second = new PatchedTable(address, SamplePatch.RamStart + 32, length, 1);
        var patch = SamplePatch.Patch with { Ram = new MemoryRange(SamplePatch.RamStart, 64) };

        AssertDamaged(FindWith(patch with { Tables = [SamplePatch.FirstTable, second] }), "overlap");
        AssertDamaged(FindWith(patch with { Tables = [second, SamplePatch.FirstTable] }), "overlap");
    }

    [Fact]
    public void TablesSideBySideInRom_AreFine()
    {
        PatchedTable second = SamplePatch.SecondTable with { RomAddress = 0x100 + 15 };

        Assert.Equal(PatchRecordStatus.Ok, FindWith(SamplePatch.Patch with { Tables = [SamplePatch.FirstTable, second] }).Status);
    }

    [Theory]
    [InlineData(0x300u)] // the same pointer twice
    [InlineData(0x303u)]
    [InlineData(0x2FDu)]
    public void PointersThatOverlap_AreDamaged(uint address)
    {
        var second = new ChangedPointer(address, 0, 0);

        AssertDamaged(FindWith(SamplePatch.Patch with { Pointers = [SamplePatch.FirstPointer, second] }), "the pointer at 0x300");
    }

    [Theory]
    [InlineData(0x0FDu)]
    [InlineData(0x104u)]
    [InlineData(0x10Eu)]
    public void APointerOnATablesCells_IsDamaged(uint address)
    {
        FoundPatchRecord found = FindWith(SamplePatch.Patch with { Pointers = [new ChangedPointer(address, 0, 0)] });

        AssertDamaged(found, "the table at 0x100");
        AssertDamaged(found, "overlap");
    }

    [Theory]
    [InlineData(0xFEFFFFFCu)]
    [InlineData(0x00FF8000u)]
    [InlineData(0u)]
    public void RamThatCantBeReachedOverSsm_IsDamaged(uint start)
    {
        AssertDamaged(FindWith(SamplePatch.Patch with { Ram = new MemoryRange(start, 64), Tables = [] }), "can't be reached over SSM");
    }

    [Fact]
    public void TheLowestRamSsmReaches_IsFine()
    {
        var patch = SamplePatch.Patch with { Ram = new MemoryRange(0xFF000000, 64), Tables = [] };

        Assert.Equal(PatchRecordStatus.Ok, FindWith(patch).Status);
    }

    [Fact]
    public void MoreThan64KbOfRam_IsDamaged()
    {
        var patch = SamplePatch.Patch with { Ram = new MemoryRange(0xFFFE0000, 64 * 1024), Tables = [] };

        Assert.Equal(PatchRecordStatus.Ok, FindWith(patch).Status);
        AssertDamaged(FindWith(patch with { Ram = new MemoryRange(0xFFFE0000, 64 * 1024 + 4) }), "more than 64 KB");
    }

    // Comparing every one with every other would take far longer.
    [Fact]
    public void TheMostTablesAndPointers_AreQuick()
    {
        const int recordAt = 0x100000;
        const uint ramLength = 64 * 1024;
        var tables = new List<PatchedTable>();
        for (uint i = 0; i < (ramLength - 16) / 4; i++) // as many as fit after the marker
        {
            tables.Add(new PatchedTable(i * 4, 0xFF000010 + i * 4, 4, 4));
        }
        var pointers = new List<ChangedPointer>();
        for (uint i = 0; i < ushort.MaxValue; i++)
        {
            pointers.Add(new ChangedPointer(0x80000 + i * 4, 0, 0));
        }
        var patch = new RomPatch("0102030405", 1, new MemoryRange(0xFF000000, ramLength), new MemoryRange(recordAt, 0x200000), tables, pointers);
        var rom = new byte[0x300000];
        PatchRecordWriter.Write(patch).CopyTo(rom, recordAt);
        Stopwatch clock = Stopwatch.StartNew();

        Assert.Equal(PatchRecordStatus.Ok, PatchRecordFinder.Find(rom).Status);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"It took {clock.Elapsed}.");
    }

    [Theory]
    [InlineData(SamplePatch.RomSize - 3u)]
    [InlineData(0xFFFFFFFFu)]
    public void APointerPastTheEnd_IsDamaged(uint address)
    {
        AssertDamaged(FindWith(SamplePatch.Patch with { Pointers = [new ChangedPointer(address, 0, 0)] }), "past the end of the ROM");
    }

    [Fact]
    public void APointerThatHoldsSomethingElse_IsDamaged()
    {
        byte[] rom = SamplePatch.RomWith(SamplePatch.Patch);
        BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan((int)SamplePatch.FirstPointer.Address), SamplePatch.FirstPointer.Before);

        AssertDamaged(PatchRecordFinder.Find(rom), "the pointer at 0x300 doesn't hold");
    }

    // A record that's damaged in a way its hash doesn't show could have any numbers in it.
    [Fact]
    public void RandomContentsWithARightHash_NeverCrash()
    {
        var random = new Random(1234);
        for (int i = 0; i < 5000; i++)
        {
            byte[] record = PatchRecordWriter.Write(SamplePatch.Patch);
            for (int changes = 0; changes < 4; changes++)
            {
                record[random.Next(16, record.Length)] = (byte)random.Next(256);
            }

            PatchRecordFinder.Find(SamplePatch.RomWith(SamplePatch.WithRightHash(record)));
        }
    }
}
