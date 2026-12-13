using System.Buffers.Binary;
using System.Text.Json;
using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp.Tests;

public sealed class RomChangeToolsTests : IDisposable
{
    private const string Cells = "cells";

    private readonly TestFolders _folders = new();

    public void Dispose() => _folders.Dispose();

    // Opens a made-up ROM as rom-1.
    private RomToolCaller OpenRom(byte[]? bytes = null)
    {
        var tools = new RomToolCaller(_folders);
        tools.Call("open_rom", new { path = _folders.WriteRom("a.bin", bytes) });
        return tools;
    }

    private static JsonElement Change(RomToolCaller tools, string table, string part, string way, double amount) =>
        tools.Call("change_table", new { romId = "rom-1", table, part, way, amount });

    private static string RowsOf(RomToolCaller tools, string table) =>
        tools.Call("read_table", new { romId = "rom-1", table }).GetProperty("rows").GetRawText();

    private static string AxisOf(RomToolCaller tools, string table, string axis) =>
        tools.Call("read_table", new { romId = "rom-1", table }).GetProperty(axis).GetProperty("values").GetRawText();

    private static int ChangesIn(RomToolCaller tools) =>
        tools.Call("list_changes", new { romId = "rom-1" }).GetProperty("changesInRom").GetInt32();

    private static List<string?> Texts(JsonElement list) => list.EnumerateArray().Select(item => item.GetString()).ToList();

    [Theory]
    [InlineData("set", 12, "[[12,12,12],[12,12,12]]")]
    [InlineData("add", -1, "[[-1,4,9],[14,19,24]]")]
    [InlineData("multiply", 1.1, "[[0,5.5,11],[16.5,22,27.5]]")]
    public void CellsCanBeSetAddedToAndMultiplied(string way, double amount, string rows)
    {
        RomToolCaller tools = OpenRom();

        Change(tools, "Sample Timing", Cells, way, amount);

        Assert.Equal(rows, RowsOf(tools, "Sample Timing"));
    }

    [Theory]
    [InlineData("x", "set", 2, "xAxis", "[2,2,2]")]
    [InlineData("x", "add", 0.5, "xAxis", "[1,1.6,2]")]
    [InlineData("x", "multiply", 2, "xAxis", "[1,2.2,3]")]
    [InlineData("y", "set", 1500, "yAxis", "[1500,1500]")]
    [InlineData("y", "add", 500, "yAxis", "[1500,2500]")]
    [InlineData("y", "multiply", 1.5, "yAxis", "[1500,3000]")]
    public void AxesCanBeSetAddedToAndMultiplied(string part, string way, double amount, string axis, string values)
    {
        RomToolCaller tools = OpenRom();

        Change(tools, "Sample Timing", part, way, amount);

        Assert.Equal(values, AxisOf(tools, "Sample Timing", axis));
        Assert.Equal("[[0,5,10],[15,20,25]]", RowsOf(tools, "Sample Timing"));
    }

    [Fact]
    public void AnAnswer_NamesTheRom_AndGivesOldAndNewValues_CountedFrom1()
    {
        JsonElement answer = OpenRom().Call("change_table",
            new { romId = "rom-1", table = "Sample Timing", part = Cells, way = "add", amount = -1, range = new { fromX = 2, fromY = 2 } });

        Assert.Equal("rom-1", answer.GetProperty("romId").GetString());
        Assert.Equal("MADEUP01", answer.GetProperty("idInRom").GetString());
        Assert.Equal("""[{"x":2,"y":2,"old":20,"new":19},{"x":3,"y":2,"old":25,"new":24}]""", answer.GetProperty("values").GetRawText());
        Assert.Equal(2, answer.GetProperty("changed").GetInt32());
        Assert.Equal(0, answer.GetProperty("keptToALimit").GetInt32());
        Assert.Equal(0, answer.GetProperty("pastALimit").GetInt32());
        Assert.Equal(2, answer.GetProperty("changesInRom").GetInt32());
        Assert.Equal(50, answer.GetProperty("max").GetDouble());
        Assert.False(answer.TryGetProperty("alsoChanged", out _));
    }

