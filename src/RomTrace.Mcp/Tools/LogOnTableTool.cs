using System.Text.Json;
using System.Text.Json.Nodes;
using RomTrace.AgentRom;
using RomTrace.Core;
using RomTrace.Mcp.Protocol;
using RomTrace.Replay;
using RomTrace.RomEditor;
using RomTrace.Settings;
using RomTrace.Trace;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The tool that says which of a table's cells a log used: how many rows fell in each, where the
/// ECU heard knock, and what was logged there. It changes nothing.
/// </summary>
/// <remarks>
/// Only the table's size and axes come from the ROM. The log is read here, and never goes to RomTrace.
/// </remarks>
public sealed class LogOnTableTool
{
    private const int MostColumns = 5;
    private const int CellsAtOnce = 250;

    // Below this, one odd reading can sway a cell's average.
    private const int EnoughRows = 10;

    // Keeps an answer under about 60 KB, with room for what's said besides the cells. Agent apps
    // cut off or refuse one much longer.
    private const int MostCellText = 50_000;

    private readonly SettingsFile _settingsFile;
    private readonly RomDrafts _drafts;
    private readonly RomInRomTrace _inRomTrace;
    private readonly LogFiles _logs = new();

    public LogOnTableTool(SettingsFile settingsFile, RomDrafts drafts, RomInRomTrace inRomTrace)
    {
        _settingsFile = settingsFile;
        _drafts = drafts;
        _inRomTrace = inRomTrace;
    }

    public McpTool Tool() =>
        new("log_on_table",
            $"Says which cells of an open ROM's table a log used: the rows that fell nearest each cell, how many knocks were heard there, the worst knock, and the min, average and max of up to {MostColumns} logged columns. The same cells, rows and knocks as RomTrace's heat map and knock marks, with the axes as they are now. \"x\" and \"y\" say which logged value each axis was matched to, or why it can't be: then there are no cells. Don't read too much into an average: a cell's rows come from different pulls, gears and temperatures, some while speeding up and some while slowing down, and a wideband reads late, so its values can belong to a cell the car has just left. Look at the rows themselves with read_log before suggesting a change. \"fewRows\" marks a cell with under {EnoughRows} rows: too few to go by. Go by \"knocks\" for where knock was heard, not by \"worstKnock\": that's the lowest reading while in the cell, and a correction stays pulled for a while after a knock, in cells where there was none. Only if \"worstKnockIs\" names a feedback knock correction does below 0 mean knock at all. A knock heard as a reading was missed is placed by that value's last reading, so a cell can have a knock and 0 rows. Rows past an axis's end count in its end cell. Null knocks means no knock value was logged, never that there was none. Up to {CellsAtOnce} cells at a time, fewer with columns. Parts only fit together if the log and the axes stay the same: for a log still being recorded, give every part the same \"toMs\", one it has already reached. Not for switches, checksum tables or combined tables.",
            [
                SharedArguments.Log,
                SharedArguments.RomId,
                SharedArguments.Table,
                SharedArguments.FromMs,
                SharedArguments.ToMs,
                new ToolArgument("columns", "array", $"The names of the log's columns to sum up in each cell, up to {MostColumns}. If not given, none."),
                SharedArguments.From,
            ],
            ReadOnly: true, Destructive: false, arguments => PutLogOnTable(new ToolArguments(arguments)));

