using RomTrace.Mcp.Protocol;
using RomTrace.RomEditor;

namespace RomTrace.Mcp;

/// <summary>
/// A ROM the agent has open. Changes are made only to this copy in memory.
/// </summary>
/// <param name="Id">what the agent calls it, like "rom-1"</param>
/// <param name="Path">the file's full path</param>
/// <param name="LastWrittenUtc">when the file had last been written, just before it was read</param>
/// <param name="FileSize">how big the file was, in bytes</param>
/// <param name="Rom">the ROM, with its changes</param>
/// <param name="ChecksumsAsOpened">what its checksums were like before any change</param>
/// <param name="Found">the definition it was opened with</param>
/// <param name="TablesLeftOut">the definition's tables that couldn't be used, each as "Name: why"</param>
public sealed record RomDraft(string Id, string Path, DateTime LastWrittenUtc, int FileSize, RomImage Rom, ChecksumReport ChecksumsAsOpened,
    FoundDefinition Found, IReadOnlyList<string> TablesLeftOut)
{
    /// <summary>
    /// Whether the file isn't the one that was read any more: it's been written again, or is gone.
    /// </summary>
    public bool FileHasChanged()
    {
        var file = new FileInfo(Path);
        return !file.Exists || file.Length != FileSize || file.LastWriteTimeUtc != LastWrittenUtc;
    }

    /// <summary>
    /// How many of the ROM's values differ from the file it was opened from. Where tables with
    /// values of different sizes overlap, one change can be counted more than once.
    /// </summary>
    public int CountChanges()
    {
        // By address, as two tables can share an axis, and that's one change.
        var changed = new HashSet<int>();
        foreach (TableDefinition table in Rom.Tables)
        {
            foreach (TablePart part in TablePart.Of(table))
            {
                for (int i = 0; i < part.Values.Count; i++)
                {
                    if (Rom.IsChanged(part.Values, i))
                    {
                        changed.Add(part.Values.AddressOf(i));
                    }
                }
            }
        }
        return changed.Count;
    }
}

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
        // Always a new number, so an ID from before can never mean another customer's ROM.
        _lastNumber++;
        var draft = new RomDraft($"rom-{_lastNumber}", path, lastWrittenUtc, fileSize, rom, rom.CheckChecksums(), found, tablesLeftOut);
        _open.Add(draft);
        return draft;
    }

    /// <summary>
    /// Throws the draft away, with its changes.
    /// </summary>
    public void Remove(RomDraft draft) => _open.Remove(draft);
}
