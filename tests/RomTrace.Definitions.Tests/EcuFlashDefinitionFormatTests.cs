using System.Text;
using RomTrace.Definitions.EcuFlash;
using RomTrace.Definitions.RomRaider;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.Tests;

/// <summary>
/// Reading EcuFlash's XML definition files, with made-up ROMs in a temporary folder. None of
/// the IDs, addresses, names or formulas here come from a real definition.
/// </summary>
public sealed class EcuFlashDefinitionFormatTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("EcuFlashDefinitionTests").FullName;
    private readonly EcuFlashDefinitionFormat _ecuFlash = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string WriteFile(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    // For a test where the ROM includes no base.
    private static string? NoOtherFile(string baseId) => null;

    // A made-up base, with one of each kind of table, and the scalings they name.
    private const string MadeUpBase = """
        <?xml version="1.0" encoding="UTF-8"?>
        <rom>
          <romid>
            <xmlid>MADEBASE</xmlid>
            <memmodel>SH7058</memmodel>
            <checksummodule>madesum</checksummodule>
          </romid>
          <scaling name="MadeDegrees" units="degrees" toexpr="x*0.5-10" frexpr="(x+10)/0.5" format="%.1f" min="-10" max="50" inc="0.5" storagetype="uint8" endian="big" />
          <scaling name="MadeSpeed" units="rpm" toexpr="x*2" frexpr="x/2" format="%d" inc="50" storagetype="uint16" endian="big" />
          <scaling name="MadeLoad" units="g/rev" toexpr="x" frexpr="x" format="%.2f" storagetype="float" endian="big" />
          <scaling name="MadeRatio" units="ratio" toexpr="x/100" frexpr="x*100" format="%.2f" inc="0.01" storagetype="uint16" endian="little" />
          <scaling name="MadeOnOff" storagetype="bloblist">
            <data name="on" value="41F00000" />
            <data name="off" value="00000000" />
          </scaling>
          <table name="Made Grid" category="Made Category" type="3D" scaling="MadeDegrees">
            <description>A made-up grid.</description>
            <table name="Made Load" type="X Axis" elements="3" scaling="MadeLoad" />
            <table name="Made Speed" type="Y Axis" elements="2" scaling="MadeSpeed" />
          </table>
          <table name="Made Row" category="Made Category" type="2D" scaling="MadeRatio">
            <table name="Made Gear" type="Static Y Axis" elements="2">
              <data>1st</data>
              <data>2nd</data>
            </table>
          </table>
          <table name="Made Value" category="Made Category" type="1D" scaling="MadeRatio" />
          <table name="Made Switch" category="Made Switches" type="1D" scaling="MadeOnOff" />
          <table name="Checksum Fix" category="Made Checksums" type="1D" scaling="MadeOnOff" />
        </rom>
        """;

    // A made-up ROM that includes the base and says where its tables are.
    private const string MadeUpRom = """
        <?xml version="1.0" encoding="UTF-8"?>
        <rom>
          <romid>
            <xmlid>MADE0001</xmlid>
            <internalidaddress>10</internalidaddress>
            <internalidstring>MADE0001</internalidstring>
            <ecuid>0011223344</ecuid>
            <year>2001</year>
            <market>Nowhere</market>
            <make>Made</make>
            <model>Up</model>
            <submodel>Test</submodel>
            <transmission>5MT</transmission>
            <memmodel>SH7058</memmodel>
            <flashmethod>madeflash</flashmethod>
            <filesize>1kb</filesize>
          </romid>
          <include>MADEBASE</include>
          <!-- SCALINGS -->
          <table name="Made Grid" address="100">
            <table name="X" address="80" />
            <table name="Y" address="90" />
          </table>
          <table name="Made Row" storageaddress="200" />
          <table name="Made Value" address="210" />
          <table name="Made Switch" address="240" />
          <table name="Checksum Fix" address="300" />
        </rom>
        """;

    // The made-up ROM and its base, each in a file of its own, as EcuFlash keeps them. The ROM
    // gets these scalings of its own, if any.
    private (string RomFile, string BaseFile) WriteMadeUpRom(string romScalings = "")
    {
        string romFile = WriteFile("MADE0001.xml", MadeUpRom.Replace("<!-- SCALINGS -->", romScalings));
        string baseFile = WriteFile(Path.Combine("Bases", "MADEBASE.xml"), MadeUpBase);
        return (romFile, baseFile);
    }

    // The made-up ROM's chain, its base found in the base's file.
    private IReadOnlyList<DefinitionRom> LoadMadeUpRom(string romScalings = "")
    {
        (string romFile, string baseFile) = WriteMadeUpRom(romScalings);
        return _ecuFlash.LoadChain(romFile, "MADE0001", baseId => baseId == "MADEBASE" ? baseFile : null);
    }

    // A ROM, with these tables, that includes a base, with these tables.
    private IReadOnlyList<DefinitionRom> LoadRomAndBase(string romTables, string baseTables)
    {
        string romFile = WriteFile("rom.xml", $"""
            <rom>
              <romid><xmlid>MADE0001</xmlid></romid>
              <include>MADEBASE</include>
              {romTables}
            </rom>
            """);
        string baseFile = WriteFile("base.xml", $"""
            <rom>
              <romid><xmlid>MADEBASE</xmlid></romid>
              <scaling name="MadeByte" units="u" toexpr="x" frexpr="x" format="%d" storagetype="uint8" />
              {baseTables}
            </rom>
            """);
        return _ecuFlash.LoadChain(romFile, "MADE0001", baseId => baseId == "MADEBASE" ? baseFile : null);
    }

    // A made-up 1 KB ROM with its ID at the address.
    private static byte[] ImageWithId(string id, int address)
    {
        var image = new byte[1024];
        Encoding.ASCII.GetBytes(id).CopyTo(image, address);
        return image;
    }

    [Theory]
    [InlineData("rom.xml", "<rom><romid><xmlid>MADE0001</xmlid></romid></rom>", true)]
    [InlineData("doctype.xml", "<?xml version=\"1.0\"?>\n<!DOCTYPE rom SYSTEM \"made.dtd\">\n<rom></rom>", true)]
    [InlineData("based.xml", """<rom base="MADEBASE"><romid><xmlid>MADE0001</xmlid></romid></rom>""", false)]
    [InlineData("emptybase.xml", """<rom base=""><romid><xmlid>MADE0001</xmlid></romid></rom>""", false)]
    [InlineData("roms.xml", "<roms><rom><romid><xmlid>MADE0001</xmlid></romid></rom></roms>", false)]
    [InlineData("logger.xml", "<logger version=\"1\"><protocols /></logger>", false)]
    [InlineData("rom.json", "<rom></rom>", false)]
    public void IsThisFormat_GoesByTheEnding_AndTheFirstElement(string name, string text, bool isEcuFlash)
    {
        string file = WriteFile(name, text);

        Assert.Equal(isEcuFlash, _ecuFlash.IsThisFormat(file));
    }

    [Theory]
    [InlineData("<rom><romid><xmlid>MADE0001</xmlid></romid></rom>")]
    [InlineData("""<rom base="MADEBASE"><romid><xmlid>MADE0001</xmlid></romid></rom>""")]
    [InlineData("<roms><rom><romid><xmlid>MADE0001</xmlid></romid></rom></roms>")]
    public void IsThisFormat_ThisAndTheOtherXmlFormat_NeverBothSayYes(string text)
    {
        string file = WriteFile("defs.xml", text);

        Assert.NotEqual(_ecuFlash.IsThisFormat(file), new RomRaiderDefinitionFormat().IsThisFormat(file));
    }

    [Fact]
    public void IsThisFormat_AnXmlFileThatIsntXml_IsTaken_SoItsNamedAsUnreadable()
    {
        string file = WriteFile("broken.xml", "this isn't xml at all");

        Assert.True(_ecuFlash.IsThisFormat(file));
        FileRoms roms = _ecuFlash.ReadRomIds(file);
        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
    }

    [Fact]
    public void ReadRomIds_GivesTheRomsId()
    {
        (string romFile, _) = WriteMadeUpRom();

        FileRoms roms = _ecuFlash.ReadRomIds(romFile);

        Assert.Null(roms.Problem);
        DefinitionRomId romId = Assert.Single(roms.RomIds);
        Assert.Equal("MADE0001", romId.XmlId);
        Assert.Equal("10", romId.InternalIdAddress);
        Assert.Equal("MADE0001", romId.InternalIdString);
        Assert.Equal("2001", romId.Year);
        Assert.Equal("Nowhere", romId.Market);
        Assert.Equal("Made", romId.Make);
        Assert.Equal("Up", romId.Model);
        Assert.Equal("Test", romId.SubModel);
        Assert.Equal("5MT", romId.Transmission);
        Assert.Equal("SH7058", romId.MemModel);
        Assert.Equal("1kb", romId.FileSize);
    }

    [Fact]
    public void ReadRomIds_ABasesId_IsGiven_WithItsChecksumModule()
    {
        (_, string baseFile) = WriteMadeUpRom();

        DefinitionRomId romId = Assert.Single(_ecuFlash.ReadRomIds(baseFile).RomIds);

        Assert.Equal("MADEBASE", romId.XmlId);
        Assert.Null(romId.InternalIdString);
        Assert.Equal("madesum", romId.ChecksumModule);
    }

    [Fact]
    public void ReadRomIds_ReadsOnlyTheStartOfTheFile()
    {
        // What comes after <romid> isn't read, so a folder of a thousand files is quick. Here
        // it isn't even XML.
        string file = WriteFile("start.xml", "<rom><romid><xmlid>MADE0001</xmlid></romid><table name=\"Made\" <<< not xml");

        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.Null(roms.Problem);
        Assert.Equal("MADE0001", Assert.Single(roms.RomIds).XmlId);
    }

    [Fact]
    public void ReadRomIds_AnEmptyRomId_StopsThereToo()
    {
        string file = WriteFile("empty.xml", "<rom><romid/><table name=\"Made\" <<< not xml");

        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.Null(roms.Problem);
        Assert.Null(Assert.Single(roms.RomIds).XmlId);
    }

    [Fact]
    public void ReadRomIds_AFileWithNoRomId_HasAProblem()
    {
        string file = WriteFile("noid.xml", "<rom><table name=\"Made\" /></rom>");

        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.Equal("it has no <romid>, so it can't be matched to a ROM.", roms.Problem);
    }

    [Fact]
    public void ReadRomIds_ARomIdDeeperDown_IsntTheRomsId()
    {
        string file = WriteFile("deeper.xml", "<rom><table><romid><xmlid>MADE0001</xmlid></romid></table></rom>");

        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
    }

    [Theory]
    [InlineData("<roms><rom><romid><xmlid>MADE0001</xmlid></romid></rom></roms>")]
    [InlineData("""<rom base="MADEBASE"><romid><xmlid>MADE0001</xmlid></romid></rom>""")]
    public void ReadRomIds_TheOtherXmlFormatsFile_HasNoIds(string text)
    {
        string file = WriteFile("other.xml", text);

        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.Equal("it isn't an EcuFlash definition file.", roms.Problem);
    }

    [Fact]
    public void ReadRomIds_ABrokenFile_HasAProblem_WithTheLine_AndNoRoms()
    {
        string file = WriteFile("broken.xml", "<rom>\n<romid>\n<xmlid>\n</romid>");

        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.Contains("Line 4", roms.Problem);
    }

    [Fact]
    public void ReadRomIds_AFileThatIsntThere_SaysSo_WithoutItsFolder()
    {
        FileRoms roms = _ecuFlash.ReadRomIds(Path.Combine(_folder, "gone.xml"));

        Assert.Empty(roms.RomIds);
        Assert.Equal("it isn't there any more.", roms.Problem);
    }

    [Fact]
    public void ReadRomIds_AnEncodingDotNetDoesntHave_HasAProblem_RatherThanThrowing()
    {
        string file = WriteFile("encoding.xml", "<?xml version=\"1.0\" encoding=\"windows-1252\"?>\n<rom></rom>");

        Assert.True(_ecuFlash.IsThisFormat(file));
        FileRoms roms = _ecuFlash.ReadRomIds(file);
        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
    }

    [Fact]
    public void ALockedFile_IsNamedAsUnreadable_NeverThrownRaw()
    {
        string file = WriteFile("locked.xml", MadeUpRom);
        using var writer = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.True(_ecuFlash.IsThisFormat(file));
        FileRoms roms = _ecuFlash.ReadRomIds(file);
        Assert.Empty(roms.RomIds);
        Assert.Equal("it's in use by another program or can't be opened.", roms.Problem);
        var ex = Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.Equal("Couldn't read locked.xml: it's in use by another program or can't be opened.", ex.Message);
    }

    [Fact]
    public void ADirectoryCalledSomethingXml_HasAProblem_RatherThanThrowing()
    {
        string folderAsFile = Path.Combine(_folder, "folder.xml");
        Directory.CreateDirectory(folderAsFile);

        FileRoms roms = _ecuFlash.ReadRomIds(folderAsFile);

        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<!-- only a comment -->")]
    public void AnEmptyFile_HasNoRoms_AndDoesntThrow(string text)
    {
        string file = WriteFile("empty.xml", text);

        _ecuFlash.IsThisFormat(file);
        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
        Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(file, "MADE0001", NoOtherFile));
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    public void AFileWithAByteOrderMark_IsRead(string encodingName)
    {
        string text = $"<?xml version=\"1.0\" encoding=\"{encodingName}\"?><rom><romid><xmlid>MADE0001</xmlid></romid></rom>";
        Encoding encoding = encodingName == "utf-8" ? new UTF8Encoding(true) : new UnicodeEncoding(false, true);
        string path = Path.Combine(_folder, "bom.xml");
        File.WriteAllText(path, text, encoding);

        Assert.True(_ecuFlash.IsThisFormat(path));
        FileRoms roms = _ecuFlash.ReadRomIds(path);

        Assert.Null(roms.Problem);
        Assert.Equal("MADE0001", Assert.Single(roms.RomIds).XmlId);
        Assert.Single(_ecuFlash.LoadChain(path, "MADE0001", NoOtherFile));
    }

    [Fact]
    public void ADoctype_IsntFollowed()
    {
        // The DOCTYPE names a file that would define the entity; it must never be fetched, and
        // a file using an entity it would have defined can't be read.
        string secret = WriteFile("secret.txt", "MADESECRET");
        string file = WriteFile("doctype.xml", $"""
            <?xml version="1.0"?>
            <!DOCTYPE rom [ <!ENTITY made SYSTEM "{secret}"> ]>
            <rom><romid><xmlid>&made;</xmlid></romid></rom>
            """);

        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.DoesNotContain(roms.RomIds, id => id.XmlId?.Contains("MADESECRET") == true);
        Assert.ThrowsAny<Exception>(() => _ecuFlash.LoadChain(file, "MADESECRET", NoOtherFile));
    }

    [Fact]
    public void AnEntityBomb_IsNotExpanded_AndReturnsQuickly()
    {
        string file = WriteFile("bomb.xml", """
            <?xml version="1.0"?>
            <!DOCTYPE rom [
              <!ENTITY a "aaaaaaaaaa">
              <!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">
              <!ENTITY c "&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;">
            ]>
            <rom><romid><xmlid>&c;</xmlid></romid></rom>
            """);

        var timer = System.Diagnostics.Stopwatch.StartNew();
        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(roms.RomIds, id => id.XmlId?.StartsWith("aaaa") == true);
    }

    // A ROM file with this many tables one inside another, inside <romid> or after it. <rom> is
    // level 0, so the deepest table is that many levels down, or one more inside <romid>.
    private string FileWithNestedTables(int tables, bool insideRomId)
    {
        var nested = new StringBuilder();
        for (int i = 0; i < tables; i++)
        {
            nested.Append("<table>");
        }
        for (int i = 0; i < tables; i++)
        {
            nested.Append("</table>");
        }

        string text = insideRomId
            ? $"<rom><romid><xmlid>MADE0001</xmlid>{nested}</romid></rom>"
            : $"<rom><romid><xmlid>MADE0001</xmlid></romid>{nested}</rom>";
        return WriteFile("deep.xml", text);
    }

    [Theory]
    [InlineData(33)]
    [InlineData(100_000)]
    public void AFileNestedTooDeep_CantBeLoaded(int tables)
    {
        // 33 tables put the deepest one 33 levels down, just past the limit. Its ID can still
        // be read, as that's before the deep part.
        string file = FileWithNestedTables(tables, insideRomId: false);

        Assert.Equal("MADE0001", Assert.Single(_ecuFlash.ReadRomIds(file).RomIds).XmlId);
        var ex = Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith("Couldn't read deep.xml: it's nested more than 32 levels deep", ex.Message);
    }

    [Theory]
    [InlineData(32)]
    [InlineData(100_000)]
    public void ARomIdNestedTooDeep_HasAProblem_RatherThanRunningOutOfStack(int tables)
    {
        // <romid> is level 1, so 32 tables in it put the deepest one 33 levels down.
        string file = FileWithNestedTables(tables, insideRomId: true);

        FileRoms roms = _ecuFlash.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.Contains("nested more than 32 levels deep", roms.Problem);
    }

    [Fact]
    public void AFileNestedAsDeepAsTheLimit_IsRead()
    {
        // 32 tables put the deepest one 32 levels down, right at the limit.
        string file = FileWithNestedTables(32, insideRomId: false);

        Assert.Null(_ecuFlash.ReadRomIds(file).Problem);
        Assert.Single(_ecuFlash.LoadChain(file, "MADE0001", NoOtherFile));
    }

    [Fact]
    public void AFileOverTheSizeLimit_HasAProblem_SayingItsTooBig()
    {
        var oneMegabyte = new EcuFlashDefinitionFormat(largestFileBytes: 1024 * 1024);
        string small = WriteFile("small.xml", MadeUpRom);
        string big = WriteFile("big.xml", MadeUpRom.Replace("<!-- SCALINGS -->", new string(' ', 1024 * 1024)));

        Assert.Null(oneMegabyte.ReadRomIds(small).Problem);
        FileRoms roms = oneMegabyte.ReadRomIds(big);
        Assert.Empty(roms.RomIds);
        Assert.Equal("it's over 1 MB, too big for a definition file.", roms.Problem);
        var ex = Assert.Throws<RomDefinitionException>(() => oneMegabyte.LoadChain(big, "MADE0001", NoOtherFile));
        Assert.Equal("Couldn't read big.xml: it's over 1 MB, too big for a definition file.", ex.Message);
    }

    [Fact]
    public void LoadChain_ReadsTheRom_ThenTheBaseItIncludes()
    {
        IReadOnlyList<DefinitionRom> chain = LoadMadeUpRom();

        Assert.Equal(["MADE0001", "MADEBASE"], chain.Select(rom => rom.RomId!.XmlId));
        Assert.Equal("MADEBASE", chain[0].Base);
        Assert.Null(chain[1].Base);
        Assert.Equal("madesum", chain[1].RomId!.ChecksumModule);
    }

    [Fact]
    public void LoadChain_AnAxisTheRomPlaces_HasNoName_SoTheBasesNameIsKept()
    {
        IReadOnlyList<DefinitionRom> chain = LoadMadeUpRom();

        DefinitionTable grid = chain[0].Tables.Single(table => table.Name == "Made Grid");
        Assert.Null(grid.Type);
        Assert.Equal("100", grid.StorageAddress);
        DefinitionTable x = grid.Tables![0];
        Assert.Equal("X Axis", x.Type);
        Assert.Null(x.Name);
        Assert.Equal("80", x.StorageAddress);
        DefinitionTable y = grid.Tables[1];
        Assert.Equal("Y Axis", y.Type);
        Assert.Null(y.Name);
    }

    [Fact]
    public void TheTables_ResolveFromTheRomAndItsBase()
    {
        ResolvedTables resolved = TableResolver.Resolve(LoadMadeUpRom(), 1024);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(["Made Grid", "Made Row", "Made Value", "Made Switch"], resolved.Tables.Select(table => table.Name));

        TableDefinition grid = resolved.Tables[0];
        Assert.Equal(TableKind.Table3D, grid.Kind);
        Assert.Equal("Made Category", grid.Category);
        Assert.Equal("A made-up grid.", grid.Description);
        Assert.Equal(3, grid.SizeX);
        Assert.Equal(2, grid.SizeY);
        Assert.Equal(0x100, grid.Cells!.Address);
        Assert.Equal("uint8", grid.Cells.Storage.Name);
        Scaling cells = grid.Cells.Scaling;
        Assert.Equal("degrees", cells.Units);
        Assert.Equal("x*0.5-10", cells.Expression);
        Assert.Equal("(x+10)/0.5", cells.ToByte);
        Assert.Equal("0.0", cells.Format);
        Assert.Equal(0.5, cells.FineIncrement);
        Assert.Equal(5, cells.CoarseIncrement);
        Assert.Equal(-10, cells.Min);
        Assert.Equal(50, cells.Max);

        Assert.Equal("Made Load", grid.XAxis!.Name);
        Assert.Equal(0x80, grid.XAxis.Values!.Address);
        Assert.Equal("float", grid.XAxis.Values.Storage.Name);
        Assert.Equal("0.00", grid.XAxis.Values.Scaling.Format);
        Assert.Equal("Made Speed", grid.YAxis!.Name);
        Assert.Equal(0x90, grid.YAxis.Values!.Address);
        Assert.Equal("uint16", grid.YAxis.Values.Storage.Name);
        Assert.Equal("rpm", grid.YAxis.Units);
        Assert.Equal("0", grid.YAxis.Values.Scaling.Format);

        TableDefinition row = resolved.Tables[1];
        Assert.Equal(TableKind.Table2D, row.Kind);
        Assert.Equal(2, row.SizeX);
        Assert.Equal(0x200, row.Cells!.Address);
        Assert.False(row.Cells.Storage.BigEndian);
        Assert.Equal(["1st", "2nd"], row.XAxis!.Labels!);

        TableDefinition value = resolved.Tables[2];
        Assert.Equal(TableKind.Table2D, value.Kind);
        Assert.Equal(1, value.SizeX);
        Assert.Null(value.XAxis);
        Assert.Equal(0x210, value.Cells!.Address);

        TableDefinition switchTable = resolved.Tables[3];
        Assert.Equal(TableKind.Switch, switchTable.Kind);
        Assert.Equal(0x240, switchTable.SwitchAddress);
        Assert.Equal(4, switchTable.SwitchSize);
        Assert.Equal(["on", "off"], switchTable.States!.Select(state => state.Name));
        Assert.Equal([0x41, 0xF0, 0x00, 0x00], switchTable.States![0].Data);
    }

    [Fact]
    public void TheChecksumTable_IsLeftOut_AndTheStatusSaysTheChecksumsAreLeftToTheFlashingTool()
    {
        // EcuFlash finds the checksum table itself, so the definition doesn't say how big it is,
        // and a table of unknown size must never be rewritten.
        WriteMadeUpRom();
        byte[] image = ImageWithId("MADE0001", 0x10);
        FoundDefinition found = new RomDefinitionFinder([_ecuFlash]).Find(_folder, image);
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, image.Length);

        Assert.DoesNotContain(found.Chain.SelectMany(rom => rom.Tables), table => table.Name == "Checksum Fix");
        Assert.DoesNotContain(resolved.Tables, table => table.IsChecksum);
        Assert.Empty(resolved.LeftOut);

        var rom = new ThirtyTwoBitRom("made.bin", image, resolved.Tables, found.EcuKind, found.ChecksumModule);
        Assert.Equal(EcuKind.ThirtyTwoBit, rom.EcuKind);
        ChecksumReport checksums = rom.CheckChecksums();
        Assert.Equal(ChecksumStatus.NoTable, checksums.Status);
        Assert.Contains("leaves its checksums to the flashing tool (checksum module \"madesum\")", checksums.Text);
    }

    [Fact]
    public void AValueAboveTheMax_IsKeptAtTheMax_AndCountedAsClamped()
    {
        ResolvedTables resolved = TableResolver.Resolve(LoadMadeUpRom(), 1024);
        TableDefinition grid = resolved.Tables.Single(table => table.Name == "Made Grid");
        var rom = new ThirtyTwoBitRom("made.bin", ImageWithId("MADE0001", 0x10), resolved.Tables, EcuKind.ThirtyTwoBit);

        EditResult result = ValueEditor.Set(rom, grid.Cells!, [0], 60);

        Assert.Equal(1, result.Clamped);
        Assert.Equal(50, rom.ReadValue(grid.Cells!, 0));
    }

    [Fact]
    public void ARomsOwnScaling_WinsOverTheBasesOfTheSameName_EvenForTheBasesTable()
    {
        IReadOnlyList<DefinitionRom> chain = LoadMadeUpRom(
            """<scaling name="MadeDegrees" units="own degrees" toexpr="x" frexpr="x" format="%.0f" storagetype="uint8" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Scaling cells = resolved.Tables.Single(table => table.Name == "Made Grid").Cells!.Scaling;
        Assert.Equal("own degrees", cells.Units);
        Assert.Equal("0", cells.Format);
        Assert.Null(cells.Max);
    }

    [Fact]
    public void AScaling_IsFoundInTheIncludesInclude_AndTheNearerOneWins()
    {
        string romFile = WriteFile("rom.xml", """
            <rom><romid><xmlid>MADE0001</xmlid></romid><include>MADEMID</include>
              <table name="Made Value" address="10" />
              <table name="Made Other" address="20" />
            </rom>
            """);
        string midFile = WriteFile("mid.xml", """
            <rom><romid><xmlid>MADEMID</xmlid></romid><include>MADEBASE</include>
              <scaling name="MadeShared" units="mid" toexpr="x" frexpr="x" storagetype="uint8" />
            </rom>
            """);
        string baseFile = WriteFile("base.xml", """
            <rom><romid><xmlid>MADEBASE</xmlid></romid>
              <scaling name="MadeShared" units="base" toexpr="x" frexpr="x" storagetype="uint8" />
              <scaling name="MadeOnlyHere" units="only base" toexpr="x" frexpr="x" storagetype="uint8" />
              <table name="Made Value" type="1D" scaling="MadeShared" />
              <table name="Made Other" type="1D" scaling="MadeOnlyHere" />
            </rom>
            """);
        string? FileWithRom(string baseId) => baseId == "MADEMID" ? midFile : baseId == "MADEBASE" ? baseFile : null;

        IReadOnlyList<DefinitionRom> chain = _ecuFlash.LoadChain(romFile, "MADE0001", FileWithRom);
        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Equal(["MADE0001", "MADEMID", "MADEBASE"], chain.Select(rom => rom.RomId!.XmlId));
        Assert.Equal("mid", resolved.Tables.Single(table => table.Name == "Made Value").Cells!.Scaling.Units);
        Assert.Equal("only base", resolved.Tables.Single(table => table.Name == "Made Other").Cells!.Scaling.Units);
    }

    [Fact]
    public void AScalingDefinedTwiceDifferently_LeavesTheTablesUsingItOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Twice" address="10" /><table name="Made Once" address="20" />""",
            baseTables: """
                <scaling name="MadeTwice" units="first" toexpr="x" frexpr="x" storagetype="uint8" />
                <scaling name="MadeTwice" units="second" toexpr="x" frexpr="x" storagetype="uint8" />
                <table name="Made Twice" type="1D" scaling="MadeTwice" />
                <table name="Made Once" type="1D" scaling="MadeByte" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Equal("Made Once", Assert.Single(resolved.Tables).Name);
        Assert.Equal(
            "Made Twice: its scaling \"MadeTwice\" is in base.xml twice, saying different things, so which is meant can't be told.",
            Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void AScalingDefinedTwiceTheSame_IsUsed()
    {
        // The same attributes in another order, and the same states, say the same thing.
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Switch" address="10" />""",
            baseTables: """
                <scaling name="MadeOnOff" storagetype="bloblist" units="state"><data name="on" value="01" /><data name="off" value="00" /></scaling>
                <scaling units="state" name="MadeOnOff" storagetype="bloblist"><data name="on" value="01" /><data name="off" value="00" /></scaling>
                <table name="Made Switch" type="1D" scaling="MadeOnOff" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(TableKind.Switch, Assert.Single(resolved.Tables).Kind);
    }

    [Fact]
    public void AScalingThatIsntThere_LeavesTheTableOut_SayingWhereItIs()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Lost" address="10" />""",
            baseTables: """<table name="Made Lost" type="1D" scaling="MadeNowhere" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal(
            "Made Lost: line 4 of base.xml: its scaling \"MadeNowhere\" isn't in this file or the ones it includes.",
            Assert.Single(resolved.LeftOut));
    }

    // A made-up grid whose base table has this attribute, resolved.
    private ResolvedTables ResolveGridWith(string attribute)
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Grid" address="10"><table name="X" address="80" /><table name="Y" address="90" /></table>""",
            baseTables: $"""
                <table name="Made Grid" type="3D" scaling="MadeByte" {attribute}>
                  <table name="Made Across" type="X Axis" elements="2" scaling="MadeByte" />
                  <table name="Made Down" type="Y Axis" elements="2" scaling="MadeByte" />
                </table>
                """);
        return TableResolver.Resolve(chain, 1024);
    }

    [Theory]
    [InlineData("swapxy=\"true\"")]
    [InlineData("flipx=\"1\"")]
    [InlineData("flipy=\"yes\"")]
    public void ALayoutRomTraceCantShow_LeavesTheTableOut(string attribute)
    {
        ResolvedTables resolved = ResolveGridWith(attribute);

        Assert.Empty(resolved.Tables);
        Assert.Equal($"Made Grid: it has {attribute}, which RomTrace can't show yet.", Assert.Single(resolved.LeftOut));
    }

    [Theory]
    [InlineData("swapxy=\"false\"")]
    [InlineData("flipx=\" FALSE \"")]
    [InlineData("level=\"2\" userlevel=\"3\"")]
    public void ALayoutSetToFalse_OrAnAttributeThatChangesNoBytes_IsFine(string attribute)
    {
        ResolvedTables resolved = ResolveGridWith(attribute);

        Assert.Empty(resolved.LeftOut);
        Assert.Single(resolved.Tables);
    }

    [Theory]
    [InlineData("storagetype=\"uint16\"", "storagetype")]
    [InlineData("endian=\"little\"", "endian")]
    [InlineData("sizex=\"4\"", "sizex")]
    [InlineData("sizey=\"4\"", "sizey")]
    [InlineData("offset=\"2\"", "offset")]
    [InlineData("ramoffset=\"0\"", "ramoffset")]
    public void AnAttributeThatWouldChangeHowTheBytesAreRead_LeavesTheTableOut(string attribute, string name)
    {
        ResolvedTables resolved = ResolveGridWith(attribute);

        Assert.Empty(resolved.Tables);
        Assert.Equal($"Made Grid: it has {name}, which RomTrace doesn't read on a table yet.", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void AnAttributeThatWouldChangeHowTheBytesAreRead_OnAnAxis_LeavesTheTableOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Row" address="10"><table name="Y" address="80" offset="1" /></table>""",
            baseTables: """
                <table name="Made Row" type="2D" scaling="MadeByte">
                  <table name="Made Along" type="Y Axis" elements="2" scaling="MadeByte" />
                </table>
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.EndsWith("it has offset, which RomTrace doesn't read on a table yet.", Assert.Single(resolved.LeftOut));
    }

    [Theory]
    [InlineData("1D")]
    [InlineData("2D")]
    [InlineData("3D")]
    public void ATableThatNamesNoScaling_IsLeftOut(string type)
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Bare" address="10" />""",
            baseTables: $"""<table name="Made Bare" type="{type}" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal("Made Bare: line 4 of base.xml: it names no scaling, so how its numbers are stored isn't known.", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void AnAxisThatNamesNoScaling_LeavesItsTableOut_ButAStaticAxisNeedsNone()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Bare Axis" address="10"><table name="Y" address="80" /></table>
                <table name="Made Labels" address="20" />
                """,
            baseTables: """
                <table name="Made Bare Axis" type="2D" scaling="MadeByte">
                  <table name="Made Along" type="Y Axis" elements="2" />
                </table>
                <table name="Made Labels" type="2D" scaling="MadeByte">
                  <table name="Made Gear" type="Static Y Axis" elements="2"><data>1st</data><data>2nd</data></table>
                </table>
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Equal("Made Labels", Assert.Single(resolved.Tables).Name);
        Assert.EndsWith("line 5 of base.xml: it names no scaling, so how its numbers are stored isn't known.", Assert.Single(resolved.LeftOut));
    }

    [Theory]
    [InlineData("""<scaling name="MadeLoose" units="u" toexpr="x" frexpr="x" />""",
        "line 4 of base.xml: its scaling \"MadeLoose\" doesn't say how its numbers are stored.")]
    [InlineData("""<scaling name="MadeLoose" units="u" toexpr="x" frexpr="x" storagetype=" " endian="big" />""",
        "line 4 of base.xml: its scaling \"MadeLoose\" doesn't say how its numbers are stored.")]
    [InlineData("""<scaling name="MadeLoose" units="u" toexpr="x" frexpr="x" storagetype="uint16" />""",
        "line 4 of base.xml: its scaling \"MadeLoose\" is uint16 but doesn't say which byte comes first (endian).")]
    [InlineData("""<scaling name="MadeLoose" units="u" toexpr="x" frexpr="x" storagetype="int32" endian="" />""",
        "line 4 of base.xml: its scaling \"MadeLoose\" is int32 but doesn't say which byte comes first (endian).")]
    public void AScalingThatDoesntSayHowItsNumbersAreStored_LeavesItsTablesOut(string scaling, string problem)
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="20" />""",
            baseTables: $"""
                {scaling}
                <table name="Made Value" type="1D" scaling="MadeLoose" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal("Made Value: " + problem, Assert.Single(resolved.LeftOut));
    }

    [Theory]
    [InlineData("uint8", "")]
    [InlineData("int8", "")]
    [InlineData("float", "")]
    [InlineData("uint16", "endian=\"little\"")]
    public void AOneByteOrFloatScaling_NeedsNoEndian_AndOneThatGivesItIsFine(string storageType, string endian)
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="20" />""",
            baseTables: $"""
                <scaling name="MadeStated" units="u" toexpr="x" frexpr="x" storagetype="{storageType}" {endian} />
                <table name="Made Value" type="1D" scaling="MadeStated" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(storageType, Assert.Single(resolved.Tables).Cells!.Storage.Name);
    }

    [Fact]
    public void ARomTableWithNoType_KeepsItsBasesScaling()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="20" />""",
            baseTables: """<table name="Made Value" type="1D" scaling="MadeByte" />""");

        TableDefinition table = Assert.Single(TableResolver.Resolve(chain, 1024).Tables);

        Assert.Equal("u", table.Cells!.Scaling.Units);
    }

    [Fact]
    public void ARomTableThatChangesItsBasesScaling_IsLeftOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <scaling name="MadeOther" units="other" toexpr="x" frexpr="x" storagetype="uint8" />
                <table name="Made Value" address="20" scaling="MadeOther" />
                """,
            baseTables: """<table name="Made Value" type="1D" scaling="MadeByte" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal("Made Value: it changes its base table's scaling, which RomTrace can't follow yet.", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void ARomAxisThatChangesItsBasesScaling_LeavesTheTableOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Row" address="10"><table name="Y" address="80" scaling="MadeByte" /></table>""",
            baseTables: """
                <table name="Made Row" type="2D" scaling="MadeByte">
                  <table name="Made Along" type="Y Axis" elements="2" scaling="MadeByte" />
                </table>
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.EndsWith("it changes its base table's scaling, which RomTrace can't follow yet.", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void ATableDefinedTwiceDifferently_InOneFile_IsLeftOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Value" address="20" />
                <table name="MADE VALUE" address="30" />
                <table name="Made Other" address="40" />
                """,
            baseTables: """
                <table name="Made Value" type="1D" scaling="MadeByte" />
                <table name="Made Other" type="1D" scaling="MadeByte" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Equal("Made Other", Assert.Single(resolved.Tables).Name);
        Assert.Equal(
            "Made Value: lines 4 and 5 of rom.xml: it's defined twice in this file, saying different things, so which is meant can't be told.",
            Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void ATableDefinedTwice_DifferingOnlyInAComment_IsLeftOut()
    {
        // Two copies that differ in any way are taken as different, to be safe.
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Value" address="20"><!-- one --></table>
                <table name="Made Value" address="20"><!-- other --></table>
                """,
            baseTables: """<table name="Made Value" type="1D" scaling="MadeByte" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.StartsWith("Made Value: lines 4 and 5 of rom.xml: it's defined twice", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void ATableDefinedTwiceTheSame_InOneFile_IsUsedOnce()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Value" address="20" />
                <table address="20" name="Made Value" />
                """,
            baseTables: """
                <table name="Made Value" type="1D" scaling="MadeByte" />
                <table name="Made Value" type="1D" scaling="MadeByte" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(0x20, Assert.Single(resolved.Tables).Cells!.Address);
        Assert.Single(chain[0].Tables);
        Assert.Single(chain[1].Tables);
    }

    [Fact]
    public void ATableGivenThreeTimes_WhenTheThirdDiffers_IsLeftOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Value" address="20" />
                <table name="Made Value" address="20" />
                <table name="Made Value" address="30" />
                """,
            baseTables: """
                <table name="Made Value" type="1D" scaling="MadeByte" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Single(resolved.LeftOut);
    }

    [Fact]
    public void ATableGivenTwice_WithAxesThatDiffer_IsLeftOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Grid" address="100"> <table name="X" address="80" /> </table>
                <table name="Made Grid" address="100"> <table name="X" address="84" /> </table>
                """,
            baseTables: """
                <table name="Made Grid" type="2D" scaling="MadeByte">
                  <table name="Made X" type="X Axis" elements="2" scaling="MadeByte" />
                </table>
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Contains("defined twice", Assert.Single(resolved.LeftOut));
    }

    [Theory]
    [InlineData("<include></include>")]
    [InlineData("<include>   </include>")]
    [InlineData("<include />")]
    public void AnEmptyInclude_IsNoBase(string include)
    {
        string file = WriteFile("alone.xml", $"<rom><romid><xmlid>MADE0001</xmlid></romid>{include}</rom>");

        DefinitionRom rom = Assert.Single(_ecuFlash.LoadChain(file, "MADE0001", NoOtherFile));

        Assert.Null(rom.Base);
    }

    [Fact]
    public void AScalingDefinedTwiceDifferently_InTheRomsOwnFile_LeavesTheTableOut_EvenWithAGoodOneInTheBase()
    {
        // The base's MadeByte is fine, but the ROM's own file is looked in first.
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <scaling name="MadeByte" units="first" toexpr="x" frexpr="x" storagetype="uint8" />
                <scaling name="MadeByte" units="second" toexpr="x" frexpr="x" storagetype="uint8" />
                <table name="Made Value" address="20" />
                """,
            baseTables: """<table name="Made Value" type="1D" scaling="MadeByte" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal(
            "Made Value: its scaling \"MadeByte\" is in rom.xml twice, saying different things, so which is meant can't be told.",
            Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void ALongValue_IsCutShortInTheMessage()
    {
        string longAddress = "0x" + new string('1', 60);
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: $"""<table name="Made Value" address="{longAddress}" storageaddress="20" />""",
            baseTables: """<table name="Made Value" type="1D" scaling="MadeByte" />""");

        string leftOut = Assert.Single(TableResolver.Resolve(chain, 1024).LeftOut);

        Assert.Equal($"Made Value: line 4 of rom.xml: address=\"{longAddress[..40]}...\" and storageaddress=\"20\" differ.", leftOut);
    }

    [Theory]
    [InlineData("short", "short")]
    [InlineData("1234567890123456789012345678901234567890", "1234567890123456789012345678901234567890")]
    [InlineData("12345678901234567890123456789012345678901", "1234567890123456789012345678901234567890...")]
    public void MessageText_IsCutAfter40Characters(string text, string expected)
    {
        Assert.Equal(expected, MessageText.Shorten(text));
    }

    [Fact]
    public void ALongChecksumModule_IsCutShortInTheStatus()
    {
        string longModule = new string('m', 100);
        var rom = new ThirtyTwoBitRom("made.bin", new byte[1024], [], EcuKind.ThirtyTwoBit, longModule);

        string text = rom.CheckChecksums().Text;

        Assert.Contains($"(checksum module \"{new string('m', 40)}...\")", text);
        Assert.DoesNotContain(new string('m', 41), text);
    }

    [Fact]
    public void AnAxisCountThatIsntAWholeNumber_LeavesOnlyThatTableOut_SayingWhereItIs()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Row" address="10"><table name="Y" address="80" /></table>
                <table name="Made Value" address="20" />
                """,
            baseTables: """
                <table name="Made Row" type="2D" scaling="MadeByte">
                  <table name="Made Along" type="Y Axis" elements="1O" scaling="MadeByte" />
                </table>
                <table name="Made Value" type="1D" scaling="MadeByte" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Equal("Made Value", Assert.Single(resolved.Tables).Name);
        Assert.Equal(
            "Made Row: its axis \"Made Along\": line 5 of base.xml: elements=\"1O\" isn't a whole number.",
            Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void ALimitThatIsntANumber_LeavesTheTableOut_NamingTheScalingsLine()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="20" />""",
            baseTables: """
                <scaling name="MadeLimited" units="u" toexpr="x" frexpr="x" min="none" storagetype="uint8" />
                <table name="Made Value" type="1D" scaling="MadeLimited" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal("Made Value: line 4 of base.xml: min=\"none\" isn't a number.", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void ALongLimitThatIsntANumber_IsCutShortInTheReason()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="20" />""",
            baseTables: $"""
                <scaling name="MadeLimited" units="u" toexpr="x" frexpr="x" max="{new string('z', 50)}" storagetype="uint8" />
                <table name="Made Value" type="1D" scaling="MadeLimited" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Equal($"Made Value: line 4 of base.xml: max=\"{new string('z', 40)}...\" isn't a number.", Assert.Single(resolved.LeftOut));
    }

    [Theory]
    [InlineData("inc=\"1e999\"")]
    [InlineData("inc=\"1e308\"")] // ten of these, the big step, is infinity
    [InlineData("max=\"Infinity\"")]
    [InlineData("min=\"NaN\"")]
    public void ANumberThatIsntFinite_LeavesTheTableOut_NamingTheScalingsLine(string attribute)
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="20" />""",
            baseTables: $"""
                <scaling name="MadeLimited" units="u" toexpr="x" frexpr="x" {attribute} storagetype="uint8" />
                <table name="Made Value" type="1D" scaling="MadeLimited" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal($"Made Value: line 4 of base.xml: {attribute} isn't a number RomTrace can use.", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void AStepThatCantBeRead_IsLeftToTheUsualSteps()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="20" />""",
            baseTables: """
                <scaling name="MadeStep" units="u" toexpr="x" frexpr="x" inc="tiny" storagetype="uint8" />
                <table name="Made Value" type="1D" scaling="MadeStep" />
                """);

        Scaling scaling = Assert.Single(TableResolver.Resolve(chain, 1024).Tables).Cells!.Scaling;

        Assert.Equal(1, scaling.FineIncrement);
        Assert.Equal(10, scaling.CoarseIncrement);
    }

    [Fact]
    public void AStateThatIsntHexBytes_LeavesTheSwitchOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Switch" address="20" />""",
            baseTables: """
                <scaling name="MadeOnOff" storagetype="bloblist">
                  <data name="on" value="0102" />
                  <data name="off" value="010" />
                </scaling>
                <table name="Made Switch" type="1D" scaling="MadeOnOff" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal("Made Switch: line 6 of base.xml: value=\"010\" isn't a run of hex bytes.", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void AListOfStatesOnABiggerTable_LeavesItOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Row" address="20" />""",
            baseTables: """
                <scaling name="MadeOnOff" storagetype="bloblist"><data name="on" value="01" /></scaling>
                <table name="Made Row" type="2D" scaling="MadeOnOff" />
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal("Made Row: it's a 2D table whose scaling is a list of states, which RomTrace can't show.", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void AnAxisCountTheRomGives_SetsTheTablesSize()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Grid" address="100">
                  <table name="X" address="80" elements="4" />
                  <table name="Y" address="90" />
                </table>
                """,
            baseTables: """
                <table name="Made Grid" type="3D" scaling="MadeByte">
                  <table name="Made Across" type="X Axis" elements="2" scaling="MadeByte" />
                  <table name="Made Down" type="Y Axis" elements="3" scaling="MadeByte" />
                </table>
                """);

        TableDefinition grid = Assert.Single(TableResolver.Resolve(chain, 1024).Tables);

        Assert.Equal(4, grid.SizeX);
        Assert.Equal(3, grid.SizeY);
        Assert.Equal(4, grid.XAxis!.Values!.Count);
        Assert.Equal("Made Across", grid.XAxis.Name);
    }

    [Fact]
    public void AnAddressAndAStorageAddressThatDiffer_LeaveTheTableOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="20" storageaddress="0x30" />""",
            baseTables: """<table name="Made Value" type="1D" scaling="MadeByte" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal("Made Value: line 4 of rom.xml: address=\"20\" and storageaddress=\"0x30\" differ.", Assert.Single(resolved.LeftOut));
    }

    [Fact]
    public void AnAddressAndAStorageAddressThatAgree_AreFine()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="0x20" storageaddress="0X20" />""",
            baseTables: """<table name="Made Value" type="1D" scaling="MadeByte" />""");

        Assert.Equal(0x20, Assert.Single(TableResolver.Resolve(chain, 1024).Tables).Cells!.Address);
    }

    [Fact]
    public void ABasesProblem_IsKept_WhenTheRomGivesOnlyAnAddress()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Grid" address="10" swapxy="false" />""",
            baseTables: """<table name="Made Grid" type="1D" scaling="MadeByte" swapxy="true" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Single(resolved.LeftOut);
    }

    [Fact]
    public void LoadChain_ARomIncludingMoreThanOneFile_IsRefused()
    {
        string file = WriteFile("two.xml", "<rom><romid><xmlid>MADE0001</xmlid></romid><include>MADEA</include><include>MADEB</include></rom>");

        var ex = Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(file, "MADE0001", NoOtherFile));

        Assert.Equal("ROM MADE0001 in two.xml includes more than one file, which RomTrace can't read yet.", ex.Message);
    }

    [Fact]
    public void LoadChain_AMissingBase_SaysWhichOne()
    {
        (string romFile, _) = WriteMadeUpRom();

        var ex = Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(romFile, "MADE0001", NoOtherFile));

        Assert.Contains("MADEBASE", ex.Message);
    }

    [Fact]
    public void LoadChain_ARomThatIsntInTheFile_SaysSo()
    {
        (string romFile, _) = WriteMadeUpRom();

        var ex = Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(romFile, "MADE0002", NoOtherFile));

        Assert.Equal("MADE0001.xml has no ROM MADE0002.", ex.Message);
    }

    [Fact]
    public void LoadChain_ABrokenBaseFile_SaysItCouldntBeRead_ByName()
    {
        (string romFile, _) = WriteMadeUpRom();
        string broken = WriteFile(Path.Combine("Other", "broken.xml"), "<rom><romid>");

        var ex = Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(romFile, "MADE0001", _ => broken));

        Assert.StartsWith("Couldn't read broken.xml: ", ex.Message);
        Assert.DoesNotContain(_folder, ex.Message);
    }

    [Fact]
    public void LoadChain_AnIncludeThatIsARomRaiderShapedFile_IsRefused_NotReadAsABase()
    {
        // The finder could hand back a file of the other XML format for the included ID.
        (string romFile, _) = WriteMadeUpRom();
        string otherFormat = WriteFile("Other.xml", """<rom base="MADEOTHER"><romid><xmlid>MADEBASE</xmlid></romid></rom>""");

        Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(romFile, "MADE0001", _ => otherFormat));
    }

    [Fact]
    public void AScalingNameThatDiffersOnlyInCase_IsNotTheSameScaling()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """<table name="Made Value" address="20" />""",
            baseTables: """<table name="Made Value" type="1D" scaling="madebyte" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Contains("\"madebyte\" isn't in this file", Assert.Single(resolved.LeftOut));
    }

    [Theory]
    [InlineData("made across")]
    [InlineData("Made Across")]
    public void AnAxisTheRomPlacesByItsBasesName_IsThatAxis(string name)
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: $"""
                <table name="Made Grid" address="100">
                  <table name="{name}" address="80" elements="4" />
                  <table name="Made Down" address="90" />
                </table>
                """,
            baseTables: """
                <table name="Made Grid" type="3D" scaling="MadeByte">
                  <table name="Made Across" type="X Axis" elements="2" scaling="MadeByte" />
                  <table name="Made Down" type="Y Axis" elements="3" scaling="MadeByte" />
                </table>
                """);

        TableDefinition grid = Assert.Single(TableResolver.Resolve(chain, 1024).Tables);

        Assert.Equal(4, grid.SizeX);
        Assert.Equal(3, grid.SizeY);
        Assert.Equal(0x80, grid.XAxis!.Values!.Address);
        Assert.Equal(4, grid.XAxis.Values.Count);
        Assert.Equal(0x90, grid.YAxis!.Values!.Address);
    }

    [Theory]
    [InlineData("Made Other", "Made Down")] // the base has no axis of this name
    [InlineData("Made Across", "Made Across")] // both of the base's axes have this name
    public void AnAxisTheRomPlacesByAName_ThatIsntOneOfItsBasesAxes_LeavesTheTableOut(string name, string downName)
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: $"""
                <table name="Made Grid" address="100">
                  <table name="{name}" address="80" elements="4" />
                </table>
                """,
            baseTables: $"""
                <table name="Made Grid" type="3D" scaling="MadeByte">
                  <table name="Made Across" type="X Axis" elements="2" scaling="MadeByte" />
                  <table name="{downName}" type="Y Axis" elements="3" scaling="MadeByte" />
                </table>
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        string leftOut = Assert.Single(resolved.LeftOut);
        Assert.StartsWith($"Made Grid: its axis \"{name}\": ", leftOut);
        Assert.Contains("which of its base's axes it is can't be told", leftOut);
    }

    [Fact]
    public void AnAxisTheRomPlacesByAnUnknownName_WithNoSize_OnlyLeavesThatAxisOut()
    {
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Grid" address="100">
                  <table name="Made Other" address="80" />
                </table>
                """,
            baseTables: """
                <table name="Made Grid" type="3D" scaling="MadeByte">
                  <table name="Made Across" type="X Axis" elements="2" scaling="MadeByte" />
                  <table name="Made Down" type="Y Axis" elements="3" scaling="MadeByte" />
                </table>
                """);

        TableDefinition grid = Assert.Single(TableResolver.Resolve(chain, 1024).Tables);

        Assert.Equal(2, grid.SizeX);
        Assert.Equal(3, grid.SizeY);
        Assert.Null(grid.XAxis);
    }

    [Fact]
    public void AnAxisPlacementTheBaseHasNoAxisFor_DoesNotStopTheTableOpening()
    {
        // The ROM places a Y axis, but the base's table has only an X axis.
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: """
                <table name="Made Row" address="100">
                  <table name="X" address="80" />
                  <table name="Y" address="90" />
                </table>
                """,
            baseTables: """
                <table name="Made Row" type="2D" scaling="MadeByte">
                  <table name="Made Across" type="X Axis" elements="2" scaling="MadeByte" />
                </table>
                """);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        TableDefinition table = Assert.Single(resolved.Tables);
        Assert.Equal(2, table.SizeX);
        Assert.Null(table.YAxis);
    }

    [Fact]
    public void ABaseWithAChecksumTable_NeverGivesItToTheRomThatIncludesIt()
    {
        // The ROM doesn't mention it at all, so only the base could bring it in.
        IReadOnlyList<DefinitionRom> chain = LoadRomAndBase(
            romTables: "",
            baseTables: """<table name="Checksum Fix" type="1D" scaling="MadeByte" />""");

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.Tables);
        Assert.Empty(resolved.LeftOut);
    }

    [Fact]
    public void ReadRomIds_AFileWithManyMegabytesAfterTheRomId_IsReadFromTheStartOnly()
    {
        // The rest isn't even XML, and is far bigger than the start.
        string path = Path.Combine(_folder, "huge.xml");
        using (var writer = new StreamWriter(path))
        {
            writer.Write("<rom><romid><xmlid>MADE0001</xmlid></romid>");
            string line = new string('x', 1023) + "\n";
            for (int i = 0; i < 20 * 1024; i++)
            {
                writer.Write(line);
            }
        }

        FileRoms roms = _ecuFlash.ReadRomIds(path);

        Assert.Null(roms.Problem);
        Assert.Equal("MADE0001", Assert.Single(roms.RomIds).XmlId);
    }

    [Fact]
    public void LoadChain_ARomThatIncludesItself_SaysItsALoop()
    {
        string file = WriteFile("loop.xml", "<rom><romid><xmlid>MADELOOP</xmlid></romid><include>MADELOOP</include></rom>");

        var ex = Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(file, "MADELOOP", _ => file));

        Assert.Contains("loop", ex.Message);
    }

    [Fact]
    public void LoadChain_AFileGoneBackTo_IsntReadAgain()
    {
        // Two ROMs that include each other. The first file is deleted before it's asked for
        // again: the loop is still found, as the file was kept from the first time it was read.
        string firstFile = WriteFile("first.xml", "<rom><romid><xmlid>MADEA</xmlid></romid><include>MADEB</include></rom>");
        string secondFile = WriteFile("second.xml", "<rom><romid><xmlid>MADEB</xmlid></romid><include>MADEA</include></rom>");
        string? FileWithRom(string baseId)
        {
            if (baseId == "MADEB")
            {
                return secondFile;
            }
            File.Delete(firstFile);
            return firstFile;
        }

        var ex = Assert.Throws<RomDefinitionException>(() => _ecuFlash.LoadChain(firstFile, "MADEA", FileWithRom));

        Assert.Contains("loop", ex.Message);
    }

    [Fact]
    public void TheFinder_FindsTheRom_AndItsBaseInTheNearestFolder()
    {
        // Two sets of definitions, each with its own base of the same ID.
        WriteFile(Path.Combine("metric", "MADE0001.xml"), MadeUpRom);
        WriteFile(Path.Combine("metric", "Bases", "MADEBASE.xml"), MadeUpBase);
        WriteFile(Path.Combine("standard", "Bases", "MADEBASE.xml"), MadeUpBase.Replace("units=\"degrees\"", "units=\"standard degrees\""));
        var finder = new RomDefinitionFinder([_ecuFlash]);

        FoundDefinition found = finder.Find(_folder, ImageWithId("MADE0001", 0x10));

        Assert.Equal("EcuFlash", found.Format);
        Assert.Equal(Path.Combine("metric", "MADE0001.xml"), found.File);
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, 1024);
        Assert.Equal("degrees", resolved.Tables.Single(table => table.Name == "Made Grid").Cells!.Scaling.Units);
    }

    [Fact]
    public void TheFinder_PrefersRomRaider_AndNamesTheEcuFlashFileAsFoundToo()
    {
        WriteMadeUpRom();
        WriteFile("romraider.xml", """
            <roms><rom><romid><xmlid>MADE0001</xmlid><internalidaddress>10</internalidaddress><internalidstring>MADE0001</internalidstring></romid></rom></roms>
            """);
        var finder = new RomDefinitionFinder([new RomRaiderDefinitionFormat(), _ecuFlash]);

        FoundDefinition found = finder.Find(_folder, ImageWithId("MADE0001", 0x10));

        Assert.Equal("RomRaider", found.Format);
        Assert.Equal("romraider.xml", found.File);
        Assert.Equal(["MADE0001.xml"], found.AlsoMatching);
    }

    [Fact]
    public void TheFinder_PassesOverALoggerFile_AndNamesABrokenOne()
    {
        WriteMadeUpRom();
        WriteFile("logger.xml", "<logger version=\"1\"><protocols /></logger>");
        WriteFile(Path.Combine("more", "broken.xml"), "<rom><romid>");
        var finder = new RomDefinitionFinder([_ecuFlash]);

        FoundDefinition found = finder.Find(_folder, ImageWithId("MADE0001", 0x10));

        Assert.Equal("MADE0001.xml", found.File);
        UnreadableFile unreadable = Assert.Single(found.Unreadable);
        Assert.Equal(Path.Combine("more", "broken.xml"), unreadable.File);
    }

    [Theory]
    [InlineData("%.2f", "0.00")]
    [InlineData(" %.1f ", "0.0")]
    [InlineData("%0.3f", "0.000")]
    [InlineData("%5.0f", "0")]
    [InlineData("%f", "0.000000")]
    [InlineData("%d", "0")]
    [InlineData("%i", "0")]
    [InlineData("%x", null)]
    [InlineData("%.2f%%", null)]
    [InlineData("%.f", null)]
    [InlineData("%.11f", null)]
    [InlineData("%.99999999999f", null)]
    [InlineData("%99999999999.2f", "0.00")]
    [InlineData("0.00", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void APrintfFormat_IsWrittenAsDotNetWritesIt(string? printf, string? expected)
    {
        Assert.Equal(expected, EcuFlashElements.NetFormat(printf));
    }

    [Theory]
    [InlineData("41F00000", "41 F0 00 00")]
    [InlineData("0a", "0A")]
    [InlineData("01 02", "01 02")]
    [InlineData("010", null)]
    [InlineData("0G", null)]
    [InlineData("", null)]
    public void AStatesValue_IsWrittenAsSpacedHexBytes(string value, string? expected)
    {
        Assert.Equal(expected, EcuFlashElements.SpacedHexBytes(value));
    }
}
