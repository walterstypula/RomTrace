using System.Text.Json.Nodes;
using RomTrace.RomEditor;

namespace RomTrace.AgentRom;

/// <summary>
/// What the agent can read of an open ROM: the list of its tables, and one table's values.
/// </summary>
public static class TableReader
{
    public const int TablesAtOnce = 200;

    // Keeps a full answer to about 60 KB, even for a table one cell wide, which has as many axis
    // values as cells. Agent apps cut off or refuse one much longer.
    public const int MostCells = 1500;

    private const int MostNearNames = 5;

    public static JsonObject ListTables(RomDraft draft, ToolArguments arguments)
    {
        string? category = arguments.Text("category");
        string search = arguments.Text("search") ?? "";
        int from = arguments.WholeNumber("from", ifNotGiven: 1, lowest: 1);

        var categories = new JsonArray();
        foreach (var group in draft.Rom.Tables.GroupBy(table => table.Category))
        {
            categories.Add(new JsonObject { ["category"] = group.Key, ["tables"] = group.Count() });
        }

        var tables = new List<TableDefinition>();
        foreach (TableDefinition table in draft.Rom.Tables)
        {
            bool isInCategory = category is null || IsSameName(table.Category, category);
            if (isInCategory && Has(table.Name, search))
            {
                tables.Add(table);
            }
        }

        JsonObject answer = RomAnswer.AboutRom(draft);
        answer["categories"] = categories;
        Answer.AddPage(answer, "tables", tables, from, TablesAtOnce, table => new JsonObject
        {
            ["name"] = table.Name,
            ["category"] = table.Category,
            ["kind"] = KindOf(table),
            ["sizeX"] = table.SizeX,
            ["sizeY"] = table.SizeY,
            ["units"] = table.Cells?.Scaling.Units,
        });
        return answer;
    }

    public static JsonObject ReadTable(RomDraft draft, ToolArguments arguments)
    {
        TableDefinition table = FindTable(draft.Rom, arguments.RequiredText("table"), out int sameName);

        JsonObject answer = RomAnswer.AboutRom(draft);
        answer["table"] = table.Name;
        answer["category"] = table.Category;
        answer["kind"] = KindOf(table);
        if (table.Description.Length > 0)
        {
            answer["description"] = table.Description;
        }
        answer["changed"] = draft.Rom.IsModified(table);
        if (sameName > 1)
        {
            answer["warning"] = SameNameWarning(sameName);
        }

        if (table.Cells is null)
        {
            AddSwitch(answer, draft.Rom, table);
        }
        else
        {
            AddCells(answer, draft.Rom, table, table.Cells, CellRange.Read(arguments.Parts("range"), table.SizeX, table.SizeY));
        }
        return answer;
    }

    private static void AddSwitch(JsonObject answer, RomImage rom, TableDefinition table)
    {
        if (table.IsChecksum)
        {
            answer["note"] = "This table holds the ROM's checksums. It can't be changed by hand.";
            return;
        }
        // Null when the ROM has none of them.
        answer["state"] = rom.SwitchState(table);
        answer["states"] = Answer.TextArray(table.States.Select(state => state.Name));
        answer["note"] = "This is a switch. It can be read here, but only changed in RomTrace.";
    }

    private static void AddCells(JsonObject answer, RomImage rom, TableDefinition table, StoredValues cells, CellRange range)
    {
        (int fromX, int toX, int fromY, int toY) = range;
        if (range.Count > MostCells)
        {
            throw new ToolException($"That's {range.Count} cells, and up to {MostCells} can be read at once. \"{table.Name}\" is {table.SizeX} across and {table.SizeY} down: give a \"range\" with fromX, toX, fromY and toY.");
        }

        RomAnswer.AddUnitsAndLimits(answer, cells.Scaling);
        answer["sizeX"] = table.SizeX;
        answer["sizeY"] = table.SizeY;
        answer["fromX"] = fromX;
        answer["toX"] = toX;
        answer["fromY"] = fromY;
        answer["toY"] = toY;
        answer["xAxis"] = DescribeAxis(rom, table.XAxis, fromX, toX);
        answer["yAxis"] = DescribeAxis(rom, table.YAxis, fromY, toY);

        var rows = new JsonArray();
        for (int y = fromY; y <= toY; y++)
        {
            var row = new JsonArray();
            for (int x = fromX; x <= toX; x++)
            {
                int index = (y - 1) * table.SizeX + (x - 1);
                row.Add(Answer.Number(rom.ReadValue(cells, index)));
            }
            rows.Add(row);
        }
        answer["rows"] = rows;
    }

    // The axis beside the cells in the range, or null if the table has none there.
    private static JsonObject? DescribeAxis(RomImage rom, Axis? axis, int from, int to)
    {
        if (axis is null)
        {
            return null;
        }

        var answer = new JsonObject { ["name"] = axis.Name };
        if (axis.Values is null)
        {
            // A definition can have fewer labels than the table has cells.
            answer["units"] = axis.Units;
            answer["labels"] = Answer.TextArray((axis.Labels ?? []).Skip(from - 1).Take(to - from + 1));
            return answer;
        }

        RomAnswer.AddUnitsAndLimits(answer, axis.Values.Scaling);
        var values = new JsonArray();
        for (int i = from; i <= to && i <= axis.Values.Count; i++)
        {
            values.Add(Answer.Number(rom.ReadValue(axis.Values, i - 1)));
        }
        answer["values"] = values;
        return answer;
    }

    /// <summary>
    /// The table with this name, ignoring capitals and spaces round it. Throws if there's none,
    /// naming a few that are close.
    /// </summary>
    /// <param name="sameName">how many tables have the name</param>
    internal static TableDefinition FindTable(RomImage rom, string name, out int sameName)
    {
        List<TableDefinition> named = rom.Tables.Where(table => IsSameName(table.Name, name)).ToList();
        sameName = named.Count;
        if (named.Count == 0)
        {
            List<string> near = NearNames(rom, name);
            string hint = near.Count == 0
                ? "list_tables gives their names."
                : $"Close ones are: {string.Join(", ", near.Select(close => $"\"{close}\""))}.";
            throw new ToolException($"This ROM has no table \"{name}\". {hint}");
        }
        // Two can differ only by a space at the end, so the one written just the same comes first.
        return named.Find(table => table.Name == name) ?? named[0];
    }

    internal static string SameNameWarning(int sameName) =>
        $"This ROM's definition has {sameName} tables with this name, and this is only one of them.";

    // The names that share the most words with this one.
    private static List<string> NearNames(RomImage rom, string name)
    {
        string[] words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return rom.Tables
            .Select(table => (table.Name, Shared: words.Count(word => Has(table.Name, word))))
            .Where(candidate => candidate.Shared > 0)
            .OrderByDescending(candidate => candidate.Shared)
            .Take(MostNearNames)
            .Select(candidate => candidate.Name)
            .ToList();
    }

    private static string KindOf(TableDefinition table)
    {
        if (table.IsChecksum)
        {
            return "checksums";
        }
        return table.Kind switch
        {
            TableKind.Table3D => "3D",
            TableKind.Table2D => "2D",
            _ => "switch",
        };
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static bool IsSameName(string name, string other) =>
        string.Equals(name.Trim(), other.Trim(), StringComparison.OrdinalIgnoreCase);
}
