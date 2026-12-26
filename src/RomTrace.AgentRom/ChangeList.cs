using System.Globalization;
using System.Text;
using RomTrace.RomEditor;

namespace RomTrace.AgentRom;

/// <summary>
/// One value that differs from the ROM as it was opened or last saved.
/// </summary>
/// <param name="X">which column it's in, counting from 1</param>
/// <param name="Y">which row it's in, counting from 1</param>
public sealed record ChangedValue(TablePart Part, int X, int Y, double Old, double New)
{
    /// <summary>
    /// The name of who changed it last, or null if none was kept: in a ROM the user has open, their
    /// own changes have none, and on an agent's own copy nothing has.
    /// </summary>
    public string? ChangedBy { get; init; }

    /// <param name="index">which of the part's values it is, row by row, counting from 0</param>
    public static ChangedValue At(TablePart part, int index, double oldValue, double newValue) =>
        new(part, index % part.Width + 1, index / part.Width + 1, oldValue, newValue);

    /// <summary>
    /// Where it is, like "x 2, y 1". An axis has only one way to count.
    /// </summary>
    public string Place
    {
        get
        {
            return Part.Name switch
            {
                TablePart.XAxis => $"x {X}",
                TablePart.YAxis => $"y {Y}",
                _ => $"x {X}, y {Y}",
            };
        }
    }

    /// <summary>
    /// How the new value is past its own table's limits, like "above the definition's max of
    /// 50", or null if it isn't.
    /// </summary>
    public string? PastLimit
    {
        get
        {
            Scaling limits = Part.Values.Scaling;
            if (limits.IsAboveMax(New))
            {
                return $"above the definition's max of {Answer.NumberText(limits.Max!.Value)}";
            }
            if (limits.IsBelowMin(New))
            {
                return $"below the definition's min of {Answer.NumberText(limits.Min!.Value)}";
            }
            return limits.IsPastLimits(New) ? "not a number, so not inside the definition's min and max" : null;
        }
    }
}

/// <summary>
/// Every change made to a ROM, table by table: for the agent, and for the text file beside a
/// saved ROM, which is what the user checks it by.
/// </summary>
public static class ChangeList
{
    /// <summary>
    /// Told to the agent with every saved ROM, and written in the file beside it. Take it out
    /// when saving has been proven on real ROMs.
    /// </summary>
    public const string DontFlashYet = "Saving has only been tested on a made-up ROM so far, so don't flash a ROM saved by RomTrace yet.";

    /// <summary>
    /// Finds the values that were changed. Tables can share an axis, or even their cells. A change
    /// to those is given under each of the tables, as it changes them all. Changed switches aren't
    /// values: <see cref="SwitchesChanged"/> finds those.
    /// </summary>
    public static List<ChangedValue> Of(RomImage rom)
    {
        var changes = new List<ChangedValue>();
        foreach (TableDefinition table in rom.Tables)
        {
            foreach (TablePart part in TablePart.Of(table))
            {
                AddChangesIn(part, rom, changes);
            }
        }
        return changes;
    }

    /// <summary>
    /// The switches that differ from the ROM as it was opened or last saved. The agent can't change
    /// one, so in a ROM the user has open, these are the user's own changes. A checksum table isn't
    /// a switch, though a definition gives it as one.
    /// </summary>
    public static List<TableDefinition> SwitchesChanged(RomImage rom)
    {
        var switches = new List<TableDefinition>();
        foreach (TableDefinition table in rom.Tables)
        {
            if (table.Kind == TableKind.Switch && !table.IsChecksum && rom.IsModified(table))
            {
                switches.Add(table);
            }
        }
        return switches;
    }

    /// <summary>
    /// How many bytes outside every table and switch differ from the ROM as it was opened or last saved.
    /// No table shows those, so they're only counted.
    /// </summary>
    public static int BytesChangedElsewhere(RomImage rom)
    {
        var isInATable = new bool[rom.Length];
        foreach (TableDefinition table in rom.Tables)
        {
            foreach (TablePart part in TablePart.Of(table))
            {
                isInATable.AsSpan(part.Values.Address, part.Values.ByteCount).Fill(true);
            }
            if (table.Kind == TableKind.Switch)
            {
                isInATable.AsSpan(table.SwitchAddress, table.SwitchSize).Fill(true);
            }
        }

        int changed = 0;
        for (int address = 0; address < rom.Length; address++)
        {
            if (!isInATable[address] && rom.IsChanged(address, 1))
            {
                changed++;
            }
        }
        return changed;
    }

