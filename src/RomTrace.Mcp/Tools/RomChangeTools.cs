using System.Text.Json.Nodes;
using RomTrace.Mcp.Protocol;
using RomTrace.RomEditor;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The tools that change an open ROM in memory: change a table, list the changes, or throw them
/// away. Nothing here writes a file.
/// </summary>
public sealed class RomChangeTools
{
    // These keep a full answer to about 60 KB, as agent apps cut off or refuse one much longer.
    private const int MostCells = 500;
    internal const int ChangesAtOnce = 250;

    private const int MostTablesNamed = 50;

    private readonly RomDrafts _drafts;

    public RomChangeTools(RomDrafts drafts)
    {
        _drafts = drafts;
    }

    public IReadOnlyList<McpTool> Tools() =>
    [
        new McpTool("change_table",
            $"Changes cells or axis values of a table in an open ROM, up to {MostCells} at once. Only the copy in memory changes, not the file. Values are kept inside the definition's min and max, and to what the ROM can store, so look at the new values in the answer: they can differ from those asked for. One that's past a limit already can stay or move back, but not go further. Where the definition gives no min or max, nothing says which values are safe. Tables can share an axis or cells: the answer names the others that changed too, and if any of those would go past its own min or max, nothing is changed. Nor is anything changed if a switch or the checksums would change too, or if a value would become something that isn't a number.",
            [
                RomTools.RomId,
                new ToolArgument("table", "string", "The table's name, as list_tables gives it.", Required: true),
                new ToolArgument("part", "string", "What to change: \"cells\", \"x\" (the axis across the top) or \"y\" (the axis down the side). A 2D table's axis is x.", Required: true),
                new ToolArgument("way", "string", "How: \"set\" to the amount, \"add\" the amount (a minus number takes off), or \"multiply\" by it (1.1 is 10% more).", Required: true),
                new ToolArgument("amount", "number", "The number to set, add or multiply by. To set or add, it's in the units read_table gives.", Required: true),
                CellRange.Argument,
            ],
            ReadOnly: false, Destructive: false, arguments => ChangeTable(new ToolArguments(arguments))),

        new McpTool("list_changes",
            $"Lists every change made to an open ROM since it was opened, table by table, with the old and new values, {ChangesAtOnce} at a time. One that's past its table's min or max has a warning. Show them to the user before saving.",
            [RomTools.RomId, Answer.From],
            ReadOnly: true, Destructive: false, arguments => ListChanges(new ToolArguments(arguments))),

        new McpTool("close_rom",
            "Closes an open ROM and throws its changes away. They can't be got back. The file isn't touched.",
            [RomTools.RomId],
            ReadOnly: false, Destructive: true, arguments => CloseRom(new ToolArguments(arguments))),
    ];

    private JsonObject ChangeTable(ToolArguments arguments)
    {
        double amount = arguments.RequiredNumber("amount");
        RomDraft draft = _drafts.Get(arguments.RequiredText("romId"));
        TableDefinition table = RomTools.FindTable(draft.Rom, arguments.RequiredText("table"), out int sameName);
        ThrowIfCantBeChanged(draft.Rom, table, sameName);
        TablePart part = PartToChange(table, arguments.RequiredText("part"));
        string way = arguments.RequiredText("way");
        CellRange range = CellRange.Read(arguments.Parts("range"), part.Width, part.Height);
        if (range.Count > MostCells)
        {
            throw new ToolException($"That's {range.Count} values, and up to {MostCells} can be changed at once. There are {part.Width} across and {part.Height} down: give a \"range\" with fromX, toX, fromY and toY.");
        }

        List<int> indexes = range.IndexesIn(part.Width);
        List<double> oldValues = ReadValues(draft.Rom, part.Values, indexes);

        // Tried on a copy first, so a change that's refused never touches the open ROM, and can't
        // leave it partly changed.
        RomImage changedCopy = draft.Rom.CopyAsItIsNow();
        Change(changedCopy, part, indexes, way, amount);
        ThrowIfASwitchOrChecksumsChanged(changedCopy);
        List<TablePart> othersChanged = SharedValues.OtherPartsChanged(changedCopy, part);
        ThrowIfNoLongerANumber(draft.Rom, changedCopy, [part, .. othersChanged]);
        ThrowIfTakenPastLimits(draft.Rom, changedCopy, othersChanged);
        EditResult result = Change(draft.Rom, part, indexes, way, amount);

        JsonObject answer = RomTools.AboutRom(draft);
        answer["table"] = table.Name;
        answer["part"] = part.Name;
        RomTools.AddUnitsAndLimits(answer, part.Values.Scaling);
        answer["changed"] = result.Changed;
        answer["keptToALimit"] = result.Clamped;
        answer["leftAsTheyWere"] = result.NotKeptInsideLimits;
        answer["pastALimit"] = CountPastLimits(draft.Rom, part.Values, indexes);
        answer["whatTheseMean"] = "keptToALimit: stopped at the definition's min or max, or at what the ROM can store. leftAsTheyWere: couldn't be kept inside the min and max, so not changed. pastALimit: past the min or max now, as the ROM had them past it before.";
        answer["values"] = DescribeValues(draft.Rom, part, indexes, oldValues);
        AddOthersChanged(answer, othersChanged);
        answer["changesInRom"] = draft.CountChanges();
        return answer;
    }

