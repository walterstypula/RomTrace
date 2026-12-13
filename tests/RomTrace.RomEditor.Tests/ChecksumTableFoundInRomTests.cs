using System.Buffers.Binary;
using RomTrace.Definitions.EcuFlash;
using RomTrace.Definitions.Json;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Opening and saving a ROM whose definition names the "subarudbw" checksum module but doesn't
/// say where the checksum table is, so it's looked for in the ROM. The ROM is the made-up test
/// ROM, whose table is at 0x300 with two checksums; the definitions are made up too.
/// </summary>
public sealed class ChecksumTableFoundInRomTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly List<RomMessage> _sent = [];
    private readonly LogLines _log = new();
    private readonly RomSession _session;

    private const string FoundOne =
        "This ROM's definition doesn't say where the checksum table is, so RomTrace looked in the ROM and found one (at 0x300, 2 checksums).";

    private const string FoundText = FoundOne + " The checksums in that table are good, and RomTrace fixes them on saving.";

    private const string FixedText = FoundOne + " RomTrace fixed the checksums in that table.";

    public ChecksumTableFoundInRomTests()
    {
        _testRom.Write("test.bin");
        _session = new RomSession(() => _testRom.DefinitionFolder, [new JsonDefinitionFormat(), new EcuFlashDefinitionFormat()],
            loggerFactory: _log, writeDefinitionAsJson: new JsonDefinitionFormat().Write);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private string RomPath(string name) => Path.Combine(_testRom.Folder, name);

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomErrorMessage? LastError => _sent.OfType<RomErrorMessage>().LastOrDefault();

    private Task OpenAsync() => _session.RunAsync(new RomCommand("rom.open", File: RomPath("test.bin")));

    private Task SaveAsync(string name) => _session.RunAsync(new RomCommand("rom.saveAs", File: RomPath(name), RomNumber: 1));

    /// <summary>
    /// Puts a made-up EcuFlash definition of the test ROM in the JSON sample's place. Like
    /// EcuFlash's own, it doesn't say where the checksum table is. It has one table, "Made
    /// Value", on the test ROM's byte at 0x100, which the first checksum covers.
    /// </summary>
    private void WriteEcuFlashDefinition(string memModel = "SH7058", string checksumModule = "subarudbw")
    {
        File.Delete(Path.Combine(_testRom.DefinitionFolder, "sample.json"));
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "TEST0001.xml"), $"""
            <rom>
              <romid>
                <xmlid>TEST0001</xmlid>
                <internalidaddress>10</internalidaddress>
                <internalidstring>TEST0001</internalidstring>
                <memmodel>{memModel}</memmodel>
                <checksummodule>{checksumModule}</checksummodule>
              </romid>
              <scaling name="MadeSteps" units="steps" toexpr="x" frexpr="x" format="%d" storagetype="uint8" endian="big" />
              <table name="Made Value" category="Made" type="1D" scaling="MadeSteps" address="100" />
            </rom>
            """);
    }

    private bool LoggedASearch => _log.Lines.Exists(line => line.Contains("Looked in test.bin for its checksum table"));

    [Fact]
    public async Task Opening_FindsTheTableInTheRom_AndSaysSo()
    {
        WriteEcuFlashDefinition();

        await OpenAsync();

        Assert.Null(LastError);
        Assert.Equal(FoundText, LastState.Rom!.Checksums);
        Assert.Contains(" RomTrace found its checksum table in the ROM itself.", LastState.Status);
        Assert.Contains(_log.Lines, line => line.Contains("Looked in test.bin for its checksum table, as its definition has none: found one, which is used. 0x300 (2 checksums)"));
        // It isn't one of the ROM's tables: it's never listed.
        Assert.DoesNotContain(LastState.Tables, table => table.Name.StartsWith("Checksum Fix", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SavingAnEdit_FixesTheFoundTable_AndChangesNothingElse()
    {
        WriteEcuFlashDefinition();
        await OpenAsync();

        await _session.RunAsync(new RomCommand("rom.set", Table: "Made Value", Part: "cells", Indexes: [0], Value: "21", RomNumber: 1));
        await SaveAsync("tuned.bin");

        Assert.Null(LastError);
        // Said in the past tense once saved: they were fixed, not still to be fixed.
        Assert.Equal($"Saved tuned.bin. {FixedText}", LastState.Status);
        Assert.Equal(FixedText, LastState.Rom!.Checksums);
        Assert.Contains(_log.Lines, line => line.Contains("Saved ") && line.Contains(FixedText));
        byte[] before = TestRom.Bytes();
        byte[] after = File.ReadAllBytes(RomPath("tuned.bin"));
        Assert.Equal(ChecksumStatus.Good, SubaruChecksum.Check(after, [TestRom.ChecksumTable]).Status);
        Assert.Equal(21, after[0x100]);
        // Only the edited byte and the first checksum's stored number (0x308 to 0x30B) differ.
        for (int i = 0; i < before.Length; i++)
        {
            bool mayDiffer = i == 0x100 || (i >= 0x308 && i < 0x30C);
            if (!mayDiffer)
            {
                Assert.True(before[i] == after[i], $"The byte at 0x{i:X} changed.");
            }
        }
    }

    [Fact]
    public async Task WhenTheChecksumsAreWrong_NoTableIsFound_AndSavingLeavesTheBytesAsTheyWere()
    {
        WriteEcuFlashDefinition();
        byte[] wrong = TestRom.Bytes();
        wrong[0x30B]++;
        _testRom.Write("test.bin", wrong);
        const string noneText = "This ROM's definition leaves its checksums to the flashing tool (checksum module \"subarudbw\"), "
            + "and RomTrace couldn't find its checksum table in the ROM (it can't when they're wrong or turned off), so RomTrace didn't check or fix them. Your flashing tool must fix them.";

        await OpenAsync();

        Assert.Equal(noneText, LastState.Rom!.Checksums);
        Assert.Contains(noneText, LastState.Status);
        Assert.DoesNotContain("found its checksum table in the ROM itself", LastState.Status);
        Assert.Contains(_log.Lines, line => line.Contains("found none."));

        await SaveAsync("copy.bin");

        Assert.Equal($"Saved copy.bin, but its checksums were NOT fixed. {noneText}", LastState.Status);
        Assert.Equal(wrong, File.ReadAllBytes(RomPath("copy.bin")));
    }

    [Fact]
    public async Task WhenTwoTablesCouldBeIt_NeitherIsUsed_AndSavingLeavesTheBytesAsTheyWere()
    {
        WriteEcuFlashDefinition();
        byte[] bytes = TestRom.Bytes();
        // A second made-up table at 0x340, over ranges the first one's first checksum covers.
        // The first one's checksums are worked out again after, as its second covers 0x340.
        WriteEntry(bytes, 0x340, 0x000, 0x100);
        WriteEntry(bytes, 0x34C, 0x100, 0x200);
        SubaruChecksum.Fix(bytes, TestRom.ChecksumTable);
        _testRom.Write("test.bin", bytes);
        const string twoText = "This ROM's definition leaves its checksums to the flashing tool (checksum module \"subarudbw\"), "
            + "and RomTrace found 2 tables in the ROM that could be its checksum table (at 0x300, 0x340), so it didn't check or fix them rather than guess. Your flashing tool must fix them.";

        await OpenAsync();

        Assert.Equal(twoText, LastState.Rom!.Checksums);
        Assert.Contains(_log.Lines, line => line.Contains("found 2, so none is used. 0x300 (2 checksums), 0x340 (2 checksums)"));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Made Value", Part: "cells", Indexes: [0], Value: "21", RomNumber: 1));
        await SaveAsync("copy.bin");

        Assert.Equal($"Saved copy.bin, but its checksums were NOT fixed. {twoText}", LastState.Status);
        byte[] expected = (byte[])bytes.Clone();
        expected[0x100] = 21;
        Assert.Equal(expected, File.ReadAllBytes(RomPath("copy.bin")));
    }

    // An entry over start to end, with its stored number worked out.
    private static void WriteEntry(byte[] bytes, int entry, uint start, uint end)
    {
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(entry), start);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(entry + 4), end);
        uint sum = 0;
        for (uint address = start; address < end; address += 4)
        {
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan((int)address)));
        }
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(entry + 8), unchecked(0x5AA5A55Au - sum));
    }

    [Fact]
    public async Task A16BitRom_IsNeverSearched()
    {
        WriteEcuFlashDefinition(memModel: "68HC16Y5");

        await OpenAsync();

        Assert.Equal("Like RomRaider, RomTrace doesn't check or fix a 16-bit ECU's checksum. Your flashing tool must.", LastState.Rom!.Checksums);
        Assert.False(LoggedASearch);
    }

    [Fact]
    public async Task AnotherChecksumModule_IsNeverSearched()
    {
        WriteEcuFlashDefinition(checksumModule: "madeupsum");

        await OpenAsync();

        Assert.Equal("This ROM's definition leaves its checksums to the flashing tool (checksum module \"madeupsum\"), so RomTrace didn't check or fix them. Your flashing tool must fix them.",
            LastState.Rom!.Checksums);
        Assert.False(LoggedASearch);
    }

    [Fact]
    public async Task TheModuleCountsWithAnyCapitals()
    {
        WriteEcuFlashDefinition(checksumModule: "SubaruDBW");

        await OpenAsync();

        Assert.Equal(FoundText, LastState.Rom!.Checksums);
    }

    [Fact]
    public async Task ADefinitionWithAChecksumTable_IsNeverSearched()
    {
        string path = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string json = File.ReadAllText(path);
        Assert.Contains("\"xmlId\": \"TESTBASE\" }", json);
        File.WriteAllText(path, json.Replace("\"xmlId\": \"TESTBASE\" }", "\"xmlId\": \"TESTBASE\", \"checksumModule\": \"subarudbw\" }"));

        await OpenAsync();

        Assert.Equal("Checksums are good.", LastState.Rom!.Checksums);
        Assert.DoesNotContain("found its checksum table in the ROM itself", LastState.Status);
        Assert.False(LoggedASearch);
    }

    [Fact]
    public async Task SaveDefinitionAsJson_AfterATableWasFound_WritesNoChecksumTable()
    {
        WriteEcuFlashDefinition();
        await OpenAsync();

        await _session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

        Assert.Null(LastError);
        string saved = File.ReadAllText(Path.Combine(_testRom.DefinitionFolder, "TEST0001.json"));
        Assert.DoesNotContain("Checksum Fix", saved);
        Assert.Contains("subarudbw", saved);
    }

    [Fact]
    public void ACopyOfTheRom_KeepsTheFoundTable()
    {
        IReadOnlyList<TableDefinition> found = SubaruChecksumFinder.Find(TestRom.Bytes());
        var rom = new ThirtyTwoBitRom("test.bin", TestRom.Bytes(), [], EcuKind.ThirtyTwoBit, "subarudbw", found);

        RomImage copy = rom.CopyAsItIsNow();

        Assert.Equal(0x300, Assert.IsType<ThirtyTwoBitRom>(copy).FoundChecksumTableInUse!.SwitchAddress);
        Assert.Equal(FoundText, copy.CheckChecksums().Text);
    }

    [Fact]
    public async Task OpeningARomToCompare_FindsItsTableToo()
    {
        WriteEcuFlashDefinition();
        _testRom.Write("other.bin");
        await OpenAsync();

        await _session.RunAsync(new RomCommand("rom.openCompare", File: RomPath("other.bin")));

        Assert.Null(LastError);
        Assert.Contains(_log.Lines, line => line.Contains("Looked in other.bin for its checksum table, as its definition has none: found one, which is used. 0x300 (2 checksums)"));
    }

    [Fact]
    public void WhenSixTablesCouldBeIt_TheMessageNamesTheFirstFive()
    {
        var found = new List<TableDefinition>();
        for (int i = 0; i < 6; i++)
        {
            found.Add(new TableDefinition
            {
                Name = SubaruChecksumFinder.FoundTableName,
                Category = "Checksum Fix",
                Kind = TableKind.Switch,
                SwitchAddress = 0x1000 * (i + 1),
                SwitchSize = 24,
            });
        }
        var rom = new ThirtyTwoBitRom("test.bin", TestRom.Bytes(), [], EcuKind.ThirtyTwoBit, "subarudbw", found);

        string text = rom.CheckChecksums().Text;

        Assert.Contains("RomTrace found 6 tables in the ROM that could be its checksum table (at 0x1000, 0x2000, 0x3000, 0x4000, 0x5000; the first 5)", text);
        Assert.DoesNotContain("0x6000", text);
    }
}
