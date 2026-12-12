namespace RomTrace.RomEditor;

/// <summary>
/// Finds a Subaru ROM's checksum table in the ROM's own bytes, for a definition that doesn't
/// say where it is.
/// </summary>
/// <remarks>
/// A table is only found when its checksums are right on the ROM as it is, so a ROM whose
/// checksums are wrong or turned off has none to find. It looks at every 4-byte step of the ROM
/// for a run of entries like this:
/// <list type="bullet">
/// <item>at least two real entries first, or one followed straight away by at least four unused
/// entries (0, 0, 0x5AA5A55A). A real entry covers a range that starts on a 4-byte step, isn't
/// empty, is inside the ROM, and adds up right with its stored number;</item>
/// <item>then any more entries that are real or unused (0, 0, 0x5AA5A55A), up to the first
/// that's neither;</item>
/// <item>and the 12 bytes before it aren't a right entry, so it's the start of the run, not
/// part way along one.</item>
/// </list>
/// A run is left out when the 12 bytes just after it add up right in any shape: then the run
/// may have been cut short. It's also left out when the 12 bytes just before or after it look
/// like an entry but don't add up: it's most likely part of a table whose checksums are wrong.
/// So is a run whose ranges cover its own bytes: its stored numbers are part of their own sums,
/// so it could never be fixed. Every run found is given back; whoever asks decides what none,
/// one or more mean.
/// </remarks>
public static class SubaruChecksumFinder
{
    /// <summary>
    /// The name a found table is given. It starts like a definition's checksum table, so it's
    /// treated as one.
    /// </summary>
    public const string FoundTableName = "Checksum Fix (found in the ROM)";

    // One real entry on its own could be any three numbers that happen to add up, so a table
    // needs at least two in a row before it's believed...
    private const int LeastRealEntries = 2;

    // ...or one, followed straight away by at least this many unused entries. Some ROMs use
    // only one checksum and leave the rest of the table unused. Each unused entry is the same
    // twelve bytes, 0, 0 and 0x5AA5A55A, which ordinary data almost never holds, so four in a
    // row straight after an entry that adds up make it as certain as a second real entry would.
    private const int LeastUnusedAfterOneReal = 4;

    private const int EntrySize = SubaruChecksum.EntrySize;

    /// <summary>
    /// The rules that can refuse a table at an offset, in the order they're tried.
    /// </summary>
    private enum Refusal
    {
        None,                  // nothing refuses it: it's a table
        NotARealEntry,         // its first entry isn't a real entry
        PartWayAlongARun,      // the 12 bytes before it are a right entry
        TooFewRealEntries,     // not enough real entries at its start
        WrongEntryBefore,      // the 12 bytes before it look like an entry but don't add up
        RightEntryAfter,       // the 12 bytes after it add up, but aren't a real or unused entry
        WrongEntryAfter,       // the 12 bytes after it look like an entry but don't add up
        CoversItself,          // an entry's range takes in the table's own bytes
    }

    /// <summary>
    /// Every run of entries in the ROM that could be its checksum table, in the order they're
    /// in the ROM. None if the ROM's length isn't a whole number of 32-bit words.
    /// </summary>
    public static IReadOnlyList<TableDefinition> Find(byte[] bytes)
    {
        var tables = new List<TableDefinition>();
        if (bytes.Length % 4 != 0)
        {
            return tables;
        }

        uint[] totals = RunningTotals(bytes);
        for (int offset = 0; offset + EntrySize <= bytes.Length; offset += 4)
        {
            if (RefusalAt(bytes, totals, offset, out int entries) == Refusal.None)
            {
                tables.Add(MakeTable(offset, entries));
            }
        }
        return tables;
    }

