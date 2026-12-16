using System.Buffers.Binary;

namespace RomTrace.RomEditor.Tests;

public sealed class SaveAsTests : IDisposable
{
    private readonly TestRom _testRom = new();

    public void Dispose() => _testRom.Dispose();

    [Fact]
    public void AnOpenedRom_HasGoodChecksums()
    {
        Assert.Equal(ChecksumStatus.Good, _testRom.Open().CheckChecksums().Status);
    }

    [Fact]
    public void SavingUnchanged_WritesTheSameBytes()
    {
        RomImage rom = _testRom.Open();
        string path = Path.Combine(_testRom.Folder, "copy.bin");

        ChecksumReport report = rom.SaveAs(path);

        Assert.Equal(ChecksumStatus.Good, report.Status);
        Assert.Equal(TestRom.Bytes(), File.ReadAllBytes(path));
    }

    [Fact]
    public void SavingAChange_FixesTheChecksums_AndLeavesTheOriginalFileAlone()
    {
        string originalPath = _testRom.Write();
        RomImage rom = _testRom.Open();
        TableDefinition timing = rom.FindTable("Sample Timing")!;
        ValueEditor.Set(rom, timing.Cells!, [0], 3);
        Assert.Equal(ChecksumStatus.Wrong, rom.CheckChecksums().Status); // the change is inside the first checksum's range

        string path = Path.Combine(_testRom.Folder, "tuned.bin");
        rom.SaveAs(path);

        byte[] saved = File.ReadAllBytes(path);
        RomImage reopened = _testRom.Open(saved);
        Assert.Equal(ChecksumStatus.Good, reopened.CheckChecksums().Status);
        Assert.Equal(3, reopened.ReadValue(reopened.FindTable("Sample Timing")!.Cells!, 0));
        Assert.Equal(TestRom.Bytes(), File.ReadAllBytes(originalPath));

        // Only the cell and the stored checksum differ from the original.
        byte[] original = TestRom.Bytes();
        List<int> differences = Enumerable.Range(0, saved.Length).Where(i => saved[i] != original[i]).ToList();
        Assert.Contains(0x100, differences);
        Assert.All(differences, i => Assert.True(i == 0x100 || (i >= 0x308 && i < 0x30C), $"byte {i:X} changed"));
    }

    [Fact]
    public void AfterSaving_TheSavedFileIsTheOneBeingEdited()
    {
        RomImage rom = _testRom.Open();
        ValueEditor.Set(rom, rom.FindTable("Sample Timing")!.Cells!, [0], 3);

        rom.SaveAs(Path.Combine(_testRom.Folder, "tuned.bin"));

        Assert.Equal("tuned.bin", rom.FileName);
        Assert.False(rom.HasUnsavedChanges);
        Assert.False(rom.CanUndo);
        Assert.False(rom.IsModified(rom.FindTable("Sample Timing")!));
        Assert.Equal(ChecksumStatus.Good, rom.CheckChecksums().Status);
    }

    [Fact]
    public async Task TheLog_HasTheSavedFilesName_ButNotItsFolder()
    {
        var log = new LogLines();
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, loggerFactory: log);
        await session.RunAsync(new RomCommand("rom.open", File: _testRom.Write()));
        log.Lines.Clear();

        string path = Path.Combine(_testRom.Folder, "tuned.bin");
        await session.SaveOpenRomAsync(session.OpenRomNumber, TimeSpan.FromSeconds(5), _ => new RomSave(path, "Saved it"));

