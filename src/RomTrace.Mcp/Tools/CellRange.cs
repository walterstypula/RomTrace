using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The cells of a table the agent asks for, counting from 1 at the top left.
/// </summary>
public sealed record CellRange(int FromX, int ToX, int FromY, int ToY)
{
    /// <summary>
    /// The argument that says which cells.
    /// </summary>
    public static readonly ToolArgument Argument = new("range", "object",
        "Only these cells, counting from 1 at the top left. Whatever isn't given is the table's edge, so without a range it's the whole table.",
        Parts:
        [
            new ToolArgument("fromX", "integer", "The first column."),
            new ToolArgument("toX", "integer", "The last column."),
            new ToolArgument("fromY", "integer", "The first row."),
            new ToolArgument("toY", "integer", "The last row."),
        ]);

    public int Count => (ToX - FromX + 1) * (ToY - FromY + 1);

    /// <summary>
    /// Reads fromX, toX, fromY and toY. Whatever isn't given is the table's edge. Throws if any
    /// of it is outside the table.
    /// </summary>
    public static CellRange Read(ToolArguments? given, int width, int height)
    {
        int fromX = given?.WholeNumber("fromX", 1, lowest: 1, highest: width) ?? 1;
        int toX = given?.WholeNumber("toX", width, lowest: 1, highest: width) ?? width;
        int fromY = given?.WholeNumber("fromY", 1, lowest: 1, highest: height) ?? 1;
        int toY = given?.WholeNumber("toY", height, lowest: 1, highest: height) ?? height;
        if (fromX > toX || fromY > toY)
        {
            throw new ToolException("The range ends before it starts: fromX must be no more than toX, and fromY no more than toY.");
        }
        return new CellRange(fromX, toX, fromY, toY);
    }

    /// <summary>
    /// Each cell's number in the table, row by row, counting from 0.
    /// </summary>
    /// <param name="width">how many cells the whole table has across</param>
    public List<int> IndexesIn(int width)
    {
        var indexes = new List<int>();
        for (int y = FromY; y <= ToY; y++)
        {
            for (int x = FromX; x <= ToX; x++)
            {
                indexes.Add((y - 1) * width + (x - 1));
            }
        }
        return indexes;
    }
}
