using System.Globalization;
using System.Text.Json.Nodes;
using RomTrace.AgentRom;
using RomTrace.Mcp.Protocol;
using RomTrace.Replay;
using RomTrace.Settings;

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

    private static readonly ToolArgument Log = new("log", "string", "The log's file name, as list_logs gives it.", Required: true);

    private readonly SettingsFile _settingsFile;
    private readonly LogFolder _logs;

    // Where the logs are, set at the start of every call, so that all of a call uses one folder
    // even if the user changes it meanwhile.
    private string _folder = "";

    public LogTools(SettingsFile settingsFile)
    {
        _settingsFile = settingsFile;
        // A link can lead out of the log folder, so links are left out.
        _logs = new LogFolder(() => _folder, leaveOutLinks: true);
    }

    public IReadOnlyList<McpTool> Tools() =>
    [
        new McpTool("list_logs",
            $"Lists the logs in RomTrace's log folder, newest first, {LogsAtOnce} at a time: name, size in bytes, when last written (UTC) and length in milliseconds.",
            [SharedArguments.From],
            ReadOnly: true, Destructive: false, arguments => ListLogs(new ToolArguments(arguments))),

        new McpTool("analyze_log",
            $"Says what's in a log: its length, top boost, peak rpm, worst knock, its columns, and up to {MostEvents} pulls, knocks and boost spikes with when and at what rpm. Worst knock is the lowest value of the column it names, the first that the user's settings say falls on knock. Only if that's a feedback knock correction does below 0 mean the ECU heard knock. A null means \"not logged, so can't tell\", never \"none\": \"pulls\" without an engine speed column, \"knocks\" without a knock column. Times are milliseconds from the log's start. The same as RomTrace's Analyze page.",
            [Log],
            ReadOnly: true, Destructive: false, arguments => AnalyzeLog(new ToolArguments(arguments))),

        new McpTool("read_log",
            "Reads a log's values over a time, like one pull from analyze_log. A long time is thinned out: the rows are real ones, one in every so many (\"oneRowInEvery\"). Each column's lowest and highest are from every row in that time, even those not given.",
            [
                Log,
                new ToolArgument("columns", "array", $"The names of the columns wanted, up to {MostColumns}. If not given, the most useful ones."),
                new ToolArgument("fromMs", "number", "Where to start, in milliseconds from the log's start. If not given, the start."),
                new ToolArgument("toMs", "number", "Where to end, in milliseconds from the log's start. If not given, the end."),
                new ToolArgument("maxRows", "integer", $"The most rows to give, up to {MostRows}. {RowsIfNotSaid} if not given."),
            ],
            ReadOnly: true, Destructive: false, arguments => ReadLog(new ToolArguments(arguments))),
    ];

    private JsonObject ListLogs(ToolArguments arguments)
    {
        int from = arguments.WholeNumber("from", ifNotGiven: 1, lowest: 1);
        UseLogFolderOf(_settingsFile.Read());

        var answer = new JsonObject { ["folder"] = _folder };
        if (!Directory.Exists(_folder))
        {
            answer["note"] = "The log folder isn't there. Nothing has been logged yet, or it's been moved.";
        }
        Answer.AddPage(answer, "logs", ListFolder(), from, LogsAtOnce, log => new JsonObject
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
            ["lengthMs"] = LengthOf(analysis),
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
        double toMs = toMsGiven ?? LengthOf(analysis);
        List<int> rows = RowsBetween(analysis, fromMs, toMs);
        if (rows.Count == 0)
        {
            throw new ToolException($"{name} has no rows from {Plain(fromMs)} to {Plain(toMs)} ms. It runs from 0 to {LengthOf(analysis)} ms.");
        }
        List<AnalysisColumn> columns = wanted is null ? MostUsefulColumns(analysis) : ColumnsNamed(analysis, wanted);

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
            answer["columnsNotGiven"] = Answer.TextArray(analysis.Columns.Except(columns).Select(HeadingOf));
        }
        return answer;
    }

    private void UseLogFolderOf(AppSettings settings)
    {
        _folder = SettingsFile.RealFolder(settings.LogFolder, "log folder");
    }

    private LogAnalysisMessage Analyze(string name, AppSettings settings)
    {
        UseLogFolderOf(settings);

        // Only a name the folder's own list has, so nothing else on the computer can be reached
        // through one.
        if (!ListFolder().Any(log => log.Name == name))
        {
            throw new ToolException($"There's no log \"{name}\" in the log folder. list_logs gives their names.");
        }

        try
        {
            _logs.CheckSizeOf([name]);
            LoggedRun run = _logs.Read(name, known: [], keepTexts: false);
            return LogAnalyzer.Analyze(run, settings.Knock);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new ToolException($"{name} can't be read. {ex.Message}", ex);
        }
    }

    private IReadOnlyList<LogFolderEntry> ListFolder()
    {
        try
        {
            return _logs.List();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ToolException($"The log folder, {_folder}, can't be read. {ex.Message}", ex);
        }
    }

    private static long LengthOf(LogAnalysisMessage analysis) => analysis.TimesMs.Count == 0 ? 0 : TimeAt(analysis, analysis.TimesMs.Count - 1);

    private static long TimeAt(LogAnalysisMessage analysis, int row) => Answer.Milliseconds(analysis.TimesMs[row]);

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
            ["atMs"] = TimeAt(analysis, row.Value),
        };
    }

    private static List<int> RowsBetween(LogAnalysisMessage analysis, double fromMs, double toMs)
    {
        var rows = new List<int>();
        for (int i = 0; i < analysis.TimesMs.Count; i++)
        {
            // The time as the answers give it, so a row is found by the time it was given with.
            long time = TimeAt(analysis, i);
            if (time >= fromMs && time <= toMs)
            {
                rows.Add(i);
            }
        }
        return rows;
    }

    private static JsonArray Row(LogAnalysisMessage analysis, List<AnalysisColumn> columns, int row)
    {
        var values = new JsonArray(TimeAt(analysis, row));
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

    private static List<AnalysisColumn> ColumnsNamed(LogAnalysisMessage analysis, List<string> wanted)
    {
        var columns = new List<AnalysisColumn>();
        foreach (string name in wanted)
        {
            // Every column with the name, as a log can have one value in two units.
            List<AnalysisColumn> named = analysis.Columns.Where(column => IsNamed(column, name.Trim())).ToList();
            if (named.Count == 0)
            {
                throw new ToolException($"{analysis.File} has no column \"{name}\". It has: {string.Join(", ", analysis.Columns.Select(HeadingOf))}.");
            }
            columns.AddRange(named.Except(columns));
        }

        if (columns.Count is 0 or > MostColumns)
        {
            throw new ToolException($"Ask for 1 to {MostColumns} columns, not {columns.Count}.");
        }
        return columns;
    }

    private static bool IsNamed(AnalysisColumn column, string name)
    {
        return string.Equals(column.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(HeadingOf(column), name, StringComparison.OrdinalIgnoreCase);
    }

    // As in the log's first line, like "Engine Speed (rpm)".
    private static string HeadingOf(AnalysisColumn column) =>
        column.Units.Length == 0 ? column.Name : $"{column.Name} ({column.Units})";

    private static string Plain(double ms) => ms.ToString(CultureInfo.InvariantCulture);
}
