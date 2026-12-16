using System.Text;
using System.Text.Json;
using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp.Tests;

public sealed class ProtocolTests : IDisposable
{
    private const string Ping = """{"jsonrpc":"2.0","id":99,"method":"ping"}""";

    private readonly TestFolders _folders = new();
    private readonly TestAgent _agent;

    public ProtocolTests()
    {
        _agent = new TestAgent(_folders);
    }

    public void Dispose() => _folders.Dispose();

    private static int ErrorCode(JsonElement answer) => answer.GetProperty("error").GetProperty("code").GetInt32();

    [Theory]
    [InlineData("2024-11-05", "2024-11-05")]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2025-11-25", "2025-11-25")]
    [InlineData("2025-03-26", "2025-11-25")]
    [InlineData("someday", "2025-11-25")]
    public void Initialize_AnswersWithTheVersionAskedFor_OrTheNewest(string asked, string expected)
    {
        JsonElement answer = Assert.Single(_agent.Send(
            $$$$"""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"{{{{asked}}}}","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}"""));

        JsonElement result = answer.GetProperty("result");
        Assert.Equal(expected, result.GetProperty("protocolVersion").GetString());
        Assert.Equal("RomTrace", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Object, result.GetProperty("capabilities").GetProperty("tools").ValueKind);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("1.0")]
    [InlineData("12345678901234567890123")]
    [InlineData("\"abc \\u00e9\"")]
    public void AnId_GoesBackJustAsItCame(string id)
    {
        JsonElement answer = Assert.Single(_agent.Send($$"""{"jsonrpc":"2.0","id":{{id}},"method":"ping"}"""));

        Assert.Equal(id, answer.GetProperty("id").GetRawText());
        Assert.Equal("{}", answer.GetProperty("result").GetRawText());
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","method":"notifications/initialized"}""")]
    [InlineData("""{"jsonrpc":"2.0","method":"no/such/thing"}""")]
    [InlineData("""{"jsonrpc":"2.0","method":"tools/call","params":{"name":"list_logs"}}""")]
    [InlineData("")]
    [InlineData("   \r")]
    public void ANotification_OrABlankLine_IsNeverAnswered(string line)
    {
        JsonElement answer = Assert.Single(_agent.Send(line, Ping));

        Assert.Equal(99, answer.GetProperty("id").GetInt32());
    }

    [Theory]
    [InlineData("nonsense", -32700)]
    [InlineData("{\"jsonrpc\":\"2.0\",", -32700)]
    [InlineData("[]", -32600)]
    [InlineData("5", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1}""", -32600)]
    [InlineData("""{"id":1,"method":"ping"}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":null,"method":"ping"}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":{},"method":"ping"}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"\ud800"}""", -32600)]
    [InlineData("""{"\ud800":1,"jsonrpc":"2.0","id":1,"method":"nothing"}""", -32601)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"nothing"}""", -32601)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call"}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":[]}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"flash_car"}}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"list_logs","arguments":5}}""", -32602)]
    public void ABadMessage_IsAnsweredWithAnError_AndTheNextOneStillWorks(string line, int code)
    {
        List<JsonElement> answers = _agent.Send(line, Ping);

        Assert.Equal(2, answers.Count);
        Assert.Equal(code, ErrorCode(answers[0]));
        Assert.Equal("{}", answers[1].GetProperty("result").GetRawText());
    }

    [Fact]
    public void AMessageNestedTooDeep_IsAnsweredWithAnError()
    {
        string deep = new string('[', 100_000);

        Assert.Equal(-32700, ErrorCode(_agent.Send(deep, Ping)[0]));
    }

    [Fact]
    public void ALineOfOver1Mb_IsPassedOver_AndTheNextOneStillWorks()
    {
        string huge = new string(' ', MessageReader.MaxLineBytes - Ping.Length) + Ping;

        // Just the longest one allowed, then one byte more.
        Assert.Equal(99, Assert.Single(_agent.Send(huge)).GetProperty("id").GetInt32());
        List<JsonElement> answers = _agent.Send(" " + huge, Ping);

        Assert.Equal(2, answers.Count);
        Assert.Equal(-32600, ErrorCode(answers[0]));
        Assert.Equal(JsonValueKind.Null, answers[0].GetProperty("id").ValueKind);
        Assert.Equal(99, answers[1].GetProperty("id").GetInt32());
    }

    [Fact]
    public void TheLastMessage_IsAnswered_EvenWithNoLineBreak()
    {
        Assert.Single(_agent.SendBytes(Encoding.UTF8.GetBytes(Ping)));
        Assert.Empty(_agent.SendBytes([]));
    }

    [Fact]
    public void ToolsList_DescribesEveryTool_AndSaysWhichChangeThings()
    {
        JsonElement answer = Assert.Single(_agent.Send("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}"""));

        List<JsonElement> tools = answer.GetProperty("result").GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal(
            ["list_logs", "analyze_log", "read_log", "list_roms", "open_rom", "list_tables", "read_table", "change_table", "list_changes", "close_rom", "save_rom", "log_on_table"],
            tools.Select(tool => tool.GetProperty("name").GetString()));
        foreach (JsonElement tool in tools)
        {
            string name = tool.GetProperty("name").GetString()!;
            JsonElement hints = tool.GetProperty("annotations");
            Assert.Equal(name is not ("change_table" or "close_rom" or "save_rom"), hints.GetProperty("readOnlyHint").GetBoolean());
            Assert.Equal(name is "close_rom" or "save_rom", hints.GetProperty("destructiveHint").GetBoolean());
            Assert.Equal("object", tool.GetProperty("inputSchema").GetProperty("type").GetString());
        }

        JsonElement readTable = tools[6].GetProperty("inputSchema");
        JsonElement changeTable = tools[7].GetProperty("inputSchema");
        Assert.Equal(readTable.GetProperty("properties").GetProperty("range").GetRawText(), changeTable.GetProperty("properties").GetProperty("range").GetRawText());
        Assert.Equal(["romId", "table"], readTable.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
        Assert.Equal("integer", readTable.GetProperty("properties").GetProperty("range").GetProperty("properties").GetProperty("fromX").GetProperty("type").GetString());
    }

    [Fact]
    public void AnArgumentTheToolDoesntHave_IsRefused_NotPassedOver()
    {
        Assert.Equal("list_logs has no argument called \"form\".", _agent.AskAndFail("list_logs", new { form = 2 }));
        Assert.Equal("read_table has no argument called \"fromZ\".",
            _agent.AskAndFail("read_table", new { romId = "rom-1", table = "Big Map", range = new { fromZ = 1 } }));
    }

    [Fact]
    public void AnUnexpectedError_IsAPlainSentence_WithItsDetailsOnlyInTheLog()
    {
        var tool = new McpTool("broken", "Fails.", [], ReadOnly: true, Destructive: false, _ => throw new NullReferenceException("the details"));
        using var log = new StringWriter();
        using var output = new MemoryStream();
        var server = new McpServer("1.0.0", "", [tool], log);

        server.Run(new MemoryStream("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"broken"}}"""u8.ToArray()), output);

        string answer = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("\"isError\":true", answer);
        Assert.DoesNotContain("the details", answer);
        Assert.Contains("the details", log.ToString());
    }
}
