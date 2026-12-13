using System.Text;
using System.Text.Json;

namespace RomTrace.Mcp.Tests;

/// <summary>
/// Stands in for an AI agent's app: runs the real program on streams in memory.
/// </summary>
public sealed class TestAgent
{
    private readonly string[] _options;
    private readonly List<string> _lines = [];

    /// <param name="romFolders">what to start the program with --rom-folder for</param>
    public TestAgent(TestFolders folders, params string[] romFolders)
    {
        var options = new List<string> { "--settings", folders.SettingsPath };
        foreach (string folder in romFolders)
        {
            options.Add("--rom-folder");
            options.Add(folder);
        }
        _options = options.ToArray();
    }

    /// <summary>Whether to start the program with --allow-save.</summary>
    public bool AllowSave { get; init; }

    /// <summary>What the program wrote to its error output.</summary>
    public string Log { get; private set; } = "";

    /// <summary>
    /// Sends these lines to the program, and gives the messages it answered with.
    /// </summary>
    public List<JsonElement> Send(params string[] lines) => SendBytes(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));

    public List<JsonElement> SendBytes(byte[] bytes)
    {
        using var output = new MemoryStream();
        using var log = new StringWriter();
        string[] options = AllowSave ? [.. _options, "--allow-save"] : _options;
        int exitCode = Program.Run(options, new MemoryStream(bytes), output, log);
        Log = log.ToString();
        Assert.Equal(0, exitCode);

        string text = Encoding.UTF8.GetString(output.ToArray());
        Assert.True(text.Length == 0 || text.EndsWith('\n'), "The last message has no line break.");
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonElement.Parse(line)).ToList();
    }

    /// <summary>
    /// Adds a call, to be made with the ones after it in one run of the program.
    /// </summary>
    public TestAgent Then(string tool, object? arguments = null)
    {
        _lines.Add(JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = _lines.Count + 1,
            method = "tools/call",
            @params = new { name = tool, arguments = arguments ?? new { } },
        }));
        return this;
    }

    /// <summary>
    /// Makes the calls added, then this one, and gives this one's answer. It must not be an error.
    /// </summary>
    public JsonElement Ask(string tool, object? arguments = null)
    {
        JsonElement result = LastResult(tool, arguments);
        Assert.False(result.GetProperty("isError").GetBoolean(), TextOf(result));
        return JsonElement.Parse(TextOf(result));
    }

    /// <summary>
    /// As <see cref="Ask"/>, but the answer must be an error. Gives its message.
    /// </summary>
    public string AskAndFail(string tool, object? arguments = null)
    {
        JsonElement result = LastResult(tool, arguments);
        Assert.True(result.GetProperty("isError").GetBoolean(), TextOf(result));
        return TextOf(result);
    }

    private JsonElement LastResult(string tool, object? arguments)
    {
        Then(tool, arguments);
        string[] lines = _lines.ToArray();
        _lines.Clear();
        return Send(lines)[^1].GetProperty("result");
    }

    private static string TextOf(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString()!;
}
