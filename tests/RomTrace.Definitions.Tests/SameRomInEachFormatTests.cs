using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using RomTrace.Definitions.EcuFlash;
using RomTrace.Definitions.Json;
using RomTrace.Definitions.RomRaider;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.Tests;

/// <summary>
/// One made-up ROM, described the same in RomTrace JSON, RomRaider XML and EcuFlash XML (the
/// folders under TestData\SameRom). Whichever format its definition comes from, the ROM must
/// open with the same tables and save the same bytes: a format read differently would write
/// wrong bytes into a ROM that gets flashed to a car. None of it comes from a real definition.
/// </summary>
public sealed class SameRomInEachFormatTests : IDisposable
{
    private static readonly string TestDataFolder = Path.Combine(AppContext.BaseDirectory, "TestData", "SameRom");

    // The folder of each format's files, under TestData\SameRom, and the format's name.
    public static readonly TheoryData<string, string> FormatsAndNames = new()
    {
        { "Json", "RomTrace JSON" },
        { "RomRaider", "RomRaider" },
        { "EcuFlash", "EcuFlash" },
    };

    public static readonly TheoryData<string> Formats = new() { "Json", "RomRaider", "EcuFlash" };

    private readonly string _folder = Directory.CreateTempSubdirectory("SameRomTests").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // Every format, in the order RomTrace prefers them, as the app reads them.
    private static RomDefinitionFinder Finder() =>
        new([new JsonDefinitionFormat(), new RomRaiderDefinitionFormat(), new EcuFlashDefinitionFormat()]);