    [Fact]
    public void AChange_IsOnlyInMemory()
    {
        RomToolCaller tools = OpenRom();

        Change(tools, "Sample Timing", Cells, "set", 12);

        Assert.Equal(TestFolders.RomBytes(), File.ReadAllBytes(Path.Combine(_folders.Roms, "a.bin")));
        Assert.Single(Directory.GetFiles(_folders.Roms));
    }

    [Theory]
    [InlineData("set", 1000, "[[50,50,50],[50,50,50]]")]
    [InlineData("set", -1000, "[[-10,-10,-10],[-10,-10,-10]]")]
    [InlineData("add", 40, "[[40,45,50],[50,50,50]]")]
    [InlineData("multiply", 1e300, "[[0,50,50],[50,50,50]]")]
    public void LimitsHold_EvenWhenSettingsSayToIgnoreThem(string way, double amount, string rows)
    {
        _folders.WriteSettings(_folders.Logs, ignoreDefinitionLimits: true);
        RomToolCaller tools = OpenRom();

        JsonElement answer = Change(tools, "Sample Timing", Cells, way, amount);

        Assert.Equal(rows, RowsOf(tools, "Sample Timing"));
        Assert.True(answer.GetProperty("keptToALimit").GetInt32() > 0);
        Assert.Equal(0, answer.GetProperty("pastALimit").GetInt32());
    }

    [Fact]
    public void ACellPastALimitAlready_CanStayOrComeBack_ButNeverGoFurther()
    {
        byte[] bytes = TestFolders.RomBytes();
        bytes[0x100] = 140; // 60 degrees, with a max of 50
        RomToolCaller tools = OpenRom(bytes);
        JsonElement FirstCell(double amount) => tools.Call("change_table",
            new { romId = "rom-1", table = "Sample Timing", part = Cells, way = "add", amount, range = new { toX = 1, toY = 1 } });

        JsonElement further = FirstCell(5);
        JsonElement back = FirstCell(-5);

        Assert.Equal("""[{"x":1,"y":1,"old":60,"new":60}]""", further.GetProperty("values").GetRawText());
        Assert.Equal(0, further.GetProperty("changed").GetInt32());
        Assert.Equal(1, further.GetProperty("pastALimit").GetInt32());
        Assert.Equal("""[{"x":1,"y":1,"old":60,"new":55}]""", back.GetProperty("values").GetRawText());
        Assert.Equal(1, back.GetProperty("pastALimit").GetInt32());
    }

    [Fact]
    public void ATableWithNoLimits_IsSaidSo_AndIsKeptToWhatTheRomCanStore()
    {
        RomToolCaller tools = OpenRom();

        JsonElement answer = tools.Call("change_table",
            new { romId = "rom-1", table = "Big Map", part = Cells, way = "set", amount = 300, range = new { toX = 1, toY = 1 } });

        Assert.Contains("no min or max", answer.GetProperty("limits").GetString());
        Assert.Equal(255, answer.GetProperty("values")[0].GetProperty("new").GetDouble());
        Assert.Equal(1, answer.GetProperty("keptToALimit").GetInt32());
    }

