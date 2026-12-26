using System.Globalization;
using System.Text.Json.Nodes;
using RomTrace.AgentRom;
using RomTrace.Mcp.Protocol;
using RomTrace.Replay;
using RomTrace.Settings;
using RomTrace.Trace;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The tools that read RomTrace's CSV logs: list them, say what's in one, and read its values.
/// </summary>
public sealed class LogTools
{
    private const int LogsAtOnce = 100;
    private const int MostEvents = 200;

    // With both at their most, an answer is about 60 KB. Agent apps cut off or refuse one much
    // longer.
    private const int MostRows = 250;
    private const int MostColumns = 12;

    private const int RowsIfNotSaid = 100;

    private const string WhoseCar = "A log doesn't say which car it's from. Ask the user before using it with a ROM.";

    private readonly SettingsFile _settingsFile;
    private readonly LogFiles _logs = new();

    public LogTools(SettingsFile settingsFile)
    {
        _settingsFile = settingsFile;
    }

    public IReadOnlyList<McpTool> Tools() =>
    [
        new McpTool("list_logs",
            $"Lists the logs in RomTrace's log folder, newest first, {LogsAtOnce} at a time: name, size in bytes, when last written (UTC) and length in milliseconds.",
            [SharedArguments.From],
            ReadOnly: true, Destructive: false, arguments => ListLogs(new ToolArguments(arguments))),

        new McpTool("analyze_log",
            $"Says what's in a log: its length, top boost, peak rpm, worst knock, its columns, and up to {MostEvents} pulls, knocks and boost spikes with when and at what rpm. Worst knock is the lowest value of the column it names, the first that the user's settings say falls on knock. Only if that's a feedback knock correction does below 0 mean the ECU heard knock. A null means \"not logged, so can't tell\", never \"none\": \"pulls\" without an engine speed column, \"knocks\" without a knock column. Times are milliseconds from the log's start. The same as RomTrace's Analyze page.",
            [SharedArguments.Log],
            ReadOnly: true, Destructive: false, arguments => AnalyzeLog(new ToolArguments(arguments))),

        new McpTool("read_log",
            "Reads a log's values over a time, like one pull from analyze_log. A long time is thinned out: the rows are real ones, one in every so many (\"oneRowInEvery\"). Each column's lowest and highest are from every row in that time, even those not given.",
            [
                SharedArguments.Log,
                new ToolArgument("columns", "array", $"The names of the columns wanted, up to {MostColumns}. If not given, the most useful ones."),
                SharedArguments.FromMs,
                SharedArguments.ToMs,
                new ToolArgument("maxRows", "integer", $"The most rows to give, up to {MostRows}. {RowsIfNotSaid} if not given."),
            ],
            ReadOnly: true, Destructive: false, arguments => ReadLog(new ToolArguments(arguments))),
    ];

    private JsonObject ListLogs(ToolArguments arguments)
    {
        int from = arguments.WholeNumber("from", ifNotGiven: 1, lowest: 1);
        IReadOnlyList<LogFolderEntry> logs = _logs.List(_settingsFile.Read());

        var answer = new JsonObject { ["folder"] = _logs.Folder };
        if (!Directory.Exists(_logs.Folder))
        {
            answer["note"] = "The log folder isn't there. Nothing has been logged yet, or it's been moved.";
        }
        Answer.AddPage(answer, "logs", logs, from, LogsAtOnce, log => new JsonObject
        {
            ["name"] = log.Name,
            ["bytes"] = log.Bytes,
            ["lastWrittenUtc"] = log.LastWrittenUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ["lengthMs"] = log.LengthMs is double length ? Answer.Milliseconds(length) : null,
            ["tooBigToRead"] = log.TooBig,
        });
        return answer;
    }

    private JsonObject AnalyzeLog(ToolArguments arguments)
    {
        AppSettings settings = _settingsFile.Read();
        LogAnalysisMessage analysis = Analyze(arguments.RequiredText("log"), settings);
        bool hasRpm = analysis.Columns.Any(column => column.Role == "rpm");
        bool hasKnock = analysis.Columns.Any(column => settings.Knock.IsKnockValue(column.Name));

        var columns = new JsonArray();
        foreach (AnalysisColumn column in analysis.Columns)
        {
            columns.Add(new JsonObject { ["name"] = column.Name, ["units"] = column.Units, ["role"] = column.Role });
        }
        var events = new JsonArray();
        foreach (LogEvent found in analysis.Events.Take(MostEvents))
        {
            events.Add(new JsonObject
            {
                ["kind"] = found.Kind,
                ["title"] = found.Title,
                ["startMs"] = Answer.Milliseconds(found.StartMs),
                ["endMs"] = Answer.Milliseconds(found.EndMs),
                ["detail"] = found.Detail,
            });
        }

        return new JsonObject
        {
            ["log"] = analysis.File,
            ["lengthMs"] = LogParts.LengthOf(analysis),
            ["rows"] = analysis.TimesMs.Count,
            // Null when the log doesn't have that value. It mustn't look as if there was none.
            ["topBoost"] = Highest(analysis, "boost"),
            ["peakRpm"] = Highest(analysis, "rpm"),
            ["worstKnock"] = Lowest(analysis, "knock"),
            ["pulls"] = !hasRpm ? null : analysis.Events.Count(found => found.Kind == "pull"),
            ["knocks"] = !hasKnock ? null : analysis.Events.Count(found => found.Kind == "knock"),
            ["columns"] = columns,
            ["eventsTotal"] = analysis.Events.Count,
            ["events"] = events,
            ["note"] = WhoseCar,
        };
    }

