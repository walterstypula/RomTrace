using RomTrace.AgentRom;
using RomTrace.RomEditor;

namespace RomTrace.Mcp;

/// <summary>
/// The ROMs the agent has open.
/// </summary>
public sealed class RomDrafts
{
    /// <summary>
    /// The most ROMs open at once. An agent has no reason to need more, and would go on opening
    /// them without ever closing one.
    /// </summary>
    public const int MostOpen = 4;

    private readonly List<RomDraft> _open = [];
    private int _lastNumber;

    /// <summary>
    /// The draft of the ROM at this path, or null if it isn't open.
    /// </summary>
    public RomDraft? FindByPath(string path) =>
        _open.Find(draft => string.Equals(draft.Path, path, AllowedFolders.PathComparison));

    public RomDraft Get(string id)
    {
        return _open.Find(draft => draft.Id == id)
            ?? throw new ToolException($"There's no open ROM \"{id}\". Open one with open_rom, and use the romId it gives.");
    }

    /// <summary>
    /// Throws if no more ROMs can be open at once, so it's known before one is read.
    /// </summary>
    public void ThrowIfFull()
    {
        if (_open.Count >= MostOpen)
        {
            string open = string.Join(", ", _open.Select(draft => $"{draft.Id} ({draft.Path})"));
            throw new ToolException($"{MostOpen} ROMs are open, which is the most at once: {open}. Close one with close_rom first. That throws its changes away, so save them or ask the user before.");
        }
    }

    /// <summary>
    /// Adds a ROM that has been read. Whether there's room is for the caller to ask first.
    /// </summary>
    public RomDraft Add(string path, DateTime lastWrittenUtc, int fileSize, RomImage rom, FoundDefinition found, IReadOnlyList<string> tablesLeftOut)
    {
        var draft = new RomDraft(NextId(), path, lastWrittenUtc, fileSize, rom, rom.CheckChecksums(), found, tablesLeftOut);
        _open.Add(draft);
        return draft;
    }

    /// <summary>
    /// An ID for a ROM about to be opened, here or elsewhere. Always a new one, so an ID from
    /// before can never mean another customer's ROM.
    /// </summary>
    public string NextId()
    {
        _lastNumber++;
        return $"rom-{_lastNumber}";
    }

    /// <summary>
    /// Throws the draft away, with its changes.
    /// </summary>
    public void Remove(RomDraft draft) => _open.Remove(draft);
}
