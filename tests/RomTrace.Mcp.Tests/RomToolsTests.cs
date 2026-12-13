using System.Text.Json;
using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp.Tests;

public sealed class RomToolsTests : IDisposable
{
    private readonly TestFolders _folders = new();
    private readonly TestAgent _agent;

    public RomToolsTests()
    {
        _agent = new TestAgent(_folders, _folders.Roms);
    }

    public void Dispose() => _folders.Dispose();

    // Opens a made-up ROM as rom-1, before whatever is asked next.
    private TestAgent WithRomOpen()
    {
        string path = _folders.WriteRom("a.bin");
        return _agent.Then("open_rom", new { path });
    }

    private static List<string?> Texts(JsonElement list) => list.EnumerateArray().Select(item => item.GetString()).ToList();

    [Fact]
    public void ListRoms_GivesFullPaths_AndSearches()
    {
        string first = _folders.WriteRom("a.bin");
        string second = _folders.WriteRom(Path.Combine("Forester", "b.hex"));
        _folders.WriteRom(Path.Combine(_folders.Outside, "c.bin"));

        Assert.Equal([first, second], Texts(_agent.Ask("list_roms").GetProperty("roms")));
        Assert.Equal([second], Texts(_agent.Ask("list_roms", new { search = "forester" }).GetProperty("roms")));
    }

    [Fact]
    public void ListRoms_Gives100AtATime()
    {
        for (int i = 0; i < 101; i++)
        {
            _folders.WriteRom($"{i}.bin", []);
        }

        Assert.Equal(101, _agent.Ask("list_roms").GetProperty("next").GetInt32());
        Assert.Equal(1, _agent.Ask("list_roms", new { from = 101 }).GetProperty("roms").GetArrayLength());
    }

    [Fact]
    public void ListRoms_SaysWhichFoldersArentThere_AndThatNoneAreAllowed()
    {
        string gone = Path.Combine(_folders.Roms, "gone");

        Assert.Equal([gone], Texts(new TestAgent(_folders, gone).Ask("list_roms").GetProperty("foldersNotThere")));
        Assert.Contains("hasn't allowed any ROM folder", new TestAgent(_folders).AskAndFail("list_roms"));
    }

    [Fact]
    public void OpenRom_SaysWhatItIs()
    {
        string path = _folders.WriteRom("a.bin");

        JsonElement answer = _agent.Ask("open_rom", new { path });

        Assert.Equal("rom-1", answer.GetProperty("romId").GetString());
        Assert.Equal(path, answer.GetProperty("path").GetString());
        Assert.Equal("MADEUP01", answer.GetProperty("idInRom").GetString());
        Assert.Equal("SAMPLE_CAR_99", answer.GetProperty("definitionId").GetString());
        Assert.NotEqual("", answer.GetProperty("car").GetString());
        Assert.Equal("32-bit", answer.GetProperty("ecu").GetString());
        Assert.Contains("made-up.json", answer.GetProperty("definition").GetString());
        Assert.Equal(5, answer.GetProperty("tables").GetInt32());
        Assert.Equal(1, answer.GetProperty("tablesThatCantBeUsed").GetInt32());
        Assert.Contains("Past The End", answer.GetProperty("whyTheyCant")[0].GetString());
        Assert.Contains("good", answer.GetProperty("checksums").GetString());
        Assert.False(answer.TryGetProperty("warnings", out _));
        Assert.False(answer.GetProperty("wasAlreadyOpen").GetBoolean());
        Assert.Equal(0, answer.GetProperty("changes").GetInt32());
    }

    [Fact]
    public void OpenRom_WithWrongChecksums_Opens_WithAWarning()
    {
        byte[] bytes = TestFolders.RomBytes();
        bytes[0x100]++;

        JsonElement answer = _agent.Ask("open_rom", new { path = _folders.WriteRom("a.bin", bytes) });

        Assert.Contains("wrong", answer.GetProperty("checksums").GetString());
        Assert.Contains("bad read", answer.GetProperty("warnings")[0].GetString());
    }

