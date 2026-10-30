using System.Text;

namespace RomDefsXmlToJson.Tests;

public class RomXmlReaderTests
{
    public static readonly string SampleXmlPath = Path.Combine(AppContext.BaseDirectory, "TestData", "sample-ecu-defs.xml");

    private static readonly RomDefinition Sample = RomXmlReader.Load(SampleXmlPath);

    private static Rom Derived => Sample.Roms[0];

    private static Rom Base => Sample.Roms[1];

    private static RomDefinition LoadText(string xml) => RomXmlReader.Load(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

    [Fact]
    public void Load_ReadsEveryRomInOrder()
    {
        Assert.Equal(["TEST0001", "TESTBASE"], Sample.Roms.Select(rom => rom.RomId?.XmlId));
        Assert.Equal("TESTBASE", Derived.Base);
        Assert.Null(Base.Base);
    }

    [Fact]
    public void Load_ReadsTheWholeRomId()
    {
        Assert.Equal(new RomId
        {
            XmlId = "TEST0001",
            InternalIdAddress = "2000",
            InternalIdString = "TEST0001",
            EcuId = "1234567890",
            Year = "99",
            Market = "XDM",
            Make = "Sample",
            Model = "Testcar",
            SubModel = "GT",
            Transmission = "MT",
            MemModel = "SH7055",
            FlashMethod = "sample",
            FileSize = "1kb",
            ChecksumModule = "subarudbw",
        }, Derived.RomId);
    }

    [Fact]
    public void Load_DerivedRom_KeepsAddressesAsWrittenAndNamesWithTheirSpaces()
    {
        Assert.Equal(["Sample Timing", "Sample Timing ", "Sample Switch", "Checksum Fix", "Sample Limit"], Derived.Tables.Select(t => t.Name));

        Table timing = Derived.Tables[0];
        Assert.Equal("100", timing.StorageAddress);
        Assert.Equal(3, timing.SizeX);
        Assert.Equal(2, timing.SizeY);
        Assert.Null(timing.Type);
        Assert.Equal(["X Axis", "Y Axis"], timing.Tables!.Select(t => t.Type));
        Assert.Equal("0xe0", timing.Tables![0].StorageAddress);
        Assert.Equal(3, timing.Tables[0].Elements);

        Table limit = Derived.Tables[4];
        Assert.Equal("1B0", limit.Address);
        Assert.Equal(4, limit.Level);
    }

    [Fact]
    public void Load_TextInsideARom_IsKeptAsNotes()
    {
        Assert.Equal(["DONE"], Derived.Notes);
        Assert.Null(Base.Notes);
    }

    [Fact]
    public void Load_3DTable_HasEverything()
    {
        Table timing = Base.Tables[0];

        Assert.Equal("3D", timing.Type);
        Assert.Equal("Ignition Timing", timing.Category);
        Assert.Equal("uint8", timing.StorageType);
        Assert.Equal("big", timing.Endian);
        Assert.Equal(1, timing.UserLevel);
        Assert.Equal("E1", timing.LogParam);
        Assert.Equal("Made-up timing, with \"quotes\" & ° in it.", timing.Description);
        Assert.Equal(
            [new Scaling { Units = "degrees", Expression = "(x*.3515625)-20", ToByte = "(x+20)/.3515625", Format = "0.00", FineIncrement = 0.35m, CoarseIncrement = 1m }],
            timing.Scalings!);

        Table load = timing.Tables![0];
        Assert.Equal("X Axis", load.Type);
        Assert.Equal("Engine Load", load.Name);
        Assert.Equal("float", load.StorageType);
        Assert.Equal("little", load.Endian);
        Assert.Equal("P1", load.LogParam);
    }

    [Fact]
    public void Load_SeveralScalings_AreKeptInOrder_AndAMisspeltOneIsReadAsAScaling()
    {
        Table speed = Base.Tables[0].Tables![1];

        Assert.Equal("", speed.Units);
        Assert.Equal(["Metric", "Standard"], speed.Scalings!.Select(s => s.Name));
        Assert.Equal(50m, speed.Scalings![0].FineIncrement);
    }

    [Fact]
    public void Load_StaticAxis_KeepsItsLabelsTrimmed()
    {
        Table limit = Base.Tables[1];
        Assert.True(limit.BeforeRam);
        Assert.Equal("Static Y Axis", limit.Tables![0].Type);
        Assert.Equal(["Low", "High"], limit.Tables[0].Data);

        Table speeds = Base.Tables[2];
        Assert.Equal("Static X Axis", speeds.Type);
        Assert.Equal(["100", "200"], speeds.Data);
    }

    [Fact]
    public void Load_Switch_KeepsItsStates()
    {
        Table sample = Base.Tables[3];

        Assert.Equal("Switch", sample.Type);
        Assert.Equal("Turns the made-up thing on.", sample.Description);
        Assert.Equal([new State { Name = "on", Data = "00 01" }, new State { Name = "off", Data = "00 00" }], sample.States!);
    }

    [Fact]
    public void Load_MissingThings_AreNull()
    {
        Table sample = Base.Tables[3];

        Assert.Null(sample.StorageType);
        Assert.Null(sample.Scalings);
        Assert.Null(sample.Tables);
        Assert.Null(sample.Data);
        Assert.Null(Base.RomId!.InternalIdAddress);
    }

    [Fact]
    public void Load_ARomOnItsOwn_WithoutRoms_Works()
    {
        RomDefinition definition = LoadText("""<rom><romid><xmlid>ALONE</xmlid></romid><table name="A" /></rom>""");

        Assert.Equal("ALONE", Assert.Single(definition.Roms).RomId!.XmlId);
        Assert.Equal("A", Assert.Single(definition.Roms[0].Tables).Name);
    }

    [Fact]
    public void Load_UnknownAttribute_FailsWithTheLineNumber()
    {
        var ex = Assert.Throws<RomXmlException>(() => LoadText("<roms>\n<rom>\n<table name=\"A\" colour=\"red\" />\n</rom>\n</roms>"));

        Assert.Equal("Line 3, <table name=\"A\">: Unknown attribute colour=\"red\". " +
            "The converter would leave it out of the JSON, so it stops instead.", ex.Message);
    }

    [Fact]
    public void Load_UnknownElement_Fails()
    {
        var ex = Assert.Throws<RomXmlException>(() => LoadText("<roms><rom><romid><author>me</author></romid></rom></roms>"));

        Assert.Contains("<author>: Unknown element inside <romid>.", ex.Message);
    }

    [Fact]
    public void Load_SizeThatIsntANumber_Fails()
    {
        var ex = Assert.Throws<RomXmlException>(() => LoadText("""<roms><rom><table name="A" sizex="lots" /></rom></roms>"""));

        Assert.Contains("sizex=\"lots\" should be a whole number.", ex.Message);
    }

    [Fact]
    public void Load_OtherRoot_Fails()
    {
        var ex = Assert.Throws<RomXmlException>(() => LoadText("<logger />"));

        Assert.Contains("This isn't an ECU definition file.", ex.Message);
    }
}