    /// <summary>
    /// The made-up 1 KB ROM the definitions describe.
    /// </summary>
    private static byte[] RomBytes()
    {
        var bytes = new byte[1024];
        Encoding.ASCII.GetBytes("SAME0001").CopyTo(bytes, 0x10);

        // Base Timing Primary Cruise: loads 0.5, 1.0 and 1.5 (floats) across, 1000 and 2000
        // rpm (500 and 1000, x*2) down. Its cells, row by row, are 0 to 25 degrees (x*0.5-10).
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0x80), 0.5f);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0x84), 1.0f);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0x88), 1.5f);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0x90), 500);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0x92), 1000);
        byte[] timing = [20, 30, 40, 50, 60, 70];
        timing.CopyTo(bytes, 0x100);

        // Knock Correction Advance Max Cruise, 2 by 2: loads 0.5 and 1.5, 1000 and 2000 rpm.
        // Its cells are 1 to 4 degrees (x*0.25).
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xA0), 0.5f);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xA4), 1.5f);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xB0), 500);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xB2), 1000);
        byte[] knock = [4, 8, 12, 16];
        knock.CopyTo(bytes, 0x120);

        // Same Limit: little-endian int16 100 and 200, which are 10.0 and 20.0 kPa (x/10), on
        // steps 1 and 2.
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(0x200), 100);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(0x202), 200);
        bytes[0x210] = 1;
        bytes[0x211] = 2;

        // Same Value: big-endian uint16 150.
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0x220), 150);

        // Same Switch: on.
        bytes[0x241] = 1;

        return bytes;
    }

    /// <summary>
    /// Copies the format's folder of definitions into a folder of the same name in the test's
    /// folder, keeping its subfolders.
    /// </summary>
    private void CopyDefinitions(string formatFolder)
    {
        string from = Path.Combine(TestDataFolder, formatFolder);
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(_folder, formatFolder, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
    }

    /// <summary>
    /// The definition found for the made-up ROM, in a folder of only this format's files.
    /// </summary>
    private FoundDefinition FindIn(string formatFolder)
    {
        CopyDefinitions(formatFolder);
        return Finder().Find(Path.Combine(_folder, formatFolder), RomBytes());
    }

    private RomImage Open(string formatFolder)
    {
        FoundDefinition found = FindIn(formatFolder);
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, RomBytes().Length);
        Assert.Empty(resolved.LeftOut);
        return new ThirtyTwoBitRom("same.bin", RomBytes(), resolved.Tables, found.EcuKind, found.ChecksumModule);
    }

    [Theory]
    [MemberData(nameof(FormatsAndNames))]
    public void EachFormat_IsFound_AndEveryTableOpens(string formatFolder, string formatName)
    {
        FoundDefinition found = FindIn(formatFolder);
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, RomBytes().Length);

        Assert.Equal(formatName, found.Format);
        Assert.Equal(["SAME0001", "SAMEBASE"], found.Chain.Select(rom => rom.RomId!.XmlId));
        Assert.Equal(EcuKind.ThirtyTwoBit, found.EcuKind);
        Assert.Equal("samesum", found.ChecksumModule);
        Assert.Empty(resolved.LeftOut);
        Assert.Equal(
            ["Base Timing Primary Cruise", "Knock Correction Advance Max Cruise", "Same Limit", "Same Value", "Same Switch"],
            resolved.Tables.Select(table => table.Name));
    }

    [Fact]
    public void AllThreeFormats_GiveTheSameTables()
    {
        List<string> fromJson = DescribeTables("Json");
        List<string> fromRomRaider = DescribeTables("RomRaider");
        List<string> fromEcuFlash = DescribeTables("EcuFlash");

        Assert.Equal(fromJson, fromRomRaider);
        Assert.Equal(fromJson, fromEcuFlash);
    }

    [Fact]
    public void TheTables_AreWhatTheFilesSay()
    {
        // The tables are the same from each format (above), so checking one checks all three:
        // this makes sure they're the same because they're right, not because all are wrong.
        RomImage rom = Open("EcuFlash");

        TableDefinition timing = rom.FindTable("Base Timing Primary Cruise")!;
        Assert.Equal(TableKind.Table3D, timing.Kind);
        Assert.Equal((3, 2), (timing.SizeX, timing.SizeY));
        Assert.Equal(0x100, timing.Cells!.Address);
        Assert.Equal(-10, timing.Cells.Scaling.Min);
        Assert.Equal(50, timing.Cells.Scaling.Max);
        Assert.Equal([0, 5, 10, 15, 20, 25], ReadAll(rom, timing.Cells));
        Assert.Equal([0.5, 1.0, 1.5], ReadAll(rom, timing.XAxis!.Values!));
        Assert.Equal([1000, 2000], ReadAll(rom, timing.YAxis!.Values!));

        TableDefinition knock = rom.FindTable("Knock Correction Advance Max Cruise")!;
        Assert.Equal(TableKind.Table3D, knock.Kind);
        Assert.Equal((2, 2), (knock.SizeX, knock.SizeY));
        Assert.Equal([1, 2, 3, 4], ReadAll(rom, knock.Cells!));
        Assert.Equal([0.5, 1.5], ReadAll(rom, knock.XAxis!.Values!));
        Assert.Equal([1000, 2000], ReadAll(rom, knock.YAxis!.Values!));

        TableDefinition limit = rom.FindTable("Same Limit")!;
        Assert.Equal(TableKind.Table2D, limit.Kind);
        Assert.False(limit.Cells!.Storage.BigEndian);
        Assert.Equal([10, 20], ReadAll(rom, limit.Cells));
        Assert.Equal([1, 2], ReadAll(rom, limit.XAxis!.Values!));

        TableDefinition oneValue = rom.FindTable("Same Value")!;
        Assert.Equal(TableKind.Table2D, oneValue.Kind);
        Assert.Equal(1, oneValue.Cells!.Count);
        Assert.Null(oneValue.XAxis);
        Assert.Equal([150], ReadAll(rom, oneValue.Cells));

        TableDefinition switchTable = rom.FindTable("Same Switch")!;
        Assert.Equal(TableKind.Switch, switchTable.Kind);
        Assert.Equal((0x240, 2), (switchTable.SwitchAddress, switchTable.SwitchSize));
        Assert.Equal(
            ["on = 0001", "off = 0000"],
            switchTable.States.Select(state => $"{state.Name} = {Convert.ToHexString(state.Data)}"));
    }

    [Theory]
    // The expected bytes, worked out by hand: 12.5 degrees is (12.5+10)/0.5 = 45; 2.5 degrees
    // is 2.5/0.25 = 10; 99.9 kPa is 999 = 0x03E7, little endian; 300 is 0x012C, big endian.
    [InlineData("Base Timing Primary Cruise", 4, 12.5, 0x104, "2D")]
    [InlineData("Knock Correction Advance Max Cruise", 3, 2.5, 0x123, "0A")]
    [InlineData("Same Limit", 1, 99.9, 0x202, "E703")]
    [InlineData("Same Value", 0, 300, 0x220, "012C")]
    public void AOneCellChange_SavesTheSameBytes_FromEachFormat(string tableName, int cell, double value,
        int cellAddress, string cellBytes)
    {
        byte[] fromJson = SaveWithOneChange("Json", tableName, cell, value);
        byte[] fromRomRaider = SaveWithOneChange("RomRaider", tableName, cell, value);
        byte[] fromEcuFlash = SaveWithOneChange("EcuFlash", tableName, cell, value);

        Assert.Equal(fromJson, fromRomRaider);
        Assert.Equal(fromJson, fromEcuFlash);

        // And only the cell's own bytes changed, to the right value. There's no checksum table
        // in any of them: the EcuFlash definition leaves checksums to the flashing tool, so the
        // others match it.
        byte[] expected = RomBytes();
        Convert.FromHexString(cellBytes).CopyTo(expected, cellAddress);
        Assert.Equal(expected, fromJson);
    }

    [Fact]
    public void TheSameRomInAllThreeFormats_UsesTheJson_AndNamesTheOthers()
    {
        CopyDefinitions("EcuFlash");
        CopyDefinitions("RomRaider");
        CopyDefinitions("Json");

        FoundDefinition found = Finder().Find(_folder, RomBytes());

        Assert.Equal("RomTrace JSON", found.Format);
        Assert.Equal(Path.Combine("Json", "same-rom.json"), found.File);
        Assert.Equal(
            [Path.Combine("RomRaider", "same-rom.xml"), Path.Combine("EcuFlash", "SAME0001.xml")],
            found.AlsoMatching);
        Assert.Empty(found.Unreadable);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void TheBuiltInTotalTiming_IsFound_WithItsAxesMatchedByNameAndUnits(string formatFolder)
    {
        // No axis here says which logged value it is, as EcuFlash's never do, so the knock
        // table's axes can only be lined up with the timing table's by their names and units.
        RomImage rom = Open(formatFolder);

        List<CombinedTable> found = CombinedTableFinder.FindAll(rom, Recipes.BuiltIn, out List<UnavailableCombinedTable> unavailable);

        Assert.Empty(unavailable);
        CombinedTable totalTiming = Assert.Single(found);
        Assert.Equal("Total Timing Cruise", totalTiming.Name);
        Assert.Equal("Base Timing Primary Cruise", totalTiming.Base.Name);
        LinedUpPart knock = Assert.Single(totalTiming.Parts);
        Assert.Equal("Knock Correction Advance Max Cruise", knock.Table.Name);
        Assert.Same(totalTiming.Base.XAxis, knock.AcrossGoesBy);
        Assert.Same(totalTiming.Base.YAxis, knock.DownGoesBy);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Folding_GivesTheSameTables_AsTheChain(string formatFolder)
    {
        FoundDefinition found = FindIn(formatFolder);
        int fileLength = RomBytes().Length;

        ResolvedTables fromChain = TableResolver.Resolve(found.Chain, fileLength);
        FoldedDefinition folded = TableResolver.Fold(found.Chain);
        ResolvedTables fromFolded = TableResolver.Resolve([folded.Rom], fileLength);

        Assert.Empty(folded.LeftOut);
        Assert.Empty(fromFolded.LeftOut);
        Assert.Equal(DescribeAll(fromChain.Tables), DescribeAll(fromFolded.Tables));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void TheDefinitionSavedAsJson_ReadBack_OpensTheRomTheSame(string formatFolder)
    {
        FoundDefinition found = FindIn(formatFolder);
        ResolvedTables fromChain = TableResolver.Resolve(found.Chain, RomBytes().Length);
        var json = new JsonDefinitionFormat();
        string savedFolder = Path.Combine(_folder, "Saved");
        Directory.CreateDirectory(savedFolder);
        File.WriteAllText(Path.Combine(savedFolder, "SAME0001.json"), json.Write(TableResolver.Fold(found.Chain).Rom));

        FoundDefinition saved = Finder().Find(savedFolder, RomBytes());
        ResolvedTables fromSaved = TableResolver.Resolve(saved.Chain, RomBytes().Length);

        Assert.Equal("RomTrace JSON", saved.Format);
        DefinitionRom savedRom = Assert.Single(saved.Chain);
        Assert.Null(savedRom.Base);
        Assert.Equal(found.EcuKind, saved.EcuKind);
        Assert.Equal(found.ChecksumModule, saved.ChecksumModule);
        Assert.Equal(found.RomId with { MemModel = "SH7058", ChecksumModule = "samesum" }, saved.RomId);
        Assert.Empty(fromSaved.LeftOut);
        Assert.Equal(DescribeAll(fromChain.Tables), DescribeAll(fromSaved.Tables));
    }

    private static List<string> DescribeAll(IReadOnlyList<TableDefinition> tables)
    {
        var lines = new List<string>();
        foreach (TableDefinition table in tables)
        {
            lines.Add(Describe(table));
        }
        return lines;
    }

    // The ROM saved with one cell changed, opened with this format's definition.
    private byte[] SaveWithOneChange(string formatFolder, string tableName, int cell, double value)
    {
        RomImage rom = Open(formatFolder);
        TableDefinition table = rom.FindTable(tableName)!;

        EditResult result = ValueEditor.Set(rom, table.Cells!, [cell], value);
        Assert.Equal(1, result.Changed);

        string path = Path.Combine(_folder, formatFolder + ".bin");
        rom.SaveAs(path);
        return File.ReadAllBytes(path);
    }

    private static List<double> ReadAll(RomImage rom, StoredValues values)
    {
        var read = new List<double>();
        for (int i = 0; i < values.Count; i++)
        {
            read.Add(rom.ReadValue(values, i));
        }
        return read;
    }

    /// <summary>
    /// Each table of the made-up ROM, as this format's definition gives it, written out in
    /// full as one line of text, so two formats can be compared and a difference is easy to see.
    /// </summary>
    private List<string> DescribeTables(string formatFolder)
    {
        RomImage rom = Open(formatFolder);

        var lines = new List<string>();
        foreach (TableDefinition table in rom.Tables)
        {
            lines.Add(Describe(table));
        }
        return lines;
    }

    private static string Describe(TableDefinition table)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture,
            $"{table.Name}: {table.Kind} in \"{table.Category}\", \"{table.Description}\", logged as {table.LogParam ?? "-"}, {table.SizeX} by {table.SizeY}");
        text.Append("; cells ").Append(Describe(table.Cells));
        text.Append("; X axis ").Append(Describe(table.XAxis));
        text.Append("; Y axis ").Append(Describe(table.YAxis));
        text.Append(CultureInfo.InvariantCulture, $"; switch at {table.SwitchAddress:X}, {table.SwitchSize} bytes");
        foreach (SwitchState state in table.States)
        {
            text.Append(CultureInfo.InvariantCulture, $", {state.Name} = {Convert.ToHexString(state.Data)}");
        }
        return text.ToString();
    }

    private static string Describe(Axis? axis)
    {
        if (axis is null)
        {
            return "none";
        }
        string labels = axis.Labels is null ? "-" : string.Join(",", axis.Labels);
        return $"\"{axis.Name}\" logged as {axis.LogParam ?? "-"} in {axis.Units}, labels {labels}, values {Describe(axis.Values)}";
    }

    private static string Describe(StoredValues? values)
    {
        if (values is null)
        {
            return "none";
        }
        StorageType storage = values.Storage;
        Scaling scaling = values.Scaling;
        return string.Create(CultureInfo.InvariantCulture,
            $"at {values.Address:X}, {values.Count} of {storage.Name} {(storage.BigEndian ? "big" : "little")} endian, "
            + $"in {scaling.Units} = {scaling.Expression}, back {scaling.ToByte ?? "-"}, shown {scaling.Format}, "
            + $"steps {scaling.FineIncrement:R} and {scaling.CoarseIncrement:R}, from {scaling.Min?.ToString("R", CultureInfo.InvariantCulture) ?? "-"} "
            + $"to {scaling.Max?.ToString("R", CultureInfo.InvariantCulture) ?? "-"}");
    }
}