        Assert.Contains(log.Lines, line => line.Contains("Saved tuned.bin"));
        Assert.DoesNotContain(log.Lines, line => line.Contains(_testRom.Folder));
    }

    [Fact]
    public void Saving_FixesEveryChecksumTable()
    {
        // The second table's one range has a byte that isn't 0, and its stored number is still 0,
        // so it's wrong. The first table's checksums are good.
        byte[] bytes = WithSecondRange(TestRom.Bytes());
        RomImage rom = WithSecondChecksumTable(bytes);
        Assert.Equal("Checksum 1 in \"Checksum Fix 2\" is wrong.", rom.CheckChecksums().Text);

        string path = Path.Combine(_testRom.Folder, "both.bin");
        ChecksumReport report = rom.SaveAs(path);

        Assert.Equal(ChecksumStatus.Good, report.Status);
        byte[] saved = File.ReadAllBytes(path);
        Assert.NotEqual(0u, BinaryPrimitives.ReadUInt32BigEndian(saved.AsSpan(0x228)));
        Assert.Equal(ChecksumStatus.Good, WithSecondChecksumTable(saved).CheckChecksums().Status);
    }

    [Fact]
    public void Saving_IsRefused_IfAChecksumIsStillWrongAfterFixing()
    {
        // The first table's second entry covers the second table, which is fixed after it. So
        // fixing the second table makes the first one wrong again.
        byte[] bytes = WithSecondRange(TestRom.Bytes());
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x30C), 0x220);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x310), 0x22C);
        RomImage rom = WithSecondChecksumTable(bytes);
        string path = Path.Combine(_testRom.Folder, "wrong.bin");

        var ex = Assert.Throws<InvalidDataException>(() => rom.SaveAs(path));

        Assert.Contains("still wrong", ex.Message);
        Assert.False(File.Exists(path));
    }

    // Fills in the second checksum table's one entry (at 0x220): it covers 0x240 to 0x2C0,
    // where one byte is 9. Nothing in the first table's two ranges is changed.
    private static byte[] WithSecondRange(byte[] bytes)
    {
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x220), 0x240);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x224), 0x2C0);
        bytes[0x240] = 9;
        return bytes;
    }

    // The ROM with the sample's checksum table, and a second one at 0x220 with one entry.
    private static RomImage WithSecondChecksumTable(byte[] bytes)
    {
        var secondTable = new TableDefinition
        {
            Name = "Checksum Fix 2",
            Category = "Checksum Fix",
            Kind = TableKind.Switch,
            SwitchAddress = 0x220,
            SwitchSize = 12,
        };
        return new ThirtyTwoBitRom("test.bin", bytes, [TestRom.ChecksumTable, secondTable]);
    }

    private const string SixteenBitChecksumText = "Like RomRaider, RomTrace doesn't check or fix a 16-bit ECU's checksum. Your flashing tool must.";

    [Fact]
    public void OnA16BitEcu_TheChecksumTable_IsNeitherCheckedNorFixed()
    {
        RomImage rom = _testRom.Open(ecuKind: EcuKind.SixteenBit);
        ValueEditor.Set(rom, rom.FindTable("Sample Timing")!.Cells!, [0], 3);
        Assert.Equal(new ChecksumReport(ChecksumStatus.NotForThisEcu, SixteenBitChecksumText), rom.CheckChecksums());

        string path = Path.Combine(_testRom.Folder, "tuned.bin");
        ChecksumReport report = rom.SaveAs(path);

        Assert.Equal(new ChecksumReport(ChecksumStatus.NotForThisEcu, SixteenBitChecksumText), report);
        // Only the cell changed: the checksum table's bytes are as they were.
        byte[] saved = File.ReadAllBytes(path);
        byte[] original = TestRom.Bytes();
        List<int> differences = Enumerable.Range(0, saved.Length).Where(i => saved[i] != original[i]).ToList();
        Assert.Equal([0x100], differences);
        // It's still in the list, read only.
        Assert.NotNull(rom.FindTable("Checksum Fix"));
    }

    [Theory]
    [InlineData(EcuKind.ThirtyTwoBit)]
    [InlineData(EcuKind.Unknown)]
    public void OnA32BitEcu_OrOneThatCantBeTold_TheChecksumsAreFixed(EcuKind kind)
    {
        RomImage rom = _testRom.Open(ecuKind: kind);
        ValueEditor.Set(rom, rom.FindTable("Sample Timing")!.Cells!, [0], 3);
        Assert.Equal(ChecksumStatus.Wrong, rom.CheckChecksums().Status);

        string path = Path.Combine(_testRom.Folder, "tuned.bin");
        ChecksumReport report = rom.SaveAs(path);

        Assert.Equal(ChecksumStatus.Good, report.Status);
        byte[] saved = File.ReadAllBytes(path);
        Assert.NotEqual(TestRom.Bytes().AsSpan(0x308, 4).ToArray(), saved.AsSpan(0x308, 4).ToArray());
        Assert.Equal(ChecksumStatus.Good, _testRom.Open(saved).CheckChecksums().Status);
    }

    [Fact]
    public void OnA16BitEcu_SavingUnchanged_WritesTheSameBytes_EvenWhereThe32BitSumWouldBeWrong()
    {
        // As a 32-bit ROM these checksums would be wrong; on a 16-bit one they're just bytes.
        byte[] bytes = TestRom.Bytes();
        bytes[0x308] ^= 0xFF;
        bytes[0x30B] ^= 0x01;
        Assert.Equal(ChecksumStatus.Wrong, _testRom.Open(bytes).CheckChecksums().Status);
        RomImage rom = _testRom.Open(bytes, EcuKind.SixteenBit);
        Assert.Equal(ChecksumStatus.NotForThisEcu, rom.CheckChecksums().Status);

        string path = Path.Combine(_testRom.Folder, "copy.bin");
        ChecksumReport report = rom.SaveAs(path);

        Assert.Equal(ChecksumStatus.NotForThisEcu, report.Status);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void OnA16BitEcu_AChangeThatsUndone_SavesTheOriginalBytes()
    {
        RomImage rom = _testRom.Open(ecuKind: EcuKind.SixteenBit);
        ValueEditor.Set(rom, rom.FindTable("Sample Timing")!.Cells!, [0], 3);
        rom.Undo();

        string path = Path.Combine(_testRom.Folder, "copy.bin");
        rom.SaveAs(path);

        Assert.Equal(TestRom.Bytes(), File.ReadAllBytes(path));
    }

    [Fact]
    public void A16BitRom_WithNoChecksumTable_IsNotForThisEcu_NotNoTable()
    {
        var rom = new SixteenBitRom("test.bin", TestRom.Bytes(), []);

        Assert.Equal(ChecksumStatus.NotForThisEcu, rom.CheckChecksums().Status);
        Assert.Equal(ChecksumStatus.NotForThisEcu, rom.SaveAs(Path.Combine(_testRom.Folder, "copy.bin")).Status);
    }

    [Fact]
    public void SavingOverAFileThatsThere_IsRefused_AndChangesNothing()
    {
        string path = _testRom.Write("there.bin", [1, 2, 3]);
        RomImage rom = _testRom.Open();
        ValueEditor.Set(rom, rom.FindTable("Sample Timing")!.Cells!, [0], 3);

        IOException error = Assert.Throws<IOException>(() => rom.SaveAs(path));

        Assert.Equal($"The file '{path}' already exists.", error.Message);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
        Assert.True(rom.HasUnsavedChanges);
        Assert.True(rom.CanUndo);
    }

    [Fact]
    public void SavingThatFails_NamesTheFileAskedFor_AndChangesNothing()
    {
        string path = Path.Combine(_testRom.Folder, "gone", "tuned.bin");
        RomImage rom = _testRom.Open();
        ValueEditor.Set(rom, rom.FindTable("Sample Timing")!.Cells!, [0], 3);

        var error = Assert.Throws<DirectoryNotFoundException>(() => rom.SaveAs(path));

        Assert.Equal($"Could not find a part of the path '{path}'.", error.Message);
        Assert.True(rom.HasUnsavedChanges);
        Assert.True(rom.CanUndo);
        Assert.Equal("test.bin", rom.FileName);
    }

    [Fact]
    public async Task ASavedRom_NeverHasItsNameBeforeItsAllThere()
    {
        // A long ROM, so that writing it takes a while, saved while another thread keeps looking.
        var bytes = new byte[8 * 1024 * 1024];
        var rom = new SixteenBitRom("long.bin", bytes, []);
        string path = Path.Combine(_testRom.Folder, "copy.bin");
        using var lookingStarted = new ManualResetEventSlim();

        Task<long> firstLengthSeen = Task.Run(() =>
        {
            lookingStarted.Set();
            DateTime giveUp = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < giveUp)
            {
                var file = new FileInfo(path);
                if (file.Exists)
                {
                    return file.Length;
                }
            }
            return -1;
        });
        lookingStarted.Wait();
        rom.SaveAs(path);

        Assert.Equal(bytes.Length, await firstLengthSeen);
    }
}
