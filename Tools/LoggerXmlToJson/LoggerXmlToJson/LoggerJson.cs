using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LoggerXmlToJson;

/// <summary>
/// Turns a <see cref="LoggerDefinition"/> into JSON text and back.
/// </summary>
public static class LoggerJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // Write characters like °, ü and < as they are, instead of °, ü and <.
        // ("Unsafe" only matters when JSON is pasted into an HTML page, which this isn't.)
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Serialize(LoggerDefinition definition)
    {
        JsonNode json = JsonSerializer.SerializeToNode(definition, Options)!;
        return JsonFormatter.Format(json, Options);
    }

    public static LoggerDefinition Deserialize(string json) =>
        JsonSerializer.Deserialize<LoggerDefinition>(json, Options)
        ?? throw new JsonException("The JSON is null, not a logger definition.");
}