    [Theory]
    [InlineData("1e999")]
    [InlineData("-1e999")]
    [InlineData("NaN")]
    [InlineData("\"NaN\"")]
    [InlineData("\"5\"")]
    [InlineData("null")]
    public void AnAmountThatIsntANumber_ChangesNothing(string amount)
    {
        // As text, as 1e999 can't be written any other way.
        string path = JsonSerializer.Serialize(_folders.WriteRom("a.bin"));
        string open = $$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"open_rom","arguments":{"path":{{path}} } } }""";
        string change = $$"""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"change_table","arguments":{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":{{amount}} } } }""";
        const string list = """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"list_changes","arguments":{"romId":"rom-1"}}}""";

        var agent = new TestAgent(_folders, _folders.Roms);
        List<JsonElement> answers = agent.Send(open, change, list);

        bool wasRefused = answers[1].TryGetProperty("error", out _) || answers[1].GetProperty("result").GetProperty("isError").GetBoolean();
        Assert.True(wasRefused, answers[1].GetRawText());
        Assert.Contains("\\\"changesInRom\\\":0", answers[2].GetRawText().Replace("\\u0022", "\\\""));
        Assert.Equal("", agent.Log);
    }

    [Fact]
    public void ARefusedChange_ChangesNothing_EvenTheCellsThatCouldHaveChanged()
    {
        byte[] bytes = TestFolders.RomBytes();
        bytes[0x110] = 4; // 1/4
        bytes[0x111] = 2; // 1/2
        RomToolCaller tools = OpenRom(bytes);

        // The first cell could change. The second would be 0, and there's no x that makes 1/x 0.
        string error = Refused(tools, new { romId = "rom-1", table = "Sample Timing Trim", part = Cells, way = "add", amount = -0.5 });

        Assert.Contains("Nothing was changed", error);
        Assert.Equal("[[0.25,0.5]]", RowsOf(tools, "Sample Timing Trim"));
        Assert.Equal(0, ChangesIn(tools));
    }

    [Fact]
    public void ATableThatCantBeTurnedBackIntoStoredNumbers_IsRefused()
    {
        _folders.ChangeDefinitions("\"toByte\": \"(x+10)/.5\", ", "");
        RomToolCaller tools = OpenRom();

        Assert.Contains("can't be changed", Refused(tools, new { romId = "rom-1", table = "Sample Timing", part = Cells, way = "set", amount = 1 }));
        Assert.Equal(0, ChangesIn(tools));
    }

    private static string Refused(RomToolCaller tools, object arguments) =>
        Assert.Throws<ToolException>(() => tools.Call("change_table", arguments)).Message;

    [Fact]
    public void WrongArguments_AreRefused_AndChangeNothing()
    {
        RomToolCaller tools = OpenRom();
        const string timing = "Sample Timing";

        Assert.Contains("\"toX\" must be a whole number, from 1 to 3", Refused(tools, new { romId = "rom-1", table = timing, part = Cells, way = "set", amount = 1, range = new { toX = 4 } }));
        Assert.Contains("\"fromY\" must be", Refused(tools, new { romId = "rom-1", table = timing, part = Cells, way = "set", amount = 1, range = new { fromY = 0 } }));
        // An axis across the top has one row, and one down the side has one column.
        Assert.Contains("\"toY\" must be", Refused(tools, new { romId = "rom-1", table = timing, part = "x", way = "set", amount = 1, range = new { toY = 2 } }));
        Assert.Contains("\"toX\" must be", Refused(tools, new { romId = "rom-1", table = timing, part = "y", way = "set", amount = 1, range = new { toX = 2 } }));
        Assert.Contains("ends before it starts", Refused(tools, new { romId = "rom-1", table = timing, part = Cells, way = "set", amount = 1, range = new { fromX = 3, toX = 2 } }));
        Assert.Contains("\"way\" must be", Refused(tools, new { romId = "rom-1", table = timing, part = Cells, way = "divide", amount = 1 }));
        Assert.Contains("\"part\" must be", Refused(tools, new { romId = "rom-1", table = timing, part = "z", way = "set", amount = 1 }));
        Assert.Contains("\"amount\" is needed", Refused(tools, new { romId = "rom-1", table = timing, part = Cells, way = "set" }));
        Assert.Contains("no table", Refused(tools, new { romId = "rom-1", table = "Gone", part = Cells, way = "set", amount = 1 }));
        Assert.Contains("no x axis", Refused(tools, new { romId = "rom-1", table = "Sample Timing Trim", part = "x", way = "set", amount = 1 }));
        Assert.Contains("no y axis", Refused(tools, new { romId = "rom-1", table = "Big Map", part = "y", way = "set", amount = 1 }));
        Assert.Equal(0, ChangesIn(tools));
    }

    [Fact]
    public void ASwitch_TheChecksums_AndATableWithAnothersName_ArentChanged()
    {
        _folders.ChangeDefinitions("\"Sample Timing Trim\"", "\"Sample Timing \"");
        RomToolCaller tools = OpenRom();

        Assert.Contains("is a switch", Refused(tools, new { romId = "rom-1", table = "Sample Switch", part = Cells, way = "set", amount = 0 }));
        Assert.Contains("checksums", Refused(tools, new { romId = "rom-1", table = "Checksum Fix", part = Cells, way = "set", amount = 0 }));
        Assert.Contains("2 tables", Refused(tools, new { romId = "rom-1", table = "Sample Timing", part = Cells, way = "set", amount = 0 }));
        Assert.Equal(0, ChangesIn(tools));
    }

    [Fact]
    public void Over500Values_NeedARange()
    {
        RomToolCaller tools = OpenRom();
        Assert.Contains("2500 values", Refused(tools, new { romId = "rom-1", table = "Big Map", part = Cells, way = "set", amount = 60 }));

        JsonElement answer = tools.Call("change_table", new { romId = "rom-1", table = "Big Map", part = Cells, way = "set", amount = 60, range = new { toY = 10 } });

        Assert.Equal(500, answer.GetProperty("changed").GetInt32());
        Assert.Equal(500, answer.GetProperty("values").GetArrayLength());
    }

    [Fact]
    public void ListChanges_Gives250AtATime()
    {
        RomToolCaller tools = OpenRom();
        tools.Call("change_table", new { romId = "rom-1", table = "Big Map", part = Cells, way = "set", amount = 60, range = new { toY = 6 } });

        JsonElement first = tools.Call("list_changes", new { romId = "rom-1" });
        JsonElement second = tools.Call("list_changes", new { romId = "rom-1", from = 251 });

        Assert.Equal(300, first.GetProperty("changesInRom").GetInt32());
        Assert.Equal(250, first.GetProperty("changes").GetArrayLength());
        Assert.Equal(251, first.GetProperty("next").GetInt32());
        Assert.Equal(50, second.GetProperty("changes").GetArrayLength());
    }

    [Fact]
    public void ListChanges_GivesEachChange_AgainstTheRomAsOpened()
    {
        RomToolCaller tools = OpenRom();
        Change(tools, "Sample Timing", "y", "add", 500);
        Change(tools, "Sample Timing", "y", "add", 500);
        tools.Call("change_table", new { romId = "rom-1", table = "Sample Timing", part = Cells, way = "set", amount = 1, range = new { fromX = 3, toY = 1 } });

        JsonElement answer = tools.Call("list_changes", new { romId = "rom-1" });

        Assert.Equal(
            [
                """{"table":"Sample Timing","part":"cells","x":3,"y":1,"old":10,"new":1}""",
                """{"table":"Sample Timing","part":"y","y":1,"old":1000,"new":2000}""",
                """{"table":"Sample Timing","part":"y","y":2,"old":2000,"new":3000}""",
            ],
            answer.GetProperty("changes").EnumerateArray().Select(change => change.GetRawText()));
    }

    [Fact]
    public void ASharedAxis_IsSaid_AndListedUnderBothTables_ButCountedOnce()
    {
        // Big Map gets the axis Sample Timing has down its side, as its own across the top.
        _folders.ChangeDefinitions("\"storageAddress\": \"1000\", \"storageType\": \"uint8\", \"sizeX\": 50, \"sizeY\": 50,",
            """
            "storageAddress": "1000", "storageType": "uint8", "sizeX": 2, "sizeY": 50,
            "tables": [{ "type": "X Axis", "name": "Engine Speed", "storageAddress": "F0", "storageType": "uint16", "endian": "big",
              "scalings": [{ "units": "rpm", "expression": "x*2", "toByte": "x/2", "format": "0" }] }],
            """);
        RomToolCaller tools = OpenRom();

        JsonElement answer = tools.Call("change_table",
            new { romId = "rom-1", table = "Sample Timing", part = "y", way = "set", amount = 2500, range = new { fromY = 2 } });
        JsonElement list = tools.Call("list_changes", new { romId = "rom-1" });

        Assert.Equal(["Big Map, x axis"], Texts(answer.GetProperty("alsoChanged")));
        Assert.Equal("[1000,2500]", AxisOf(tools, "Big Map", "xAxis"));
        Assert.Equal(1, list.GetProperty("changesInRom").GetInt32());
        Assert.Equal(2, list.GetProperty("changes").GetArrayLength());
    }

    [Fact]
    public void FullAnswers_ArentTooLongForAnAgentApp()
    {
        // One cell wide, so it has as many axis values as cells, and every number is a long one.
        // All its values are below its min, so each change has a warning.
        const string name = "Made-Up Compensation With A Rather Long Name (Per Cylinder, Bank 1)";
        _folders.ChangeDefinitions("\"name\": \"Big Map\"", $"\"name\": \"{name}\"");
        _folders.ChangeDefinitions("\"storageType\": \"uint8\", \"sizeX\": 50, \"sizeY\": 50,",
            """
            "storageType": "float", "endian": "big", "sizeX": 1, "sizeY": 1500,
            "tables": [{ "type": "Y Axis", "name": "Engine Speed", "storageAddress": "2800", "storageType": "float", "endian": "big",
              "scalings": [{ "units": "rpm", "expression": "x", "toByte": "x", "format": "0" }] }],
            """);
        _folders.ChangeDefinitions("\"toByte\": \"x\", \"format\": \"0\" }]", "\"toByte\": \"x\", \"format\": \"0\", \"min\": 0 }]");
        byte[] bytes = TestFolders.RomBytes();
        for (int i = 0; i < 1500; i++)
        {
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0x1000 + i * 4), -1.234567E-05f);
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0x2800 + i * 4), -1.234567E-05f);
        }
        RomToolCaller tools = OpenRom(bytes);

        JsonElement read = tools.Call("read_table", new { romId = "rom-1", table = name });
        JsonElement changed = tools.Call("change_table", new { romId = "rom-1", table = name, part = Cells, way = "multiply", amount = 0.9, range = new { fromY = 1001 } });
        JsonElement listed = tools.Call("list_changes", new { romId = "rom-1", from = 251 });

        Assert.Equal(1500, read.GetProperty("rows").GetArrayLength());
        Assert.Equal(500, changed.GetProperty("changed").GetInt32());
        Assert.Equal(250, listed.GetProperty("changes").GetArrayLength());
        Assert.True(listed.GetProperty("changes")[0].TryGetProperty("warning", out _));
        Assert.InRange(read.GetRawText().Length, 1, 60_000);
        Assert.InRange(changed.GetRawText().Length, 1, 60_000);
        Assert.InRange(listed.GetRawText().Length, 1, 60_000);
    }

    [Fact]
    public void AChange_ToASwitchInTheSameBytes_IsRefused_OnlyIfItReallyChanges()
    {
        // The trim's two cells are now Sample Timing's last, and the switch is its first two.
        _folders.ChangeDefinitions("\"storageAddress\": \"110\"", "\"storageAddress\": \"104\"");
        _folders.ChangeDefinitions("\"storageAddress\": \"1A0\"", "\"storageAddress\": \"100\"");
        RomToolCaller tools = OpenRom();
        JsonElement Set(int x, int y, double amount) => tools.Call("change_table",
            new { romId = "rom-1", table = "Sample Timing", part = Cells, way = "set", amount, range = new { fromX = x, toX = x, fromY = y, toY = y } });

        Assert.Equal(["Sample Timing Trim"], Texts(Set(2, 2, 7).GetProperty("alsoChanged")));
        Assert.False(Set(3, 1, 7).TryGetProperty("alsoChanged", out _));
        // Set to what it is already, so the switch isn't changed either.
        Assert.Equal(0, Set(1, 1, 0).GetProperty("changed").GetInt32());

        // Every cell, though only the first two are the switch's.
        string error = Refused(tools, new { romId = "rom-1", table = "Sample Timing", part = Cells, way = "set", amount = 9 });

        Assert.Contains("Nothing was changed", error);
        Assert.Contains("\"Sample Switch\", a switch", error);
        Assert.Equal("[[0,5,7],[15,7,25]]", RowsOf(tools, "Sample Timing"));
        Assert.Equal(2, ChangesIn(tools));
    }

    [Theory]
    [InlineData(false, "\"Checksum Fix\"")]
    [InlineData(true, "\"Checksum Fix (found in the ROM)\"")]
    public void AChange_ToTheChecksumsInTheSameBytes_IsRefused(bool onlyInTheRom, string tableName)
    {
        // The trim's two cells are now part of the checksum table's first entry: 1 and 8 in its
        // end address, 0x108.
        _folders.ChangeDefinitions("\"storageAddress\": \"110\"", "\"storageAddress\": \"306\"");
        byte[] bytes = TestFolders.RomBytes();
        if (onlyInTheRom)
        {
            _folders.ChangeDefinitions("\"name\": \"Checksum Fix\", \"category\": \"Checksum Fix\", \"storageAddress\": \"300\"",
                "\"name\": \"Another Switch\", \"category\": \"Switches\", \"storageAddress\": \"1B0\"");
            _folders.ChangeDefinitions("\"memModel\": \"SH7058\"", "\"memModel\": \"SH7058\", \"checksumModule\": \"subarudbw\"");
            // Unused entries after the real one, as it isn't taken for a checksum table without.
            for (int entry = 1; entry <= 5; entry++)
            {
                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x300 + entry * 12 + 8), 0x5AA5A55A);
            }
        }
        RomToolCaller tools = OpenRom(bytes);

        string error = Refused(tools, new { romId = "rom-1", table = "Sample Timing Trim", part = Cells, way = "set", amount = 0.5 });

        Assert.Contains("Nothing was changed", error);
        Assert.Contains(tableName, error);
        Assert.Equal("[[1,0.125]]", RowsOf(tools, "Sample Timing Trim"));
        Assert.Equal(0, ChangesIn(tools));
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"min\": 0")]
    public void AValue_ThatWouldntBeANumberOnceStored_IsRefused(string limits)
    {
        // In 1/x, a big value is stored as a small number, and 1000 as 0.001, which rounds to 0.
        _folders.ChangeDefinitions("\"expression\": \"1/x\", \"toByte\": \"1/x\", \"format\": \"0.00\"", $"\"expression\": \"1/x\", \"toByte\": \"1/x\", \"format\": \"0.00\"{limits}");
        RomToolCaller tools = OpenRom();
        object SetSecond(double amount) => new { romId = "rom-1", table = "Sample Timing Trim", part = Cells, way = "set", amount, range = new { fromX = 2 } };

        string error = Refused(tools, SetSecond(1000));

        Assert.Contains("Nothing was changed", error);
        Assert.Contains("\"Sample Timing Trim\" at x 2", error);
        Assert.Contains("not a number", error);
        Assert.Equal("[[null,0.3333333]]", RowsOf(tools, "Sample Timing Trim"));
        Assert.Equal(0, ChangesIn(tools));
        // The cell that wasn't a number already can be made one.
        tools.Call("change_table", new { romId = "rom-1", table = "Sample Timing Trim", part = Cells, way = "set", amount = 0.5, range = new { toX = 1 } });
        Assert.Equal("[[0.5,0.3333333]]", RowsOf(tools, "Sample Timing Trim"));
    }

    [Theory]
    [InlineData("\"format\": \"0.00\"")]
    [InlineData("\"min\": 0")]
    public void AChange_ThatLeavesASharedValueNotANumber_IsRefused(string limits)
    {
        PutTheTrimInTheTimingsCells("1/x", limits);
        RomToolCaller tools = OpenRom();

        // -10 degrees is stored as 0.
        string error = Refused(tools, OneCell(1, "set", -10));

        Assert.Contains("Nothing was changed", error);
        Assert.Contains("\"Sample Timing Trim\" at x 1", error);
        Assert.Contains("not a number", error);
        Assert.Equal("[[0,5,10],[15,20,25]]", RowsOf(tools, "Sample Timing"));
        Assert.Equal(0, ChangesIn(tools));
    }

    // Puts Sample Timing Trim in the same bytes as the start of Sample Timing's cells, which are
    // stored 20 and 30 (0 and 5 degrees), with its own formula and limits.
    private void PutTheTrimInTheTimingsCells(string expression, string limits, string storageType = "uint8")
    {
        _folders.ChangeDefinitions("\"storageAddress\": \"110\", \"storageType\": \"uint8\"", $"\"storageAddress\": \"100\", \"storageType\": \"{storageType}\"");
        _folders.ChangeDefinitions("\"expression\": \"1/x\", \"toByte\": \"1/x\"", $"\"expression\": \"{expression}\", \"toByte\": \"x\", {limits}");
    }

    // For Sample Timing, one cell in its first row.
    private static object OneCell(int x, string way, double amount) =>
        new { romId = "rom-1", table = "Sample Timing", part = Cells, way, amount, range = new { fromX = x, toX = x, toY = 1 } };

    [Theory]
    // The same units, with a tighter max or min.
    [InlineData("(x*.5)-10", "\"max\": 10", "uint8", 1, 10, 10.5, "above the definition's max of 10")]
    [InlineData("(x*.5)-10", "\"min\": -5", "uint8", 1, -5, -5.5, "below the definition's min of -5")]
    // Another scale.
    [InlineData("x/10", "\"min\": 1, \"max\": 4", "uint8", 1, 10, 11, "above the definition's max of 4")]
    // Falling scales, where more timing is a smaller value.
    [InlineData("100-x", "\"min\": 50, \"max\": 90", "uint8", 1, 15, 16, "below the definition's min of 50")]
    [InlineData("100-x", "\"min\": 50, \"max\": 90", "uint8", 1, -5, -6, "above the definition's max of 90")]
    [InlineData("x*-2", "\"min\": -100", "uint8", 1, 15, 16, "below the definition's min of -100")]
    // Two of the timing's cells make one value here: 20 and 30 are 20 * 256 + 30 = 5150.
    [InlineData("x", "\"max\": 5200", "uint16", 2, 30, 31, "above the definition's max of 5200")]
    // 0/0 isn't a number, so it can't be inside the limits.
    [InlineData("x/x", "\"min\": 0, \"max\": 2", "uint8", 1, -9.5, -10, "not a number")]
    public void AChange_ThatTakesAnotherTablePastItsLimits_IsRefused(
        string expression, string limits, string storageType, int x, double allowed, double refused, string why)
    {
        PutTheTrimInTheTimingsCells(expression, limits, storageType);
        RomToolCaller tools = OpenRom();

        tools.Call("change_table", OneCell(x, "set", allowed));
        string timing = RowsOf(tools, "Sample Timing");
        string trim = RowsOf(tools, "Sample Timing Trim");
        int changes = ChangesIn(tools);
        string error = Refused(tools, OneCell(x, "set", refused));

        Assert.Contains("Nothing was changed", error);
        Assert.Contains("\"Sample Timing Trim\"", error);
        Assert.Contains(why, error);
        // The change that was allowed is still there, and nothing else.
        Assert.Equal(timing, RowsOf(tools, "Sample Timing"));
        Assert.Equal(trim, RowsOf(tools, "Sample Timing Trim"));
        Assert.Equal(changes, ChangesIn(tools));
    }

    [Fact]
    public void AChangeRefusedForOneSharedCell_ChangesNoneOfTheOthers_AndSaysWhere()
    {
        PutTheTrimInTheTimingsCells("(x*.5)-10", "\"min\": -8, \"max\": 10");
        RomToolCaller tools = OpenRom();

        // Every cell could go up by 6 but the second, which would be 11 in the trim.
        string error = Refused(tools, new { romId = "rom-1", table = "Sample Timing", part = Cells, way = "add", amount = 6 });

        Assert.Contains("at x 2, y 1 would go from 5 to 11", error);
        Assert.Contains("min -8, max 10", error);
        Assert.Equal("[[0,5,10],[15,20,25]]", RowsOf(tools, "Sample Timing"));
        Assert.Equal(0, ChangesIn(tools));
    }

    [Fact]
    public void AChange_ThatTakesASharedAxisPastItsLimits_IsRefused()
    {
        // Big Map has the axis down Sample Timing's side across its top, in thousands, up to 2.2.
        _folders.ChangeDefinitions("\"storageAddress\": \"1000\", \"storageType\": \"uint8\", \"sizeX\": 50, \"sizeY\": 50,",
            """
            "storageAddress": "1000", "storageType": "uint8", "sizeX": 2, "sizeY": 50,
            "tables": [{ "type": "X Axis", "name": "Engine Speed", "storageAddress": "F0", "storageType": "uint16", "endian": "big",
              "scalings": [{ "units": "thousand rpm", "expression": "x/500", "toByte": "x*500", "format": "0.0", "max": 2.2 }] }],
            """);
        RomToolCaller tools = OpenRom();
        object SetSecond(double amount) => new { romId = "rom-1", table = "Sample Timing", part = "y", way = "set", amount, range = new { fromY = 2 } };

        tools.Call("change_table", SetSecond(2200));
        string error = Refused(tools, SetSecond(2500));

        Assert.Contains("\"Big Map, x axis\" (thousand rpm)", error);
        Assert.Contains("at x 2 would go from 2.2 to 2.5", error);
        Assert.Contains("min none, max 2.2", error);
        Assert.Equal("[1000,2200]", AxisOf(tools, "Sample Timing", "yAxis"));
    }

    [Fact]
    public void ASharedValuePastItsLimitsAlready_CanComeBack_ButNotGoFurther_OrPastTheOtherEnd()
    {
        PutTheTrimInTheTimingsCells("(x*.5)-10", "\"min\": -5, \"max\": 10");
        byte[] bytes = TestFolders.RomBytes();
        bytes[0x100] = 60; // 20 degrees: fine for Sample Timing, but the trim's max is 10
        RomToolCaller tools = OpenRom(bytes);

        Assert.Contains("from 20 to 21", Refused(tools, OneCell(1, "add", 1)));
        tools.Call("change_table", OneCell(1, "add", -5));
        // Further than it is now, though not than it was at first.
        Assert.Contains("from 15 to 16", Refused(tools, OneCell(1, "add", 1)));
        Assert.Contains("below", Refused(tools, OneCell(1, "set", -8)));
        // The cell beside it can change, as that one stays as it is.
        tools.Call("change_table", OneCell(2, "set", 7));

        Assert.Equal("[[15,7]]", RowsOf(tools, "Sample Timing Trim"));
        Assert.Equal(2, ChangesIn(tools));
    }

    [Fact]
    public void ListChanges_WarnsOfAValuePastItsOwnTablesLimits_OnlyUnderThatTable()
    {
        PutTheTrimInTheTimingsCells("(x*.5)-10", "\"max\": 10");
        byte[] bytes = TestFolders.RomBytes();
        bytes[0x100] = 60; // 20 degrees, with a max of 10 in the trim
        RomToolCaller tools = OpenRom(bytes);
        tools.Call("change_table", OneCell(1, "add", -5));

        JsonElement answer = tools.Call("list_changes", new { romId = "rom-1" });

        Assert.Equal(
            [
                """{"table":"Sample Timing","part":"cells","x":1,"y":1,"old":20,"new":15}""",
                """{"table":"Sample Timing Trim","part":"cells","x":1,"y":1,"old":20,"new":15,"warning":"The new value is above the definition\u0027s max of 10."}""",
            ],
            answer.GetProperty("changes").EnumerateArray().Select(change => change.GetRawText()));
    }

    [Fact]
    public void AChangedRom_StillSaysItsChecksumsWereGood_WhenOpenedAgain()
    {
        RomToolCaller tools = OpenRom();
        Change(tools, "Sample Timing", Cells, "set", 12);

        JsonElement again = tools.Call("open_rom", new { path = Path.Combine(_folders.Roms, "a.bin") });

        Assert.Equal(6, again.GetProperty("changes").GetInt32());
        Assert.Contains("good", again.GetProperty("checksums").GetString());
        Assert.False(again.TryGetProperty("warnings", out _));
    }

    [Fact]
    public void A16BitRom_CanBeChanged()
    {
        _folders.MakeDefinitions16Bit();
        RomToolCaller tools = OpenRom();

        Change(tools, "Sample Timing", Cells, "set", 100);

        Assert.Equal("[[50,50,50],[50,50,50]]", RowsOf(tools, "Sample Timing"));
        Assert.Equal(6, ChangesIn(tools));
    }

    [Fact]
    public void CloseRom_ThrowsTheChangesAway_AndLeavesTheFileAlone()
    {
        RomToolCaller tools = OpenRom();
        Change(tools, "Sample Timing", Cells, "set", 12);

        JsonElement answer = tools.Call("close_rom", new { romId = "rom-1" });

        Assert.Equal(6, answer.GetProperty("changesThrownAway").GetInt32());
        Assert.Throws<ToolException>(() => tools.Call("list_changes", new { romId = "rom-1" }));
        JsonElement again = tools.Call("open_rom", new { path = Path.Combine(_folders.Roms, "a.bin") });
        Assert.Equal("rom-2", again.GetProperty("romId").GetString());
        Assert.Equal(0, again.GetProperty("changes").GetInt32());
        Assert.Equal(TestFolders.RomBytes(), File.ReadAllBytes(Path.Combine(_folders.Roms, "a.bin")));
    }
}
