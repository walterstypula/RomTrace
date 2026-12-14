using System.Text.Json.Nodes;
using RomTrace.AgentRom;
using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The only tool that writes files: it saves a changed ROM as a new one, with a list of the
/// changes beside it, and only if the user has allowed saving.
/// </summary>
public sealed class RomSaveTool
{
    private readonly AllowedFolders _folders;
    private readonly RomDrafts _drafts;
    private readonly bool _allowSave;

    /// <param name="allowSave">whether the user lets the agent save ROMs</param>
    public RomSaveTool(AllowedFolders folders, RomDrafts drafts, bool allowSave)
    {
        _folders = folders;
        _drafts = drafts;
        _allowSave = allowSave;
    }

    public McpTool Tool() =>
        new("save_rom",
            "Saves an open ROM with its changes as a new file in the original's folder, with a text file beside it that lists the changes, then closes it. Never overwrites a file. Works only if the user has turned saving on. Show the user the changes and ask before using it.",
            [
                SharedArguments.RomId,
                new ToolArgument("fileName", "string", "The new file's name, without a folder, ending in .bin or .hex. If not given, the original's name with \"-changed\" after it."),
            ],
            ReadOnly: false, Destructive: true, arguments => Save(new ToolArguments(arguments)));

    private JsonObject Save(ToolArguments arguments)
    {
        if (!_allowSave)
        {
            throw new ToolException("Saving is turned off. Only the user can turn it on, by adding --allow-save to the options RomTrace.Mcp is started with, in the agent app's MCP settings.");
        }

        RomDraft draft = _drafts.Get(arguments.RequiredText("romId"));
        return RomSaver.Save(draft, arguments, _folders.Check, _drafts.Remove);
    }
}