    [Fact]
    public void OpenRom_OfA16BitEcu_SaysItsChecksumsArentChecked()
    {
        _folders.MakeDefinitions16Bit();

        JsonElement answer = _agent.Ask("open_rom", new { path = _folders.WriteRom("a.bin") });

        Assert.Equal("16-bit", answer.GetProperty("ecu").GetString());
        Assert.Contains("16-bit ECU's checksum", answer.GetProperty("checksums").GetString());
    }

    [Fact]
    public void OpeningARomThatsOpen_GivesTheSameRomId()
    {
        string path = _folders.WriteRom("a.bin");
        string other = _folders.WriteRom("b.bin");

        JsonElement again = _agent.Then("open_rom", new { path }).Then("open_rom", new { path = other }).Ask("open_rom", new { path });

        Assert.Equal("rom-1", again.GetProperty("romId").GetString());
        Assert.True(again.GetProperty("wasAlreadyOpen").GetBoolean());
    }

    [Fact]
    public void ARomThatChangedOnDisk_IsReadAgain_UnderANewRomId()
    {
        var tools = new RomToolCaller(_folders);
        string path = _folders.WriteRom("a.bin");
        tools.Call("open_rom", new { path });
        // With as many open as there may be, as the new one takes the old one's place.
        for (int i = 0; i < 3; i++)
        {
            tools.Call("open_rom", new { path = _folders.WriteRom($"other{i}.bin") });
        }
        byte[] bytes = TestFolders.RomBytes();
        bytes[0x1000] = 99;
        _folders.WriteRom("a.bin", bytes);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

        JsonElement again = tools.Call("open_rom", new { path });

        Assert.Equal("rom-5", again.GetProperty("romId").GetString());
        Assert.Contains("rom-1 is closed", again.GetProperty("note").GetString());
        Assert.Throws<ToolException>(() => tools.Call("list_tables", new { romId = "rom-1" }));
        JsonElement table = tools.Call("read_table", new { romId = "rom-5", table = "Big Map", range = new { toX = 1, toY = 1 } });
        Assert.Equal("[[99]]", table.GetProperty("rows").GetRawText());
    }

    [Fact]
    public void ARomThatChangedOnDisk_ButCantBeRead_LeavesTheOldOneOpen()
    {
        var tools = new RomToolCaller(_folders);
        string path = _folders.WriteRom("a.bin");
        tools.Call("open_rom", new { path });
        File.Delete(path);

        Assert.Throws<ToolException>(() => tools.Call("open_rom", new { path }));

        tools.Call("list_tables", new { romId = "rom-1" });
    }

    [Fact]
    public void Only4Roms_CanBeOpenAtOnce()
    {
        for (int i = 1; i <= 4; i++)
        {
            _agent.Then("open_rom", new { path = _folders.WriteRom($"{i}.bin") });
        }

        string error = _agent.AskAndFail("open_rom", new { path = _folders.WriteRom("5.bin") });
        Assert.Contains("4 ROMs", error);
        Assert.Contains("close_rom", error);
    }

    [Fact]
    public void ARomOutsideTheFolders_IsntOpened()
    {
        string outside = _folders.WriteRom(Path.Combine(_folders.Outside, "a.bin"));

        Assert.Contains("outside the folders", _agent.AskAndFail("open_rom", new { path = outside }));
        Assert.Contains("hasn't allowed any ROM folder", new TestAgent(_folders).AskAndFail("open_rom", new { path = outside }));
    }

    [Fact]
    public void AFileThatCantBeOpened_IsSaidPlainly()
    {
        string missing = Path.Combine(_folders.Roms, "gone.bin");
        string empty = _folders.WriteRom("empty.bin", []);
        string unknown = _folders.WriteRom("other.bin", new byte[1000]);
        string tooBig = _folders.WriteRom("big.bin", new byte[9 * 1024 * 1024]);

        foreach (string path in new[] { missing, empty, unknown, tooBig })
        {
            Assert.NotEqual("", _agent.AskAndFail("open_rom", new { path }));
            Assert.Equal("", _agent.Log); // so it wasn't an unexpected error
        }
        Assert.Contains("too big", _agent.AskAndFail("open_rom", new { path = tooBig }));
    }

