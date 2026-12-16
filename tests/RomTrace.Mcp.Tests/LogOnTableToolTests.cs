using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using RomTrace.AgentRom;
using RomTrace.Core;
using RomTrace.Definitions.Json;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Trace;

namespace RomTrace.Mcp.Tests;

/// <summary>
/// A log put on a table: which cells it used, and what was logged in each.
/// </summary>
/// <remarks>
/// Sample Timing is 3 across and 2 down: loads 0.5, 1.1 and 1.5, and 1000 and 2000 rpm. Its axes
/// have no logger IDs, so the log's values are found by name.
/// </remarks>
public sealed class LogOnTableToolTests : IAsyncLifetime
{
    private const string Timing = "Sample Timing";
    private const string Heading = "Time,Elapsed (ms),Engine Speed (rpm),Engine Load (g/rev),Feedback Knock Correction (degrees),Air Fuel Ratio (AFR)";
    private const string PastTheEnd = "{ \"type\": \"2D\", \"name\": \"Past The End\"";
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(10);

    private readonly TestFolders _folders = new();
    private readonly string _rom;

    // RomTrace itself, with the ROM open, for the tests that need it.
    private readonly List<RomMessage> _sent = [];
    private readonly RomSession _session;
    private readonly AgentAccess _access;
    private readonly AgentLink _link;

    public LogOnTableToolTests()
    {
        _rom = _folders.WriteRom("test.bin");
        _session = new RomSession(() => _folders.Definitions, [new JsonDefinitionFormat()], dialogs: null,
            knockSettings: () => new KnockSettings(), loggerDefinitionsPath: () => Path.Combine(_folders.LoggerDefinitions, "logger.json"));
        _session.Send += _sent.Add;
        _access = new AgentAccess(_session, longestWait: LongWait);
        _link = new AgentLink(_access, _folders.LinkName, "1.2.3");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _link.CloseAsync();
        _folders.Dispose();
    }

    // Writes a log with a row every 100 ms. Each row is "rpm,load,knock,afr".
    private string WriteRows(params string[] rows) => WriteRowsUnder(Heading, rows);

    private string WriteRowsUnder(string heading, params string[] rows)
    {
        var lines = new List<string> { heading };
        for (int i = 0; i < rows.Length; i++)
        {
            lines.Add($"2026-01-01 10:00:00.000,{i * 100},{rows[i]}");
        }
        File.WriteAllLines(Path.Combine(_folders.Logs, "made-up.csv"), lines);
        return "made-up.csv";
    }

    private TestAgent AgentWithCopy() => new TestAgent(_folders, _folders.Roms).Then("open_rom", new { path = _rom });

    private JsonElement Ask(string log, string table = Timing) =>
        AgentWithCopy().Ask("log_on_table", new { log, romId = "rom-1", table });

    private string AskAndFail(object arguments) => AgentWithCopy().AskAndFail("log_on_table", arguments);

    private static int Number(JsonElement answer, string name) => answer.GetProperty(name).GetInt32();

    private static string? Why(JsonElement answer, string axis) => answer.GetProperty(axis).GetProperty("why").GetString();

    private static JsonElement CellAt(JsonElement answer, int x, int y) =>
        answer.GetProperty("cells").EnumerateArray().Single(cell => Number(cell, "x") == x && Number(cell, "y") == y);

    // A long drive across the table, past its edges and halfway between cells, with knocks and
    // missed readings.
    private static string[] LongDrive()
    {
        var rows = new string[600];
        for (int i = 0; i < rows.Length; i++)
        {
            string rpm = i % 37 == 0 ? "" : $"{800 + i * 7 % 1600}";
            string load = i % 41 == 0 ? "" : (0.3 + i * 13 % 150 / 100.0).ToString(CultureInfo.InvariantCulture);
            string knock = i % 53 == 0 ? "" : (i % 29) switch { 0 => "-1.4", 1 => "-2.8", 2 => "-2.8", _ => "0" };
            rows[i] = $"{rpm},{load},{knock},14.7";
        }
        // A knock just as a reading is missed, which only the reading before can place.
        rows[200] = "1500,,-5,14.7";
        return rows;
    }

