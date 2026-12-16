using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The arguments that several tools take.
/// </summary>
internal static class SharedArguments
{
    /// <summary>
    /// Which ROM.
    /// </summary>
    public static readonly ToolArgument RomId = new("romId", "string", "The ROM's romId, as open_rom gives it.", Required: true);

    /// <summary>
    /// Which table.
    /// </summary>
    public static readonly ToolArgument Table = new("table", "string", "The table's name, as list_tables gives it.", Required: true);

    /// <summary>
    /// Which log.
    /// </summary>
    public static readonly ToolArgument Log = new("log", "string", "The log's file name, as list_logs gives it.", Required: true);

    /// <summary>
    /// Where a part of a log starts.
    /// </summary>
    public static readonly ToolArgument FromMs = new("fromMs", "number", "Where to start, in milliseconds from the log's start. If not given, the start.");

    /// <summary>
    /// Where it ends.
    /// </summary>
    public static readonly ToolArgument ToMs = new("toMs", "number", "Where to end, in milliseconds from the log's start. If not given, the end.");

    /// <summary>
    /// Where to start in a long list.
    /// </summary>
    public static readonly ToolArgument From = new("from", "integer",
        "Which one to start at, counting from 1. To get the rest of a long list, give the \"next\" from the answer before.");

    /// <summary>
    /// Which cells of a table.
    /// </summary>
    public static readonly ToolArgument Range = new("range", "object",
        "Only these cells, counting from 1 at the top left. Whatever isn't given is the table's edge, so without a range it's the whole table.",
        Parts:
        [
            new ToolArgument("fromX", "integer", "The first column."),
            new ToolArgument("toX", "integer", "The last column."),
            new ToolArgument("fromY", "integer", "The first row."),
            new ToolArgument("toY", "integer", "The last row."),
        ]);
}