    [Fact]
    public void ARomInSeveralDefinitionFiles_IsWarnedOf()
    {
        File.Copy(Path.Combine(_folders.Definitions, "made-up.json"), Path.Combine(_folders.Definitions, "made-up 2.json"));

        JsonElement answer = _agent.Ask("open_rom", new { path = _folders.WriteRom("a.bin") });

        Assert.Equal(1, answer.GetProperty("alsoInDefinitions").GetArrayLength());
        Assert.Contains("1 other definition file has this ROM too", answer.GetProperty("warnings")[0].GetString());
    }

    [Fact]
    public void ABrokenDefinitionFile_IsNamed_WithWhatsWrong()
    {
        File.WriteAllText(Path.Combine(_folders.Definitions, "broken.json"), """{ "formatVersion": 999, "roms": [] }""");

        JsonElement answer = _agent.Ask("open_rom", new { path = _folders.WriteRom("a.bin") });
        string error = _agent.AskAndFail("open_rom", new { path = _folders.WriteRom("other.bin", new byte[1000]) });

        Assert.Contains("broken.json", answer.GetProperty("warnings")[0].GetString());
        Assert.Contains("broken.json", error);
        Assert.DoesNotContain("own log says why", error);
    }

    [Fact]
    public void ListTables_GivesTheCategories_AndPicksTables()
    {
        JsonElement all = WithRomOpen().Ask("list_tables", new { romId = "rom-1" });

        Assert.Equal("MADEUP01", all.GetProperty("idInRom").GetString());
        Assert.Equal(5, all.GetProperty("total").GetInt32());
        Assert.Contains(all.GetProperty("categories").EnumerateArray(), category => category.GetRawText() == """{"category":"Timing","tables":2}""");
        Assert.Contains(all.GetProperty("tables").EnumerateArray(),
            table => table.GetRawText() == """{"name":"Sample Timing","category":"Timing","kind":"3D","sizeX":3,"sizeY":2,"units":"degrees"}""");

        JsonElement some = WithRomOpen().Ask("list_tables", new { romId = "rom-1", category = "timing", search = "TRIM" });
        Assert.Equal("Sample Timing Trim", Assert.Single(some.GetProperty("tables").EnumerateArray()).GetProperty("name").GetString());
    }

    [Fact]
    public void ReadTable_GivesAxesUnitsLimitsAndValues()
    {
        JsonElement table = WithRomOpen().Ask("read_table", new { romId = "rom-1", table = "sample timing" });

        Assert.Equal("rom-1", table.GetProperty("romId").GetString());
        Assert.Equal("Sample Timing", table.GetProperty("table").GetString());
        Assert.Equal("degrees", table.GetProperty("units").GetString());
        Assert.Equal(-10, table.GetProperty("min").GetDouble());
        Assert.Equal(50, table.GetProperty("max").GetDouble());
        Assert.False(table.TryGetProperty("limits", out _));
        Assert.Equal("[[0,5,10],[15,20,25]]", table.GetProperty("rows").GetRawText());
        // A float's 1.1 is really 1.10000002384.
        Assert.Equal("[0.5,1.1,1.5]", table.GetProperty("xAxis").GetProperty("values").GetRawText());
        Assert.Equal("[1000,2000]", table.GetProperty("yAxis").GetProperty("values").GetRawText());
        Assert.Contains("no min or max", table.GetProperty("yAxis").GetProperty("limits").GetString());
    }

    [Fact]
    public void ReadTable_WithARange_GivesOnlyThoseCells_CountedFrom1()
    {
        JsonElement table = WithRomOpen().Ask("read_table", new { romId = "rom-1", table = "Sample Timing", range = new { fromX = 2, fromY = 2, toY = 2 } });

        Assert.Equal("[[20,25]]", table.GetProperty("rows").GetRawText());
        Assert.Equal("[1.1,1.5]", table.GetProperty("xAxis").GetProperty("values").GetRawText());
        Assert.Equal("[2000]", table.GetProperty("yAxis").GetProperty("values").GetRawText());
        Assert.Equal(3, table.GetProperty("toX").GetInt32());
    }

