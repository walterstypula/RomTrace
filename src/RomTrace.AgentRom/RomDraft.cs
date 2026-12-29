using RomTrace.RomEditor;

namespace RomTrace.AgentRom;

/// <summary>
/// A ROM the agent works on: either its own copy in memory, or the ROM open in RomTrace itself,
/// which the user is changing too.
/// </summary>
/// <param name="Id">what the agent calls it, like "rom-1"</param>
/// <param name="Path">the file's full path</param>
/// <param name="LastWrittenUtc">when the file had last been written, as the ROM was opened or last saved; the default if that isn't known</param>
/// <param name="FileSize">how big the file was, in bytes</param>
/// <param name="Rom">the ROM, with its changes: the agent's, and the user's own if it's open in RomTrace</param>
/// <param name="ChecksumsAsOpened">what its checksums were like when it was opened, whatever was changed or saved since</param>
/// <param name="Found">the definition it was opened with</param>
/// <param name="TablesLeftOut">the definition's tables that couldn't be used, each as "Name: why"</param>
public sealed record RomDraft(string Id, string Path, DateTime LastWrittenUtc, int FileSize, RomImage Rom, ChecksumReport ChecksumsAsOpened,
    FoundDefinition Found, IReadOnlyList<string> TablesLeftOut)
{
    /// <summary>
    /// Whether it's the ROM open in RomTrace itself, not a copy of the agent's own.
    /// </summary>
    public bool IsOpenInRomTrace { get; init; }

    /// <summary>
    /// Whether the file isn't the one that was opened or last saved any more: it's been written
    /// again, or is gone.
    /// </summary>
    public bool FileHasChanged()
    {
        var file = new FileInfo(Path);
        if (!file.Exists || file.Length != FileSize)
        {
            return true;
        }
        // Without a time to compare with, saying it has changed would only be a guess.
        bool timeIsKnown = LastWrittenUtc != default;
        return timeIsKnown && file.LastWriteTimeUtc != LastWrittenUtc;
    }

    /// <summary>
    /// How many of the ROM's values and switches differ from the ROM as opened or last saved. Where
    /// tables with values of different sizes overlap, or a switch and a table do, one change can be
    /// counted more than once. All that changed outside the tables and switches counts as one.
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
        foreach (TableDefinition table in ChangeList.SwitchesChanged(Rom))
        {
            changed.Add(table.SwitchAddress);
        }
        // How many of those bytes belong together isn't known, so they count as one change.
        int elsewhere = ChangeList.BytesChangedElsewhere(Rom) > 0 ? 1 : 0;
        return changed.Count + elsewhere;
    }
}
