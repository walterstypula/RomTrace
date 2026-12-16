using System.Globalization;
using RomTrace.AgentRom;
using RomTrace.Replay;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// Finds the rows and columns of a log that the agent asked for.
/// </summary>
internal static class LogParts
{
    public static long LengthOf(LogAnalysisMessage analysis) => analysis.TimesMs.Count == 0 ? 0 : TimeAt(analysis, analysis.TimesMs.Count - 1);

    public static long TimeAt(LogAnalysisMessage analysis, int row) => Answer.Milliseconds(analysis.TimesMs[row]);

    /// <summary>
    /// The rows in this time, counting from 0. Throws if there are none.
    /// </summary>
    /// <param name="toMsGiven">null for the log's end</param>
    public static List<int> RowsBetween(LogAnalysisMessage analysis, double fromMs, double? toMsGiven)
    {
        double toMs = toMsGiven ?? LengthOf(analysis);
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
        if (rows.Count == 0)
        {
            throw new ToolException($"{analysis.File} has no rows from {Plain(fromMs)} to {Plain(toMs)} ms. It runs from 0 to {LengthOf(analysis)} ms.");
        }
        return rows;
    }

    /// <summary>
    /// The columns with these names. Throws if one isn't there, or there are too many.
    /// </summary>
    public static List<AnalysisColumn> ColumnsNamed(LogAnalysisMessage analysis, List<string> wanted, int most)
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

        if (columns.Count == 0 || columns.Count > most)
        {
            throw new ToolException($"Ask for 1 to {most} columns, not {columns.Count}.");
        }
        return columns;
    }

    /// <summary>
    /// As in the log's first line, like "Engine Speed (rpm)".
    /// </summary>
    public static string HeadingOf(AnalysisColumn column) =>
        column.Units.Length == 0 ? column.Name : $"{column.Name} ({column.Units})";

    private static bool IsNamed(AnalysisColumn column, string name)
    {
        return string.Equals(column.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(HeadingOf(column), name, StringComparison.OrdinalIgnoreCase);
    }

    private static string Plain(double ms) => ms.ToString(CultureInfo.InvariantCulture);
}
