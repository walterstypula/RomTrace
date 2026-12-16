using System.Text.Json.Nodes;
using RomTrace.RomEditor;
using RomTrace.Trace;

namespace RomTrace.AgentRom;

/// <summary>
/// What has to be known of a table to find which of its cells a row of logged values falls in:
/// its size, and its axes as they are now.
/// </summary>
/// <param name="X">the axis across the top, or null if the definition gives none; a value that isn't a number is NaN</param>
/// <param name="Y">the axis down the side, the same way</param>
public sealed record TableShape(int SizeX, int SizeY, TracedAxis? X, TracedAxis? Y)
{
    /// <summary>
    /// What to ask for over the link to get a table's shape.
    /// </summary>
    public const string Request = "table_shape";

    /// <summary>
    /// The shape of a table of this ROM, as it can be sent over the link, and which ROM it is.
    /// Changes nothing.
    /// </summary>
    public static JsonObject Describe(RomDraft draft, ToolArguments arguments)
    {
        TableDefinition table = TableReader.FindTable(draft.Rom, arguments.RequiredText("table"), out int sameName);
        if (table.IsChecksum)
        {
            throw new ToolException($"\"{table.Name}\" holds the ROM's checksums, so a log has no place in it.");
        }
        if (table.Cells is null)
        {
            throw new ToolException($"\"{table.Name}\" is a switch, so a log has no place in it.");
        }

        JsonObject answer = RomAnswer.AboutRom(draft);
        answer["table"] = table.Name;
        if (sameName > 1)
        {
            answer["warning"] = TableReader.SameNameWarning(sameName);
        }
        answer["sizeX"] = table.SizeX;
        answer["sizeY"] = table.SizeY;
        answer["xAxis"] = DescribeAxis(draft.Rom.ReadTracedAxis(table.XAxis));
        answer["yAxis"] = DescribeAxis(draft.Rom.ReadTracedAxis(table.YAxis));
        return answer;
    }

    /// <summary>
    /// The shape in an answer that <see cref="Describe"/> made.
    /// </summary>
    public static TableShape Read(JsonObject answer)
    {
        return new TableShape((int)answer["sizeX"]!, (int)answer["sizeY"]!, ReadAxis(answer["xAxis"]), ReadAxis(answer["yAxis"]));
    }

    private static JsonObject? DescribeAxis(TracedAxis? axis)
    {
        if (axis is null)
        {
            return null;
        }
        var values = new JsonArray();
        foreach (double value in axis.Labels)
        {
            // With all its digits: a rounded one could put a row in the cell beside its own. JSON
            // has no way to write one that isn't a number.
            values.Add(double.IsFinite(value) ? JsonValue.Create(value) : null);
        }
        return new JsonObject
        {
            ["logParam"] = axis.LogParam,
            ["name"] = axis.Name,
            ["units"] = axis.Units,
            ["values"] = values,
        };
    }

    private static TracedAxis? ReadAxis(JsonNode? axis)
    {
        if (axis is null)
        {
            return null;
        }
        var values = new List<double>();
        foreach (JsonNode? value in axis["values"]!.AsArray())
        {
            values.Add((double?)value ?? double.NaN);
        }
        return new TracedAxis((string?)axis["logParam"], (string)axis["name"]!, (string)axis["units"]!, values);
    }
}