    [Fact]
    public void ReadTable_WithCellsOutsideTheTable_IsRefused()
    {
        string Refused(object range) => WithRomOpen().AskAndFail("read_table", new { romId = "rom-1", table = "Sample Timing", range });

        Assert.Contains("\"toX\" must be a whole number, from 1 to 3", Refused(new { toX = 4 }));
        Assert.Contains("\"fromY\" must be", Refused(new { fromY = 0 }));
        Assert.Contains("\"fromX\" must be", Refused(new { fromX = 1.5 }));
        Refused(new { fromX = 3, toX = 2 });
        Assert.Equal("", _agent.Log);
    }

    [Fact]
    public void ReadTable_OfOver1500Cells_NeedsARange()
    {
        Assert.Contains("2500 cells", WithRomOpen().AskAndFail("read_table", new { romId = "rom-1", table = "Big Map" }));

        JsonElement part = WithRomOpen().Ask("read_table", new { romId = "rom-1", table = "Big Map", range = new { fromY = 21 } });
        Assert.Equal(30, part.GetProperty("rows").GetArrayLength());
        Assert.Equal(20, part.GetProperty("rows")[0][0].GetDouble());
    }

    [Fact]
    public void ReadTable_GivesNullForWhatIsntANumber_7Digits_AndAnAxisOfLabels()
    {
        JsonElement table = WithRomOpen().Ask("read_table", new { romId = "rom-1", table = "Sample Timing Trim" });

        Assert.Equal("[[null,0.3333333]]", table.GetProperty("rows").GetRawText());
        Assert.Equal("gear", table.GetProperty("xAxis").GetProperty("units").GetString());
        Assert.Equal("""["Low","High"]""", table.GetProperty("xAxis").GetProperty("labels").GetRawText());
        Assert.Contains("no min or max", table.GetProperty("limits").GetString());
    }

    [Fact]
    public void ASwitch_AndTheChecksums_CanBeRead()
    {
        JsonElement onOff = WithRomOpen().Ask("read_table", new { romId = "rom-1", table = "Sample Switch" });
        Assert.Equal("on", onOff.GetProperty("state").GetString());
        Assert.Equal(["on", "off"], Texts(onOff.GetProperty("states")));

        JsonElement checksums = WithRomOpen().Ask("read_table", new { romId = "rom-1", table = "Checksum Fix" });
        Assert.Equal("checksums", checksums.GetProperty("kind").GetString());
    }

    [Fact]
    public void AWrongTableName_IsAnsweredWithNearOnes()
    {
        string error = WithRomOpen().AskAndFail("read_table", new { romId = "rom-1", table = "Timing Trim Map" });

        // The one sharing the most words comes first.
        int trim = error.IndexOf("Sample Timing Trim", StringComparison.Ordinal);
        int bigMap = error.IndexOf("Big Map", StringComparison.Ordinal);
        Assert.True(trim >= 0 && trim < bigMap, error);
        Assert.DoesNotContain("Switch", error);
        Assert.Contains("list_tables", WithRomOpen().AskAndFail("read_table", new { romId = "rom-1", table = "xyz" }));
    }

    [Fact]
    public void TwoTablesWithOneName_AreSaid()
    {
        _folders.ChangeDefinitions("\"Sample Timing Trim\"", "\"Sample Timing \"");

        JsonElement table = WithRomOpen().Ask("read_table", new { romId = "rom-1", table = "Sample Timing" });

        Assert.Contains("2 tables", table.GetProperty("warning").GetString());
        Assert.Equal("3D", table.GetProperty("kind").GetString());
    }

    [Fact]
    public void ARomThatIsntOpen_IsSaid()
    {
        Assert.Contains("\"rom-1\"", _agent.AskAndFail("list_tables", new { romId = "rom-1" }));
        Assert.Contains("\"rom-2\"", WithRomOpen().AskAndFail("read_table", new { romId = "rom-2", table = "Big Map" }));
    }
}