    private JsonObject PutLogOnTable(ToolArguments arguments)
    {
        string logName = arguments.RequiredText("log");
        double fromMs = arguments.Number("fromMs") ?? 0;
        double? toMs = arguments.Number("toMs");
        List<string>? wanted = arguments.TextList("columns");
        int from = arguments.WholeNumber("from", ifNotGiven: 1, lowest: 1);

        JsonObject answer = AskForShape(arguments);
        TableShape shape = TableShape.Read(answer);
        // The axes' values are in read_table's answer. Here they'd only make a long answer longer.
        answer.Remove("xAxis");
        answer.Remove("yAxis");

        AppSettings settings = _settingsFile.Read();
        IReadOnlyList<LoggableValue> known = ReadKnownValues(settings);
        LoggedRun run = _logs.Read(logName, settings, known);
        LogAnalysisMessage analysis = LogAnalyzer.Analyze(run, settings.Knock);
        List<int> rows = LogParts.RowsBetween(analysis, fromMs, toMs);
        List<AnalysisColumn> columns = wanted is null ? [] : LogParts.ColumnsNamed(analysis, wanted, MostColumns);

        answer["log"] = logName;
        answer["rowsInThisTime"] = rows.Count;

        // Every row of a log has the same values in it, so the first tells what each axis follows.
        IReadOnlyList<LiveValue> firstRow = run.Rows[0];
        var trace = new TableTrace(shape.SizeX, shape.SizeY, shape.X, shape.Y, valueLogParam: null, valueUnits: "");
        string? whyNotX = WhyNotFollowed(shape.X, shape.SizeX, AxisFollowing.AcrossTheTop, known, trace.ValueAlongX(firstRow));
        string? whyNotY = WhyNotFollowed(shape.Y, shape.SizeY, AxisFollowing.DownTheSide, known, trace.ValueAlongY(firstRow));
        answer["x"] = DescribeMatch(shape.X, trace.ValueAlongX(firstRow), whyNotX);
        answer["y"] = DescribeMatch(shape.Y, trace.ValueAlongY(firstRow), whyNotY);
        if (whyNotX is null && whyNotY is null)
        {
            AddCells(answer, shape, run, analysis, rows, columns, settings.Knock, from);
        }
        answer["note"] = "Nothing checks that this log is from this ROM's car. Ask the user before going by it.";
        return answer;
    }

    // The table's size and axes, and which ROM it's in.
    private JsonObject AskForShape(ToolArguments arguments)
    {
        string romId = arguments.RequiredText("romId");
        string table = arguments.RequiredText("table");
        if (_inRomTrace.HasGiven(romId))
        {
            // Only the table's name is sent: nothing about the log.
            return _inRomTrace.Call(romId, TableShape.Request, JsonSerializer.SerializeToElement(new { table }));
        }
        return TableShape.Describe(_drafts.Get(romId), arguments);
    }

    private static List<LoggableValue> ReadKnownValues(AppSettings settings)
    {
        string path = settings.FindDefinitionsFile()
            ?? throw new ToolException("RomTrace needs logger.json to tell which value is which in a log. The user can set its folder in RomTrace's Settings.");
        try
        {
            return ParameterDatabase.LoadLoggableValues(path);
        }
        catch (Exception ex)
        {
            // Whatever is wrong in the file, it's for the user to put right.
            throw new ToolException($"{path} can't be read, so it isn't known which value is which in a log. {ex.Message}", ex);
        }
    }

    // Why the log can't be followed along this axis. Null if it can.
    private static string? WhyNotFollowed(TracedAxis? axis, int size, string place, IReadOnlyList<LoggableValue> known, LiveValue? value)
    {
        // With only one cell along it, every row is in that cell.
        if (size == 1)
        {
            return null;
        }
        if (value is null)
        {
            FollowNote? note = AxisFollowing.NoteForTracedAxis(axis, size, place, known);
            return AxisFollowing.NoteForRow(axis, note, value, replayed: true)!.Text;
        }
        // Rows can't be placed between values when one of them isn't a number.
        if (axis!.Labels.Any(label => !double.IsFinite(label)))
        {
            return $"The axis {place} has a value in the ROM that isn't a number.";
        }
        return null;
    }

    private static JsonObject DescribeMatch(TracedAxis? axis, LiveValue? value, string? whyNot)
    {
        if (whyNot is not null)
        {
            return new JsonObject { ["why"] = whyNot };
        }
        if (value is null)
        {
            return new JsonObject { ["note"] = "Only one cell along this axis, so it needs no logged value." };
        }
        var match = new JsonObject { ["name"] = value.Name, ["units"] = value.Units };
        var notes = new List<string>();
        FollowNote? note = AxisFollowing.NoteWhenPlaced(axis, value);
        if (note is not null)
        {
            notes.Add(note.Text);
        }
        if (string.IsNullOrWhiteSpace(axis!.Units))
        {
            notes.Add("The ROM's definition gives no units for this axis, so nothing checks that the log's are the same. If they aren't, the cells are wrong.");
        }
        if (notes.Count > 0)
        {
            match["note"] = string.Join(" ", notes);
        }
        return match;
    }

