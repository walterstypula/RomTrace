using System.Buffers.Binary;

namespace SsmLogger.RomEditor.Tests;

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
        return new RomImage("test.bin", bytes, [TestRom.ChecksumTable, secondTable]);
    }

    [Fact]
    public void SavingOverAFileThatsThere_IsRefused_AndChangesNothing()
    {
        string path = _testRom.Write("there.bin", [1, 2, 3]);
        RomImage rom = _testRom.Open();
        ValueEditor.Set(rom, rom.FindTable("Sample Timing")!.Cells!, [0], 3);

        Assert.Throws<IOException>(() => rom.SaveAs(path));

        Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
        Assert.True(rom.HasUnsavedChanges);
        Assert.True(rom.CanUndo);
    }
}
