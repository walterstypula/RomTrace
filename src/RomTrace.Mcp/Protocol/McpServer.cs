using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using RomTrace.AgentRom;

namespace RomTrace.Mcp.Protocol;

/// <summary>
/// Answers an AI agent's app with the Model Context Protocol (MCP): JSON-RPC messages, one on
/// each line. It knows how to talk, not what the tools do.
/// </summary>
/// <remarks>
/// One message is read and answered before the next is read, so the tools never run at once.
/// Nothing the agent sends ends the program: whatever is wrong is answered with an error.
/// </remarks>
public sealed class McpServer
{
    // The versions of the protocol spoken here, newest first. 2025-03-26 isn't one: it needs
    // several messages in one line.
    private static readonly string[] Versions = ["2025-11-25", "2025-06-18", "2024-11-05"];

    // JSON-RPC's own numbers for what went wrong.
    private const int NotJson = -32700;
    private const int NotARequest = -32600;
    private const int UnknownMethod = -32601;
    private const int BadParameters = -32602;
    private const int InternalError = -32603;

    // For an answer to a message whose ID couldn't be read.
    private const string NoId = "null";

    // Leaves quotes and letters like é readable, rather than written as \u0022. The escaping
    // this turns off is only for JSON put in a web page.
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string _instructions;
    private readonly string _programVersion;
    private readonly IReadOnlyList<McpTool> _tools;
    private readonly TextWriter _log;

    /// <param name="programVersion">this program's version, which the agent app may show</param>
    /// <param name="instructions">what the agent should know before using the tools</param>
    /// <param name="log">where to write what went wrong, for the user; never where the answers go</param>
    public McpServer(string programVersion, string instructions, IReadOnlyList<McpTool> tools, TextWriter log)
    {
        _programVersion = programVersion;
        _instructions = instructions;
        _tools = tools;
        _log = log;
    }

    // A request that can't be answered as asked, and why.
    private sealed class RequestException(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }

    /// <summary>
    /// Answers messages until there are no more.
    /// </summary>
    public void Run(Stream input, Stream output)
    {
        var reader = new MessageReader(input);
        while (reader.Read() is { } line)
        {
            string? answer = AnswerTo(line);
            if (answer is null)
            {
                continue;
            }
            // Sent at once, as the agent app is waiting for it.
            output.Write(Encoding.UTF8.GetBytes(answer + "\n"));
            output.Flush();
        }
    }

    // The whole message to send back, or null when there's nothing to answer.
    private string? AnswerTo(IncomingLine line)
    {
        if (line.TooLong)
        {
            return ErrorAnswer(NoId, NotARequest, $"That message is longer than {MessageReader.MaxLineBytes} bytes, so it wasn't read.");
        }
        if (string.IsNullOrWhiteSpace(line.Text))
        {
            return null;
        }

        try
        {
            using JsonDocument message = JsonDocument.Parse(line.Text);
            return AnswerTo(message.RootElement);
        }
        catch (JsonException)
        {
            return ErrorAnswer(NoId, NotJson, "That isn't JSON.");
        }
        catch (InvalidOperationException)
        {
            // A name in it has half a character (like "\ud800"): JSON, but nothing can read it.
            return ErrorAnswer(NoId, NotARequest, "That isn't a JSON-RPC 2.0 request.");
        }
    }

    private string? AnswerTo(JsonElement message)
    {
        string? method = message.ValueKind == JsonValueKind.Object ? TextOf(message, "method") : null;
        if (method is null || TextOf(message, "jsonrpc") != "2.0")
        {
            return ErrorAnswer(NoId, NotARequest, "That isn't a JSON-RPC 2.0 request.");
        }

        if (!message.TryGetProperty("id", out JsonElement idElement))
        {
            // Without an ID it's only telling us something, like notifications/initialized, and
            // must never be answered.
            return null;
        }
        if (idElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
        {
            return ErrorAnswer(NoId, NotARequest, "A request's ID must be text or a number.");
        }

        // The ID goes back just as it was written: 1.0 mustn't come back as 1.
        string id = idElement.GetRawText();
        try
        {
            JsonObject result = ResultOf(method, message);
            return $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"result\":{result.ToJsonString(JsonOptions)}}}";
        }
        catch (RequestException ex)
        {
            return ErrorAnswer(id, ex.Code, ex.Message);
        }
        catch (Exception ex)
        {
            _log.WriteLine($"Couldn't answer {method}: {ex}");
            return ErrorAnswer(id, InternalError, "Something went wrong in RomTrace's MCP server. Its error output says what.");
        }
    }

    private static string ErrorAnswer(string id, int code, string message)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        return $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"error\":{error.ToJsonString(JsonOptions)}}}";
    }