    private static void ThrowIfCantBeChanged(RomImage rom, TableDefinition table, int sameName)
    {
        if (sameName > 1)
        {
            throw new ToolException($"This ROM's definition has {sameName} tables called \"{table.Name}\", so it isn't clear which one to change. The user can change it in RomTrace.");
        }
        if (table.IsChecksum)
        {
            throw new ToolException($"\"{table.Name}\" holds the ROM's checksums. {rom.WhyChecksumsArentEdited("They aren't changed by hand.")}");
        }
        if (table.Cells is null)
        {
            throw new ToolException($"\"{table.Name}\" is a switch. It can be read here, but only changed in RomTrace.");
        }
    }

    private static TablePart PartToChange(TableDefinition table, string name)
    {
        if (name is not (TablePart.Cells or TablePart.XAxis or TablePart.YAxis))
        {
            throw new ToolException("\"part\" must be \"cells\", \"x\" or \"y\".");
        }
        return TablePart.Of(table).Find(part => part.Name == name)
            ?? throw new ToolException($"\"{table.Name}\" has no {name} axis that can be changed: it has none, or only labels from the definition.");
    }

    // Nothing has changed if this throws: the whole change is worked out before any of it is made.
    private static EditResult Change(RomImage rom, TablePart part, List<int> indexes, string way, double amount)
    {
        // The limits are kept to here, whatever the user's settings say. Going past them is for a
        // person looking at the table, not for an agent.
        const bool ignoreLimits = false;
        try
        {
            return way switch
            {
                "set" => ValueEditor.Set(rom, part.Values, indexes, amount, ignoreLimits: ignoreLimits, tableName: part.Table.Name),
                "add" => ValueEditor.Add(rom, part.Values, indexes, amount, ignoreLimits: ignoreLimits, tableName: part.Table.Name),
                "multiply" => ValueEditor.MultiplyBy(rom, part.Values, indexes, amount, ignoreLimits: ignoreLimits, tableName: part.Table.Name),
                _ => throw new ToolException("\"way\" must be \"set\", \"add\" or \"multiply\"."),
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            throw new ToolException($"Nothing was changed. {ex.Message}", ex);
        }
    }

    // A cell can use the same bytes as a switch or a checksum, which the agent may not change.
    private static void ThrowIfASwitchOrChecksumsChanged(RomImage changedCopy)
    {
        TableDefinition? table = SharedValues.FindSwitchOrChecksumsChanged(changedCopy);
        if (table is null)
        {
            return;
        }
        string why = table.IsChecksum
            ? $"That would also change \"{table.Name}\", which holds the ROM's checksums and uses some of the same bytes of the ROM. {changedCopy.WhyChecksumsArentEdited("They aren't changed by hand.")}"
            : $"That would also change \"{table.Name}\", a switch that uses some of the same bytes of the ROM. A switch can only be changed in RomTrace.";
        throw new ToolException($"Nothing was changed. {why} Leave out the values it shares.");
    }

    // A value is rounded to what the ROM can store, and that can be a number its formula has no
    // answer for, like 0 in 1/x. The limits can't catch that in a table that doesn't have both.
    private static void ThrowIfNoLongerANumber(RomImage before, RomImage after, List<TablePart> parts)
    {
        ChangedValue? lost = SharedValues.FindNoLongerANumber(before, after, parts);
        if (lost is not null)
        {
            throw new ToolException($"Nothing was changed. The value of \"{lost.Part.FullName}\" at {lost.Place} would go from {Answer.NumberText(lost.Old)} to something that's not a number, once rounded to what the ROM can store.");
        }
    }

    // The table being changed has been kept to its own limits. Another that uses the same bytes
    // can have tighter ones, or be in other units.
    private static void ThrowIfTakenPastLimits(RomImage before, RomImage after, List<TablePart> sharing)
    {
        ChangedValue? past = SharedValues.FindTakenPastLimits(before, after, sharing);
        if (past is null)
        {
            return;
        }
        Scaling scaling = past.Part.Values.Scaling;
        string min = scaling.Min is null ? "none" : Answer.NumberText(scaling.Min.Value);
        string max = scaling.Max is null ? "none" : Answer.NumberText(scaling.Max.Value);
        string units = scaling.Units.Length == 0 ? "" : $" ({scaling.Units})";
        throw new ToolException($"Nothing was changed. \"{past.Part.FullName}\"{units} uses the same bytes of the ROM, and its value at {past.Place} would go from {Answer.NumberText(past.Old)} to {Answer.NumberText(past.New)}, which is {past.PastLimit}. Its limits: min {min}, max {max}. Change these cells by less, or leave out the ones it shares.");
    }

    private static List<double> ReadValues(RomImage rom, StoredValues values, List<int> indexes)
    {
        var numbers = new List<double>();
        foreach (int index in indexes)
        {
            numbers.Add(rom.ReadValue(values, index));
        }
        return numbers;
    }

    private static int CountPastLimits(RomImage rom, StoredValues values, List<int> indexes)
    {
        int count = 0;
        foreach (int index in indexes)
        {
            if (values.Scaling.IsPastLimits(rom.ReadValue(values, index)))
            {
                count++;
            }
        }
        return count;
    }

    private static JsonArray DescribeValues(RomImage rom, TablePart part, List<int> indexes, List<double> oldValues)
    {
        var values = new JsonArray();
        for (int i = 0; i < indexes.Count; i++)
        {
            double newValue = rom.ReadValue(part.Values, indexes[i]);
            values.Add(DescribeValue(ChangedValue.At(part, indexes[i], oldValues[i], newValue)));
        }
        return values;
    }

    // An axis has only one way to count.
    private static JsonObject DescribeValue(ChangedValue value)
    {
        var answer = new JsonObject();
        if (value.Part.Name != TablePart.YAxis)
        {
            answer["x"] = value.X;
        }
        if (value.Part.Name != TablePart.XAxis)
        {
            answer["y"] = value.Y;
        }
        answer["old"] = Answer.Number(value.Old);
        answer["new"] = Answer.Number(value.New);
        return answer;
    }

    private static void AddOthersChanged(JsonObject answer, List<TablePart> others)
    {
        if (others.Count > 0)
        {
            answer["alsoChangedTotal"] = others.Count;
            answer["alsoChanged"] = Answer.TextArray(others.Take(MostTablesNamed).Select(part => part.FullName));
            answer["whyAlsoChanged"] = "These use the same bytes of the ROM, so they changed too. Tell the user.";
        }
    }

    private JsonObject ListChanges(ToolArguments arguments)
    {
        RomDraft draft = _drafts.Get(arguments.RequiredText("romId"));
        int from = arguments.WholeNumber("from", ifNotGiven: 1, lowest: 1);

        JsonObject answer = RomTools.AboutRom(draft);
        answer["changesInRom"] = draft.CountChanges();
        answer["note"] = "Tables can share an axis or cells. A change to those is listed under each of them. changesInRom counts it once, or more than once where the tables store values of different sizes.";
        Answer.AddPage(answer, "changes", ChangeList.Of(draft.Rom), from, ChangesAtOnce, DescribeChange);
        return answer;
    }

    /// <summary>
    /// A change, with the table it's in, and a warning if it's past that table's limits.
    /// </summary>
    internal static JsonObject DescribeChange(ChangedValue change)
    {
        JsonObject answer = DescribeValue(change);
        answer.Insert(0, "table", change.Part.Table.Name);
        answer.Insert(1, "part", change.Part.Name);
        if (change.PastLimit is not null)
        {
            answer["warning"] = $"The new value is {change.PastLimit}.";
        }
        return answer;
    }

    private JsonObject CloseRom(ToolArguments arguments)
    {
        RomDraft draft = _drafts.Get(arguments.RequiredText("romId"));
        JsonObject answer = RomTools.AboutRom(draft);
        answer["closed"] = true;
        answer["changesThrownAway"] = draft.CountChanges();
        _drafts.Remove(draft);
        return answer;
    }
}
