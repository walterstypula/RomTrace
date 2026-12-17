using System.Text.Json;
using System.Text.Json.Nodes;
using RomTrace.AgentRom;

namespace RomTrace.Mcp;

/// <summary>
/// The ROM open in RomTrace itself, while the user lets the agent work on it there. RomTrace runs
/// the tools for it, so the user sees every change at once.
/// </summary>
/// <remarks>
/// Each connection gets a romId of its own. Once the connection has ended, that ID is refused for
/// good: RomTrace may have another ROM open by then. It's never answered from a copy instead.
/// </remarks>
public sealed class RomInRomTrace(string linkName, RomDrafts drafts, LinkWaits? waits = null) : IDisposable
{
    private readonly Dictionary<string, string> _whyEnded = []; // by the romId it had
    private AgentLinkClient? _connection;
    private string _romId = "";     // the connection's, while there is one

    /// <summary>
    /// Connects to RomTrace, unless it's connected already, and says which ROM is open there.
    /// </summary>
    public JsonObject Open()
    {
        bool wasAlreadyOpen = IsConnected();
        if (!wasAlreadyOpen)
        {
            _connection = AgentLinkClient.Connect(linkName, waits);
            _romId = drafts.NextId();
        }

        JsonObject answer = AskWhichRom();
        answer["wasAlreadyOpen"] = wasAlreadyOpen;
        answer["note"] = "This is the ROM the user is looking at. They see each change at once, can undo it, and can make changes of their own meanwhile, so read a table again before changing it.";
        return answer;
    }

    /// <summary>
    /// Whether this is, or was, a romId for the ROM open in RomTrace.
    /// </summary>
    public bool HasGiven(string romId) => _whyEnded.ContainsKey(romId) || (_connection is not null && romId == _romId);

    /// <summary>
    /// Runs a tool on the ROM the romId in its arguments is for: in RomTrace, if it's the one
    /// open there, or else here, on the agent's copy.
    /// </summary>
    /// <param name="given">the tool's arguments, as the agent gave them</param>
    public JsonObject Run(string tool, JsonElement given, Func<RomDraft, ToolArguments, JsonObject> runOnCopy)
    {
        var arguments = new ToolArguments(given);
        string romId = arguments.RequiredText("romId");
        if (HasGiven(romId))
        {
            return Call(romId, tool, given);
        }
        return runOnCopy(drafts.Get(romId), arguments);
    }

    /// <summary>
    /// Has RomTrace run the tool. Throws if the connection this romId was for has ended.
    /// </summary>
    /// <param name="given">the tool's arguments, as the agent gave them</param>
    public JsonObject Call(string romId, string tool, JsonElement given)
    {
        ThrowIfEnded(romId);

        // RomTrace has only the one ROM, and knows nothing of the IDs here.
        JsonObject arguments = JsonObject.Create(given)!;
        arguments.Remove("romId");
        JsonObject answer = _connection!.Call(tool, JsonSerializer.SerializeToElement(arguments));
        answer["romId"] = romId;
        return answer;
    }

    /// <summary>
    /// Ends the connection. The ROM stays open in RomTrace, with its changes.
    /// </summary>
    public JsonObject Close(string romId)
    {
        ThrowIfEnded(romId);
        End("It was closed with close_rom.");
        return new JsonObject
        {
            ["romId"] = romId,
            ["closed"] = true,
            ["note"] = "The ROM is still open in RomTrace, with all its changes, and the user's switch for AI agents is still on.",
        };
    }

    /// <summary>
    /// Whether there's a ROM to work on in RomTrace, and which, or why not.
    /// </summary>
    public JsonObject Describe()
    {
        try
        {
            JsonObject rom = IsConnected() ? AskWhichRom() : LookWhichRom();
            rom["available"] = true;
            return rom;
        }
        catch (ToolException ex)
        {
            // Connected, it may only be busy just now.
            return new JsonObject { ["available"] = IsConnected(), ["why"] = ex.Message };
        }
    }

    /// <summary>
    /// Why no copy may be opened now, and what to do. Null if one may, as the user's switch is off.
    /// </summary>
    /// <remarks>
    /// The user is looking at the ROM in RomTrace, and would take changes to a copy for changes to it.
    /// </remarks>
    public string? WhyNoCopy()
    {
        const string ifACopyIsWanted = "Only if the user wants a copy opened: they can turn RomTrace's switch for AI agents off first. Copies opened before can still be used.";
        if (!IsConnected())
        {
            try
            {
                using AgentLinkClient? connection = AgentLinkClient.ConnectIfThere(linkName, waits);
                if (connection is null)
                {
                    return null;
                }
            }
            catch (ToolException ex)
            {
                return $"No copy was opened, as RomTrace's switch for AI agents is on, but its ROM can't be used now. {ex.Message} Then use open_rom with openInRomTrace. {ifACopyIsWanted}";
            }
        }
        return $"The user lets you work on the ROM open in RomTrace, so no copy was opened. Use open_rom with openInRomTrace instead. {ifACopyIsWanted}";
    }

    public void Dispose() => _connection?.Dispose();

    // The path is asked for each time, as saving moves the ROM to a new file.
    private JsonObject AskWhichRom()
    {
        JsonObject changes = Call(_romId, "list_changes", JsonSerializer.SerializeToElement(new { }));
        return new JsonObject
        {
            ["romId"] = _romId,
            ["where"] = changes["where"]?.DeepClone(),
            ["path"] = changes["path"]?.DeepClone(),
            ["idInRom"] = changes["idInRom"]?.DeepClone(),
            ["changes"] = changes["changesInRom"]?.DeepClone(),
        };
    }

    // Connects only to look, and lets go again, so another agent can still have it.
    private JsonObject LookWhichRom()
    {
        using AgentLinkClient connection = AgentLinkClient.ConnectIfThere(linkName, waits) ?? throw new ToolException(AgentLinkClient.NothingThere);
        return new JsonObject { ["path"] = connection.RomPath, ["idInRom"] = connection.IdInRom };
    }

    private bool IsConnected()
    {
        if (_connection?.WhyEnded is { } why)
        {
            End(why);
        }
        return _connection is not null;
    }

    private void End(string why)
    {
        _whyEnded[_romId] = why;
        _connection!.Dispose();
        _connection = null;
    }

    private void ThrowIfEnded(string romId)
    {
        if (!IsConnected() || romId != _romId)
        {
            throw new ToolException($"{romId} can't be used any more. {_whyEnded[romId]} This call did nothing. " +
                "To go on with the ROM open in RomTrace, which may be another one now, use open_rom with openInRomTrace, and the new romId it gives.");
        }
    }
}