    // The rows and knocks in each cell as the page shows them, e.g. "2,1: 14 rows, 3 knocks".
    private async Task<List<string>> CellsOnThePageAsync(string log)
    {
        List<LoggableValue> known = ParameterDatabase.LoadLoggableValues(Path.Combine(_folders.LoggerDefinitions, "logger.json"));
        LoggedRun run = new LogFolder(() => _folders.Logs).Read(log, known);
        await _session.RunAsync(new RomCommand("rom.open", File: _rom));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: Timing));
        _session.UseReplayedLogs([new LogRows(run.File, run.Times, run.Rows)]);

        IReadOnlyList<int> hits = _sent.OfType<RomTraceMessage>().Last().Hits;
        IReadOnlyList<KnockMark> marks = _sent.OfType<RomKnocksMessage>().Last().Marks;
        var cells = new List<string>();
        for (int i = 0; i < hits.Count; i++)
        {
            int column = i % 3;
            int row = i / 3;
            int knocks = marks.SingleOrDefault(mark => mark.Column == column && mark.Row == row)?.Count ?? 0;
            if (hits[i] > 0 || knocks > 0)
            {
                cells.Add($"{column + 1},{row + 1}: {hits[i]} rows, {knocks} knocks");
            }
        }
        return cells;
    }

    private static List<string> CellsIn(JsonElement answer) => answer.GetProperty("cells").EnumerateArray()
        .Select(cell => $"{Number(cell, "x")},{Number(cell, "y")}: {Number(cell, "rows")} rows, {Number(cell, "knocks")} knocks")
        .ToList();

    [Fact]
    public async Task TheCells_AreThoseThePageShows()
    {
        _folders.WriteLoggerJson();
        string log = WriteRows(LongDrive());

        List<string> onThePage = await CellsOnThePageAsync(log);
        JsonElement answer = Ask(log);

        Assert.Equal(6, onThePage.Count);
        Assert.Contains(onThePage, cell => !cell.EndsWith(" 0 knocks"));
        Assert.Equal(onThePage, CellsIn(answer));
        Assert.Equal(600, Number(answer, "rowsInThisTime"));
        Assert.True(Number(answer, "rowsPlaced") < 600);
    }

    [Fact]
    public async Task OnTheRomOpenInRomTrace_ItUsesTheAxesAsTheyAreNow()
    {
        _folders.WriteLoggerJson();
        string log = WriteRows("1000,1.0,0,14.7");
        await _session.RunAsync(new RomCommand("rom.open", File: _rom));
        _access.Run(new AgentCommand("agent.allow", _session.OpenRomNumber, On: true));
        using var tools = new RomToolCaller(_folders, waits: new LinkWaits { Connect = LongWait });
        tools.Call("open_rom", new { openInRomTrace = true });
        var onTable = new { log, romId = "rom-1", table = Timing };

        JsonElement before = tools.Call("log_on_table", onTable);
        await _session.RunAsync(new RomCommand("rom.set", Table: Timing, Part: "x", Indexes: [0], Value: "0.95", RomNumber: _session.OpenRomNumber));
        JsonElement after = tools.Call("log_on_table", onTable);

        Assert.Equal("the ROM open in RomTrace", before.GetProperty("where").GetString());
        Assert.Equal("rom-1", before.GetProperty("romId").GetString());
        Assert.Equal(["2,1: 1 rows, 0 knocks"], CellsIn(before));
        Assert.Equal(["1,1: 1 rows, 0 knocks"], CellsIn(after));
    }

    [Fact]
    public async Task AnAgentsWholeRound_OnTheRomOpenInRomTrace_ShowsInThePageAndStopsWithTheSwitch()
    {
        _folders.WriteLoggerJson();
        string log = WriteRows("1000,0.5,0,14.7", "2000,1.5,0,14.7");
        await _session.RunAsync(new RomCommand("rom.open", File: _rom));
        _access.Run(new AgentCommand("agent.allow", _session.OpenRomNumber, On: true));
        using var tools = new RomToolCaller(_folders, waits: new LinkWaits { Connect = LongWait });
        tools.Call("open_rom", new { openInRomTrace = true });
        var onTable = new { log, romId = "rom-1", table = Timing };

        JsonElement first = tools.Call("log_on_table", onTable);
        JsonElement found = CellAt(first, 1, 1);
        // The agent changes the first cell the log used.
        tools.Call("change_table", new
        {
            romId = "rom-1",
            table = Timing,
            part = "cells",
            way = "set",
            amount = 7,
            range = new { fromX = Number(found, "x"), toX = Number(found, "x"), fromY = Number(found, "y"), toY = Number(found, "y") },
        });
        JsonElement second = tools.Call("log_on_table", onTable);
        JsonElement changes = tools.Call("list_changes", new { romId = "rom-1" });

        Assert.Equal(["1,1: 1 rows, 0 knocks", "3,2: 1 rows, 0 knocks"], CellsIn(first));
        Assert.Equal(CellsIn(first), CellsIn(second)); // a cell's value doesn't move the axes
        Assert.Equal(1, changes.GetProperty("changesInRom").GetInt32());
        Assert.Equal("the ROM open in RomTrace", changes.GetProperty("where").GetString());
        RomTableMessage onThePage = _sent.OfType<RomTableMessage>().Last();
        Assert.Equal(Timing, onThePage.Name);
        Assert.Equal([new NamedChange("cells", 0, "the AI agent")], onThePage.ChangedBy);
        Assert.Equal("The AI agent changed Sample Timing.", _sent.OfType<RomStateMessage>().Last().Status);

        _access.Run(new AgentCommand("agent.allow", _session.OpenRomNumber, On: false));

        Assert.Throws<ToolException>(() => tools.Call("log_on_table", onTable));
        Assert.Throws<ToolException>(() => tools.Call("list_changes", new { romId = "rom-1" }));
        Assert.True(await _session.EditOpenRomAsync(_session.OpenRomNumber, null, LongWait, rom => new RomEdit<bool>(rom.Rom.HasUnsavedChanges)));
    }

    [Fact]
    public void EachCell_HasItsRowsKnocksAndColumns()
    {
        _folders.WriteLoggerJson();
        string log = WriteRows(
            "1000,0.5,0,14",
            "1000,0.5,-1.4,12",
            "1000,0.5,-2.8,",
            "1000,0.5,-2.8,10",
            "2000,1.5,0,11");

        JsonElement answer = AgentWithCopy().Ask("log_on_table",
            new { log, romId = "rom-1", table = Timing, columns = new[] { "air fuel ratio", "Engine Speed (rpm)" } });

        Assert.Equal("Engine Load", answer.GetProperty("x").GetProperty("name").GetString());
        Assert.Equal("g/rev", answer.GetProperty("x").GetProperty("units").GetString());
        Assert.Equal("Engine Speed", answer.GetProperty("y").GetProperty("name").GetString());
        Assert.Equal((5, 5, 2, 2), (Number(answer, "rowsInThisTime"), Number(answer, "rowsPlaced"), Number(answer, "knocks"), Number(answer, "knocksPlaced")));
        Assert.Equal("the lowest Feedback Knock Correction (degrees)", answer.GetProperty("worstKnockIs").GetString());
        Assert.Contains("Nothing checks that this log is from this ROM's car", answer.GetProperty("note").GetString());
        Assert.Equal("""{"x":1,"y":1,"rows":4,"fewRows":true,"knocks":2,"worstKnock":-2.8,"columns":[{"name":"Air Fuel Ratio","units":"AFR","min":10,"average":12,"max":14},{"name":"Engine Speed","units":"rpm","min":1000,"average":1000,"max":1000}]}""",
            CellAt(answer, 1, 1).GetRawText());
        Assert.Equal(2, Number(answer, "total"));
        Assert.Equal(0, Number(CellAt(answer, 3, 2), "knocks"));
    }

    [Fact]
    public void Under10Rows_IsFew()
    {
        _folders.WriteLoggerJson();
        var rows = new List<string>();
        rows.AddRange(Enumerable.Repeat("1000,0.5,0,14.7", 9));
        rows.AddRange(Enumerable.Repeat("2000,1.5,0,14.7", 10));

        JsonElement answer = Ask(WriteRows(rows.ToArray()));

        Assert.True(CellAt(answer, 1, 1).GetProperty("fewRows").GetBoolean());
        Assert.False(CellAt(answer, 3, 2).GetProperty("fewRows").GetBoolean());
    }

    [Fact]
    public void AnAxisThatIsntLogged_IsSaid_WithNoCells()
    {
        _folders.WriteLoggerJson();
        string log = WriteRowsUnder("Time,Elapsed (ms),Engine Speed (rpm)", "1000", "2000");

        JsonElement answer = Ask(log);

        Assert.Equal("Engine Load (g/rev) isn't in this log.", Why(answer, "x"));
        Assert.Equal("Engine Speed", answer.GetProperty("y").GetProperty("name").GetString());
        Assert.False(answer.TryGetProperty("cells", out _));
        Assert.Contains("Nothing checks", answer.GetProperty("note").GetString());
    }

    [Fact]
    public void AnAxisLoggedInOtherUnits_IsSaid_WithNoCells()
    {
        _folders.WriteLoggerJson(loadUnits: "%");
        string log = WriteRowsUnder("Time,Elapsed (ms),Engine Speed (rpm),Engine Load (%)", "1000,50", "2000,60");

        JsonElement answer = Ask(log);

        Assert.Equal("Engine Load is logged in %, not in the table's units (g/rev).", Why(answer, "x"));
        Assert.False(answer.TryGetProperty("cells", out _));
    }

    [Fact]
    public void AnAxisWithAnId_IsFoundThroughLoggerJson_WhateverItsName()
    {
        _folders.WriteLoggerJson();
        _folders.ChangeDefinitions("\"name\": \"Engine Load\"", "\"name\": \"Made-Up Axis\", \"logParam\": \"P902\"");

        JsonElement answer = Ask(WriteRows("1000,0.5,0,14.7"));

        Assert.Equal("Engine Load", answer.GetProperty("x").GetProperty("name").GetString());
        Assert.Equal(["1,1: 1 rows, 0 knocks"], CellsIn(answer));
    }

    [Fact]
    public void AnAxisWithAnIdThatCantBeLogged_IsSaid()
    {
        _folders.WriteLoggerJson();
        _folders.ChangeDefinitions("\"name\": \"Engine Load\"", "\"name\": \"Engine Load\", \"logParam\": \"P999\"");

        Assert.Contains("logger.json has no value with that ID", Why(Ask(WriteRows("1000,0.5,0,14.7")), "x"));
    }

    [Fact]
    public void AnAxisValueThatIsntANumber_IsSaid_WithNoCells()
    {
        _folders.WriteLoggerJson();
        byte[] bytes = TestFolders.RomBytes();
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xE4), float.NaN);
        _folders.WriteRom("test.bin", bytes);

        JsonElement answer = Ask(WriteRows("1000,0.5,0,14.7"));

        Assert.Contains("isn't a number", Why(answer, "x"));
        Assert.False(answer.TryGetProperty("cells", out _));
    }

    [Fact]
    public void FixedLabels_AndAMissingAxis_AreSaid_AndOneCellNeedsNoValue()
    {
        _folders.WriteLoggerJson();
        string log = WriteRows("1000,0.5,0,14.7");

        JsonElement trim = Ask(log, "Sample Timing Trim");
        string labelled = trim.GetProperty("x").TryGetProperty("why", out _) ? "x" : "y";
        string oneCell = labelled == "x" ? "y" : "x";
        Assert.Contains("has labels, not numbers", Why(trim, labelled));
        Assert.Contains("Only one cell", trim.GetProperty(oneCell).GetProperty("note").GetString());

        JsonElement bigMap = Ask(log, "Big Map");
        Assert.Contains("doesn't give the axis across the top", Why(bigMap, "x"));
        Assert.Contains("doesn't give the axis down the side", Why(bigMap, "y"));
    }

    [Fact]
    public void WithNoLoggerJson_OrABadOne_ItsRefusedWithTheReason()
    {
        string log = WriteRows("1000,0.5,0,14.7");
        var arguments = new { log, romId = "rom-1", table = Timing };

        Assert.Contains("needs logger.json", AskAndFail(arguments));

        File.WriteAllText(_folders.WriteLoggerJson(), "{ not json");
        Assert.Contains("logger.json can't be read", AskAndFail(arguments));
    }

    [Fact]
    public void ATimeRange_CountsOnlyTheKnocksThatBeganInIt()
    {
        _folders.WriteLoggerJson();
        // Knock is heard at 100 ms, stays pulled to 300, and is heard again at 400.
        string log = WriteRows(
            "1000,0.5,0,14.7",
            "1000,0.5,-1.4,14.7",
            "1000,0.5,-1.4,14.7",
            "1000,0.5,-1.4,14.7",
            "1000,0.5,-2.8,14.7");

        JsonElement still = AgentWithCopy().Ask("log_on_table", new { log, romId = "rom-1", table = Timing, fromMs = 200, toMs = 300 });
        JsonElement again = AgentWithCopy().Ask("log_on_table", new { log, romId = "rom-1", table = Timing, fromMs = 400 });

        Assert.Equal(["1,1: 2 rows, 0 knocks"], CellsIn(still));
        Assert.Equal(-1.4, CellAt(still, 1, 1).GetProperty("worstKnock").GetDouble());
        // Seen only by looking at the row before the range.
        Assert.Equal(["1,1: 1 rows, 1 knocks"], CellsIn(again));
        Assert.Contains("has no rows from 900 to 1000 ms. It runs from 0 to 400 ms.",
            AskAndFail(new { log, romId = "rom-1", table = Timing, fromMs = 900, toMs = 1000 }));
    }

    [Fact]
    public void AKnockWithAMissedReading_IsPlacedByTheReadingBefore()
    {
        _folders.WriteLoggerJson();
        string log = WriteRows("1000,0.5,0,14.7", "2000,1.5,0,14.7", ",1.5,-2.8,14.7", "2000,,0,14.7");

        JsonElement answer = AgentWithCopy().Ask("log_on_table", new { log, romId = "rom-1", table = Timing, fromMs = 200 });

        Assert.Equal((2, 0, 1), (Number(answer, "rowsInThisTime"), Number(answer, "rowsPlaced"), Number(answer, "knocksPlaced")));
        Assert.Equal("""{"x":3,"y":2,"rows":0,"fewRows":true,"knocks":1,"worstKnock":-2.8}""",
            Assert.Single(answer.GetProperty("cells").EnumerateArray()).GetRawText());
    }

    [Fact]
    public void WithNoReadingOfAColumn_ItsSummaryIsNull_NotZero()
    {
        _folders.WriteLoggerJson();
        string log = WriteRows("1000,0.5,0,");

        JsonElement answer = AgentWithCopy().Ask("log_on_table", new { log, romId = "rom-1", table = Timing, columns = new[] { "Air Fuel Ratio" } });

        JsonElement ratio = CellAt(answer, 1, 1).GetProperty("columns")[0];
        foreach (string name in new[] { "min", "average", "max" })
        {
            Assert.Equal(JsonValueKind.Null, ratio.GetProperty(name).ValueKind);
        }
    }

    [Fact]
    public void WithNoReadingOfTheKnockColumnInThisTime_KnocksAreNull_NotZero()
    {
        _folders.WriteLoggerJson();
        string log = WriteRows("1000,0.5,-2.8,14.7", "1000,0.5,,14.7", "1000,0.5,,14.7");

        JsonElement answer = AgentWithCopy().Ask("log_on_table", new { log, romId = "rom-1", table = Timing, fromMs = 100 });

        Assert.Equal(JsonValueKind.Null, answer.GetProperty("knocks").ValueKind);
        Assert.Equal(2, Number(CellAt(answer, 1, 1), "rows"));
        Assert.Equal(JsonValueKind.Null, CellAt(answer, 1, 1).GetProperty("knocks").ValueKind);
    }

    [Fact]
    public void AnAxisWithNoUnits_IsFollowed_AndSaidToBeUnchecked()
    {
        _folders.WriteLoggerJson();
        _folders.ChangeDefinitions("\"units\": \"g/rev\"", "\"units\": \"\"");

        JsonElement answer = Ask(WriteRows("1000,0.5,0,14.7"));

        Assert.Contains("gives no units", answer.GetProperty("x").GetProperty("note").GetString());
        Assert.False(answer.GetProperty("y").TryGetProperty("note", out _));
        Assert.Equal(["1,1: 1 rows, 0 knocks"], CellsIn(answer));
        Assert.Contains("Nothing checks that this log is from this ROM's car", answer.GetProperty("note").GetString());
    }

    [Fact]
    public void WithNoKnockColumn_KnocksAreNull_NotZero()
    {
        _folders.WriteLoggerJson();

        JsonElement answer = Ask(WriteRowsUnder("Time,Elapsed (ms),Engine Speed (rpm),Engine Load (g/rev)", "1000,0.5"));

        Assert.Equal(JsonValueKind.Null, answer.GetProperty("knocks").ValueKind);
        Assert.Equal(JsonValueKind.Null, CellAt(answer, 1, 1).GetProperty("knocks").ValueKind);
        Assert.Equal(JsonValueKind.Null, CellAt(answer, 1, 1).GetProperty("worstKnock").ValueKind);
    }

    [Fact]
    public void AKnockCount_GivesKnocks_ButNoWorstKnock()
    {
        _folders.WriteLoggerJson();

        JsonElement answer = Ask(WriteRowsUnder("Time,Elapsed (ms),Engine Speed (rpm),Engine Load (g/rev),Knock Count (count)", "1000,0.5,4", "1000,0.5,5"));

        Assert.Equal(1, Number(CellAt(answer, 1, 1), "knocks"));
        Assert.Equal(JsonValueKind.Null, CellAt(answer, 1, 1).GetProperty("worstKnock").ValueKind);
    }

    [Fact]
    public void WrongArguments_AreRefused()
    {
        _folders.WriteLoggerJson();
        string log = WriteRows("1000,0.5,0,14.7");
        File.WriteAllText(Path.Combine(_folders.Outside, "secret.csv"), Heading + "\n");

        Assert.Contains("has no column \"Boost\"", AskAndFail(new { log, romId = "rom-1", table = Timing, columns = new[] { "Boost" } }));
        Assert.Contains("Ask for 1 to 5 columns, not 0", AskAndFail(new { log, romId = "rom-1", table = Timing, columns = Array.Empty<string>() }));
        Assert.Contains("There's no log", AskAndFail(new { log = "..\\outside\\secret.csv", romId = "rom-1", table = Timing }));
        Assert.Contains("There's no log", AskAndFail(new { log = Path.Combine(_folders.Outside, "secret.csv"), romId = "rom-1", table = Timing }));
        Assert.Contains("is a switch", AskAndFail(new { log, romId = "rom-1", table = "Sample Switch" }));
        Assert.Contains("checksums", AskAndFail(new { log, romId = "rom-1", table = "Checksum Fix" }));
        Assert.Contains("has no table", AskAndFail(new { log, romId = "rom-1", table = "Nothing" }));
        Assert.Contains("\"from\"", AskAndFail(new { log, romId = "rom-1", table = Timing, from = 0 }));
        Assert.Contains("rom-7", AskAndFail(new { log, romId = "rom-7", table = Timing }));
    }

    [Fact]
    public void MoreThan5Columns_AreRefused()
    {
        _folders.WriteLoggerJson();
        string log = WriteRowsUnder("Time,Elapsed (ms),Engine Speed (rpm),Engine Load (g/rev),A,B,C,D", "1000,0.5,1,2,3,4");

        Assert.Contains("Ask for 1 to 5 columns, not 6",
            AskAndFail(new { log, romId = "rom-1", table = Timing, columns = new[] { "Engine Speed", "Engine Load", "A", "B", "C", "D" } }));
    }

    // Adds a table of 20 by 20, with loads of 0 to 19 and 0 to 1900 rpm, and writes a log with a
    // row in each of its 400 cells and 5 more columns of long numbers.
    private string WriteWideMapAndLog()
    {
        _folders.ChangeDefinitions(PastTheEnd, """
            {
              "type": "3D", "name": "Wide Map", "category": "Fueling", "storageAddress": "2100", "storageType": "uint8", "sizeX": 20, "sizeY": 20,
              "scalings": [{ "units": "count", "expression": "x", "toByte": "x", "format": "0" }],
              "tables": [
                { "type": "X Axis", "name": "Engine Load", "storageAddress": "2000", "storageType": "uint8",
                  "scalings": [{ "units": "g/rev", "expression": "x", "toByte": "x", "format": "0" }] },
                { "type": "Y Axis", "name": "Engine Speed", "storageAddress": "2020", "storageType": "uint8",
                  "scalings": [{ "units": "rpm", "expression": "x*100", "toByte": "x/100", "format": "0" }] }
              ]
            },
            """ + PastTheEnd);
        byte[] bytes = TestFolders.RomBytes();
        var rows = new List<string>();
        for (int y = 0; y < 20; y++)
        {
            bytes[0x2000 + y] = (byte)y;
            bytes[0x2020 + y] = (byte)y;
            for (int x = 0; x < 20; x++)
            {
                rows.Add($"{y * 100},{x}" + string.Concat(Enumerable.Repeat(",-0.00001234567", 5)));
            }
        }
        _folders.WriteRom("test.bin", bytes);

        string heading = "Time,Elapsed (ms),Engine Speed (rpm),Engine Load (g/rev)";
        for (int column = 1; column <= 5; column++)
        {
            heading += $",Made-Up Value With A Long Name {column} (degrees)";
        }
        return WriteRowsUnder(heading, rows.ToArray());
    }

    [Fact]
    public void MoreThan250Cells_ComeAPartAtATime()
    {
        _folders.WriteLoggerJson();
        string log = WriteWideMapAndLog();

        JsonElement first = Ask(log, "Wide Map");
        JsonElement rest = AgentWithCopy().Ask("log_on_table", new { log, romId = "rom-1", table = "Wide Map", from = 251 });

        Assert.Equal((400, 251), (Number(first, "total"), Number(first, "next")));
        Assert.Equal(250, first.GetProperty("cells").GetArrayLength());
        Assert.Equal(150, rest.GetProperty("cells").GetArrayLength());
        Assert.False(rest.TryGetProperty("next", out _));
        Assert.Equal((11, 13), (Number(rest.GetProperty("cells")[0], "x"), Number(rest.GetProperty("cells")[0], "y")));
    }

    [Fact]
    public void WithAllItsColumns_EveryAnswerIsShortEnough_AndNoCellIsLeftOut()
    {
        _folders.WriteLoggerJson();
        string log = WriteWideMapAndLog();
        string[] columns = Enumerable.Range(1, 5).Select(column => $"Made-Up Value With A Long Name {column}").ToArray();

        var places = new HashSet<(int, int)>();
        int from = 1;
        while (true)
        {
            JsonElement answer = AgentWithCopy().Ask("log_on_table", new { log, romId = "rom-1", table = "Wide Map", columns, from });
            Assert.InRange(answer.GetRawText().Length, 1, 60_000);
            foreach (JsonElement cell in answer.GetProperty("cells").EnumerateArray())
            {
                Assert.True(places.Add((Number(cell, "x"), Number(cell, "y"))));
            }
            if (!answer.TryGetProperty("next", out JsonElement next))
            {
                break;
            }
            Assert.True(next.GetInt32() > from);
            from = next.GetInt32();
        }

        Assert.Equal(400, places.Count);
    }

    [Fact]
    public void ALogStillBeingRecorded_IsReadUpToItsLastWholeLine()
    {
        _folders.WriteLoggerJson();
        using var recording = new FileStream(Path.Combine(_folders.Logs, "now.csv"), FileMode.Create, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(recording);
        writer.Write(Heading + "\n2026-01-01 10:00:00.000,0,1000,0.5,0,14.7\n2026-01-01 10:00:00.100,100,2000,1.");
        writer.Flush();

        Assert.Equal(["1,1: 1 rows, 0 knocks"], CellsIn(Ask("now.csv")));
    }
}
