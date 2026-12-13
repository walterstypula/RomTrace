using System.Text.Json;
using RomTrace.Definitions.Json;
using RomTrace.Mcp.Protocol;
using RomTrace.Mcp.Tools;

namespace RomTrace.Mcp.Tests;

/// <summary>
/// Calls the ROM tools one at a time, with the ROMs kept open from one call to the next. For a
/// test that has to do something to the files between two calls.
/// </summary>
public sealed class RomToolCaller(TestFolders folders)
{
    private readonly IReadOnlyList<McpTool> _tools =
        new RomTools(new SettingsFile(folders.SettingsPath), new AllowedFolders([folders.Roms]), new RomDrafts(), [new JsonDefinitionFormat()]).Tools();

    /// <summary>
    /// The tool's answer. A wrong call throws a <see cref="ToolException"/>.
    /// </summary>
    public JsonElement Call(string name, object arguments)
    {
        McpTool tool = _tools.Single(tool => tool.Name == name);
        return JsonElement.Parse(tool.Run(JsonSerializer.SerializeToElement(arguments)).ToJsonString());
    }
}
