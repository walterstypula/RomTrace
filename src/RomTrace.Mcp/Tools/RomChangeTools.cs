using System.Text.Json;
using System.Text.Json.Nodes;
using RomTrace.AgentRom;
using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The tools that change an open ROM in memory: change a table, list the changes, or throw them
/// away. Nothing here writes a file.
/// </summary>
public sealed class RomChangeTools
{
    private readonly RomDrafts _drafts;
    private readonly RomInRomTrace _inRomTrace;

    public RomChangeTools(RomDrafts drafts, RomInRomTrace inRomTrace)
    {
        _drafts = drafts;
        _inRomTrace = inRomTrace;
    }

    public IReadOnlyList<McpTool> Tools() =>
    [
        new McpTool("change_table",
            $"Changes cells or axis values of a table in an open ROM, up to {TableChanger.MostCells} at once. Only the ROM in memory changes, not the file: the copy here, or the ROM open in RomTrace if that's the romId. Values are kept inside the definition's min and max, and to what the ROM can store, so look at the new values in the answer: they can differ from those asked for. One that's past a limit already can stay or move back, but not go further. Where the definition gives no min or max, nothing says which values are safe. Tables can share an axis or cells: the answer names the others that changed too, and if any of those would go past its own min or max, nothing is changed. Nor is anything changed if a switch or the checksums would change too, or if a value would become something that isn't a number.",
            [
                SharedArguments.RomId,
                new ToolArgument("table", "string", "The table's name, as list_tables gives it.", Required: true),
                new ToolArgument("part", "string", "What to change: \"cells\", \"x\" (the axis across the top) or \"y\" (the axis down the side). A 2D table's axis is x.", Required: true),
                new ToolArgument("way", "string", "How: \"set\" to the amount, \"add\" the amount (a minus number takes off), or \"multiply\" by it (1.1 is 10% more).", Required: true),
                new ToolArgument("amount", "number", "The number to set, add or multiply by. To set or add, it's in the units read_table gives.", Required: true),
                SharedArguments.Range,
            ],
            ReadOnly: false, Destructive: false, ChangeTable),

        new McpTool("list_changes",
            $"Lists every change made to an open ROM since it was opened or last saved, the user's own too if it's the one open in RomTrace, table by table, with the old and new values, {TableChanger.ChangesAtOnce} at a time. One that's past its table's min or max has a warning. Show them to the user before saving.",
            [SharedArguments.RomId, SharedArguments.From],
            ReadOnly: true, Destructive: false, ListChanges),

        new McpTool("close_rom",
            "Closes an open ROM and throws its changes away. They can't be got back. The file isn't touched. For the ROM open in RomTrace it only lets go of it: it stays open there, with its changes.",
            [SharedArguments.RomId],
            ReadOnly: false, Destructive: true, arguments => CloseRom(new ToolArguments(arguments))),
    ];

    private JsonObject ChangeTable(JsonElement given)
    {
        var arguments = new ToolArguments(given);
        string romId = arguments.RequiredText("romId");
        if (_inRomTrace.HasGiven(romId))
        {
            return _inRomTrace.Call(romId, "change_table", given);
        }
        RomDraft draft = _drafts.Get(romId);
        return TableChanger.ChangeTable(draft, arguments);
    }

    private JsonObject ListChanges(JsonElement given)
    {
        var arguments = new ToolArguments(given);
        string romId = arguments.RequiredText("romId");
        if (_inRomTrace.HasGiven(romId))
        {
            return _inRomTrace.Call(romId, "list_changes", given);
        }
        RomDraft draft = _drafts.Get(romId);
        return TableChanger.ListChanges(draft, arguments);
    }

    private JsonObject CloseRom(ToolArguments arguments)
    {
        string romId = arguments.RequiredText("romId");
        if (_inRomTrace.HasGiven(romId))
        {
            return _inRomTrace.Close(romId);
        }
        RomDraft draft = _drafts.Get(romId);
        JsonObject answer = RomAnswer.AboutRom(draft);
        answer["closed"] = true;
        answer["changesThrownAway"] = draft.CountChanges();
        _drafts.Remove(draft);
        return answer;
    }
}