    /// <summary>
    /// What changed that isn't a table's value, a sentence each, like "Sample Switch: switch changed, now
    /// off". All the bytes changed outside every table and switch are one sentence.
    /// </summary>
    public static List<string> DescribeOtherChanges(RomImage rom)
    {
        var texts = new List<string>();
        foreach (TableDefinition table in SwitchesChanged(rom))
        {
            // Another table in some of the same bytes can leave a switch in no state at all.
            string state = rom.SwitchState(table) ?? "in none of the states its definition gives";
            texts.Add($"{table.Name}: switch changed, now {state}");
        }
        int elsewhere = BytesChangedElsewhere(rom);
        if (elsewhere > 0)
        {
            string bytes = elsewhere == 1 ? "1 byte" : $"{elsewhere} bytes";
            texts.Add($"Outside the tables and switches: {bytes} changed");
        }
        return texts;
    }

    private static void AddChangesIn(TablePart part, RomImage rom, List<ChangedValue> changes)
    {
        for (int i = 0; i < part.Values.Count; i++)
        {
            if (rom.IsChanged(part.Values, i))
            {
                ChangedValue change = ChangedValue.At(part, i, rom.ReadOriginalValue(part.Values, i), rom.ReadValue(part.Values, i));
                changes.Add(change with { ChangedBy = rom.ChangedBy(part.Values, i) });
            }
        }
    }

    /// <summary>
    /// The text file that goes beside a saved ROM. It has no folders in it, as it may be passed
    /// on with the ROM, and a folder's name can be a customer's.
    /// </summary>
    /// <param name="changes">the changed values, found before the ROM was saved</param>
    /// <param name="otherChanges">what else changed in words, found then too</param>
    /// <param name="savedPath">the new ROM</param>
    /// <param name="checksums">what was done about its checksums</param>
    /// <param name="warnings">what else the user must know</param>
    public static string ToText(RomDraft draft, IReadOnlyList<ChangedValue> changes, IReadOnlyList<string> otherChanges,
        string savedPath, string checksums, IReadOnlyList<string> warnings)
    {
        var text = new StringBuilder();
        // In the ROM the user has open, some of the changes can be their own.
        text.AppendLine(draft.IsOpenInRomTrace
            ? "Changes made to the ROM open in RomTrace, saved by an AI agent. Those the agent made last say so; the others are the user's."
            : "Changes an AI agent made to a ROM, saved by RomTrace.Mcp.");
        text.AppendLine(DontFlashYet);
        text.AppendLine();
        text.AppendLine($"New ROM:    {OneLine(Path.GetFileName(savedPath))}");
        text.AppendLine($"Made from:  {OneLine(Path.GetFileName(draft.Path))}");
        text.AppendLine($"ID in ROM:  {OneLine(draft.Found.RomId.InternalIdString ?? "not known")}");
        text.AppendLine($"Definition: {OneLine(Path.GetFileName(draft.Found.File))}");
        text.AppendLine($"Saved:      {DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");
        text.AppendLine($"Checksums:  {OneLine(checksums)}");
        foreach (string warning in warnings)
        {
            text.AppendLine($"Warning:    {OneLine(warning)}");
        }
        text.AppendLine();
        text.AppendLine("Cells count from 1 at the top left: x goes across and y goes down. Tables can share an");
        text.AppendLine("axis or cells, and a change to those is listed under each of them.");

        AddChanges(text, changes);
        AddOtherChanges(text, otherChanges);
        return text.ToString();
    }

    private static void AddChanges(StringBuilder text, IReadOnlyList<ChangedValue> changes)
    {
        TablePart? part = null;
        foreach (ChangedValue change in changes)
        {
            if (!ReferenceEquals(change.Part, part))
            {
                part = change.Part;
                text.AppendLine();
                text.AppendLine(HeadingOf(part));
            }
            string pastLimit = change.PastLimit is null ? "" : $" ({change.PastLimit})";
            string changedBy = change.ChangedBy is null ? "" : $", by {change.ChangedBy}";
            text.AppendLine($"  {change.Place}: {Answer.NumberText(change.Old)} -> {Answer.NumberText(change.New)}{pastLimit}{changedBy}");
        }
    }

    private static void AddOtherChanges(StringBuilder text, IReadOnlyList<string> otherChanges)
    {
        if (otherChanges.Count == 0)
        {
            return;
        }
        text.AppendLine();
        foreach (string change in otherChanges)
        {
            text.AppendLine(OneLine(change));
        }
    }

    // Like "Sample Timing, x axis (g/rev)".
    private static string HeadingOf(TablePart part)
    {
        Scaling scaling = part.Values.Scaling;
        string units = scaling.Units.Length == 0 ? "" : $" ({scaling.Units})";
        string noLimits = scaling.Min is null && scaling.Max is null ? " - the definition gives no min or max" : "";
        return OneLine(part.FullName + units) + noLimits;
    }

    // A name from a definition with a line break in it could pass for a line of this list.
    private static string OneLine(string text)
    {
        var line = new StringBuilder();
        foreach (char c in text)
        {
            bool breaksTheLine = char.IsControl(c) || c is '\u2028' or '\u2029';
            line.Append(breaksTheLine ? ' ' : c);
        }
        return line.ToString();
    }
}
