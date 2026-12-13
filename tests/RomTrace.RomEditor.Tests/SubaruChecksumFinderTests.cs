using System.Buffers.Binary;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Finding the checksum table in a ROM's own bytes. Every ROM here is made-up random bytes with
/// a made-up table written into it, its stored numbers worked out by the test.
/// </summary>
public class SubaruChecksumFinderTests
{
    private const uint Total = 0x5AA5A55A;
    private const int HalfMegabyte = 0x80000;
    private const int Megabyte = 0x100000;

    // The same bytes every run, so a failure can be run again.
    private static byte[] RandomRom(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static void WriteWord(byte[] bytes, int address, uint word) =>
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(address), word);

    private static uint ReadWord(byte[] bytes, int address) =>
        BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(address));

    // The 32-bit words from start to end added up, with wrap-round, worked out here with a plain
    // loop rather than by the code being tested.
    private static uint SumOf(byte[] bytes, uint start, uint end)
    {
        uint sum = 0;
        for (uint address = start; address < end; address += 4)
        {
            sum = unchecked(sum + ReadWord(bytes, (int)address));
        }
        return sum;
    }

    /// <summary>
    /// Writes a table at <paramref name="address"/>: an entry for each range, in order, each
    /// with its stored number worked out as it's written, then the unused entries.
    /// </summary>
    private static void WriteTable(byte[] bytes, int address, (uint Start, uint End)[] ranges, int unusedEntries = 0)
    {
        int entry = address;
        foreach ((uint start, uint end) in ranges)
        {
            WriteWord(bytes, entry, start);
            WriteWord(bytes, entry + 4, end);
            // Written before the sum, in case the range takes in this entry's own first words.
            WriteWord(bytes, entry + 8, 0);
            WriteWord(bytes, entry + 8, unchecked(Total - SumOf(bytes, start, end)));
            entry += 12;
        }
        for (int i = 0; i < unusedEntries; i++)
        {
            WriteUnusedEntry(bytes, entry);
            entry += 12;
        }
    }

    private static void WriteUnusedEntry(byte[] bytes, int entry)
    {
        WriteWord(bytes, entry, 0);
        WriteWord(bytes, entry + 4, 0);
        WriteWord(bytes, entry + 8, Total);
    }

    // Three ranges that keep clear of a table between 0x3FF00 and 0x40100.
    private static (uint, uint)[] RangesAroundTheMiddle(int length) =>
        [(0, 0x3FF00), (0x40100, 0x60000), (0x60000, (uint)length)];

    [Theory]
    [InlineData(HalfMegabyte, 0x40000)]   // 4-aligned, not 12-aligned
    [InlineData(HalfMegabyte, 0x40004)]   // 4-aligned, not 12-aligned
    [InlineData(Megabyte, 0x3FFFC)]       // 12-aligned
    [InlineData(Megabyte, 0x40000)]
    public void ATableWithThreeRealAndTwoUnusedEntries_IsFoundOnce(int length, int address)
    {
        byte[] bytes = RandomRom(length);
        WriteTable(bytes, address, RangesAroundTheMiddle(length), unusedEntries: 2);

        TableDefinition table = Assert.Single(SubaruChecksumFinder.Find(bytes));

        Assert.Equal(address, table.SwitchAddress);
        Assert.Equal(5 * 12, table.SwitchSize);
        Assert.Equal("Checksum Fix (found in the ROM)", table.Name);
        Assert.Equal(TableKind.Switch, table.Kind);
        Assert.True(table.IsChecksum);
        Assert.Empty(table.States);
    }

    [Fact]
    public void ATableRightAtTheEndOfTheRom_IsFound()
    {
        byte[] bytes = RandomRom(HalfMegabyte);
        int address = HalfMegabyte - 5 * 12;
        WriteTable(bytes, address, [(0, 0x1000), (0x2000, 0x40000), (0x40000, (uint)address)], unusedEntries: 2);

        TableDefinition table = Assert.Single(SubaruChecksumFinder.Find(bytes));

        Assert.Equal(address, table.SwitchAddress);
        Assert.Equal(5 * 12, table.SwitchSize);
    }

    [Fact]
    public void ARealEntryAfterAnUnusedOne_IsStillPartOfTheTable()
    {
        // Left out, its range would never be fixed on saving, and an edit there would leave
        // its checksum wrong.
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, [(0, 0x1000), (0x2000, 0x3000)], unusedEntries: 1);
        WriteTable(bytes, 0x40000 + 3 * 12, [(0x50000, 0x60000)]);

        TableDefinition table = Assert.Single(SubaruChecksumFinder.Find(bytes));

        Assert.Equal(4 * 12, table.SwitchSize);
    }

    [Fact]
    public void ARomWithNoTable_HasNoneFound()
    {
        Assert.Empty(SubaruChecksumFinder.Find(RandomRom(HalfMegabyte)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ATableWithOneStoredNumberOffByOne_IsntFound(int wrongEntry)
    {
        // Its checksums are wrong, so nothing in it can be proved right. The entries still
        // right must not be taken as a smaller table either, or saving would fix only those.
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, RangesAroundTheMiddle(HalfMegabyte), unusedEntries: 2);
        int stored = 0x40000 + wrongEntry * 12 + 8;
        WriteWord(bytes, stored, unchecked(ReadWord(bytes, stored) + 1));

        Assert.Empty(SubaruChecksumFinder.Find(bytes));
    }

    [Fact]
    public void ASingleRealEntry_FollowedByThirteenUnused_IsATable()
    {
        // As some ROMs have: one checksum, the rest of the table unused.
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, [(0, 0x1000)], unusedEntries: 13);

        TableDefinition table = Assert.Single(SubaruChecksumFinder.Find(bytes));

        Assert.Equal(0x40000, table.SwitchAddress);
        Assert.Equal(14 * 12, table.SwitchSize);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    public void ASingleRealEntry_WithFewerThanFourUnusedAfterIt_IsntATable(int unusedEntries)
    {
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, [(0, 0x1000)], unusedEntries);

        Assert.Empty(SubaruChecksumFinder.Find(bytes));
    }

    [Fact]
    public void ATableWhoseFirstEntryIsUnused_HasItsChecksumsTurnedOff_AndIsntFound()
    {
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteUnusedEntry(bytes, 0x40000);
        WriteTable(bytes, 0x40000 + 12, RangesAroundTheMiddle(HalfMegabyte), unusedEntries: 1);

        Assert.Empty(SubaruChecksumFinder.Find(bytes));
    }

    [Fact]
    public void ATableWithARangeCoveringItsOwnBytes_IsntFound()
    {
        // The second entry covers the first: it adds up, but its table could never be fixed.
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, [(0, 0x1000), (0x40000, 0x4000C), (0x50000, 0x60000)], unusedEntries: 2);

        Assert.Empty(SubaruChecksumFinder.Find(bytes));
    }

    [Theory]
    [InlineData(0x1000u, 0x80100u)]  // ends past the ROM
    [InlineData(0x3000u, 0x2000u)]   // starts after it ends
    public void AnEntryWhoseRangeIsntInTheRom_SpoilsTheTable_WithoutAnError(uint start, uint end)
    {
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, [(0, 0x1000)]);
        WriteWord(bytes, 0x40000 + 12, start);
        WriteWord(bytes, 0x40000 + 16, end);
        WriteTable(bytes, 0x40000 + 24, [(0x50000, 0x60000)], unusedEntries: 2);

        Assert.Empty(SubaruChecksumFinder.Find(bytes));
    }

    [Fact]
    public void ARomWhoseLengthIsntAWholeNumberOfWords_HasNoneFound()
    {
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, RangesAroundTheMiddle(HalfMegabyte), unusedEntries: 2);
        byte[] longer = [.. bytes, 0, 0];

        Assert.Single(SubaruChecksumFinder.Find(bytes));
        Assert.Empty(SubaruChecksumFinder.Find(longer));
    }

    [Fact]
    public void TwoTables_AreBothFound()
    {
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, [(0, 0x1000), (0x2000, 0x3000)], unusedEntries: 1);
        WriteTable(bytes, 0x50000, [(0x60000, 0x70000), (0x70000, 0x78000)]);

        IReadOnlyList<TableDefinition> tables = SubaruChecksumFinder.Find(bytes);

        Assert.Equal([0x40000, 0x50000], tables.Select(table => table.SwitchAddress));
    }

    [Theory]
    [InlineData(0x1002u, 0x2002u)]   // a range that doesn't start on a 4-byte step
    [InlineData(0x1000u, 0x1000u)]   // covers nothing, but isn't 0, 0
    public void ARunFollowedByAnEntryThatAddsUpInAnotherShape_IsntFound(uint start, uint end)
    {
        // It may be the rest of the table. Taking only the run would leave it unfixed.
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, [(0, 0x1000), (0x2000, 0x3000)]);
        WriteTable(bytes, 0x40000 + 2 * 12, [(start, end)]);
        Assert.True(SubaruChecksum.IsRight(bytes, 0x40000 + 2 * 12));

        Assert.Empty(SubaruChecksumFinder.Find(bytes));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARunNextToAnEntryThatDoesntAddUp_IsntFound_EvenIfItsRangeIsntOnAFourByteStep(bool before)
    {
        // Most likely part of a table whose checksums are wrong.
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, [(0, 0x1000), (0x2000, 0x3000)]);
        int wrong = before ? 0x40000 - 12 : 0x40000 + 2 * 12;
        WriteTable(bytes, wrong, [(0x1002, 0x2002)]);
        WriteWord(bytes, wrong + 8, unchecked(ReadWord(bytes, wrong + 8) + 1));
        Assert.Single(SubaruChecksumFinder.Find(WithTableOnly(bytes, wrong)));

        Assert.Empty(SubaruChecksumFinder.Find(bytes));
    }

    // A copy of the ROM whose 12 bytes at `entry` start after they end, so they're no entry, to
    // show the table is found without them.
    private static byte[] WithTableOnly(byte[] bytes, int entry)
    {
        byte[] copy = (byte[])bytes.Clone();
        WriteWord(copy, entry, 0xFFFFFFF0);
        WriteWord(copy, entry + 4, 0x10);
        return copy;
    }

    [Fact]
    public void FindAndWhyNoTableAt_AgreeOnEveryOffsetNearTheTable()
    {
        // The same ROMs the other tests use, each with something different that may or may
        // not stop the table being found.
        var roms = new List<byte[]>();
        byte[] found = RandomRom(HalfMegabyte);
        WriteTable(found, 0x40000, RangesAroundTheMiddle(HalfMegabyte), unusedEntries: 2);
        roms.Add(found);
        byte[] wrongStored = (byte[])found.Clone();
        wrongStored[0x40017]++;
        roms.Add(wrongStored);
        byte[] single = RandomRom(HalfMegabyte);
        WriteTable(single, 0x40000, [(0, 0x1000)], unusedEntries: 3);
        roms.Add(single);
        byte[] coversItself = RandomRom(HalfMegabyte);
        WriteTable(coversItself, 0x40000, [(0, 0x1000), (0x40000, 0x4000C), (0x50000, 0x60000)], unusedEntries: 2);
        roms.Add(coversItself);
        byte[] rightAfter = RandomRom(HalfMegabyte);
        WriteTable(rightAfter, 0x40000, [(0, 0x1000), (0x2000, 0x3000), (0x1002, 0x2002)]);
        roms.Add(rightAfter);
        byte[] twoTables = RandomRom(HalfMegabyte);
        WriteTable(twoTables, 0x40000, [(0, 0x1000), (0x2000, 0x3000)], unusedEntries: 1);
        WriteTable(twoTables, 0x40040, [(0x60000, 0x70000), (0x70000, 0x78000)]);
        roms.Add(twoTables);

        foreach (byte[] bytes in roms)
        {
            HashSet<int> foundAt = SubaruChecksumFinder.Find(bytes).Select(table => table.SwitchAddress).ToHashSet();
            for (int offset = 0x40000 - 0x40; offset < 0x40000 + 0x100; offset += 4)
            {
                string? why = SubaruChecksumFinder.WhyNoTableAt(bytes, offset);
                Assert.True(foundAt.Contains(offset) == (why is null), $"At 0x{offset:X}: found {foundAt.Contains(offset)}, but WhyNoTableAt says \"{why}\".");
            }
        }
    }

    [Fact]
    public void WhyNoTableAt_AnOffsetNearTheLargestInt_IsntInsideTheRom()
    {
        byte[] bytes = RandomRom(HalfMegabyte);

        Assert.Equal("the table isn't inside the ROM", SubaruChecksumFinder.WhyNoTableAt(bytes, int.MaxValue - 3));
        Assert.Equal("the table isn't inside the ROM", SubaruChecksumFinder.WhyNoTableAt(bytes, -4));
    }

    [Fact]
    public void ARomFullOfInRomAddresses_IsSearchedToTheEnd()
    {
        // Every 12 bytes look like an entry over most of the ROM, as pointer tables can. Adding
        // each range up from scratch would take far too long; this must just finish.
        var bytes = new byte[Megabyte];
        for (int address = 0; address < bytes.Length; address += 8)
        {
            uint small = (uint)(address % 0x100);
            WriteWord(bytes, address, small);
            WriteWord(bytes, address + 4, (uint)bytes.Length - small);
        }

        Assert.Empty(SubaruChecksumFinder.Find(bytes));
    }

    // ---- Saying why a table wasn't found ----

    [Fact]
    public void WhyNoTableAt_ATableThatsFound_IsNull()
    {
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, RangesAroundTheMiddle(HalfMegabyte), unusedEntries: 2);

        Assert.Null(SubaruChecksumFinder.WhyNoTableAt(bytes, 0x40000));
    }

    [Fact]
    public void WhyNoTableAt_SaysWhichRuleRefusedIt()
    {
        byte[] wrongFirst = RandomRom(HalfMegabyte);
        WriteTable(wrongFirst, 0x40000, RangesAroundTheMiddle(HalfMegabyte), unusedEntries: 2);
        wrongFirst[0x4000B]++;
        byte[] wrongLast = RandomRom(HalfMegabyte);
        WriteTable(wrongLast, 0x40000, RangesAroundTheMiddle(HalfMegabyte), unusedEntries: 2);
        wrongLast[0x40023]++; // the third entry's stored number
        byte[] single = RandomRom(HalfMegabyte);
        WriteTable(single, 0x40000, [(0, 0x1000)], unusedEntries: 3);
        byte[] coversItself = RandomRom(HalfMegabyte);
        WriteTable(coversItself, 0x40000, [(0, 0x1000), (0x40000, 0x4000C), (0x50000, 0x60000)], unusedEntries: 2);

        Assert.Equal("entry 1 isn't a real entry: it doesn't add up", SubaruChecksumFinder.WhyNoTableAt(wrongFirst, 0x40000));
        Assert.Equal("the 12 bytes before it look like an entry, but don't add up", SubaruChecksumFinder.WhyNoTableAt(wrongFirst, 0x4000C));
        Assert.Equal("the 12 bytes after its 2 entries look like an entry, but don't add up", SubaruChecksumFinder.WhyNoTableAt(wrongLast, 0x40000));
        Assert.Equal("fewer than 2 real entries at its start, and not 4 unused ones straight after its one real entry", SubaruChecksumFinder.WhyNoTableAt(single, 0x40000));
        Assert.Equal("one of its 5 entries covers the table's own bytes", SubaruChecksumFinder.WhyNoTableAt(coversItself, 0x40000));
        Assert.Equal("the table isn't on a 4-byte step", SubaruChecksumFinder.WhyNoTableAt(single, 0x40002));
    }

    [Fact]
    public void DescribeEntries_SaysWhatEachEntryIs_InWordsOnly()
    {
        byte[] bytes = RandomRom(HalfMegabyte);
        WriteTable(bytes, 0x40000, [(0, 0x1000)], unusedEntries: 1);
        WriteWord(bytes, 0x40018, 0x3000);
        WriteWord(bytes, 0x4001C, 0x2000);

        Assert.Equal(["entry 1 is real", "entry 2 is unused", "entry 3 starts after it ends"],
            SubaruChecksumFinder.DescribeEntries(bytes, 0x40000, 3));
    }

    // ---- A found table used by a ROM being edited and saved ----

    private static ThirtyTwoBitRom OpenWithFoundTable(byte[] bytes)
    {
        IReadOnlyList<TableDefinition> found = SubaruChecksumFinder.Find(bytes);
        return new ThirtyTwoBitRom("made-up.bin", bytes, [], EcuKind.ThirtyTwoBit, "subarudbw", found);
    }

    private static string SaveToTempFolder(RomImage rom, out byte[] saved)
    {
        string folder = Path.Combine(Path.GetTempPath(), "RomTraceFinderTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "saved.bin");
            ChecksumReport report = rom.SaveAs(path);
            saved = File.ReadAllBytes(path);
            return report.Text;
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void AHalfMegabyteRom_SavingAnEditWithAFoundTable_FixesOnlyTheStoredNumbers()
    {
        byte[] bytes = RandomRom(HalfMegabyte, seed: 7);
        WriteTable(bytes, 0x40000, [(0, 0x3FF00), (0x40100, 0x60000), (0x60000, HalfMegabyte)], unusedEntries: 2);
        byte[] before = (byte[])bytes.Clone();
        ThirtyTwoBitRom rom = OpenWithFoundTable(bytes);
        Assert.NotNull(rom.FoundChecksumTableInUse);

        rom.Apply([new ByteEdit(0x1234, [before[0x1234]], [(byte)(before[0x1234] + 1)])], whatChanged: null);
        string text = SaveToTempFolder(rom, out byte[] saved);

        Assert.EndsWith("RomTrace fixed the checksums in that table.", text);
        Assert.Equal(before.Length, saved.Length);
        Assert.Equal(ChecksumStatus.Good, SubaruChecksum.Check(saved, rom.FoundChecksumTables!).Status);
        for (int i = 0; i < before.Length; i++)
        {
            bool storedNumber = i >= 0x40000 && i < 0x40000 + 5 * 12 && (i - 0x40000) % 12 >= 8;
            if (i != 0x1234 && !storedNumber)
            {
                Assert.True(before[i] == saved[i], $"The byte at 0x{i:X} changed.");
            }
        }
        // Only the first range covers the edit, so only the first stored number differs.
        Assert.Equal(before.AsSpan(0x40000 + 20, 40).ToArray(), saved.AsSpan(0x40000 + 20, 40).ToArray());
    }

    [Theory]
    [InlineData(0x4000C)]   // the second range's start
    [InlineData(0x40010)]   // the second range's end
    [InlineData(0x40030)]   // an unused entry's start
    public void AnEditToTheFoundTablesRanges_IsSavedAsEdited_ButNoChecksumIsFixed(int rangeWord)
    {
        // The table was only proved right with the ranges it had when opened. With others, it
        // may not be a checksum table at all, so fixing it could write over anything.
        byte[] bytes = RandomRom(HalfMegabyte, seed: 8);
        WriteTable(bytes, 0x40000, [(0, 0x3FF00), (0x40100, 0x60000), (0x60000, HalfMegabyte)], unusedEntries: 2);
        ThirtyTwoBitRom rom = OpenWithFoundTable(bytes);
        const string editedText = "An edit changed the checksum table RomTrace found in the ROM (at 0x40000), so RomTrace didn't check or fix the checksums. Your flashing tool must fix them.";

        byte[] newWord = [0x00, 0x04, 0x02, 0x00];
        rom.Apply([new ByteEdit(rangeWord, rom.ReadBytes(rangeWord, 4), newWord)], whatChanged: null);
        ChecksumReport beforeSaving = rom.CheckChecksums();
        string text = SaveToTempFolder(rom, out byte[] saved);

        Assert.Equal(ChecksumStatus.NoTable, beforeSaving.Status);
        Assert.Equal(editedText, beforeSaving.Text);
        Assert.Equal(editedText, text);
        byte[] expected = (byte[])bytes.Clone();
        newWord.CopyTo(expected, rangeWord);
        Assert.Equal(expected, saved);
        // Still said after saving: the ranges are still not the ones the table was found with.
        Assert.Equal(editedText, rom.CheckChecksums().Text);
    }

    [Fact]
    public void AnEditToTheFoundTablesRanges_IsNoticedByACopyToo()
    {
        byte[] bytes = RandomRom(HalfMegabyte, seed: 8);
        WriteTable(bytes, 0x40000, [(0, 0x3FF00), (0x40100, 0x60000)], unusedEntries: 2);
        ThirtyTwoBitRom rom = OpenWithFoundTable(bytes);
        rom.Apply([new ByteEdit(0x40010, rom.ReadBytes(0x40010, 4), [0x00, 0x05, 0x00, 0x00])], whatChanged: null);

        RomImage copy = rom.CopyAsItIsNow();

        Assert.Equal(ChecksumStatus.NoTable, copy.CheckChecksums().Status);
    }

    [Fact]
    public void AnEditInTheFoundTablesStoredNumber_IsPutRightOnSaving()
    {
        byte[] bytes = RandomRom(HalfMegabyte, seed: 9);
        WriteTable(bytes, 0x40000, [(0, 0x3FF00), (0x40100, 0x60000)], unusedEntries: 2);
        byte[] before = (byte[])bytes.Clone();
        ThirtyTwoBitRom rom = OpenWithFoundTable(bytes);

        rom.Apply([new ByteEdit(0x40008, rom.ReadBytes(0x40008, 4), [1, 2, 3, 4])], whatChanged: null);
        SaveToTempFolder(rom, out byte[] saved);

        Assert.Equal(before, saved);
    }

    [Fact]
    public void AnEditToCoveredData_IsFixedOnSaving_ThoughTheEditedRomWouldHaveNoTableToFind()
    {
        byte[] bytes = RandomRom(HalfMegabyte, seed: 10);
        WriteTable(bytes, 0x40000, [(0, 0x3FF00), (0x40100, 0x60000)], unusedEntries: 2);
        ThirtyTwoBitRom rom = OpenWithFoundTable(bytes);
        rom.Apply([new ByteEdit(0x500, rom.ReadBytes(0x500, 1), [(byte)(bytes[0x500] ^ 0xFF)])], whatChanged: null);

        Assert.NotEqual(ChecksumStatus.Good, rom.CheckChecksums().Status);
        // Opened again as it is now, the ROM would have no table to find.
        Assert.Empty(SubaruChecksumFinder.Find(rom.ReadBytes(0, HalfMegabyte)));

        SaveToTempFolder(rom, out byte[] saved);
        Assert.Equal(ChecksumStatus.Good, SubaruChecksum.Check(saved, rom.FoundChecksumTables!).Status);
        Assert.Single(SubaruChecksumFinder.Find(saved));
    }

    [Fact]
    public void AMegabyteRomFullOfAddressPairs_IsSearchedQuickly()
    {
        var bytes = new byte[Megabyte];
        for (int address = 0; address < bytes.Length; address += 8)
        {
            uint small = (uint)(address % 0x100);
            WriteWord(bytes, address, small);
            WriteWord(bytes, address + 4, (uint)bytes.Length - small);
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        SubaruChecksumFinder.Find(bytes);
        clock.Stop();

        // It takes well under a second; the room is for a busy test machine.
        Assert.True(clock.ElapsedMilliseconds < 5000, $"The search took {clock.ElapsedMilliseconds} ms.");
    }
}
