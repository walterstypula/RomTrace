using System.Text.Json;
using RomTrace.Replay;
using RomTrace.Trace;

namespace RomTrace.Mcp.Tests;

public sealed class LogToolsTests : IDisposable
{
    private readonly TestFolders _folders = new();
    private readonly TestAgent _agent;

    public LogToolsTests()
    {
        _agent = new TestAgent(_folders);
    }

    public void Dispose() => _folders.Dispose();

    private static List<string?> Names(JsonElement list) => list.EnumerateArray().Select(item => item.GetProperty("name").GetString()).ToList();

    [Fact]
    public void ListLogs_GivesTheLogs_NewestFirst()
    {
        _folders.WriteLog("older.csv");
        _folders.WriteLog("newer.csv");
        File.WriteAllText(Path.Combine(_folders.Logs, "notes.txt"), "not a log");
        File.SetLastWriteTimeUtc(Path.Combine(_folders.Logs, "older.csv"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(Path.Combine(_folders.Logs, "newer.csv"), new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));

        JsonElement answer = _agent.Ask("list_logs");

        Assert.Equal(["newer.csv", "older.csv"], Names(answer.GetProperty("logs")));
        JsonElement newest = answer.GetProperty("logs")[0];
        Assert.Equal("2026-01-02 03:04:05", newest.GetProperty("lastWrittenUtc").GetString());
        Assert.Equal(5900, newest.GetProperty("lengthMs").GetDouble());
        Assert.False(answer.TryGetProperty("next", out _));
    }

    [Fact]
    public void ListLogs_Gives100AtATime()
    {
        for (int i = 0; i < 101; i++)
        {
            File.WriteAllText(Path.Combine(_folders.Logs, $"{i}.csv"), "");
        }

        JsonElement first = _agent.Ask("list_logs");
        Assert.Equal(101, first.GetProperty("total").GetInt32());
        Assert.Equal(100, first.GetProperty("logs").GetArrayLength());
        Assert.Equal(101, first.GetProperty("next").GetInt32());

        JsonElement rest = _agent.Ask("list_logs", new { from = 101 });
        Assert.Equal(1, rest.GetProperty("logs").GetArrayLength());
        Assert.False(rest.TryGetProperty("next", out _));
        Assert.Contains("\"from\" must be a whole number, 1 or more", _agent.AskAndFail("list_logs", new { from = 0 }));
    }

    [Fact]
    public void ReadLog_AFullAnswer_IsntTooLongForAnAgentApp()
    {
        // 200 columns, of which it gives 12 and names the rest, and every number is a long one.
        var lines = new List<string> { "Time,Elapsed (ms)" };
        for (int column = 1; column <= 200; column++)
        {
            lines[0] += $",Made-Up Value With A Long Name {column} (degrees)";
        }
        string values = string.Concat(Enumerable.Repeat(",-0.00001234567", 200));
        for (int row = 0; row < 250; row++)
        {
            lines.Add($"a,{10_000_000 + row * 100}{values}");
        }
        File.WriteAllLines(Path.Combine(_folders.Logs, "wide.csv"), lines);

        JsonElement answer = _agent.Ask("read_log", new { log = "wide.csv", maxRows = 250 });

        Assert.Equal(250, answer.GetProperty("rows").GetArrayLength());
        Assert.Equal(13, answer.GetProperty("rows")[0].GetArrayLength());
        Assert.Equal(188, answer.GetProperty("columnsNotGiven").GetArrayLength());
        Assert.InRange(answer.GetRawText().Length, 1, 60_000);
    }

    [Fact]
    public void AMissingLogFolder_IsSaid()
    {
        _folders.WriteSettings(Path.Combine(_folders.Logs, "gone"));

        JsonElement answer = _agent.Ask("list_logs");

        Assert.Equal(0, answer.GetProperty("total").GetInt32());
        Assert.Contains("isn't there", answer.GetProperty("note").GetString());
    }

    [Fact]
    public void AnalyzeLog_GivesTheSummary_WithTheFirstTimeOfEach()
    {
        _folders.WriteLog();

        JsonElement answer = _agent.Ask("analyze_log", new { log = "pull.csv" });

        Assert.Equal(5900, answer.GetProperty("lengthMs").GetDouble());
        Assert.Equal("""{"column":"Manifold Relative Pressure","value":15.5,"units":"psi","atMs":2300}""", answer.GetProperty("topBoost").GetRawText());
        Assert.Equal("""{"column":"Engine Speed","value":6900,"units":"rpm","atMs":4900}""", answer.GetProperty("peakRpm").GetRawText());
        Assert.Equal("""{"column":"Feedback Knock Correction","value":-2.8,"units":"degrees","atMs":3100}""", answer.GetProperty("worstKnock").GetRawText());
        Assert.Equal(1, answer.GetProperty("pulls").GetInt32());
        Assert.Equal(1, answer.GetProperty("knocks").GetInt32());
        Assert.Contains("doesn't say which car", answer.GetProperty("note").GetString());
    }

    [Fact]
    public void AnalyzeLog_FindsTheSameEventsAsTheAnalyzePage()
    {
        _folders.WriteLog();
        LoggedRun run = new LogFolder(() => _folders.Logs).Read("pull.csv", known: []);
        LogAnalysisMessage page = LogAnalyzer.Analyze(run, new KnockSettings());

        JsonElement answer = _agent.Ask("analyze_log", new { log = "pull.csv" });

        List<JsonElement> events = answer.GetProperty("events").EnumerateArray().ToList();
        Assert.Contains(events, found => found.GetProperty("kind").GetString() == "pull");
        Assert.Equal(
            page.Events.Select(found => (found.Kind, found.Title, found.StartMs, found.EndMs, found.Detail)),
            events.Select(found => (found.GetProperty("kind").GetString()!, found.GetProperty("title").GetString()!,
                found.GetProperty("startMs").GetDouble(), found.GetProperty("endMs").GetDouble(), found.GetProperty("detail").GetString()!)));
    }

    [Fact]
    public void AnalyzeLog_UsesTheKnockValuesFromTheSettings()
    {
        _folders.WriteLog();
        File.WriteAllText(_folders.SettingsPath, JsonSerializer.Serialize(new { logFolder = _folders.Logs, knock = new { fallingValues = new[] { "Something Else" } } }));

        JsonElement answer = _agent.Ask("analyze_log", new { log = "pull.csv" });

        // Nothing in the log counts as knock now, and that isn't the same as no knock.
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("knocks").ValueKind);
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("worstKnock").ValueKind);
        Assert.Equal(1, answer.GetProperty("pulls").GetInt32());
    }

    [Fact]
    public void AnalyzeLog_NamesTheColumn_WhenWhatFallsOnKnockIsntAKnockCorrection()
    {
        File.WriteAllLines(Path.Combine(_folders.Logs, "iam.csv"), ["Time,Elapsed (ms),IAM (multiplier)", "a,0,1", "b,100,0.5"]);
        File.WriteAllText(_folders.SettingsPath, JsonSerializer.Serialize(new { logFolder = _folders.Logs, knock = new { fallingValues = new[] { "IAM" } } }));

        JsonElement answer = _agent.Ask("analyze_log", new { log = "iam.csv" });

        Assert.Equal("""{"column":"IAM","value":0.5,"units":"multiplier","atMs":100}""", answer.GetProperty("worstKnock").GetRawText());
    }

    [Fact]
    public void AnalyzeLog_OfAKnockCountAlone_CountsItsKnocks()
    {
        // It rises on knock, so there's no lowest value to give, but knocks can be told.
        File.WriteAllLines(Path.Combine(_folders.Logs, "count.csv"), ["Time,Elapsed (ms),Rough Count (count)", "a,0,1", "b,100,1", "c,200,2"]);
        File.WriteAllText(_folders.SettingsPath, JsonSerializer.Serialize(new { logFolder = _folders.Logs, knock = new { risingValues = new[] { "Rough Count" } } }));

        JsonElement answer = _agent.Ask("analyze_log", new { log = "count.csv" });

        Assert.Equal(1, answer.GetProperty("knocks").GetInt32());
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("worstKnock").ValueKind);
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("pulls").ValueKind); // no engine speed
    }

    [Fact]
    public void TimesInALongLog_KeepEveryMillisecond()
    {
        File.WriteAllLines(Path.Combine(_folders.Logs, "long.csv"),
            ["Time,Elapsed (ms),Engine Speed (rpm)", "a,0,1000", "b,123456788,3000", "c,123456789,2000"]);

        JsonElement analysis = _agent.Ask("analyze_log", new { log = "long.csv" });
        JsonElement rows = _agent.Ask("read_log", new { log = "long.csv", fromMs = 123456788, toMs = 123456788 });

        Assert.Equal("123456789", analysis.GetProperty("lengthMs").GetRawText());
        Assert.Equal("123456788", analysis.GetProperty("peakRpm").GetProperty("atMs").GetRawText());
        Assert.Equal("[[123456788,3000]]", rows.GetProperty("rows").GetRawText());
        Assert.Equal("123456789", _agent.Ask("list_logs").GetProperty("logs")[0].GetProperty("lengthMs").GetRawText());
    }

    [Fact]
    public void AnalyzeLog_GivesNullForAValueTheLogDoesntHave_AndPassesOverMissedReadings()
    {
        File.WriteAllLines(Path.Combine(_folders.Logs, "short.csv"),
            ["Time,Elapsed (ms),Engine Speed (rpm),Manifold Relative Pressure (psi)", "a,0,,", "b,100,2000,", "c,200,,"]);

        JsonElement answer = _agent.Ask("analyze_log", new { log = "short.csv" });

        Assert.Equal(2000, answer.GetProperty("peakRpm").GetProperty("value").GetDouble());
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("topBoost").ValueKind); // no reading at all
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("worstKnock").ValueKind); // no column
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("knocks").ValueKind);
        Assert.Equal(0, answer.GetProperty("pulls").GetInt32()); // there's engine speed, so there really were none
    }

    [Fact]
    public void ReadLog_ThinsOutRealRows_ButFindsTheLowestAndHighestInEveryRow()
    {
        _folders.WriteLog();

        JsonElement answer = _agent.Ask("read_log", new
        {
            log = "pull.csv",
            columns = new[] { "engine speed", "Manifold Relative Pressure (psi)", "Feedback Knock Correction" },
            fromMs = 1000,
            toMs = 4900,
            maxRows = 7,
        });

        Assert.Equal(40, answer.GetProperty("rowsInThisTime").GetInt32());
        Assert.Equal(6, answer.GetProperty("oneRowInEvery").GetInt32());
        List<string> rows = answer.GetProperty("rows").EnumerateArray().Select(row => row.GetRawText()).ToList();
        Assert.Equal(7, rows.Count);
        Assert.Equal("[1000,3000,10,0]", rows[0]);
        Assert.Equal("[1600,3600,10,0]", rows[1]);

        // Neither the boost's peak nor the knock is in a row that was given.
        Assert.DoesNotContain(rows, row => row.Contains("15.5") || row.Contains("-2.8"));
        JsonElement columns = answer.GetProperty("columns");
        Assert.Equal("""{"value":15.5,"units":"psi","atMs":2300}""", columns[1].GetProperty("highest").GetRawText());
        Assert.Equal("""{"value":-2.8,"units":"degrees","atMs":3100}""", columns[2].GetProperty("lowest").GetRawText());
    }

    [Fact]
    public void ReadLog_WithOnlyTheLog_GivesTheWholeLog_AndTheUsefulColumnsFirst()
    {
        _folders.WriteLog();

        JsonElement answer = _agent.Ask("read_log", new { log = "pull.csv" });

        Assert.Equal(60, answer.GetProperty("rows").GetArrayLength());
        Assert.Equal(1, answer.GetProperty("oneRowInEvery").GetInt32());
        List<string?> names = Names(answer.GetProperty("columns"));
        Assert.Equal(5, names.Count);
        Assert.Equal("Engine Speed", names[0]);
        Assert.Equal("Battery Voltage", names[^1]); // first in the log, but nobody's first choice
    }

    [Fact]
    public void ReadLog_Gives12ColumnsAtMost()
    {
        List<string> names = Enumerable.Range(1, 14).Select(i => $"Value {i}").ToList();
        File.WriteAllLines(Path.Combine(_folders.Logs, "wide.csv"),
            ["Time,Elapsed (ms)," + string.Join(",", names), "a,0" + string.Concat(Enumerable.Repeat(",1", 14))]);

        JsonElement answer = _agent.Ask("read_log", new { log = "wide.csv" });

        Assert.Equal(12, answer.GetProperty("columns").GetArrayLength());
        Assert.Equal(["Value 13", "Value 14"], answer.GetProperty("columnsNotGiven").EnumerateArray().Select(name => name.GetString()));
        Assert.Contains("12", _agent.AskAndFail("read_log", new { log = "wide.csv", columns = names }));
    }

    [Fact]
    public void ReadLog_SaysWhatsWrongWithItsArguments()
    {
        _folders.WriteLog();

        Assert.Equal("\"log\" is needed.", _agent.AskAndFail("read_log"));
        Assert.Equal("\"log\" must be text.", _agent.AskAndFail("read_log", new { log = 5 }));
        Assert.Contains("from 1 to 250", _agent.AskAndFail("read_log", new { log = "pull.csv", maxRows = 251 }));
        Assert.Contains("must be a list of text", _agent.AskAndFail("read_log", new { log = "pull.csv", columns = "Engine Speed" }));
        Assert.Contains("5900 ms", _agent.AskAndFail("read_log", new { log = "pull.csv", fromMs = 6000 }));
        Assert.Contains("Battery Voltage (V)", _agent.AskAndFail("read_log", new { log = "pull.csv", columns = new[] { "Oil" } }));
    }

    [Fact]
    public void ANumberTooBigToHold_IsRefused()
    {
        _folders.WriteLog();

        JsonElement answer = _agent.Send(
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"read_log","arguments":{"log":"pull.csv","fromMs":1e999}}}""")[0];

        JsonElement result = answer.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Contains("\"fromMs\" must be a number", result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public void ALogThatCantBeRead_IsSaidPlainly()
    {
        File.WriteAllText(Path.Combine(_folders.Logs, "empty.csv"), "");
        File.WriteAllText(Path.Combine(_folders.Logs, "other.csv"), "Not,A log\n1,2\n");
        using (FileStream big = File.Create(Path.Combine(_folders.Logs, "big.csv")))
        {
            big.SetLength(LogFolder.MaxLogBytes + 1024 * 1024);
        }

        foreach (string name in new[] { "empty.csv", "other.csv", "big.csv" })
        {
            Assert.NotEqual("", _agent.AskAndFail("analyze_log", new { log = name }));
            Assert.Equal("", _agent.Log); // so it wasn't an unexpected error
        }
        Assert.Contains("10 MB", _agent.AskAndFail("analyze_log", new { log = "big.csv" }));
    }

    [Fact]
    public void OnlyANameFromTheList_CanBeRead()
    {
        _folders.WriteLog();
        string outside = Path.Combine(_folders.Outside, "secret.csv");
        File.Copy(Path.Combine(_folders.Logs, "pull.csv"), outside);

        foreach (string name in new[] { "../outside/secret.csv", outside, "gone.csv", "./pull.csv", "pull.csv.", "pull.csv::$DATA" })
        {
            Assert.Contains("There's no log", _agent.AskAndFail("analyze_log", new { log = name }));
            Assert.Contains("There's no log", _agent.AskAndFail("read_log", new { log = name }));
        }
    }

    [CanMakeLinksFact]
    public void ALogThatsALink_IsntListedOrRead()
    {
        _folders.WriteLog();
        string outside = Path.Combine(_folders.Outside, "secret.csv");
        File.Move(Path.Combine(_folders.Logs, "pull.csv"), outside);
        File.CreateSymbolicLink(Path.Combine(_folders.Logs, "link.csv"), outside);

        Assert.Equal(0, _agent.Ask("list_logs").GetProperty("total").GetInt32());
        Assert.Contains("There's no log", _agent.AskAndFail("analyze_log", new { log = "link.csv" }));
    }
}