    private JsonObject ReadLog(ToolArguments arguments)
    {
        string name = arguments.RequiredText("log");
        List<string>? wanted = arguments.TextList("columns");
        double fromMs = arguments.Number("fromMs") ?? 0;
        double? toMsGiven = arguments.Number("toMs");
        int maxRows = arguments.WholeNumber("maxRows", RowsIfNotSaid, lowest: 1, highest: MostRows);

        LogAnalysisMessage analysis = Analyze(name, _settingsFile.Read());
        List<int> rows = LogParts.RowsBetween(analysis, fromMs, toMsGiven);
        List<AnalysisColumn> columns = wanted is null ? MostUsefulColumns(analysis) : LogParts.ColumnsNamed(analysis, wanted, MostColumns);

        var describedColumns = new JsonArray();
        foreach (AnalysisColumn column in columns)
        {
            describedColumns.Add(new JsonObject
            {
                ["name"] = column.Name,
                ["units"] = column.Units,
                ["lowest"] = ValueAt(analysis, column, RowOfLowest(column, rows)),
                ["highest"] = ValueAt(analysis, column, RowOfHighest(column, rows)),
            });
        }

        // Rounded up, so there are never more rows than asked for.
        int oneIn = (rows.Count + maxRows - 1) / maxRows;
        var givenRows = new JsonArray();
        for (int i = 0; i < rows.Count; i += oneIn)
        {
            givenRows.Add(Row(analysis, columns, rows[i]));
        }

        var answer = new JsonObject
        {
            ["log"] = name,
            ["rowsInThisTime"] = rows.Count,
            ["oneRowInEvery"] = oneIn,
            ["columns"] = describedColumns,
            ["rowsAre"] = "the time in ms, then each column's value in the order above; null where a reading was missed",
            ["rows"] = givenRows,
        };
        if (wanted is null && columns.Count < analysis.Columns.Count)
        {
            answer["columnsNotGiven"] = Answer.TextArray(analysis.Columns.Except(columns).Select(LogParts.HeadingOf));
        }
        return answer;
    }

    private LogAnalysisMessage Analyze(string name, AppSettings settings)
    {
        LogRows run = _logs.Read(name, settings, known: []);
        return LogAnalyzer.Analyze(run, settings.Knock);
    }

    // The highest value of the first column with this role, as RomTrace's own summary gives it.
    private static JsonObject? Highest(LogAnalysisMessage analysis, string role)
    {
        AnalysisColumn? column = analysis.Columns.FirstOrDefault(column => column.Role == role);
        return column is null ? null : NamedValueAt(analysis, column, RowOfHighest(column, AllRows(analysis)));
    }

    private static JsonObject? Lowest(LogAnalysisMessage analysis, string role)
    {
        AnalysisColumn? column = analysis.Columns.FirstOrDefault(column => column.Role == role);
        return column is null ? null : NamedValueAt(analysis, column, RowOfLowest(column, AllRows(analysis)));
    }

    private static IEnumerable<int> AllRows(LogAnalysisMessage analysis) => Enumerable.Range(0, analysis.TimesMs.Count);

    // The first of these rows with the column's highest value, or null if none has a value.
    private static int? RowOfHighest(AnalysisColumn column, IEnumerable<int> rows)
    {
        int? highest = null;
        foreach (int row in rows)
        {
            if (column.Values[row] is double value && (highest is null || value > column.Values[highest.Value]))
            {
                highest = row;
            }
        }
        return highest;
    }

    private static int? RowOfLowest(AnalysisColumn column, IEnumerable<int> rows)
    {
        int? lowest = null;
        foreach (int row in rows)
        {
            if (column.Values[row] is double value && (lowest is null || value < column.Values[lowest.Value]))
            {
                lowest = row;
            }
        }
        return lowest;
    }

    // With the column's name, as a column gets its role from its name alone, and the user picks
    // what counts as knock. So only the name says what the number really is.
    private static JsonObject? NamedValueAt(LogAnalysisMessage analysis, AnalysisColumn column, int? row)
    {
        JsonObject? value = ValueAt(analysis, column, row);
        value?.Insert(0, "column", column.Name);
        return value;
    }

    private static JsonObject? ValueAt(LogAnalysisMessage analysis, AnalysisColumn column, int? row)
    {
        if (row is null)
        {
            return null;
        }
        return new JsonObject
        {
            ["value"] = Answer.Number(column.Values[row.Value]),
            ["units"] = column.Units,
            ["atMs"] = LogParts.TimeAt(analysis, row.Value),
        };
    }

    private static JsonArray Row(LogAnalysisMessage analysis, List<AnalysisColumn> columns, int row)
    {
        var values = new JsonArray(LogParts.TimeAt(analysis, row));
        foreach (AnalysisColumn column in columns)
        {
            values.Add(Answer.Number(column.Values[row]));
        }
        return values;
    }

    // The columns whose meaning is known, like engine speed and boost, come first. A log can
    // have far more columns than an agent can read.
    private static List<AnalysisColumn> MostUsefulColumns(LogAnalysisMessage analysis)
    {
        return analysis.Columns
            .OrderBy(column => column.Role.Length == 0)
            .Take(MostColumns)
            .ToList();
    }
}