    private JsonObject ResultOf(string method, JsonElement message)
    {
        // Not every method needs parameters, so they may be left out.
        JsonElement? parameters = null;
        if (message.TryGetProperty("params", out JsonElement given))
        {
            if (given.ValueKind != JsonValueKind.Object)
            {
                throw new RequestException(BadParameters, "\"params\" must be an object.");
            }
            parameters = given;
        }

        return method switch
        {
            "initialize" => Initialize(parameters),
            "ping" => new JsonObject(),
            "tools/list" => ListTools(),
            "tools/call" => CallTool(parameters),
            _ => throw new RequestException(UnknownMethod, $"There's no method \"{method}\"."),
        };
    }

    private JsonObject Initialize(JsonElement? parameters)
    {
        string? asked = parameters is null ? null : TextOf(parameters.Value, "protocolVersion");
        // The agent app decides whether the newest will do when the one it asked for isn't here.
        string version = asked is not null && Versions.Contains(asked) ? asked : Versions[0];
        return new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
            ["serverInfo"] = new JsonObject { ["name"] = "RomTrace", ["version"] = _programVersion },
            ["instructions"] = _instructions,
        };
    }

    private JsonObject ListTools()
    {
        var tools = new JsonArray();
        foreach (McpTool tool in _tools)
        {
            tools.Add(tool.Describe());
        }
        return new JsonObject { ["tools"] = tools };
    }

    private JsonObject CallTool(JsonElement? parameters)
    {
        string? name = parameters is null ? null : TextOf(parameters.Value, "name");
        if (parameters is null || name is null)
        {
            throw new RequestException(BadParameters, "\"params\" must have the tool's \"name\".");
        }
        McpTool tool = _tools.FirstOrDefault(tool => tool.Name == name)
            ?? throw new RequestException(BadParameters, $"There's no tool \"{name}\".");

        return RunTool(tool, ArgumentsIn(parameters.Value));
    }

    private static JsonElement ArgumentsIn(JsonElement parameters)
    {
        if (!parameters.TryGetProperty("arguments", out JsonElement arguments) || arguments.ValueKind == JsonValueKind.Null)
        {
            return JsonElement.Parse("{}");
        }
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            throw new RequestException(BadParameters, "\"arguments\" must be an object.");
        }
        return arguments;
    }

    // Whatever goes wrong in a tool is an answer too, marked as an error, so that the agent
    // reads it and can try again.
    private JsonObject RunTool(McpTool tool, JsonElement arguments)
    {
        try
        {
            string? unknown = tool.FindUnknownArgument(arguments);
            if (unknown is not null)
            {
                throw new ToolException($"{tool.Name} has no argument called \"{unknown}\".");
            }
            return ToolAnswer(tool.Run(arguments).ToJsonString(JsonOptions), isError: false);
        }
        catch (ToolException ex)
        {
            return ToolAnswer(ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            _log.WriteLine($"{tool.Name} failed: {ex}");
            return ToolAnswer($"Something went wrong in {tool.Name}. The error output of RomTrace's MCP server says what.", isError: true);
        }
    }

    private static JsonObject ToolAnswer(string text, bool isError)
    {
        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["isError"] = isError,
        };
    }

    // A text property, or null if it isn't there, isn't text, or has half a character in it
    // (JSON can spell one, like "\ud800", but it can't be read).
    private static string? TextOf(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