    /// <summary>
    /// The first rule that refuses a table at <paramref name="offset"/>, or
    /// <see cref="Refusal.None"/> if there's one there. Searching and saying why nothing was
    /// found both use this, so they can never disagree.
    /// </summary>
    /// <param name="entries">how many entries the run has, once that's known, or 0</param>
    private static Refusal RefusalAt(byte[] bytes, uint[] totals, int offset, out int entries)
    {
        entries = 0;
        if (!IsRealEntry(bytes, totals, offset))
        {
            return Refusal.NotARealEntry;
        }
        if (FollowsARightEntry(bytes, offset))
        {
            return Refusal.PartWayAlongARun;
        }

        entries = EntriesInRun(bytes, totals, offset);
        if (entries == 0)
        {
            return Refusal.TooFewRealEntries;
        }
        if (FollowsAWrongEntry(bytes, offset))
        {
            return Refusal.WrongEntryBefore;
        }
        if (IsFollowedByARightEntry(bytes, offset, entries))
        {
            return Refusal.RightEntryAfter;
        }
        if (IsFollowedByAWrongEntry(bytes, offset, entries))
        {
            return Refusal.WrongEntryAfter;
        }
        if (CoversItself(bytes, offset, entries))
        {
            return Refusal.CoversItself;
        }
        return Refusal.None;
    }

    /// <summary>
    /// totals[i] is the ROM's first i 32-bit words added up, wrapping round past 32 bits. Any
    /// range's sum is then one subtraction, instead of adding up the whole range each time:
    /// ROMs are full of numbers that look like ranges, and adding each one up would be slow.
    /// </summary>
    private static uint[] RunningTotals(byte[] bytes)
    {
        int words = bytes.Length / 4;
        var totals = new uint[words + 1];
        for (int i = 0; i < words; i++)
        {
            totals[i + 1] = unchecked(totals[i] + SubaruChecksum.ReadWord(bytes, i * 4));
        }
        return totals;
    }

    /// <summary>
    /// True when the 12 bytes at <paramref name="offset"/> are an entry that covers a range
    /// starting on a 4-byte step, and are right for the ROM as it is.
    /// </summary>
    private static bool IsRealEntry(byte[] bytes, uint[] totals, int offset)
    {
        uint start = SubaruChecksum.ReadWord(bytes, offset);
        // The running totals only add up words that start on a 4-byte step, so a range that
        // starts anywhere else can't be added up with them. Such an entry is never taken as
        // real: at worst a table is then not found, which is safe, rather than a wrong one found.
        if (start % 4 != 0 || !LooksLikeAnEntry(bytes, offset))
        {
            return false;
        }

        uint end = SubaruChecksum.ReadWord(bytes, offset + 4);
        uint stored = SubaruChecksum.ReadWord(bytes, offset + 8);
        long firstWord = start / 4;
        long wordsAfterLast = firstWord + ((long)end - start + 3) / 4;
        uint sum = unchecked(totals[wordsAfterLast] - totals[firstWord]);
        return unchecked(sum + stored) == SubaruChecksum.Total;
    }

    private static bool IsUnusedEntry(byte[] bytes, int offset) =>
        SubaruChecksum.ReadWord(bytes, offset) == 0
        && SubaruChecksum.ReadWord(bytes, offset + 4) == 0
        && SubaruChecksum.ReadWord(bytes, offset + 8) == SubaruChecksum.Total;

    /// <summary>
    /// True when the 12 bytes before <paramref name="offset"/> are a right entry of any kind,
    /// even an unused one. Then <paramref name="offset"/> is part way along a run, not its start.
    /// A table whose first entry is unused has its checksums turned off, and this keeps the rest
    /// of it from being found as a table of its own.
    /// </summary>
    /// <remarks>
    /// <see cref="SubaruChecksum.IsRight"/> accepts more shapes than a real entry: a range that
    /// doesn't start on a 4-byte step, or one that covers nothing but isn't 0, 0. That's on
    /// purpose. Anything that adds up just before means this may be part way along a table, and
    /// finding nothing is the safe side.
    /// </remarks>
    private static bool FollowsARightEntry(byte[] bytes, int offset)
    {
        return offset >= EntrySize && SubaruChecksum.IsRight(bytes, offset - EntrySize);
    }

