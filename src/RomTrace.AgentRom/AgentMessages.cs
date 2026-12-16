using RomTrace.RomEditor;

namespace RomTrace.AgentRom;

/// <summary>
/// What the user did with the "Let an AI agent work on this ROM" switch.
/// </summary>
/// <param name="Type">"agent.allow", the only one</param>
/// <param name="RomNumber">the ROM the user was looking at</param>
/// <param name="On">true to let an agent work on it, false to stop</param>
public sealed record AgentCommand(string Type, int? RomNumber = null, bool? On = null);

/// <summary>
/// Whether an AI agent may work on the ROM open in RomTrace, for the page.
/// </summary>
/// <param name="RomNumber">the ROM the switch was last turned on for; 0 before the first time</param>
/// <param name="Why">why it went off by itself, in a sentence; null while it's on, and when the user turned it off</param>
public sealed record AgentStateMessage(bool Allowed, int RomNumber, string? Why) : RomMessage("agentState");
