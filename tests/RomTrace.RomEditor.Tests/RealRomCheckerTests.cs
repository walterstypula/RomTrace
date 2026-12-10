using System.Buffers.Binary;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// The check of saving against real ROMs, run on the made-up ROM and definitions, with made-up
/// "RomRaider" files built here byte by byte.
/// </summary>
public sealed class RealRomCheckerTests : IDisposable
{
    // Sample Timing's cell 2 across and 2 down is at 0x104. 12.5 degrees is stored as 45.
    private const int TimingCellAddress = 0x104;
    private const byte StoredFor12Point5 = 45;
    private const string TimingChange = """{ "original": "original.bin", "table": "Sample Timing", "part": "cells", "x": 2, "y": 2, "value": 12.5 }""";

    private readonly TestRom _testRom = new();
    private readonly string _romFolder;

    public RealRomCheckerTests()
    {
        _romFolder = Path.Combine(_testRom.Folder, "roms");
        Directory.CreateDirectory(_romFolder);
    }

    public void Dispose() => _testRom.Dispose();

    private Task<RealRomReport> CheckAsync() => RealRomChecker.CheckAsync(_romFolder, _testRom.DefinitionFolder);

    private void WriteRom(string name, byte[] bytes)
    {
        string path = Path.Combine(_romFolder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    // Writes a file as RomRaider would have saved it, and the change file beside it.
    private void WriteRomRaiderFile(string name, byte[] bytes, string changeJson)
    {
        WriteRom(name, bytes);
        File.WriteAllText(Path.Combine(_romFolder, name + RealRomChecker.ChangeFileEnding), changeJson);
    }

    // The made-up ROM with one byte changed and its checksums right again, as a 32-bit ROM is saved.
    private static byte[] WithByte(int address, byte value)
    {
        byte[] bytes = TestRom.Bytes();
        bytes[address] = value;
        SubaruChecksum.Fix(bytes, TestRom.ChecksumTable);
        return bytes;
    }

    // Every file in a folder and its subfolders: its name, when it was last written, and its bytes.
    private static List<string> Snapshot(string folder)
    {
        var lines = new List<string>();
        foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order())
        {
            lines.Add($"{Path.GetRelativePath(folder, file)} {File.GetLastWriteTimeUtc(file):O} {Convert.ToHexString(File.ReadAllBytes(file))}");
        }
        return lines;
    }

    [Fact]
    public async Task AnOriginal_AndTheSameChangeAsRomRaider_Pass()
    {
        WriteRom("original.bin", TestRom.Bytes());
        WriteRomRaiderFile("tuned.bin", WithByte(TimingCellAddress, StoredFor12Point5), TimingChange);

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Empty(report.Skipped);
        Assert.Equal(2, report.Checked.Count);
        Assert.StartsWith("original.bin: it opened", report.Checked[0]);
        Assert.Contains("saved unchanged it's the same byte for byte", report.Checked[0]);
        Assert.StartsWith("tuned.bin: the same change to original.bin in RomTrace changed only that value in \"Sample Timing\" and the checksums", report.Checked[1]);
        Assert.False(report.NoChangeFiles);
        Assert.DoesNotContain("NOTHING WAS COMPARED", report.Summary());
    }

    [Fact]
    public async Task OnlyOriginals_Pass_ButTheSummarySaysNothingWasComparedWithRomRaiders()
    {
        WriteRom("original.bin", TestRom.Bytes());

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.True(report.NoChangeFiles);
        Assert.Contains("NO ROM HAD A CHANGE FILE BESIDE IT, SO NOTHING WAS COMPARED WITH ROMRAIDER'S.", report.Summary());
    }

    [Fact]
    public async Task ChangesToTheAxes_AndToATableOfOneRow_Pass()
    {
        WriteRom("original.bin", TestRom.Bytes());

        // The axis across the top: its first value, a big-endian float, becomes 0.25.
        byte[] topAxis = TestRom.Bytes();
        BinaryPrimitives.WriteSingleBigEndian(topAxis.AsSpan(0xE0), 0.25f);
        SubaruChecksum.Fix(topAxis, TestRom.ChecksumTable);
        WriteRomRaiderFile("top-axis.bin", topAxis,
            """{ "original": "original.bin", "table": "Sample Timing", "part": "xAxis", "x": 1, "value": 0.25 }""");

        // The axis down the side: its second value becomes 3000 rpm, stored as 1500.
        byte[] sideAxis = TestRom.Bytes();
        BinaryPrimitives.WriteUInt16BigEndian(sideAxis.AsSpan(0xF2), 1500);
        SubaruChecksum.Fix(sideAxis, TestRom.ChecksumTable);
        WriteRomRaiderFile("side-axis.bin", sideAxis,
            """{ "original": "original.bin", "table": "Sample Timing", "part": "yAxis", "y": 2, "value": 3000 }""");

        // A table of one row has no y: its third value, at 0x1C2, becomes 9.
        WriteRomRaiderFile("row.bin", WithByte(0x1C2, 9),
            """{ "original": "original.bin", "table": "Sample Row", "part": "cells", "x": 3, "value": 9 }""");

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Empty(report.Skipped);
        Assert.Equal(4, report.Checked.Count);
    }

    [Fact]
    public async Task AChangeToATableOfOneValue_NeedsNoXOrY()
    {
        WriteRom("original.bin", TestRom.Bytes());
        // Sample Scalar, a big-endian float at 0x1E0, becomes 4.5.
        byte[] tuned = TestRom.Bytes();
        BinaryPrimitives.WriteSingleBigEndian(tuned.AsSpan(0x1E0), 4.5f);
        SubaruChecksum.Fix(tuned, TestRom.ChecksumTable);
        WriteRomRaiderFile("scalar.bin", tuned,
            """{ "original": "original.bin", "table": "Sample Scalar", "part": "cells", "value": 4.5 }""");

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Contains(report.Checked, line => line.StartsWith("scalar.bin: the same change to original.bin in RomTrace changed only that value in \"Sample Scalar\""));
    }

    [Fact]
    public async Task AFolderThatCantBeListed_FailsTheRun_WithoutNamingIt_AndTheSavedFilesAreStillDeleted()
    {
        // A ROM folder that isn't there is the simplest way to make listing it fail.
        string missing = Path.Combine(_testRom.Folder, "missing");

        RealRomReport report = await RealRomChecker.CheckAsync(missing, _testRom.DefinitionFolder);

        Assert.Equal("The check stopped part way: a folder or file couldn't be read (DirectoryNotFoundException).", Assert.Single(report.Failures));
        Assert.DoesNotContain(_testRom.Folder, report.Summary(), StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(report.SaveFolder));
    }

    [Fact]
    public async Task RomsInSubfolders_AndHexFiles_AreChecked_AndNamedWithTheirSubfolder()
    {
        WriteRom(Path.Combine("family", "original.hex"), TestRom.Bytes());
        WriteRomRaiderFile(Path.Combine("family", "tuned.bin"), WithByte(TimingCellAddress, StoredFor12Point5),
            TimingChange.Replace("original.bin", "original.hex"));

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.StartsWith(Path.Combine("family", "original.hex") + ":", report.Checked[0]);
        Assert.StartsWith(Path.Combine("family", "tuned.bin") + ":", report.Checked[1]);
    }

    [Fact]
    public async Task AChange_WhoseOriginalIsItselfARomRaiderFile_IsChecked_AndTheOriginalIsNotCheckedTwice()
    {
        WriteRom("original.bin", TestRom.Bytes());
        byte[] first = WithByte(TimingCellAddress, StoredFor12Point5);
        WriteRomRaiderFile("tuned.bin", first, TimingChange);
        // A second change, made in RomRaider to the file the first one saved.
        byte[] second = (byte[])first.Clone();
        second[0x1C2] = 9;
        SubaruChecksum.Fix(second, TestRom.ChecksumTable);
        WriteRomRaiderFile("tuned-again.bin", second,
            """{ "original": "tuned.bin", "table": "Sample Row", "part": "cells", "x": 3, "value": 9 }""");

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Empty(report.Skipped);
        Assert.Equal(3, report.Checked.Count);
        Assert.Contains(report.Checked, line => line.StartsWith("tuned-again.bin: the same change to tuned.bin in RomTrace changed only that value in \"Sample Row\""));
    }

    [Fact]
    public async Task CapitalsInAnExtension_StillMakeAFileARom()
    {
        WriteRom("ORIGINAL.BIN", TestRom.Bytes());
        WriteRom("copy.HEX", TestRom.Bytes());

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Equal(2, report.Checked.Count);
    }

    [Fact]
    public async Task AFileTooBigToBeARom_IsSkipped_NotRead()
    {
        WriteRom("original.bin", TestRom.Bytes());
        using (FileStream big = File.Create(Path.Combine(_romFolder, "big.bin")))
        {
            big.SetLength(RomFiles.MaxRomFileLength + 1);
        }

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Equal("big.bin: it's too big to be a ROM.", Assert.Single(report.Skipped));
        Assert.Single(report.Checked);
    }

    [Fact]
    public async Task OnA16BitRom_TheChecksumsMustStayAsTheyWere()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        // As a 32-bit ROM's, these checksums would be wrong. On a 16-bit one they're just bytes.
        byte[] original = TestRom.Bytes();
        original[0x308] ^= 0xFF;
        WriteRom("original.bin", original);
        // RomRaider changes the cell and nothing else.
        byte[] tuned = (byte[])original.Clone();
        tuned[TimingCellAddress] = StoredFor12Point5;
        WriteRomRaiderFile("tuned.bin", tuned, TimingChange);

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Empty(report.Skipped);
        Assert.Contains("16-bit", report.Checked[0]);
        Assert.EndsWith("changed only that value in \"Sample Timing\", and gave the same file byte for byte.", report.Checked[1]);
    }

