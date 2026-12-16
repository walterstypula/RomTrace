using System.Text.Json;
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
    private readonly RomInRomTrace _inRomTrace;
    private readonly bool _allowSave;

    /// <param name="allowSave">whether the user lets the agent save ROMs</param>
    public RomSaveTool(AllowedFolders folders, RomDrafts drafts, RomInRomTrace inRomTrace, bool allowSave)
    {
        _folders = folders;
        _drafts = drafts;
        _inRomTrace = inRomTrace;
        _allowSave = allowSave;
    }

    public McpTool Tool() =>
        new("save_rom",
            "Saves an open ROM with its changes as a new file in the original's folder, with a text file beside it that lists the changes, then closes it. The ROM open in RomTrace isn't closed: the new file is then the one open there, with the user's own changes in it too, and undo starts again from there. Never overwrites a file. Works only if the user has turned saving on. Show the user the changes and ask before using it.",
            [
                SharedArguments.RomId,
                new ToolArgument("fileName", "string", "The new file's name, without a folder, ending in .bin or .hex. If not given, the original's name with \"-changed\" after it."),
            ],
            ReadOnly: false, Destructive: true, Save);

    private JsonObject Save(JsonElement given)
    {
        // First, whichever ROM it is: RomTrace doesn't know what this program was started with.
        if (!_allowSave)
        {
            throw new ToolException("Saving is turned off. Only the user can turn it on, by adding --allow-save to the options RomTrace.Mcp is started with, in the agent app's MCP settings.");
        }

        var arguments = new ToolArguments(given);
        string romId = arguments.RequiredText("romId");
        if (_inRomTrace.HasGiven(romId))
        {
            return _inRomTrace.Call(romId, "save_rom", given);
        }
        RomDraft draft = _drafts.Get(romId);
        return RomSaver.Save(draft, arguments, _folders.Check, _drafts.Remove);
    }
}