    /// <summary>
    /// How many entries the run starting at <paramref name="offset"/> has, or 0 if it doesn't
    /// start with enough real ones.
    /// </summary>
    private static int EntriesInRun(byte[] bytes, uint[] totals, int offset)
    {
        int entries = 0;
        while (FitsInRom(bytes, offset, entries) && IsRealEntry(bytes, totals, offset + entries * EntrySize))
        {
            entries++;
        }
        if (entries == 0)
        {
            return 0;
        }
        if (entries < LeastRealEntries && UnusedEntriesAfter(bytes, offset, entries) < LeastUnusedAfterOneReal)
        {
            return 0;
        }

        while (FitsInRom(bytes, offset, entries))
        {
            int entry = offset + entries * EntrySize;
            if (!IsRealEntry(bytes, totals, entry) && !IsUnusedEntry(bytes, entry))
            {
                break;
            }
            entries++;
        }
        return entries;
    }

    // How many unused entries come one after another straight after the first `entries` of a run.
    private static int UnusedEntriesAfter(byte[] bytes, int offset, int entries)
    {
        int unused = 0;
        while (FitsInRom(bytes, offset, entries + unused) && IsUnusedEntry(bytes, offset + (entries + unused) * EntrySize))
        {
            unused++;
        }
        return unused;
    }

    /// <summary>
    /// True when the 12 bytes just before the run look like an entry but don't add up. Then the
    /// run is most likely part of a table whose checksums are wrong, and fixing only the run
    /// would leave the wrong one as it is.
    /// </summary>
    private static bool FollowsAWrongEntry(byte[] bytes, int offset)
    {
        // It isn't right, or the run wouldn't start here.
        return offset >= EntrySize && LooksLikeAnEntry(bytes, offset - EntrySize);
    }

    /// <summary>
    /// True when the 12 bytes just after the run add up right, though they aren't a real or
    /// unused entry (or the run would have gone on). They may be the rest of the table, and
    /// saving would leave them unfixed.
    /// </summary>
    private static bool IsFollowedByARightEntry(byte[] bytes, int offset, int entries)
    {
        return FitsInRom(bytes, offset, entries) && SubaruChecksum.IsRight(bytes, offset + entries * EntrySize);
    }

    /// <summary>
    /// True when the 12 bytes just after the run look like an entry but don't add up, for the
    /// same reason as the 12 bytes before it.
    /// </summary>
    private static bool IsFollowedByAWrongEntry(byte[] bytes, int offset, int entries)
    {
        return FitsInRom(bytes, offset, entries) && LooksLikeAnEntry(bytes, offset + entries * EntrySize);
    }

    // An entry's shape, without adding up its range: a range that isn't empty and is inside the
    // ROM, wherever it starts.
    private static bool LooksLikeAnEntry(byte[] bytes, int offset)
    {
        uint start = SubaruChecksum.ReadWord(bytes, offset);
        uint end = SubaruChecksum.ReadWord(bytes, offset + 4);
        return start < end && SubaruChecksum.IsInside(bytes, start, end);
    }

    // Whether one more entry, after the first `entries` of a run, is inside the ROM.
    private static bool FitsInRom(byte[] bytes, int offset, int entries) =>
        offset + (long)(entries + 1) * EntrySize <= bytes.Length;

