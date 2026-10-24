using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LoggerXmlToJson;

/// <summary>
/// Writes JSON indented, but puts small, flat objects and lists on one line:
/// <code>
/// "conversions": [
///   { "units": "F", "expression": "32+9*(x-37)/5", "format": "0" },
///   { "units": "C", "expression": "x-37", "format": "0" }
/// ]
/// </code>
/// </summary>
/// <remarks>
/// System.Text.Json's indented output puts every value on a line of its own. For a logger file,
/// with thousands of per-ROM addresses, that's several times longer and much harder to read.
/// </remarks>
public sealed class JsonFormatter
{
    // Longer than this and an object or list is spread over several lines after all.
    private const int MaxLineLength = 140;

    private const string Indent = "  ";

    private readonly StringBuilder text = new();
    private readonly JsonSerializerOptions options;
    private int lineStart; // where the current line starts in text, to work out how long it is

    private JsonFormatter(JsonSerializerOptions options) => this.options = options;

    public static string Format(JsonNode? json, JsonSerializerOptions options)
    {
        var formatter = new JsonFormatter(options);
        formatter.WriteValue(json, depth: 0);
        formatter.text.Append('\n');
        return formatter.text.ToString();
    }

    private void WriteValue(JsonNode? value, int depth)
    {
        if (IsFlat(value))
        {
            string oneLine = OneLine(value);
            int column = text.Length - lineStart;
            if (value is not (JsonObject or JsonArray) || column + oneLine.Length + 1 <= MaxLineLength) // + 1 for a comma
            {
                text.Append(oneLine);
                return;
            }
        }

        if (value is JsonObject obj)
        {
            text.Append('{');
            int i = 0;
            foreach ((string name, JsonNode? item) in obj)
            {
                NewLine(depth + 1);
                text.Append(Name(name));
                WriteValue(item, depth + 1);
                text.Append(++i < obj.Count ? "," : "");
            }
            NewLine(depth);
            text.Append('}');
        }
        else if (value is JsonArray array)
        {
            text.Append('[');
            for (int i = 0; i < array.Count; i++)
            {
                NewLine(depth + 1);
                WriteValue(array[i], depth + 1);
                text.Append(i + 1 < array.Count ? "," : "");
            }
            NewLine(depth);
            text.Append(']');
        }
    }

    private void NewLine(int depth)
    {
        text.Append('\n');
        lineStart = text.Length;
        for (int i = 0; i < depth; i++)
        {
            text.Append(Indent);
        }
    }

    /// <summary>
    /// The value written on one line: { "units": "C", "expression": "x-37" } or ["A1B2C3D4E5", "F6G7H8I9J0"].
    /// </summary>
    private string OneLine(JsonNode? value) => value switch
    {
        JsonObject { Count: 0 } => "{}",
        JsonObject obj => "{ " + string.Join(", ", obj.Select(p => Name(p.Key) + OneLine(p.Value))) + " }",
        JsonArray array => "[" + string.Join(", ", array.Select(OneLine)) + "]",
        null => "null",
        _ => value.ToJsonString(options),
    };

    private string Name(string name) => JsonSerializer.Serialize(name, options) + ": ";

    /// <summary>
    /// True for a plain value, a list of plain values, or an object holding only those.
    /// Anything with more nesting, like a list of objects, always gets one line per item.
    /// </summary>
    private static bool IsFlat(JsonNode? value) => value switch
    {
        JsonObject obj => obj.All(p => IsPlain(p.Value) || p.Value is JsonArray list && list.All(IsPlain)),
        JsonArray array => array.All(IsPlain),
        _ => true,
    };

    private static bool IsPlain(JsonNode? value) => value is not (JsonObject or JsonArray);
}