    private static void AddCells(JsonObject answer, TableShape shape, LoggedRun run, LogAnalysisMessage analysis, List<int> rows,
        List<AnalysisColumn> columns, KnockSettings knockSettings, int from)
    {
        // The worst knock is the lowest value of the first column that falls on knock.
        AnalysisColumn? knockColumn = analysis.Columns.FirstOrDefault(column => column.Role == "knock");
        // A column with only missed readings can't tell whether there was knock.
        bool hasKnock = analysis.Columns.Any(column => knockSettings.IsKnockValue(column.Name) && rows.Any(row => column.Values[row] is not null));

        var cells = new CellsUsed(shape, columns.Count);
        int knocks = PlaceRows(cells, run, rows, columns, knockColumn, knockSettings);

        answer["rowsPlaced"] = cells.RowsPlaced;
        // Null when no knock value was logged. It mustn't look as if there was none.
        answer["knocks"] = hasKnock ? knocks : null;
        answer["knocksPlaced"] = hasKnock ? cells.KnocksPlaced : null;
        answer["worstKnockIs"] = knockColumn is null ? null : $"the lowest {LogParts.HeadingOf(knockColumn)}";

        List<CellUsed> used = cells.InOrder();
        JsonObject Describe(CellUsed cell) => DescribeCell(cell, columns, hasKnock);
        Answer.AddPage(answer, "cells", used, from, CountThatFit(used, from, Describe), Describe);
    }

    // Puts the rows in this time in their cells, and gives how many knocks there were in it.
    private static int PlaceRows(CellsUsed cells, LoggedRun run, List<int> rows, List<AnalysisColumn> columns, AnalysisColumn? knockColumn,
        KnockSettings knockSettings)
    {
        var inThisTime = new HashSet<int>(rows);
        var collector = new KnockCollector();
        int knocks = 0;
        for (int i = 0; i < run.Rows.Count; i++)
        {
            // Every row is watched for knock, not only those in this time. Otherwise a knock that
            // began before it would look like a new one, or a new one wouldn't be noticed.
            bool heardKnock = collector.Add(run.Rows[i], when: "", knockSettings);
            if (!inThisTime.Contains(i))
            {
                continue;
            }

            double? knockReading = knockColumn?.Values[i];
            cells.AddRow(run.Rows[i], knockReading, columns.Select(column => column.Values[i]).ToList());
            if (heardKnock)
            {
                knocks++;
                cells.AddKnock(collector.Events[^1], knockReading);
            }
        }
        return knocks;
    }

    private static JsonObject DescribeCell(CellUsed cell, List<AnalysisColumn> columns, bool hasKnock)
    {
        var described = new JsonObject
        {
            ["x"] = cell.X,
            ["y"] = cell.Y,
            ["rows"] = cell.Rows,
            ["fewRows"] = cell.Rows < EnoughRows,
            ["knocks"] = hasKnock ? cell.Knocks : null,
            ["worstKnock"] = Answer.Number(cell.WorstKnock),
        };
        if (columns.Count == 0)
        {
            return described;
        }

        var summaries = new JsonArray();
        for (int i = 0; i < columns.Count; i++)
        {
            summaries.Add(new JsonObject
            {
                ["name"] = columns[i].Name,
                ["units"] = columns[i].Units,
                ["min"] = Answer.Number(cell.Columns[i].Min),
                ["average"] = Answer.Number(cell.Columns[i].Average),
                ["max"] = Answer.Number(cell.Columns[i].Max),
            });
        }
        described["columns"] = summaries;
        return described;
    }

    // How many cells go in one answer. Always at least one, so the agent can get to the last.
    private static int CountThatFit(List<CellUsed> cells, int from, Func<CellUsed, JsonObject> describe)
    {
        int count = 0;
        int textLength = 0;
        foreach (CellUsed cell in cells.Skip(from - 1).Take(CellsAtOnce))
        {
            textLength += describe(cell).ToJsonString().Length + 1; // and the comma after it
            if (count > 0 && textLength > MostCellText)
            {
                break;
            }
            count++;
        }
        return count;
    }
}