    /// <summary>
    /// True when any entry's range takes in any of the table's own bytes.
    /// </summary>
    private static bool CoversItself(byte[] bytes, int offset, int entries)
    {
        long tableEnd = offset + (long)entries * EntrySize;
        for (int i = 0; i < entries; i++)
        {
            int entry = offset + i * EntrySize;
            uint start = SubaruChecksum.ReadWord(bytes, entry);
            uint end = SubaruChecksum.ReadWord(bytes, entry + 4);
            if (start >= end)
            {
                continue; // an unused entry covers nothing
            }

            // Whole words are added up, so the last one can reach a little past the end.
            long endOfWordsRead = start + ((long)end - start + 3) / 4 * 4;
            if (start < tableEnd && offset < endOfWordsRead)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Why there's no table found at <paramref name="offset"/>: the first of the rules above
    /// that refuses it, or null if one would be found there. It names offsets, counts and entry
    /// numbers (from 1), never the ROM's bytes, so it can be shown to others. For finding out
    /// why a table known to be there wasn't found.
    /// </summary>
    internal static string? WhyNoTableAt(byte[] bytes, int offset)
    {
        if (bytes.Length % 4 != 0)
        {
            return "the ROM's length isn't a whole number of 32-bit words";
        }
        // In long, so an offset near the largest int can't wrap round and look inside the ROM.
        if (offset < 0 || (long)offset + EntrySize > bytes.Length)
        {
            return "the table isn't inside the ROM";
        }
        if (offset % 4 != 0)
        {
            return "the table isn't on a 4-byte step";
        }

        uint[] totals = RunningTotals(bytes);
        Refusal refusal = RefusalAt(bytes, totals, offset, out int entries);
        switch (refusal)
        {
            case Refusal.None:
                return null;
            case Refusal.NotARealEntry:
                return $"entry 1 isn't a real entry: it {DescribeEntry(bytes, totals, offset)}";
            case Refusal.PartWayAlongARun:
                return "the 12 bytes before it are a right entry, so it's part way along a run, not its start";
            case Refusal.TooFewRealEntries:
                return $"fewer than {LeastRealEntries} real entries at its start, and not {LeastUnusedAfterOneReal} unused ones straight after its one real entry";
            case Refusal.WrongEntryBefore:
                return "the 12 bytes before it look like an entry, but don't add up";
            case Refusal.RightEntryAfter:
                return $"the 12 bytes after its {entries} entries add up, but aren't a real or unused entry, so the table may go on";
            case Refusal.WrongEntryAfter:
                return $"the 12 bytes after its {entries} entries look like an entry, but don't add up";
            case Refusal.CoversItself:
                return $"one of its {entries} entries covers the table's own bytes";
            default:
                throw new InvalidOperationException($"No words for the rule {refusal}.");
        }
    }

    /// <summary>
    /// What each of the <paramref name="count"/> entries from <paramref name="offset"/> is, like
    /// "entry 3 doesn't add up", in words only. For finding out why a table wasn't found.
    /// </summary>
    internal static List<string> DescribeEntries(byte[] bytes, int offset, int count)
    {
        var lines = new List<string>();
        if (bytes.Length % 4 != 0)
        {
            return lines;
        }

        uint[] totals = RunningTotals(bytes);
        for (int i = 0; i < count; i++)
        {
            // In long, so a large offset can't wrap round and look inside the ROM.
            long entry = offset + (long)i * EntrySize;
            if (entry < 0 || entry + EntrySize > bytes.Length)
            {
                lines.Add($"entry {i + 1} isn't inside the ROM");
                break;
            }
            lines.Add($"entry {i + 1} {DescribeEntry(bytes, totals, (int)entry)}");
        }
        return lines;
    }

    // What one entry is, as the end of a sentence.
    private static string DescribeEntry(byte[] bytes, uint[] totals, int offset)
    {
        if (IsRealEntry(bytes, totals, offset))
        {
            return "is real";
        }
        if (IsUnusedEntry(bytes, offset))
        {
            return "is unused";
        }

        uint start = SubaruChecksum.ReadWord(bytes, offset);
        uint end = SubaruChecksum.ReadWord(bytes, offset + 4);
        bool right = SubaruChecksum.IsRight(bytes, offset);
        if (start == end)
        {
            return right ? "covers nothing and is right, but isn't 0, 0" : "covers nothing and isn't right";
        }
        if (start > end)
        {
            return "starts after it ends";
        }
        if (!SubaruChecksum.IsInside(bytes, start, end))
        {
            return "covers a range that isn't inside the ROM";
        }
        if (start % 4 != 0)
        {
            return right ? "is right, but its range doesn't start on a 4-byte step" : "doesn't start on a 4-byte step and isn't right";
        }
        return "doesn't add up";
    }

    private static TableDefinition MakeTable(int offset, int entries) => new()
    {
        Name = FoundTableName,
        Category = "Checksum Fix",
        Kind = TableKind.Switch,
        SwitchAddress = offset,
        SwitchSize = entries * EntrySize,
    };
}
