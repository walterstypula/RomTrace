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
