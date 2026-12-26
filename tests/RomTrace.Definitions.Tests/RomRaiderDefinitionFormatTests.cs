using System.Text;
using RomTrace.Definitions.Json;
using RomTrace.Definitions.RomRaider;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.Tests;

/// <summary>
/// Reading RomRaider's XML definition files, with made-up ROMs in a temporary folder. None of
/// the IDs, addresses, names or formulas here come from a real definition.
/// </summary>
public sealed class RomRaiderDefinitionFormatTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("RomRaiderDefinitionTests").FullName;
    private readonly RomRaiderDefinitionFormat _romRaider = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string WriteFile(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    // For a test where no base is in another file.
    private static string? NoOtherFile(string baseId) => null;

    // A made-up ROM on a made-up base, with one of each kind of table.
    private const string MadeUpDefinitions = """
        <?xml version="1.0" encoding="UTF-8"?>
        <roms>
          <rom base="MADEBASE">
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
              <memmodel>MADE32</memmodel>
              <flashmethod>madeflash</flashmethod>
              <filesize>1kb</filesize>
              <checksummodule>madesum</checksummodule>
            </romid>
            <!-- The size test replaces this to make the file bigger. -->
            <!-- PADDING -->
            <table name="Made Grid" storageaddress="0x100">
              <table type="X Axis" storageaddress="0x80" />
              <table type="Y Axis" storageaddress="0x90" />
            </table>
            <table name="Made Row" storageaddress="200" />
            <table name="Made Gears" storageaddress="220" />
            <table name="Made Switch" storageaddress="240" />
          </rom>
          <rom>
            <romid>
              <xmlid>MADEBASE</xmlid>
              <memmodel>MADE32</memmodel>
            </romid>
            <table type="3D" name="Made Grid" category="Made Category" storagetype="uint8" endian="big" sizex="3" sizey="2" userlevel="1" logparam="M1">
              <scaling units="made" expression="x*2" to_byte="x/2" format="0.0" fineincrement=".5" coarseincrement="2" min="-1.5" max="400" />
              <description>A made-up grid.</description>
              <table type="X Axis" name="Made Speed" storagetype="uint16" endian="little" elements="3" logparam="M2">
                <scaling units="rpm" expression="x" to_byte="x" format="0" fineincrement="1" coarseincrement="10" />
              </table>
              <table type="Y Axis" name="Made Load" storagetype="uint8">
                <scaling units="load" expression="x/10" to_byte="x*10" format="0.0" fineincrement=".1" coarseincrement="1" />
              </table>
            </table>
            <table type="2D" name="Made Row" category="Made Category" storagetype="int16" endian="big" sizey="2">
              <scaling units="made" expression="x" to_byte="x" format="0" fineincrement="1" coarseincrement="5" />
              <table type="Static Y Axis" name="Made Gear" sizey="2">
                <data>1st</data>
                <data>  2nd  </data>
              </table>
            </table>
            <table type="2D" name="Made Gears" category="Made Category" storagetype="uint8" sizey="1">
              <scalin units="spelt" expression="x+1" to_byte="x-1" format="0" fineincrement="1" coarseincrement="1" />
              <scaling units="second" expression="x" to_byte="x" format="0" fineincrement="1" coarseincrement="1" />
            </table>
            <table type="Switch" name="Made Switch" category="Made Switches" sizey="2">
              <state name="on" data="00 01" />
              <state name="off" data="00 00" />
            </table>
          </rom>
        </roms>
        """;

    [Theory]
    [InlineData("roms.xml", "<roms><rom><romid><xmlid>MADE0001</xmlid></romid></rom></roms>", true)]
    [InlineData("based.xml", """<rom base="MADEBASE"><romid><xmlid>MADE0001</xmlid></romid></rom>""", true)]
    [InlineData("doctype.xml", "<?xml version=\"1.0\"?>\n<!DOCTYPE roms SYSTEM \"made.dtd\">\n<roms></roms>", true)]
    [InlineData("nobase.xml", "<rom><romid><xmlid>MADE0001</xmlid></romid></rom>", false)]
    [InlineData("emptybase.xml", """<rom base=""><romid><xmlid>MADE0001</xmlid></romid></rom>""", true)]
    [InlineData("logger.xml", "<logger version=\"1\"><protocols /></logger>", false)]
    [InlineData("roms.json", "<roms></roms>", false)]
    public void IsThisFormat_GoesByTheEnding_AndTheFirstElement(string name, string text, bool isRomRaider)
    {
        string file = WriteFile(name, text);

        Assert.Equal(isRomRaider, _romRaider.IsThisFormat(file));
    }

    [Fact]
    public void IsThisFormat_AnXmlFileThatIsntXml_IsTaken_SoItsNamedAsUnreadable()
    {
        string file = WriteFile("broken.xml", "this isn't xml at all");

        Assert.True(_romRaider.IsThisFormat(file));
        FileRoms roms = _romRaider.ReadRomIds(file);
        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
    }

    [Fact]
    public void ReadRomIds_ListsEveryRom_WithTheirIds()
    {
        string file = WriteFile("defs.xml", MadeUpDefinitions);

        FileRoms roms = _romRaider.ReadRomIds(file);

        Assert.Null(roms.Problem);
        Assert.Equal(["MADE0001", "MADEBASE"], roms.RomIds.Select(id => id.XmlId));
        DefinitionRomId romId = roms.RomIds[0];
        Assert.Equal("10", romId.InternalIdAddress);
        Assert.Equal("MADE0001", romId.InternalIdString);
        Assert.Equal("2001", romId.Year);
        Assert.Equal("Nowhere", romId.Market);
        Assert.Equal("Made", romId.Make);
        Assert.Equal("Up", romId.Model);
        Assert.Equal("Test", romId.SubModel);
        Assert.Equal("5MT", romId.Transmission);
        Assert.Equal("MADE32", romId.MemModel);
        Assert.Equal("1kb", romId.FileSize);
        Assert.Equal("madesum", romId.ChecksumModule);
    }

    [Fact]
    public void ReadRomIds_ARomWithoutAnId_IsPassedOver()
    {
        string file = WriteFile("noid.xml", "<roms><rom><table name=\"Made\" /></rom><rom><romid><xmlid>MADE0001</xmlid></romid></rom></roms>");

        FileRoms roms = _romRaider.ReadRomIds(file);

        Assert.Null(roms.Problem);
        Assert.Equal("MADE0001", Assert.Single(roms.RomIds).XmlId);
    }

    [Fact]
    public void ReadRomIds_ABrokenFile_HasAProblem_WithTheLine_AndNoRoms()
    {
        string file = WriteFile("broken.xml", "<roms>\n<rom>\n<romid>\n</roms>");

        FileRoms roms = _romRaider.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.Contains("Line 4", roms.Problem);
    }

    [Fact]
    public void ReadRomIds_AFileThatIsntThere_HasAProblem_RatherThanThrowing()
    {
        FileRoms roms = _romRaider.ReadRomIds(Path.Combine(_folder, "gone.xml"));

        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
    }

    [Fact]
    public void ReadRomIds_AnEncodingDotNetDoesntHave_HasAProblem_RatherThanThrowing()
    {
        string file = WriteFile("encoding.xml", "<?xml version=\"1.0\" encoding=\"windows-1252\"?>\n<roms></roms>");

        Assert.True(_romRaider.IsThisFormat(file));
        FileRoms roms = _romRaider.ReadRomIds(file);
        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
    }

    [Fact]
    public void ReadRomIds_ADoctype_IsntFollowed()
    {
        // The DOCTYPE names a file that would define the entity; it must never be fetched, and
        // a file using an entity it would have defined can't be read.
        string secret = WriteFile("secret.txt", "MADESECRET");
        string file = WriteFile("doctype.xml", $"""
            <?xml version="1.0"?>
            <!DOCTYPE roms [ <!ENTITY made SYSTEM "{secret}"> ]>
            <roms><rom><romid><xmlid>&made;</xmlid></romid></rom></roms>
            """);

        FileRoms roms = _romRaider.ReadRomIds(file);

        Assert.DoesNotContain(roms.RomIds, id => id.XmlId?.Contains("MADESECRET") == true);
        Assert.NotNull(roms.Problem);
    }

    [Fact]
    public void LoadChain_ReadsTheRom_AndItsBase_FromTheSameFile()
    {
        string file = WriteFile("defs.xml", MadeUpDefinitions);

        IReadOnlyList<DefinitionRom> chain = _romRaider.LoadChain(file, "made0001", NoOtherFile);

        Assert.Equal(["MADE0001", "MADEBASE"], chain.Select(rom => rom.RomId!.XmlId));
        Assert.Equal("MADEBASE", chain[0].Base);
        Assert.Null(chain[1].Base);
        Assert.Equal("madesum", chain[0].RomId!.ChecksumModule);
    }

    [Fact]
    public void LoadChain_ARomsTable_HasOnlyWhatTheRomGives()
    {
        // Anything the ROM leaves out must stay null, so its base's is used.
        string file = WriteFile("defs.xml", MadeUpDefinitions);

        DefinitionTable grid = _romRaider.LoadChain(file, "MADE0001", NoOtherFile)[0].Tables[0];

        Assert.Equal("Made Grid", grid.Name);
        Assert.Equal("0x100", grid.StorageAddress);
        Assert.Null(grid.Type);
        Assert.Null(grid.StorageType);
        Assert.Null(grid.SizeX);
        Assert.Null(grid.Scalings);
        Assert.Null(grid.Description);
        Assert.Null(grid.Data);
        Assert.Null(grid.States);
        Assert.Equal(["0x80", "0x90"], grid.Tables!.Select(axis => axis.StorageAddress));
        Assert.Null(grid.Tables![0].Scalings);
    }

    [Fact]
    public void LoadChain_ReadsA3DTable_WithItsScalingAndAxes()
    {
        string file = WriteFile("defs.xml", MadeUpDefinitions);

        DefinitionTable grid = _romRaider.LoadChain(file, "MADE0001", NoOtherFile)[1].Tables[0];

        Assert.Equal("3D", grid.Type);
        Assert.Equal("Made Category", grid.Category);
        Assert.Equal("uint8", grid.StorageType);
        Assert.Equal("big", grid.Endian);
        Assert.Equal(3, grid.SizeX);
        Assert.Equal(2, grid.SizeY);
        Assert.Equal("M1", grid.LogParam);
        Assert.Equal("A made-up grid.", grid.Description);

        DefinitionScaling scaling = Assert.Single(grid.Scalings!);
        Assert.Equal("made", scaling.Units);
        Assert.Equal("x*2", scaling.Expression);
        Assert.Equal("x/2", scaling.ToByte);
        Assert.Equal("0.0", scaling.Format);
        Assert.Equal(0.5, scaling.FineIncrement);
        Assert.Equal(2, scaling.CoarseIncrement);
        Assert.Equal(-1.5, scaling.Min);
        Assert.Equal(400, scaling.Max);

        DefinitionTable xAxis = grid.Tables![0];
        Assert.Equal("X Axis", xAxis.Type);
        Assert.Equal("Made Speed", xAxis.Name);
        Assert.Equal("uint16", xAxis.StorageType);
        Assert.Equal("little", xAxis.Endian);
        Assert.Equal(3, xAxis.Elements);
        Assert.Equal("M2", xAxis.LogParam);
        Assert.Equal("rpm", xAxis.Scalings![0].Units);
        Assert.Null(xAxis.Scalings[0].Min);
        Assert.Null(xAxis.Scalings[0].Max);
        Assert.Equal("Y Axis", grid.Tables[1].Type);
        Assert.Equal("Made Load", grid.Tables[1].Name);
    }

    [Fact]
    public void LoadChain_ReadsAStaticAxis_AndASwitch()
    {
        string file = WriteFile("defs.xml", MadeUpDefinitions);
        DefinitionRom baseRom = _romRaider.LoadChain(file, "MADE0001", NoOtherFile)[1];

        DefinitionTable staticAxis = baseRom.Tables[1].Tables![0];
        Assert.Equal("Static Y Axis", staticAxis.Type);
        Assert.Equal(["1st", "2nd"], staticAxis.Data!);

        DefinitionTable switchTable = baseRom.Tables[3];
        Assert.Equal("Switch", switchTable.Type);
        Assert.Equal(2, switchTable.SizeY);
        Assert.Equal(["on", "off"], switchTable.States!.Select(state => state.Name));
        Assert.Equal(["00 01", "00 00"], switchTable.States!.Select(state => state.Data));
    }

    [Fact]
    public void LoadChain_AMisspeltScaling_IsReadInItsPlace()
    {
        string file = WriteFile("defs.xml", MadeUpDefinitions);

        DefinitionTable gears = _romRaider.LoadChain(file, "MADE0001", NoOtherFile)[1].Tables[2];

        Assert.Equal(["spelt", "second"], gears.Scalings!.Select(scaling => scaling.Units));
    }

    [Fact]
    public void LoadChain_TableNames_KeepTheirSpaces()
    {
        string file = WriteFile("spaces.xml", """
            <roms><rom><romid><xmlid>MADE0001</xmlid></romid><table name="Made Table " /></rom></roms>
            """);

        DefinitionRom rom = Assert.Single(_romRaider.LoadChain(file, "MADE0001", NoOtherFile));

        Assert.Equal("Made Table ", rom.Tables[0].Name);
    }

    [Fact]
    public void LoadChain_SkipsWhatTheEditorDoesntUse()
    {
        string file = WriteFile("extra.xml", """
            <roms>
              <rom made="yes">
                <romid><xmlid>MADE0001</xmlid><madeup>x</madeup></romid>
                <madeelement />
                <table name="Made" storageaddress="10" beforeram="true" madeattribute="1">
                  <madechild />
                </table>
              </rom>
            </roms>
            """);

        DefinitionRom rom = Assert.Single(_romRaider.LoadChain(file, "MADE0001", NoOtherFile));

        Assert.Equal("Made", Assert.Single(rom.Tables).Name);
        Assert.Null(rom.Tables[0].Tables);
    }

    [Fact]
    public void LoadChain_ABaseInAnotherFile_IsReadFromTheFileItsGiven()
    {
        string romFile = WriteFile("rom.xml", """
            <rom base="MADEMID"><romid><xmlid>MADE0001</xmlid></romid></rom>
            """);
        // The middle base's own base is in the same file as it, not in the ROM's file.
        string baseFile = WriteFile("bases.xml", """
            <roms>
              <rom base="MADEBASE"><romid><xmlid>MADEMID</xmlid></romid></rom>
              <rom><romid><xmlid>MADEBASE</xmlid></romid><table name="Made" storagetype="uint8" /></rom>
            </roms>
            """);
        var asked = new List<string>();

        IReadOnlyList<DefinitionRom> chain = _romRaider.LoadChain(romFile, "MADE0001", baseId =>
        {
            asked.Add(baseId);
            return baseFile;
        });

        Assert.Equal(["MADE0001", "MADEMID", "MADEBASE"], chain.Select(rom => rom.RomId!.XmlId));
        Assert.Equal(["MADEMID"], asked);
        Assert.Equal("uint8", chain[2].Tables[0].StorageType);
    }

    [Fact]
    public void LoadChain_AMissingBase_SaysWhichOne()
    {
        string file = WriteFile("rom.xml", """<rom base="NOWHERE"><romid><xmlid>MADE0001</xmlid></romid></rom>""");

        var ex = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith("MADE0001 builds on NOWHERE", ex.Message);
    }

    [Fact]
    public void LoadChain_ABaseFileThatIsNoLongerThere_SaysItCouldntBeRead()
    {
        string file = WriteFile("rom.xml", """<rom base="MADEBASE"><romid><xmlid>MADE0001</xmlid></romid></rom>""");
        string gone = Path.Combine(_folder, "gone.xml");

        var ex = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", baseId => gone));
        Assert.Equal("Couldn't read gone.xml: it isn't there any more.", ex.Message);
    }

    [Fact]
    public void LoadChain_ARomThatIsntInTheFile_SaysSo()
    {
        string file = WriteFile("defs.xml", MadeUpDefinitions);

        var ex = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "NOTHERE", NoOtherFile));
        Assert.Equal("defs.xml has no ROM NOTHERE.", ex.Message);
    }

    [Fact]
    public void LoadChain_ABrokenFile_SaysItCouldntBeRead()
    {
        string file = WriteFile("broken.xml", "<roms><rom>");

        var ex = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith("Couldn't read broken.xml: ", ex.Message);
        Assert.DoesNotContain(_folder, ex.Message);
    }

    [Theory]
    [InlineData("sizex=\"three\"", "sizex=\"three\" isn't a whole number.")]
    [InlineData("elements=\"2.5\"", "elements=\"2.5\" isn't a whole number.")]
    public void LoadChain_ASizeThatIsntAWholeNumber_LeavesOnlyThatTableOut_SayingWhereItIs(string attribute, string problem)
    {
        // A size read wrongly would put the cells over the wrong bytes, so it's never guessed
        // at; but the rest of the ROM still opens.
        string file = WriteFile("badsize.xml", $"""
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="2D" name="Made" storageaddress="0" sizey="2" {attribute} />
                <table type="2D" name="Made Fine" storageaddress="4" sizey="2" />
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Equal(["Made Fine"], resolved.Tables.Select(table => table.Name));
        Assert.Equal([$"Made: line 4 of badsize.xml: {problem}"], resolved.LeftOut);
    }

    [Fact]
    public void LoadChain_ALimitThatIsntANumber_LeavesOnlyThatTableOut_SayingWhereItIs()
    {
        // Dropping the limit would let a value be set past it, so the table isn't shown.
        string file = WriteFile("badlimit.xml", """
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="2D" name="Made" storageaddress="0" sizey="2">
                  <scaling units="made" max="lots" />
                </table>
                <table type="2D" name="Made Fine" storageaddress="4" sizey="2" />
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Equal(["Made Fine"], resolved.Tables.Select(table => table.Name));
        Assert.Equal(["Made: line 5 of badlimit.xml: max=\"lots\" isn't a number."], resolved.LeftOut);
    }

    [Fact]
    public void LoadChain_ALongLimitThatIsntANumber_IsShownWholeInTheReason()
    {
        string longText = new('z', 50);
        string file = WriteFile("longlimit.xml", $"""
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="2D" name="Made" storageaddress="0" sizey="2">
                  <scaling units="made" max="{longText}" />
                </table>
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Equal([$"Made: line 5 of longlimit.xml: max=\"{longText}\" isn't a number."], resolved.LeftOut);
    }

    [Theory]
    [InlineData("fineincrement=\"1e999\"")]
    [InlineData("coarseincrement=\"NaN\"")]
    [InlineData("min=\"-Infinity\"")]
    public void LoadChain_ANumberThatIsntFinite_LeavesOnlyThatTableOut(string attribute)
    {
        // "1e999" reads as infinity. A limit or step like that is no use, and can't be saved.
        string file = WriteFile("notfinite.xml", $"""
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="2D" name="Made" storageaddress="0" sizey="2">
                  <scaling units="made" {attribute} />
                </table>
                <table type="2D" name="Made Fine" storageaddress="4" sizey="2" />
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Equal(["Made Fine"], resolved.Tables.Select(table => table.Name));
        Assert.Equal([$"Made: line 5 of notfinite.xml: {attribute} isn't a number RomTrace can use."], resolved.LeftOut);
    }

    [Fact]
    public void LoadChain_AMaxOfInfinity_InTheSecondScaling_LeavesTheTableOut()
    {
        // Only the first scaling is used to show the table, but every one is saved.
        string file = WriteFile("secondscaling.xml", """
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="2D" name="Made" storageaddress="0" sizey="2">
                  <scaling units="made" min="0" max="10" />
                  <scaling units="other" max="Infinity" />
                </table>
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Made: line 6 of secondscaling.xml: max=\"Infinity\" isn't a number RomTrace can use."], resolved.LeftOut);
    }

    [Theory]
    [InlineData("1D")]
    [InlineData(" 1d ")]
    public void LoadChain_A1DTable_IsOneValue_WithItsScaling_AndAChangeSavesItsBytes(string type)
    {
        string file = WriteFile("onevalue.xml", $"""
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="{type}" name="Made Value" storageaddress="0x20" storagetype="uint16" endian="big">
                  <scaling units="made" expression="x/10" to_byte="x*10" format="0.0" max="100" />
                </table>
              </rom>
            </roms>
            """);
        byte[] image = new byte[1024];
        image[0x21] = 150;

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);
        var rom = new ThirtyTwoBitRom("made.bin", image, resolved.Tables);
        TableDefinition table = Assert.Single(resolved.Tables);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(TableKind.Table2D, table.Kind);
        Assert.Null(table.XAxis);
        Assert.Equal(1, table.Cells!.Count);
        Assert.Equal(("made", "x/10", 100.0), (table.Cells.Scaling.Units, table.Cells.Scaling.Expression, table.Cells.Scaling.Max));
        Assert.Equal(15, rom.ReadValue(table.Cells, 0));

        ValueEditor.Set(rom, table.Cells, [0], 30);
        string saved = Path.Combine(_folder, "saved.bin");
        rom.SaveAs(saved);

        byte[] expected = (byte[])image.Clone();
        expected[0x20] = 0x01;
        expected[0x21] = 0x2C;
        Assert.Equal(expected, File.ReadAllBytes(saved));
    }

    [Theory]
    [InlineData("sizey=\"4\"", "")]
    [InlineData("sizex=\"2\"", "")]
    [InlineData("", "<table type=\"Y Axis\" name=\"Made Step\" storageaddress=\"0x40\" />")]
    public void LoadChain_A1DTableWithMoreThanOneValue_IsLeftOut(string size, string axis)
    {
        // How its values would be laid out could only be guessed, and a wrong guess saves the
        // wrong bytes, so it isn't shown; the rest of the ROM still opens.
        string file = WriteFile("manyvalues.xml", $"""
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="1D" name="Made" storageaddress="0" {size}>{axis}</table>
                <table type="1D" name="Made Fine" storageaddress="8" sizey="1" />
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Equal(["Made Fine"], resolved.Tables.Select(table => table.Name));
        Assert.Equal([OneValueProblem("Made")], resolved.LeftOut);
    }

    [Fact]
    public void LoadChain_ARomGivingItsBases1DTableASize_IsLeftOut()
    {
        // Neither table says it has more than one value on its own: only the two merged do.
        string file = WriteFile("sized1d.xml", """
            <roms>
              <rom base="MADEBASE">
                <romid><xmlid>MADE0001</xmlid></romid>
                <table name="Made Value" storageaddress="0x30" sizey="4" />
              </rom>
              <rom>
                <romid><xmlid>MADEBASE</xmlid></romid>
                <table type="1D" name="Made Value" storageaddress="0x20" storagetype="uint8">
                  <scaling units="made" expression="x" to_byte="x" />
                </table>
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal([OneValueProblem("Made Value")], resolved.LeftOut);
    }

    [Fact]
    public void LoadChain_ARomMakingItsBases3DTableA1DTable_IsLeftOut()
    {
        // The merged table keeps the base's sizes and axes, so it isn't one value.
        string file = WriteFile("made1d.xml", """
            <roms>
              <rom base="MADEBASE">
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="1D" name="Made Grid" storageaddress="0x30" />
              </rom>
              <rom>
                <romid><xmlid>MADEBASE</xmlid></romid>
                <table type="3D" name="Made Grid" storageaddress="0x20" storagetype="uint8" sizex="2" sizey="2">
                  <scaling units="made" expression="x" to_byte="x" />
                  <table type="X Axis" name="Made Load" storageaddress="0x40" storagetype="uint8">
                    <scaling units="load" expression="x" to_byte="x" />
                  </table>
                  <table type="Y Axis" name="Made Speed" storageaddress="0x50" storagetype="uint8">
                    <scaling units="rpm" expression="x" to_byte="x" />
                  </table>
                </table>
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal([OneValueProblem("Made Grid")], resolved.LeftOut);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" sizey=\"1\"")]
    public void LoadChain_ARomMakingItsBasesSwitchA1DTable_IsLeftOut(string size)
    {
        // Opened as one value, the switch's bytes would be shown and changed as a raw number.
        string file = WriteFile("switch1d.xml", $"""
            <roms>
              <rom base="MADEBASE">
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="1D" name="Made Switch" storageaddress="0x30" />
              </rom>
              <rom>
                <romid><xmlid>MADEBASE</xmlid></romid>
                <table type="Switch" name="Made Switch" storageaddress="0x20"{size}>
                  <state name="on" data="01" />
                  <state name="off" data="00" />
                </table>
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal([OneValueProblem("Made Switch")], resolved.LeftOut);
    }

    [Fact]
    public void LoadChain_A1DTableWithASizeOfZero_IsLeftOut_AsASizeThatDoesntMakeSense()
    {
        string file = WriteFile("zero1d.xml", """
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="1D" name="Made" storageaddress="0" sizey="0" />
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Made: a size of 0 doesn't make sense."], resolved.LeftOut);
    }

    private static string OneValueProblem(string tableName) =>
        $"{tableName}: it's a 1D table with more than one value, an axis or switch states, which RomTrace can't show yet.";

    [Fact]
    public void LoadChain_ARomsA1DTable_OverridesItsBasesA1DTable_ByName()
    {
        string file = WriteFile("override1d.xml", """
            <roms>
              <rom base="MADEBASE">
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="1D" name="Made Value" storageaddress="0x30" />
              </rom>
              <rom>
                <romid><xmlid>MADEBASE</xmlid></romid>
                <table type="1D" name="Made Value" storageaddress="0x20" storagetype="uint8">
                  <scaling units="made" expression="x" to_byte="x" />
                </table>
              </rom>
            </roms>
            """);
        byte[] image = new byte[1024];
        image[0x20] = 1;
        image[0x30] = 9;

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);
        var rom = new ThirtyTwoBitRom("made.bin", image, resolved.Tables);
        TableDefinition table = Assert.Single(resolved.Tables);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(9, rom.ReadValue(table.Cells!, 0));
    }

    [Fact]
    public void LoadChain_A1DTableWithABlankSize_IsLeftOut_AsNotAWholeNumber()
    {
        string file = WriteFile("blanksize.xml", """
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="1D" name="Made" storageaddress="0" sizey="" />
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Empty(resolved.Tables);
        Assert.Single(resolved.LeftOut);
        Assert.Contains("sizey=\"\" isn't a whole number", resolved.LeftOut[0]);
    }

    [Fact]
    public void LoadChain_ANumberThatCantBeReadInAnAxis_IsTheAxissProblem_AndLeavesItsTableOut()
    {
        string file = WriteFile("badaxis.xml", """
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="3D" name="Made Grid" storageaddress="0" sizex="2" sizey="2">
                  <table type="X Axis" name="Made Speed" storageaddress="10" elements="two" />
                  <table type="Y Axis" name="Made Load" storageaddress="20">
                    <scaling units="load" min="low" />
                  </table>
                </table>
                <table type="2D" name="Made Fine" storageaddress="30" sizey="2" />
              </rom>
            </roms>
            """);

        IReadOnlyList<DefinitionRom> chain = _romRaider.LoadChain(file, "MADE0001", NoOtherFile);
        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        // The table itself is fine; each axis has its own problem, and the first one is named.
        DefinitionTable grid = chain[0].Tables[0];
        Assert.Null(grid.Problem);
        Assert.Equal("line 7 of badaxis.xml: min=\"low\" isn't a number.", grid.Tables![1].Problem);
        Assert.Equal(["Made Fine"], resolved.Tables.Select(table => table.Name));
        Assert.Equal(["Made Grid: its axis \"Made Speed\": line 5 of badaxis.xml: elements=\"two\" isn't a whole number."], resolved.LeftOut);
    }

    [Fact]
    public void LoadChain_ATableWithSeveralProblems_KeepsTheFirst()
    {
        string file = WriteFile("several.xml", """
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="3D" name="Made" storageaddress="0" sizex="a" sizey="b" swapxy="true">
                  <scaling units="made" max="lots" />
                </table>
                <table type="3D" name="Made Too" storageaddress="0" sizex="a" sizey="b">
                  <scaling units="made" max="lots" />
                </table>
              </rom>
            </roms>
            """);

        List<DefinitionTable> tables = _romRaider.LoadChain(file, "MADE0001", NoOtherFile)[0].Tables;

        // The table's own attributes come before its scalings; the layout before its sizes.
        Assert.Equal("it has swapxy=\"true\", which RomTrace can't show yet.", tables[0].Problem);
        Assert.Equal("line 7 of several.xml: sizex=\"a\" isn't a whole number.", tables[1].Problem);
    }

    [Theory]
    [InlineData("swapxy=\"true\"", true)]
    [InlineData("flipx=\"1\"", true)]
    [InlineData("flipy=\" TRUE \"", true)]
    [InlineData("inverted=\"yes\"", true)]
    [InlineData("swapxy=\"\"", true)]
    [InlineData("swapxy=\"false\"", false)]
    [InlineData("flipx=\" False \"", false)]
    [InlineData("userlevel=\"1\"", false)]
    public void LoadChain_ALayoutRomTraceCantShow_LeavesTheTableOut_UnlessItsFalse(string attribute, bool leftOut)
    {
        // Anything but "false" might mean the layout is changed, so it's never taken as false.
        string file = WriteFile("layout.xml", $"""
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="2D" name="Made" storageaddress="0" sizey="2" {attribute} />
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        if (leftOut)
        {
            Assert.Empty(resolved.Tables);
            Assert.Equal([$"Made: it has {attribute}, which RomTrace can't show yet."], resolved.LeftOut);
        }
        else
        {
            Assert.Empty(resolved.LeftOut);
            Assert.Equal(["Made"], resolved.Tables.Select(table => table.Name));
        }
    }

    [Fact]
    public void LoadChain_ABasesProblem_IsKept_WhenTheRomGivesOnlyAnAddress()
    {
        // A ROM saying swapxy="false" can't clear its base's swapxy="true": that's the safe side.
        string file = WriteFile("baseproblem.xml", """
            <roms>
              <rom base="MADEBASE">
                <romid><xmlid>MADE0001</xmlid></romid>
                <table name="Made" storageaddress="0" swapxy="false" />
              </rom>
              <rom>
                <romid><xmlid>MADEBASE</xmlid></romid>
                <table type="3D" name="Made" sizex="2" sizey="2" swapxy="true" />
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal(["Made: it has swapxy=\"true\", which RomTrace can't show yet."], resolved.LeftOut);
    }

    // A ROM on a base, where either can give a ramoffset.
    private string FileWithRamOffset(string romOffset, string baseOffset) => WriteFile("shifted.xml", $"""
        <roms>
          <rom base="MADEBASE">
            <romid><xmlid>MADE0001</xmlid>{romOffset}</romid>
            <table name="Made" storageaddress="0" />
          </rom>
          <rom>
            <romid><xmlid>MADEBASE</xmlid>{baseOffset}</romid>
            <table type="2D" name="Made" sizey="2" />
          </rom>
        </roms>
        """);

    [Theory]
    [InlineData("1000")]
    [InlineData("0x20000")]
    [InlineData("lots")]
    public void LoadChain_ARomThatMovesEveryAddress_IsRefused(string offset)
    {
        // Every table would be read from, and saved to, the wrong bytes.
        string file = FileWithRamOffset($"<ramoffset>{offset}</ramoffset>", "");

        var ex = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.Equal(
            $"ROM MADE0001 in shifted.xml gives ramoffset \"{offset}\", which moves the address of every table. " +
            "RomTrace can't read a ROM like that yet, so it isn't opened.",
            ex.Message);
    }

    [Fact]
    public void LoadChain_ABaseThatMovesEveryAddress_IsRefused_InAnyCapitals()
    {
        string file = FileWithRamOffset("", "<RamOffset>8000</RamOffset>");

        var ex = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith("ROM MADEBASE in shifted.xml gives ramoffset \"8000\"", ex.Message);
    }

    [Fact]
    public void LoadChain_ARamOffsetOfZero_OverABaseThatMovesEveryAddress_IsStillRefused()
    {
        // The ROM's zero can't be trusted to undo the base's offset, so the safe side is kept.
        string file = FileWithRamOffset("<ramoffset>0</ramoffset>", "<ramoffset>8000</ramoffset>");

        var ex = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith("ROM MADEBASE in shifted.xml gives ramoffset \"8000\"", ex.Message);
    }

    [Theory]
    [InlineData("<ramoffset>0</ramoffset>")]
    [InlineData("<ramoffset> 0x0 </ramoffset>")]
    [InlineData("<ramoffset>00</ramoffset>")]
    public void LoadChain_ARamOffsetOfZero_MovesNothing_SoTheRomOpens(string ramOffset)
    {
        string file = FileWithRamOffset(ramOffset, ramOffset);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(["Made"], resolved.Tables.Select(table => table.Name));
    }

    [Fact]
    public void LoadChain_ABadNumberInAnotherRom_DoesntStopThisOne()
    {
        string file = WriteFile("other.xml", """
            <roms>
              <rom><romid><xmlid>MADEBAD</xmlid></romid><table name="Made" sizex="three" /></rom>
              <rom><romid><xmlid>MADE0001</xmlid></romid><table name="Made" sizex="3" /></rom>
            </roms>
            """);

        DefinitionRom rom = Assert.Single(_romRaider.LoadChain(file, "MADE0001", NoOtherFile));

        Assert.Equal(3, rom.Tables[0].SizeX);
    }

    [Fact]
    public void TheTables_ResolveFromTheRomAndItsBase()
    {
        string file = WriteFile("defs.xml", MadeUpDefinitions);
        IReadOnlyList<DefinitionRom> chain = _romRaider.LoadChain(file, "MADE0001", NoOtherFile);

        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.LeftOut);
        Assert.Equal(["Made Grid", "Made Row", "Made Gears", "Made Switch"], resolved.Tables.Select(table => table.Name));

        TableDefinition grid = resolved.Tables[0];
        Assert.Equal(TableKind.Table3D, grid.Kind);
        Assert.Equal(0x100, grid.Cells!.Address);
        Assert.Equal(6, grid.Cells.Count);
        Assert.Equal("made", grid.Cells.Scaling.Units);
        Assert.Equal(400, grid.Cells.Scaling.Max);
        Assert.Equal("Made Speed", grid.XAxis!.Name);
        Assert.Equal(0x80, grid.XAxis.Values!.Address);
        Assert.Equal("Made Load", grid.YAxis!.Name);
        Assert.Equal(0x90, grid.YAxis.Values!.Address);

        TableDefinition row = resolved.Tables[1];
        Assert.Equal(TableKind.Table2D, row.Kind);
        Assert.Equal(["1st", "2nd"], row.XAxis!.Labels!);

        TableDefinition switchTable = resolved.Tables[3];
        Assert.Equal(TableKind.Switch, switchTable.Kind);
        Assert.Equal(0x240, switchTable.SwitchAddress);
    }

    [Fact]
    public void TheFinder_FindsARomInRomRaiderXml_AndPrefersJson()
    {
        WriteFile("defs.xml", MadeUpDefinitions);
        byte[] image = ImageWithId("MADE0001", 0x10);
        var finder = new RomDefinitionFinder([new JsonDefinitionFormat(), _romRaider]);

        FoundDefinition fromXml = finder.Find(_folder, image);
        Assert.Equal("RomRaider", fromXml.Format);
        Assert.Equal("defs.xml", fromXml.File);
        Assert.Equal(2, fromXml.Chain.Count);

        // The same ROM in RomTrace JSON wins, and the XML is named as found too.
        WriteFile("defs.json", """
            { "formatVersion": 1, "roms": [ { "romId": { "xmlId": "MADE0001", "internalIdAddress": "10", "internalIdString": "MADE0001" } } ] }
            """);
        FoundDefinition fromJson = finder.Find(_folder, image);
        Assert.Equal("RomTrace JSON", fromJson.Format);
        Assert.Equal("defs.json", fromJson.File);
        Assert.Equal(["defs.xml"], fromJson.AlsoMatching);
    }

    [Fact]
    public void TheFinder_PassesOverALoggerFile_AndNamesABrokenOne()
    {
        WriteFile("defs.xml", MadeUpDefinitions);
        WriteFile("logger.xml", "<logger version=\"1\"><protocols /></logger>");
        WriteFile(Path.Combine("more", "broken.xml"), "<roms><rom>");
        var finder = new RomDefinitionFinder([new JsonDefinitionFormat(), _romRaider]);

        FoundDefinition found = finder.Find(_folder, ImageWithId("MADE0001", 0x10));

        Assert.Equal("defs.xml", found.File);
        UnreadableFile unreadable = Assert.Single(found.Unreadable);
        Assert.Equal(Path.Combine("more", "broken.xml"), unreadable.File);
    }

    [Fact]
    public void ALockedFile_IsNamedAsUnreadable_NeverThrownRaw()
    {
        string file = WriteFile("locked.xml", MadeUpDefinitions);
        using var writer = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.True(_romRaider.IsThisFormat(file));
        FileRoms roms = _romRaider.ReadRomIds(file);
        Assert.Empty(roms.RomIds);
        Assert.Equal("it's in use by another program or can't be opened.", roms.Problem);
        var loadEx = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.Equal("Couldn't read locked.xml: it's in use by another program or can't be opened.", loadEx.Message);

        var finder = new RomDefinitionFinder([new JsonDefinitionFormat(), _romRaider]);
        var ex = Assert.Throws<RomDefinitionException>(() => finder.Find(_folder, ImageWithId("MADE0001", 0x10)));
        Assert.Equal("locked.xml", Assert.Single(ex.Unreadable).File);
    }

    [Fact]
    public void ADirectoryCalledSomethingXml_HasAProblem_RatherThanThrowing()
    {
        string folderAsFile = Path.Combine(_folder, "folder.xml");
        Directory.CreateDirectory(folderAsFile);

        FileRoms roms = _romRaider.ReadRomIds(folderAsFile);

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

        _romRaider.IsThisFormat(file);
        FileRoms roms = _romRaider.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", NoOtherFile));
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    public void AFileWithAByteOrderMark_IsRead(string encodingName)
    {
        string text = $"<?xml version=\"1.0\" encoding=\"{encodingName}\"?><roms><rom><romid><xmlid>MADE0001</xmlid></romid></rom></roms>";
        Encoding encoding = encodingName == "utf-8" ? new UTF8Encoding(true) : new UnicodeEncoding(false, true);
        string path = Path.Combine(_folder, "bom.xml");
        File.WriteAllText(path, text, encoding);

        FileRoms roms = _romRaider.ReadRomIds(path);

        Assert.Null(roms.Problem);
        Assert.Equal("MADE0001", Assert.Single(roms.RomIds).XmlId);
    }

    [Fact]
    public void AnEntityBomb_IsNotExpanded_AndReturnsQuickly()
    {
        string file = WriteFile("bomb.xml", """
            <?xml version="1.0"?>
            <!DOCTYPE roms [
              <!ENTITY a "aaaaaaaaaa">
              <!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">
              <!ENTITY c "&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;">
            ]>
            <roms><rom><romid><xmlid>&c;</xmlid></romid></rom></roms>
            """);

        var timer = System.Diagnostics.Stopwatch.StartNew();
        FileRoms roms = _romRaider.ReadRomIds(file);

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(roms.RomIds, id => id.XmlId?.StartsWith("aaaa") == true);
    }

    [Fact]
    public void LoadChain_ARomThatIsItsOwnBase_SaysItsALoop()
    {
        string file = WriteFile("loop.xml", """
            <roms><rom base="MADELOOP"><romid><xmlid>MADELOOP</xmlid></romid></rom></roms>
            """);

        var ex = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADELOOP", NoOtherFile));

        Assert.Contains("loop", ex.Message);
    }

    [Fact]
    public void LoadChain_ADerivedTableWithEmptyElements_DoesNotWipeTheBasesAxesOrScalings()
    {
        string file = WriteFile("inherit.xml", """
            <roms>
              <rom base="MADEBASE"><romid><xmlid>MADE0002</xmlid></romid>
                <table name="Made Grid" storageaddress="0x100"><description></description></table>
                <table name="Made Row" storageaddress="0x200"></table>
              </rom>
              <rom><romid><xmlid>MADEBASE</xmlid></romid>
                <table type="2D" name="Made Grid" storagetype="uint8" sizey="2"><scaling units="u" expression="x" to_byte="x" format="0" fineincrement="1" coarseincrement="1" />
                  <table type="Y Axis" name="Axis" storageaddress="0x80" sizey="2" storagetype="uint8" /></table>
                <table type="2D" name="Made Row" storagetype="uint8" sizey="2"><scaling units="u" expression="x" to_byte="x" format="0" fineincrement="1" coarseincrement="1" />
                  <table type="Static Y Axis" name="Gear" sizey="2"><data>1st</data><data>2nd</data></table></table>
              </rom>
            </roms>
            """);

        IReadOnlyList<DefinitionRom> chain = _romRaider.LoadChain(file, "MADE0002", NoOtherFile);
        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.LeftOut);
        TableDefinition grid = resolved.Tables.Single(table => table.Name == "Made Grid");
        Assert.NotNull(grid.XAxis);
        Assert.Equal("u", grid.Cells!.Scaling.Units);
        TableDefinition row = resolved.Tables.Single(table => table.Name == "Made Row");
        Assert.Equal(["1st", "2nd"], row.XAxis!.Labels!);
    }

    [Fact]
    public void ReadRomIds_ManyRoms_AreAllListed()
    {
        var text = new StringBuilder("<roms>");
        for (int i = 0; i < 5000; i++)
        {
            text.Append($"<rom><romid><xmlid>MADE{i:D5}</xmlid></romid></rom>");
        }
        text.Append("</roms>");
        string file = WriteFile("many.xml", text.ToString());

        FileRoms roms = _romRaider.ReadRomIds(file);

        Assert.Equal(5000, roms.RomIds.Count);
    }

    // A made-up ROM whose tables give only addresses and empty elements, on a made-up base
    // whose tables have the scaling, limits and labels.
    private const string EmptyElementDefinitions = """
        <roms>
          <rom base="MADEBASE"><romid><xmlid>MADE0003</xmlid></romid>
            <table name="Made Grid" storageaddress="0x100"><scaling /></table>
            <table name="Made Spelt" storageaddress="0x180"><scalin /></table>
            <table name="Made Row" storageaddress="0x200"><table type="Static Y Axis"><data /><data>  </data></table></table>
          </rom>
          <rom><romid><xmlid>MADEBASE</xmlid></romid>
            <table type="2D" name="Made Grid" storagetype="uint8" sizey="2">
              <scaling units="u" expression="x" to_byte="x" format="0" min="-5" max="50" />
              <table type="Y Axis" name="Axis" storageaddress="0x80" sizey="2" storagetype="uint8" />
            </table>
            <table type="2D" name="Made Spelt" storagetype="uint8" sizey="2">
              <scalin units="s" expression="x" to_byte="x" format="0" min="1" max="9" />
              <table type="Y Axis" name="Axis" storageaddress="0x90" sizey="2" storagetype="uint8" />
            </table>
            <table type="2D" name="Made Row" storagetype="uint8" sizey="2">
              <scaling units="u" expression="x" to_byte="x" format="0" />
              <table type="Static Y Axis" name="Gear" sizey="2"><data>1st</data><data>2nd</data></table>
            </table>
          </rom>
        </roms>
        """;

    [Fact]
    public void LoadChain_AnEmptyScaling_IsSkipped_SoTheBasesScalingAndLimitsAreUsed()
    {
        string file = WriteFile("empty.xml", EmptyElementDefinitions);

        IReadOnlyList<DefinitionRom> chain = _romRaider.LoadChain(file, "MADE0003", NoOtherFile);
        Assert.Null(chain[0].Tables[0].Scalings);
        Assert.Null(chain[0].Tables[1].Scalings);
        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Empty(resolved.LeftOut);
        Scaling grid = resolved.Tables.Single(table => table.Name == "Made Grid").Cells!.Scaling;
        Assert.Equal("u", grid.Units);
        Assert.Equal(-5, grid.Min);
        Assert.Equal(50, grid.Max);
        Scaling spelt = resolved.Tables.Single(table => table.Name == "Made Spelt").Cells!.Scaling;
        Assert.Equal("s", spelt.Units);
        Assert.Equal(1, spelt.Min);
        Assert.Equal(9, spelt.Max);
    }

    [Fact]
    public void LoadChain_BlankLabels_AreTakenAsNotGiven_SoTheBasesLabelsAreUsed()
    {
        string file = WriteFile("empty.xml", EmptyElementDefinitions);

        IReadOnlyList<DefinitionRom> chain = _romRaider.LoadChain(file, "MADE0003", NoOtherFile);
        Assert.Null(chain[0].Tables[2].Tables![0].Data);
        ResolvedTables resolved = TableResolver.Resolve(chain, 1024);

        Assert.Equal(["1st", "2nd"], resolved.Tables.Single(table => table.Name == "Made Row").XAxis!.Labels!);
    }

    [Fact]
    public void LoadChain_IncrementsThatCantBeRead_AreLeftToTheUsualSteps()
    {
        // A step that can't be read can't put a value anywhere it shouldn't be, so it doesn't
        // stop the ROM opening.
        string file = WriteFile("steps.xml", """
            <roms>
              <rom><romid><xmlid>MADE0001</xmlid></romid>
                <table type="2D" name="Made Row" storagetype="uint8" sizey="2" storageaddress="0x10">
                  <scaling units="u" expression="x" to_byte="x" format="0" fineincrement="tiny" coarseincrement="" />
                  <table type="Static Y Axis" name="Gear" sizey="2"><data>1st</data><data>2nd</data></table>
                </table>
              </rom>
            </roms>
            """);

        IReadOnlyList<DefinitionRom> chain = _romRaider.LoadChain(file, "MADE0001", NoOtherFile);
        DefinitionScaling read = chain[0].Tables[0].Scalings![0];
        Assert.Null(read.FineIncrement);
        Assert.Null(read.CoarseIncrement);

        Scaling scaling = Assert.Single(TableResolver.Resolve(chain, 1024).Tables).Cells!.Scaling;
        Assert.Equal(1, scaling.FineIncrement);
        Assert.Equal(10, scaling.CoarseIncrement);
    }

    [Fact]
    public void ReadRomIds_ASingleRomWithNoBase_IsntRomRaiders_AndHasNoIds()
    {
        // That's the other XML format's shape.
        string file = WriteFile("other.xml", "<rom><romid><xmlid>MADE0001</xmlid></romid></rom>");

        FileRoms roms = _romRaider.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.Equal("it isn't a RomRaider definition file.", roms.Problem);
    }

    [Fact]
    public void ARomWithAnEmptyBase_IsRomRaiders_AndHasNoBase()
    {
        string file = WriteFile("emptybase.xml", """<rom base=""><romid><xmlid>MADE0001</xmlid></romid></rom>""");

        Assert.True(_romRaider.IsThisFormat(file));
        Assert.Equal("MADE0001", Assert.Single(_romRaider.ReadRomIds(file).RomIds).XmlId);
        Assert.Single(_romRaider.LoadChain(file, "MADE0001", NoOtherFile));
    }

    // A file with <roms>, one <rom>, and then this many tables one inside another. <roms> is
    // level 0, so the deepest table is that many levels plus one down.
    private string FileWithNestedTables(int tables)
    {
        var text = new StringBuilder("<roms><rom><romid><xmlid>MADE0001</xmlid></romid>");
        for (int i = 0; i < tables; i++)
        {
            text.Append("<table>");
        }
        for (int i = 0; i < tables; i++)
        {
            text.Append("</table>");
        }
        text.Append("</rom></roms>");
        return WriteFile("deep.xml", text.ToString());
    }

    [Theory]
    [InlineData(32)]
    [InlineData(100_000)]
    public void AFileNestedTooDeep_HasAProblem_RatherThanRunningOutOfStack(int tables)
    {
        // 32 tables put the deepest one 33 levels down, just past the limit.
        string file = FileWithNestedTables(tables);

        FileRoms roms = _romRaider.ReadRomIds(file);
        Assert.Empty(roms.RomIds);
        Assert.Contains("nested more than 32 levels deep", roms.Problem);

        var ex = Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith("Couldn't read deep.xml: it's nested more than 32 levels deep", ex.Message);
    }

    [Fact]
    public void AFileNestedAsDeepAsTheLimit_IsRead()
    {
        // 31 tables put the deepest one 32 levels down, right at the limit.
        string file = FileWithNestedTables(31);

        FileRoms roms = _romRaider.ReadRomIds(file);

        Assert.Null(roms.Problem);
        Assert.Equal("MADE0001", Assert.Single(roms.RomIds).XmlId);
    }

    [Fact]
    public void AFileOverTheSizeLimit_HasAProblem_SayingItsTooBig()
    {
        var oneMegabyte = new RomRaiderDefinitionFormat(largestFileBytes: 1024 * 1024);
        string small = WriteFile("small.xml", MadeUpDefinitions);
        string big = WriteFile("big.xml", MadeUpDefinitions.Replace("<!-- PADDING -->", new string(' ', 1024 * 1024)));

        Assert.Null(oneMegabyte.ReadRomIds(small).Problem);
        FileRoms roms = oneMegabyte.ReadRomIds(big);
        Assert.Empty(roms.RomIds);
        Assert.Equal("it's over 1 MB, too big for a definition file.", roms.Problem);
        var ex = Assert.Throws<RomDefinitionException>(() => oneMegabyte.LoadChain(big, "MADE0001", NoOtherFile));
        Assert.Equal("Couldn't read big.xml: it's over 1 MB, too big for a definition file.", ex.Message);
    }

    [Fact]
    public void LoadChain_AFileGoneBackTo_IsntReadAgain()
    {
        // The ROM and its last base are in one file, the base between them in another. The
        // first file is deleted before it's asked for again: the chain still loads, as the
        // file was kept from the first time it was read.
        string romFile = WriteFile("rom.xml", """
            <roms>
              <rom base="MADEMID"><romid><xmlid>MADE0001</xmlid></romid></rom>
              <rom><romid><xmlid>MADEBASE</xmlid></romid></rom>
            </roms>
            """);
        string midFile = WriteFile("mid.xml", """
            <roms><rom base="MADEBASE"><romid><xmlid>MADEMID</xmlid></romid></rom></roms>
            """);
        string? FileWithRom(string baseId)
        {
            if (baseId == "MADEMID")
            {
                return midFile;
            }
            File.Delete(romFile);
            return romFile;
        }

        IReadOnlyList<DefinitionRom> chain = _romRaider.LoadChain(romFile, "MADE0001", FileWithRom);

        Assert.Equal(["MADE0001", "MADEMID", "MADEBASE"], chain.Select(rom => rom.RomId!.XmlId));
    }

    [Fact]
    public void ReadRomIds_AFileThatIsntThere_SaysSo_WithoutItsFolder()
    {
        FileRoms roms = _romRaider.ReadRomIds(Path.Combine(_folder, "gone.xml"));

        Assert.Equal("it isn't there any more.", roms.Problem);
    }

    // A made-up 1 KB ROM with its ID at the address.
    private static byte[] ImageWithId(string id, int address)
    {
        var image = new byte[1024];
        Encoding.ASCII.GetBytes(id).CopyTo(image, address);
        return image;
    }

    [Fact]
    public void LoadChain_ASwitchWithALayoutAttribute_IsLeftOut_AndOtherSwitchesAreKept()
    {
        string file = WriteFile("switchlayout.xml", """
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="Switch" name="Made Switch" storageaddress="0" sizey="1" flipx="1">
                  <state name="on" data="01" />
                </table>
                <table type="Switch" name="Made Other Switch" storageaddress="4" sizey="1" flipx="false">
                  <state name="on" data="01" />
                </table>
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Equal(["Made Other Switch"], resolved.Tables.Select(table => table.Name));
        Assert.Equal(["Made Switch: it has flipx=\"1\", which RomTrace can't show yet."], resolved.LeftOut);
    }

    [Fact]
    public void LoadChain_ARomWhoseEveryTableHasAProblem_GivesNoTables_AndOneReasonForEach()
    {
        string file = WriteFile("alltables.xml", """
            <roms>
              <rom>
                <romid><xmlid>MADE0001</xmlid></romid>
                <table type="2D" name="Made A" storageaddress="0" sizey="two" />
                <table type="2D" name="Made B" storageaddress="10" sizey="2" swapxy="true" />
              </rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Empty(resolved.Tables);
        Assert.Equal(2, resolved.LeftOut.Count);
        Assert.StartsWith("Made A: ", resolved.LeftOut[0]);
        Assert.StartsWith("Made B: ", resolved.LeftOut[1]);
    }

    [Fact]
    public void LoadChain_ARamOffsetWithNothingInIt_IsRefused()
    {
        // It's there but can't be read as zero, so it can't be trusted to move nothing.
        string file = FileWithRamOffset("<ramoffset />", "");

        Assert.Throws<RomDefinitionException>(() => _romRaider.LoadChain(file, "MADE0001", NoOtherFile));
    }

    [Fact]
    public void LoadChain_AnotherRomsRamOffset_DoesntStopThisOne()
    {
        string file = WriteFile("otheroffset.xml", """
            <roms>
              <rom><romid><xmlid>MADEBAD</xmlid><ramoffset>8000</ramoffset></romid><table name="Made" /></rom>
              <rom><romid><xmlid>MADE0001</xmlid></romid><table type="2D" name="Made" storageaddress="0" sizey="2" /></rom>
            </roms>
            """);

        ResolvedTables resolved = TableResolver.Resolve(_romRaider.LoadChain(file, "MADE0001", NoOtherFile), 1024);

        Assert.Equal(["Made"], resolved.Tables.Select(table => table.Name));
    }
}