    [Fact]
    public async Task ARomWithItsChecksumsTurnedOff_IsChecked_AndSoIsAChangeToIt()
    {
        // The first entry covering nothing turns the checksums off. Saving leaves them so.
        byte[] original = TestRom.Bytes();
        BinaryPrimitives.WriteUInt32BigEndian(original.AsSpan(0x300), 0);
        BinaryPrimitives.WriteUInt32BigEndian(original.AsSpan(0x304), 0);
        BinaryPrimitives.WriteUInt32BigEndian(original.AsSpan(0x308), 0x5AA5A55A);
        WriteRom("original.bin", original);
        byte[] tuned = (byte[])original.Clone();
        tuned[TimingCellAddress] = StoredFor12Point5;
        WriteRomRaiderFile("tuned.bin", tuned, TimingChange);

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Empty(report.Skipped);
        Assert.Contains("checksums turned off", report.Checked[0]);
        Assert.EndsWith("changed only that value in \"Sample Timing\", and gave the same file byte for byte.", report.Checked[1]);
    }

    [Fact]
    public async Task ARomWithNoChecksumTable_IsChecked_AndSoIsAChangeToIt()
    {
        // The made-up definitions, with the checksum table left out of the ROM's own tables.
        string json = File.ReadAllText(TestRom.SampleDefinitionsPath);
        const string checksumTable = """{ "name": "Checksum Fix", "storageAddress": "300" },""";
        Assert.Contains(checksumTable, json);
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "sample.json"), json.Replace(checksumTable, ""));
        WriteRom("original.bin", TestRom.Bytes());
        // Nothing fixes the checksums, so only the cell changes.
        byte[] tuned = TestRom.Bytes();
        tuned[TimingCellAddress] = StoredFor12Point5;
        WriteRomRaiderFile("tuned.bin", tuned, TimingChange);

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Empty(report.Skipped);
        Assert.Contains("no checksum table in its definition", report.Checked[0]);
        Assert.EndsWith("changed only that value in \"Sample Timing\", and gave the same file byte for byte.", report.Checked[1]);
    }

    [Fact]
    public async Task ARomWithAnEcuFlashDefinition_IsChecked()
    {
        // The made-up ROM's ID, as an EcuFlash file with no tables, in place of the JSON.
        File.Delete(Path.Combine(_testRom.DefinitionFolder, "sample.json"));
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "TEST0001.xml"), """
            <rom>
              <romid>
                <xmlid>TEST0001</xmlid>
                <internalidaddress>10</internalidaddress>
                <internalidstring>TEST0001</internalidstring>
                <memmodel>SH7058</memmodel>
                <checksummodule>madesum</checksummodule>
              </romid>
            </rom>
            """);
        WriteRom("original.bin", TestRom.Bytes());

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.Empty(report.Skipped);
        Assert.StartsWith("original.bin: it opened (32-bit, no checksum table in its definition)", Assert.Single(report.Checked));
    }

    // The made-up definitions, with these limits on the made-up scalar (3.25 in the ROM).
    private void WriteScalarLimits(string min, string max)
    {
        string json = File.ReadAllText(TestRom.SampleDefinitionsPath);
        const string scalarScaling = "\"coarseIncrement\": 1 }] }";
        Assert.Contains(scalarScaling, json);
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "sample.json"),
            json.Replace(scalarScaling, $"\"coarseIncrement\": 1, \"min\": {min}, \"max\": {max} }}] }}"));
    }

    [Fact]
    public async Task ATableWithAMinTheSameAsItsMax_IsNamed()
    {
        // As some definitions may write to mean "no limits". 3.25 is past them too.
        WriteScalarLimits("0", "0");
        WriteRom("original.bin", TestRom.Bytes());

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.EndsWith(
            "the same byte for byte. 1 table has a min the same as its max: \"Sample Scalar\"; 1 table has a value outside its min and max: \"Sample Scalar\".",
            Assert.Single(report.Checked));
    }

    [Theory]
    [InlineData("0", "3")]
    [InlineData("3.5", "10")]
    public async Task ATableWithAValueOutsideItsLimits_IsNamed(string min, string max)
    {
        WriteScalarLimits(min, max);
        WriteRom("original.bin", TestRom.Bytes());

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.EndsWith("the same byte for byte. 1 table has a value outside its min and max: \"Sample Scalar\".", Assert.Single(report.Checked));
    }

    [Theory]
    [InlineData("3.25", "3.25", false)]
    [InlineData("0", "3.25", true)]
    [InlineData("3.25", "10", true)]
    public async Task AValueRightAtALimit_IsInside(string min, string max, bool sayNothing)
    {
        WriteScalarLimits(min, max);
        WriteRom("original.bin", TestRom.Bytes());

        RealRomReport report = await CheckAsync();

        string checkedLine = Assert.Single(report.Checked);
        Assert.DoesNotContain("outside", checkedLine);
        Assert.Equal(sayNothing, checkedLine.EndsWith("the same byte for byte.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TablesWithinTheirLimits_AreNotMentioned()
    {
        WriteRom("original.bin", TestRom.Bytes());

        RealRomReport report = await CheckAsync();

        Assert.EndsWith("saved unchanged it's the same byte for byte.", Assert.Single(report.Checked));
    }

    [Fact]
    public async Task AFileThatIsntTheSameAsRomRaiders_Fails_AndSaysWhereTheyDiffer()
    {
        WriteRom("original.bin", TestRom.Bytes());
        // As if RomRaider had rounded 12.5 to the next stored value up: 46 (0x2E), not 45 (0x2D).
        WriteRomRaiderFile("tuned.bin", WithByte(TimingCellAddress, 46), TimingChange);

        RealRomReport report = await CheckAsync();

        string failure = Assert.Single(report.Failures);
        Assert.StartsWith("tuned.bin: with the same change, RomTrace's file isn't the same as RomRaider's. They differ in ", failure);
        Assert.Contains("(offset: RomRaider, RomTrace): 0x104: 2E, 2D; 0x30", failure);
        Assert.Contains(" 1 inside \"Sample Timing\", ", failure);
        Assert.Contains(" 0 anywhere else.", failure);
        Assert.Contains("Before blaming RomTrace", failure);
        // The original itself was still fine.
        Assert.Single(report.Checked);
        Assert.Contains("Wrong:", report.Summary());
        Assert.Contains(failure, report.Summary());
    }

    [Fact]
    public async Task ARomRaiderFile_WithAByteChangedOutsideTheTable_Fails_AndSaysItsElsewhere()
    {
        WriteRom("original.bin", TestRom.Bytes());
        byte[] tuned = TestRom.Bytes();
        tuned[TimingCellAddress] = StoredFor12Point5;
        tuned[0x1F0] = 8; // not part of the change
        SubaruChecksum.Fix(tuned, TestRom.ChecksumTable);
        WriteRomRaiderFile("tuned.bin", tuned, TimingChange);

        RealRomReport report = await CheckAsync();

        string failure = Assert.Single(report.Failures);
        Assert.Contains("0x1F0: 08, 07", failure);
        Assert.Contains(" 0 inside \"Sample Timing\", ", failure);
        Assert.Contains(" 1 anywhere else.", failure);
    }

    [Fact]
    public async Task ARomRaiderFile_OfAnotherLength_Fails()
    {
        WriteRom("original.bin", TestRom.Bytes());
        WriteRomRaiderFile("tuned.bin", new byte[512], TimingChange);

        RealRomReport report = await CheckAsync();

        Assert.Equal("tuned.bin: the file RomRaider saved is 512 bytes long, but RomTrace's is 1024.", Assert.Single(report.Failures));
    }

    [Fact]
    public async Task AChangeThatChangesNothing_Fails_AsItChecksNothing()
    {
        WriteRom("original.bin", TestRom.Bytes());
        // The cell is 20 degrees already.
        WriteRomRaiderFile("tuned.bin", TestRom.Bytes(), TimingChange.Replace("12.5", "20"));

        RealRomReport report = await CheckAsync();

        Assert.StartsWith("tuned.bin: the change changed nothing", Assert.Single(report.Failures));
    }

    [Fact]
    public async Task ARomWithNoDefinition_IsSkipped_NotFailed()
    {
        WriteRom("original.bin", TestRom.Bytes());
        WriteRom("unknown.bin", TestRom.BytesWithId("NOPE0001"));

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Failures);
        Assert.StartsWith("unknown.bin: it has no definition that can be used", Assert.Single(report.Skipped));
        Assert.StartsWith("original.bin:", Assert.Single(report.Checked));
        // The report may be shown to others, so it names no folder on this computer.
        Assert.DoesNotContain(_testRom.Folder, report.Summary(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OneRomWithNoDefinition_FailsTheRun_AsNothingWasChecked()
    {
        WriteRom("unknown.bin", TestRom.BytesWithId("NOPE0001"));

        RealRomReport report = await CheckAsync();

        Assert.Single(report.Skipped);
        Assert.Empty(report.Checked);
        Assert.Equal("Nothing was checked: every ROM was skipped or wrong.", Assert.Single(report.Failures));
    }

    [Fact]
    public async Task ADefinitionFileThatCantBeRead_IsNotNamedByItsPath()
    {
        WriteRom("original.bin", TestRom.Bytes());
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "sample.json"), "this isn't JSON");

        RealRomReport report = await CheckAsync();

        Assert.StartsWith("original.bin: it has no definition that can be used", Assert.Single(report.Skipped));
        Assert.DoesNotContain(_testRom.Folder, report.Summary(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ARomWhoseChecksumsWereWrong_IsSkipped_AndAChangeMadeToItFails()
    {
        byte[] original = TestRom.Bytes();
        original[0x308] ^= 0xFF;
        WriteRom("original.bin", original);
        WriteRomRaiderFile("tuned.bin", WithByte(TimingCellAddress, StoredFor12Point5), TimingChange);

        RealRomReport report = await CheckAsync();

        Assert.Empty(report.Checked);
        Assert.StartsWith("original.bin: its checksums were wrong when it was opened. Checksum 1 in \"Checksum Fix\" is wrong.", Assert.Single(report.Skipped));
        // The change file was meant to be compared, so it not being compared fails the run.
        Assert.Equal(2, report.Failures.Count);
        Assert.StartsWith("tuned.bin: its original, original.bin, was skipped, so this change wasn't compared with RomRaider's. "
            + "Why it was skipped: its checksums were wrong", report.Failures[0]);
        Assert.Equal("Nothing was checked: every ROM was skipped or wrong.", report.Failures[1]);
    }

    [Fact]
    public async Task ALockedRom_FailsThatFile_AndTheRestAreStillChecked()
    {
        WriteRom("original.bin", TestRom.Bytes());
        WriteRom("locked.bin", TestRom.Bytes());

        RealRomReport report;
        using (File.Open(Path.Combine(_romFolder, "locked.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            report = await CheckAsync();
        }

        Assert.Equal("locked.bin: it couldn't be read (IOException).", Assert.Single(report.Failures));
        Assert.StartsWith("original.bin:", Assert.Single(report.Checked));
    }

    [Theory]
    [InlineData("this isn't JSON", "it couldn't be read as JSON.")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Timing", "part": "cells", "x": "two", "y": 2, "value": 12.5 }""", "it couldn't be read as JSON.")]
    [InlineData("null", "it has no change in it.")]
    [InlineData("""{ "table": "Sample Timing", "part": "cells", "x": 2, "y": 2, "value": 12.5 }""", "it has no original.")]
    [InlineData("""{ "original": "missing.bin", "table": "Sample Timing", "part": "cells", "x": 2, "y": 2, "value": 12.5 }""", "its original, missing.bin, isn't in the same folder.")]
    [InlineData("""{ "original": "other/original.bin", "table": "Sample Timing", "part": "cells", "x": 2, "y": 2, "value": 12.5 }""", "must be a file name only")]
    [InlineData("""{ "original": "tuned.bin", "table": "Sample Timing", "part": "cells", "x": 2, "y": 2, "value": 12.5 }""", "is the file RomRaider saved.")]
    [InlineData("""{ "original": "original.bin", "part": "cells", "x": 2, "y": 2, "value": 12.5 }""", "it has no table.")]
    [InlineData("""{ "original": "original.bin", "table": "No Such Table", "part": "cells", "x": 2, "y": 2, "value": 12.5 }""", "original.bin has no table called \"No Such Table\"")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Timing", "x": 2, "y": 2, "value": 12.5 }""", "it has no part.")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Timing", "part": "side", "x": 2, "y": 2, "value": 12.5 }""", "its part is \"side\". It must be \"cells\", \"xAxis\" or \"yAxis\".")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Timing", "part": "cells", "x": 4, "y": 2, "value": 12.5 }""", "its x is 4, but it must be from 1 to 3 there.")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Timing", "part": "cells", "x": 0, "y": 2, "value": 12.5 }""", "its x is 0, but it must be from 1 to 3 there.")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Timing", "part": "cells", "x": 2, "y": 3, "value": 12.5 }""", "its y is 3, but it must be from 1 to 2 there.")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Timing", "part": "cells", "x": 2, "value": 12.5 }""", "it has no y.")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Timing", "part": "yAxis", "x": 2, "value": 3000 }""", "it has no y.")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Timing", "part": "cells", "x": 2, "y": 2 }""", "it has no value.")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Row", "part": "yAxis", "y": 1, "value": 1 }""", "the table has no axis down the side.")]
    [InlineData("""{ "original": "original.bin", "table": "Sample Limit", "part": "xAxis", "x": 1, "value": 1 }""", "the axis across the top has fixed labels, so it can't be changed.")]
    [InlineData("""{ "original": "original.bin", "table": "sample switch", "part": "cells", "x": 1, "value": 1 }""", "\"sample switch\" is a switch, so it has no cells.")]
    public async Task ABadChangeFile_Fails_WithAMessageNamingIt(string changeJson, string expected)
    {
        WriteRom("original.bin", TestRom.Bytes());
        WriteRomRaiderFile("tuned.bin", WithByte(TimingCellAddress, StoredFor12Point5), changeJson);

        RealRomReport report = await CheckAsync();

        string failure = Assert.Single(report.Failures);
        Assert.StartsWith("tuned.bin.change.json: ", failure);
        Assert.Contains(expected, failure);
        // The original is still checked.
        Assert.Single(report.Checked);
    }

    [Fact]
    public async Task AChangeToTheChecksumTable_Fails()
    {
        WriteRom("original.bin", TestRom.Bytes());
        // The checksums are fixed on saving, never typed in, so the table has no cells to name.
        WriteRomRaiderFile("tuned.bin", TestRom.Bytes(),
            """{ "original": "original.bin", "table": "Checksum Fix", "part": "cells", "x": 1, "value": 1 }""");

        RealRomReport report = await CheckAsync();

        Assert.Equal("tuned.bin.change.json: \"Checksum Fix\" is a switch, so it has no cells.", Assert.Single(report.Failures));
    }

    [Fact]
    public async Task AValueRomTraceRefuses_Fails_WithWhatRomTraceSaid()
    {
        WriteRom("original.bin", TestRom.Bytes());
        // Sample Read Only has no formula for turning a value back into a stored number.
        WriteRomRaiderFile("tuned.bin", WithByte(0x1F0, 8),
            """{ "original": "original.bin", "table": "Sample Read Only", "part": "cells", "x": 1, "value": 8 }""");

        RealRomReport report = await CheckAsync();

        Assert.Equal("tuned.bin.change.json: RomTrace said \"Couldn't change the table\". Do the same in RomTrace to see why.", Assert.Single(report.Failures));
    }

    [Fact]
    public async Task AChangeFile_WithNoRomBesideIt_Fails()
    {
        WriteRom("original.bin", TestRom.Bytes());
        File.WriteAllText(Path.Combine(_romFolder, "gone.bin" + RealRomChecker.ChangeFileEnding), TimingChange);

        RealRomReport report = await CheckAsync();

        Assert.Equal("gone.bin.change.json: there's no file called gone.bin beside it.", Assert.Single(report.Failures));
    }

    [Fact]
    public async Task AFolderWithNoRoms_Fails_RatherThanPassingWithNothingChecked()
    {
        RealRomReport report = await CheckAsync();

        Assert.Equal("There are no ROM files (.bin or .hex) in the ROM folder.", Assert.Single(report.Failures));
    }

    [Fact]
    public async Task TheFolders_AreLeftJustAsTheyWere_AndTheSavedFilesAreDeleted()
    {
        // One of everything: a pass, a file that differs, a skipped ROM and a bad change file.
        WriteRom("original.bin", TestRom.Bytes());
        WriteRomRaiderFile("tuned.bin", WithByte(TimingCellAddress, StoredFor12Point5), TimingChange);
        WriteRomRaiderFile("differs.bin", WithByte(TimingCellAddress, 46), TimingChange);
        WriteRom("unknown.bin", TestRom.BytesWithId("NOPE0001"));
        WriteRomRaiderFile("bad.bin", TestRom.Bytes(), "this isn't JSON");
        List<string> before = Snapshot(_testRom.Folder);

        RealRomReport report = await CheckAsync();

        Assert.Equal(2, report.Checked.Count);
        Assert.Equal(2, report.Failures.Count);
        Assert.Single(report.Skipped);
        // The ROMs, the change files and the definitions: none changed, added or removed.
        Assert.Equal(before, Snapshot(_testRom.Folder));
        // This run's own folder of saved files is gone. (Others may be left from runs that
        // were stopped part way, so it's this one that's looked for.)
        Assert.StartsWith(RealRomChecker.SaveFolderPrefix, Path.GetFileName(report.SaveFolder));
        Assert.False(Directory.Exists(report.SaveFolder));
    }

    [Fact]
    public void AByteChangedOutsideTheValueAndTheChecksums_IsFound()
    {
        byte[] original = new byte[32];
        byte[] ours = new byte[32];
        ours[4] = 1;    // in the value
        ours[20] = 2;   // in the checksums
        List<RealRomChecker.ByteRange> value = [new(4, 8)];
        List<RealRomChecker.ByteRange> checksums = [new(16, 28)];
        Assert.Null(RealRomChecker.WhatChangedThatShouldNot(original, ours, "Sample Timing", value, checksums));

        ours[8] = 3;    // just past the value's end
        ours[30] = 4;

        Assert.Equal(
            "saving the change in RomTrace changed 2 bytes outside the changed value in \"Sample Timing\" and the checksums. They are (offset: original, RomTrace): 0x8: 00, 03; 0x1E: 00, 04.",
            RealRomChecker.WhatChangedThatShouldNot(original, ours, "Sample Timing", value, checksums));
    }

    [Fact]
    public void AChangeToTheCellNextToTheChangedOne_IsFound()
    {
        // A table of one-byte cells at 4 to 10; the change is to the cell at 5.
        byte[] original = new byte[32];
        byte[] ours = new byte[32];
        ours[5] = 1;
        ours[6] = 2;    // the next cell, in the same table

        string? problem = RealRomChecker.WhatChangedThatShouldNot(original, ours, "Sample Timing", [new(5, 6)], []);

        Assert.Equal(
            "saving the change in RomTrace changed 1 byte outside the changed value in \"Sample Timing\" and the checksums. They are (offset: original, RomTrace): 0x6: 00, 02.",
            problem);
    }

    [Fact]
    public void SavedUnchanged_TheSameBytesPass_AndAnyDifferenceFails()
    {
        byte[] original = [1, 2, 3, 4];

        Assert.Null(RealRomChecker.HowSavedUnchangedDiffers(original, [1, 2, 3, 4]));
        Assert.Equal(
            "saved unchanged, RomTrace's file isn't the same as the original. They differ in 1 byte. They are (offset: original, RomTrace): 0x2: 03, 09.",
            RealRomChecker.HowSavedUnchangedDiffers(original, [1, 2, 9, 4]));
        Assert.Equal(
            "saved unchanged, RomTrace's file isn't the same as the original. The original file is 4 bytes long, and RomTrace's is 3.",
            RealRomChecker.HowSavedUnchangedDiffers(original, [1, 2, 3]));
    }

    [Fact]
    public void ManyDifferences_ShowOnlyTheFirstFew()
    {
        byte[] theirs = new byte[32];
        byte[] ours = Enumerable.Repeat((byte)1, 32).ToArray();

        string? problem = RealRomChecker.HowItDiffersFromRomRaider(theirs, ours, "Sample Timing", [new(0, 4)], []);

        Assert.Contains("They differ in 32 bytes. The first 8 (offset: RomRaider, RomTrace): 0x0: 00, 01; ", problem);
        Assert.Contains("0x7: 00, 01.", problem);
        Assert.DoesNotContain("0x8:", problem);
        Assert.Contains(" 4 inside \"Sample Timing\", 0 in the checksums, 28 anywhere else.", problem);
    }

    [Fact]
    public void TheCheckIsOff_UnlessBothFoldersAreGiven_AndThere()
    {
        string there = _romFolder;
        string notThere = Path.Combine(_testRom.Folder, "not-there");
        // A made-up repository the two folders aren't in, as the temporary folder can itself be
        // inside the real one.
        string repository = Path.Combine(_testRom.Folder, "repository");

        Assert.Null(RealRomFolders.WhyNotSwitchedOn(there, _testRom.DefinitionFolder, repository));

        string? neither = RealRomFolders.WhyNotSwitchedOn(null, null, repository);
        Assert.Contains("ROMTRACE_REAL_ROMS", neither);
        Assert.Contains("ROMTRACE_REAL_DEFS", neither);
        Assert.Equal(neither, RealRomFolders.WhyNotSwitchedOn(there, null, repository));
        Assert.Equal(neither, RealRomFolders.WhyNotSwitchedOn("", there, repository));
        Assert.Equal("ROMTRACE_REAL_ROMS names a folder that isn't there.", RealRomFolders.WhyNotSwitchedOn(notThere, there, repository));
        Assert.Equal("ROMTRACE_REAL_DEFS names a folder that isn't there.", RealRomFolders.WhyNotSwitchedOn(there, notThere, repository));
    }

    [Fact]
    public void TheCheckIsOff_WhenEitherFolderIsInsideTheRepository_AndSaysSoWithoutNamingIt()
    {
        string repository = Path.Combine(_testRom.Folder, "repository");
        string inside = Path.Combine(repository, "roms");
        Directory.CreateDirectory(inside);
        string outside = _testRom.DefinitionFolder;

        string? romsInside = RealRomFolders.WhyNotSwitchedOn(inside, outside, repository);
        Assert.Equal("ROMTRACE_REAL_ROMS names a folder inside the repository. Keep real ROMs outside it, so they can't be committed by accident.", romsInside);
        Assert.DoesNotContain(_testRom.Folder, romsInside, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("ROMTRACE_REAL_DEFS names a folder inside the repository.", RealRomFolders.WhyNotSwitchedOn(outside, inside, repository));
        // The repository itself counts as inside.
        Assert.StartsWith("ROMTRACE_REAL_ROMS names a folder inside the repository.", RealRomFolders.WhyNotSwitchedOn(repository, outside, repository));
    }

    [Fact]
    public void AFolderInsideTheRepository_IsFound_WhateverItsCapitals_ButNotOneBesideIt()
    {
        string repository = Path.Combine(_testRom.Folder, "Repository");
        string inside = Path.Combine(repository, "roms");

        Assert.True(RealRomFolders.IsInside(inside, repository));
        Assert.True(RealRomFolders.IsInside(inside.ToUpperInvariant(), repository));
        Assert.True(RealRomFolders.IsInside(inside + Path.DirectorySeparatorChar, repository + Path.DirectorySeparatorChar));
        Assert.True(RealRomFolders.IsInside(Path.Combine(repository, "roms", "..", "defs"), repository));
        // Beside it, with a name that starts the same.
        Assert.False(RealRomFolders.IsInside(repository + "Roms", repository));
        Assert.False(RealRomFolders.IsInside(_testRom.DefinitionFolder, repository));
        Assert.False(RealRomFolders.IsInside(inside, null));
    }

    [Fact]
    public void TheRealRepository_IsFound_AndAFolderInItIsRefused()
    {
        string? repository = RealRomFolders.RepositoryFolder();
        Assert.NotNull(repository);
        Assert.True(File.Exists(Path.Combine(repository, "RomTrace.slnx")));

        // Folders the repository has already, so nothing is made for this.
        string tests = Path.Combine(repository, "tests");
        Assert.StartsWith("ROMTRACE_REAL_ROMS names a folder inside the repository.", RealRomFolders.WhyNotSwitchedOn(tests, repository));
        // Paths only, never made: the drive it's on, and a folder beside it.
        Assert.False(RealRomFolders.IsInside(Path.GetPathRoot(repository)!, repository));
        Assert.False(RealRomFolders.IsInside(repository + "Roms", repository));
    }
}
