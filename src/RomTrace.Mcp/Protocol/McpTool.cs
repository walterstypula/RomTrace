using System.Text.Json;
using System.Text.Json.Nodes;

namespace RomTrace.Mcp.Protocol;

/// <summary>
/// Something a tool can be given.
/// </summary>
/// <param name="Type">"string", "number", "integer", "boolean", "array" (of strings) or "object"</param>
/// <param name="Description">what it's for, for the agent to read</param>
/// <param name="Parts">what an "object" has in it; null for the other types</param>
public sealed record ToolArgument(string Name, string Type, string Description, bool Required = false, IReadOnlyList<ToolArgument>? Parts = null);

/// <summary>
/// Something the agent can ask this program to do.
/// </summary>
/// <param name="Description">what it does and gives, for the agent to read</param>
/// <param name="ReadOnly">true if it changes nothing; the agent app may then run it without asking the user</param>
/// <param name="Destructive">true if something can be lost or written by it, so the agent app should ask the user first</param>
/// <param name="Run">does it: given the arguments, gives the answer</param>
public sealed record McpTool(
    string Name,
    string Description,
    IReadOnlyList<ToolArgument> Arguments,
    bool ReadOnly,
    bool Destructive,
    Func<JsonElement, JsonObject> Run)
{
    /// <summary>
    /// The tool as the agent app is told about it.
    /// </summary>
    public JsonObject Describe()
    {
        return new JsonObject
        {
            ["name"] = Name,
            ["description"] = Description,
            ["inputSchema"] = SchemaOf(Arguments),
            ["annotations"] = new JsonObject
            {
                ["readOnlyHint"] = ReadOnly,
                ["destructiveHint"] = Destructive,
            },
        };
    }

    /// <summary>
    /// The name of something given that the tool doesn't take, or null if there's none. Passing
    /// over a misspelt argument would give the agent an answer to something it didn't ask.
    /// </summary>
    public string? FindUnknownArgument(JsonElement given) => FindUnknown(given, Arguments);

    private static string? FindUnknown(JsonElement given, IReadOnlyList<ToolArgument> known)
    {
        foreach (JsonProperty property in given.EnumerateObject())
        {
            ToolArgument? argument = known.FirstOrDefault(argument => argument.Name == property.Name);
            if (argument is null)
            {
                return property.Name;
            }
            if (argument.Parts is not null && property.Value.ValueKind == JsonValueKind.Object)
            {
                string? unknown = FindUnknown(property.Value, argument.Parts);
                if (unknown is not null)
                {
                    return unknown;
                }
            }
        }
        return null;
    }

    // What can be given, as a JSON Schema: the form agent apps read.
    private static JsonObject SchemaOf(IReadOnlyList<ToolArgument> arguments)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (ToolArgument argument in arguments)
        {
            properties[argument.Name] = SchemaOf(argument);
            if (argument.Required)
            {
                required.Add(argument.Name);
            }
        }

        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        if (required.Count > 0)
        {
            schema["required"] = required;
        }
        schema["additionalProperties"] = false;
        return schema;
    }

    private static JsonObject SchemaOf(ToolArgument argument)
    {
        JsonObject schema = argument.Parts is null
            ? new JsonObject { ["type"] = argument.Type }
            : SchemaOf(argument.Parts);
        if (argument.Type == "array")
        {
            schema["items"] = new JsonObject { ["type"] = "string" };
        }
        schema["description"] = argument.Description;
        return schema;
    }
}
