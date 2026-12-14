using RomTrace.RomEditor;

namespace RomTrace.AgentRom;

/// <summary>
/// One of the sets of numbers a table has in the ROM: its cells, or one of its axes.
/// </summary>
/// <param name="Name">"cells", "x" or "y", as the agent gives it</param>
public sealed record TablePart(TableDefinition Table, string Name, StoredValues Values)
{
    public const string Cells = "cells";
    public const string XAxis = "x";
    public const string YAxis = "y";

    /// <summary>
    /// What to call it where other tables are named too, like "Sample Timing, x axis".
    /// </summary>
    public string FullName => Name == Cells ? Table.Name : $"{Table.Name}, {Name} axis";

    /// <summary>
    /// How many values there are across.
    /// </summary>
    public int Width
    {
        get
        {
            return Name switch
            {
                Cells => Table.SizeX,
                XAxis => Values.Count,
                _ => 1, // the axis down the side
            };
        }
    }

    /// <summary>
    /// How many values there are down.
    /// </summary>
    public int Height => Values.Count / Width;

    /// <summary>
    /// The parts a table has, its cells first. A switch has none. An axis of fixed labels isn't
    /// one, as it isn't in the ROM.
    /// </summary>
    public static List<TablePart> Of(TableDefinition table)
    {
        var parts = new List<TablePart>();
        if (table.Cells is not null)
        {
            parts.Add(new TablePart(table, Cells, table.Cells));
        }
        if (table.XAxis?.Values is not null)
        {
            parts.Add(new TablePart(table, XAxis, table.XAxis.Values));
        }
        if (table.YAxis?.Values is not null)
        {
            parts.Add(new TablePart(table, YAxis, table.YAxis.Values));
        }
        return parts;
    }
}
