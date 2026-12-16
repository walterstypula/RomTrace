using System.Text.Json;
using System.Text.Json.Nodes;

namespace RomTrace.AgentRom;

/// <summary>
/// The messages that go over the link, and their number.
/// </summary>
internal static class LinkMessages
{
    /// <summary>
    /// Goes up whenever these messages, or a tool's arguments or answer, change. Each end may be
    /// from another release, and guessing what the other means isn't safe with a ROM.
    /// </summary>
    public const int Version = 2;

    /// <summary>
    /// Comes first: which ROM the agent can work on.
    /// </summary>
    public static JsonObject Hello(string programVersion, RomDraft rom) => new()
    {
        ["link"] = Version,
        ["version"] = programVersion,
        ["rom"] = new JsonObject
        {
            ["name"] = Path.GetFileName(rom.Path),
            ["path"] = rom.Path,
            ["idInRom"] = rom.Found.RomId.InternalIdString,
        },
    };

    public static JsonObject Request(string tool, JsonElement arguments) => new()
    {
        ["tool"] = tool,
        ["arguments"] = JsonObject.Create(arguments),
    };

    public static JsonObject Answer(JsonObject answer) => new() { ["answer"] = answer };

    /// <param name="why">a sentence for the agent</param>
    public static JsonObject Refused(string why) => new() { ["refused"] = why };

    /// <summary>
    /// Comes last. A request that wasn't answered before it was not carried out.
    /// </summary>
    /// <param name="why">a sentence for the agent</param>
    public static JsonObject Closed(string why) => new() { ["closed"] = why };
}
