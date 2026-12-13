namespace RomTrace.RomEditor;

/// <summary>
/// An open ROM from a 32-bit ECU. Its Subaru checksums are checked, and fixed when it's saved.
/// </summary>
/// <remarks>
/// A ROM whose definition doesn't say what kind of ECU it's for is treated as a 32-bit one too,
/// and its kind stays unknown.
/// </remarks>
public sealed class ThirtyTwoBitRom : RomImage
{
    // The checksum module some definitions name for Subaru's 32-bit checksums, where the
    // flashing tool finds the checksum table itself.
    private const string SubaruChecksumModule = "subarudbw";

    // How many found tables' addresses a message names. The log has them all.
    private const int FoundTablesNamed = 5;

    // The bytes of the checksum table found in the ROM, as they were when it was opened, or
    // null if none is used. Kept so an edit to the table's own ranges can be noticed: the table
    // was only proved right with the ranges it had then. Not changed by saving.
    private byte[]? _foundTableAsOpened;

    /// <param name="ecuKind">32-bit, or unknown when the definition doesn't say</param>
    /// <param name="checksumModule">the flashing tool's checksum code its definition names, like "subarudbw", or null</param>
    /// <param name="foundChecksumTables">
    /// the checksum tables found in the ROM's own bytes when it was opened, because its definition
    /// has none, or null if they weren't looked for
    /// </param>
    public ThirtyTwoBitRom(string fileName, byte[] bytes, IReadOnlyList<TableDefinition> tables, EcuKind ecuKind = EcuKind.Unknown,
        string? checksumModule = null, IReadOnlyList<TableDefinition>? foundChecksumTables = null)
        : base(fileName, bytes, tables, ecuKind)
    {
        if (ecuKind == EcuKind.SixteenBit)
        {
            // Fixing 32-bit checksums in a 16-bit ROM would write over bytes its ECU uses.
            throw new ArgumentException("A 16-bit ROM can't be opened as a 32-bit one.", nameof(ecuKind));
        }

        ChecksumModule = checksumModule;
        FoundChecksumTables = foundChecksumTables;

        TableDefinition? found = FoundChecksumTableInUse;
        if (found is not null)
        {
            _foundTableAsOpened = bytes.AsSpan(found.SwitchAddress, found.SwitchSize).ToArray();
        }
    }

    /// <summary>
    /// The flashing tool's checksum code the definition names, like "subarudbw", or null.
    /// </summary>
    public string? ChecksumModule { get; }

    /// <summary>
    /// The checksum tables found in the ROM's own bytes when it was opened, or null if they
    /// weren't looked for. They aren't in <see cref="Tables"/>: they aren't the definition's, so
    /// they're never listed, compared, copied or saved into a definition.
    /// </summary>
    public IReadOnlyList<TableDefinition>? FoundChecksumTables { get; }

    /// <summary>
    /// The checksum table found in the ROM that's checked and fixed, or null if there's none.
    /// It's used only when the definition has no checksum table of its own and exactly one was
    /// found: with more than one, picking one would be a guess.
    /// </summary>
    public TableDefinition? FoundChecksumTableInUse
    {
        get
        {
            if (DefinitionChecksumTables().Count > 0)
            {
                return null;
            }
            if (FoundChecksumTables is null || FoundChecksumTables.Count != 1)
            {
                return null;
            }
            return FoundChecksumTables[0];
        }
    }

    /// <summary>
    /// Looks in the ROM's own bytes for its checksum table, when its definition has none but
    /// says the ROM uses Subaru's 32-bit checksums. Null when it isn't looked for.
    /// </summary>
    /// <remarks>
    /// It goes by the checksum module, not by the definition's format: a definition saved as
    /// JSON from one that names the module is searched too, and one that names nothing gives no
    /// reason to think its ROM has this kind of table. It's searched on every opening and
    /// never kept, so two ROMs with the same ID each get their own table.
    /// </remarks>
    internal static IReadOnlyList<TableDefinition>? FindChecksumTablesIfNeeded(byte[] bytes, IReadOnlyList<TableDefinition> tables, string? checksumModule)
    {
        if (!string.Equals(checksumModule, SubaruChecksumModule, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        foreach (TableDefinition table in tables)
        {
            if (table.IsChecksum && table.Kind == TableKind.Switch)
            {
                return null; // the definition says where it is
            }
        }
        return SubaruChecksumFinder.Find(bytes);
    }

    protected override RomImage MakeCopy(byte[] bytes)
    {
        var copy = new ThirtyTwoBitRom(FileName, bytes, Tables, EcuKind, ChecksumModule, FoundChecksumTables);
        // The found table's bytes as they were when this ROM was opened, not as they are now,
        // so the copy still notices an edit to its ranges.
        copy._foundTableAsOpened = _foundTableAsOpened;
        return copy;
    }

    public override string WhyChecksumsArentEdited(string theyArent) =>
        $"The checksums are fixed when the ROM is saved. {theyArent}";

    public override ChecksumSentences SayOnOpening(ChecksumReport checksums) =>
        new(First: ChecksumsNotChecked(checksums) + ChecksumTableFoundInRom(), Last: CheckedAs32Bit(checksums));

    /// <summary>
    /// The checksum sentence when RomTrace won't fix this ROM's checksums on saving, or "". A
    /// saved ROM with wrong checksums can stop the car starting, so this is said in the status
    /// on opening, not only in the ROM's details.
    /// </summary>
    private static string ChecksumsNotChecked(ChecksumReport checksums)
    {
        if (checksums.Status == ChecksumStatus.NoTable || checksums.Status == ChecksumStatus.Off)
        {
            return " " + checksums.Text;
        }
        return "";
    }

    /// <summary>
    /// A sentence for when the checksum table being fixed was found in the ROM, not given by its
    /// definition, or "". A tuner about to flash the ROM should know that.
    /// </summary>
    private string ChecksumTableFoundInRom()
    {
        return FoundChecksumTableInUse is null ? "" : " RomTrace found its checksum table in the ROM itself.";
    }

    /// <summary>
    /// A sentence for when the checksums are wrong on a ROM whose definition doesn't say what
    /// kind of ECU it is, or "". They were checked as a 32-bit ECU's, and if it's really a
    /// 16-bit one, that's why they look wrong.
    /// </summary>
    private string CheckedAs32Bit(ChecksumReport checksums)
    {
        if (EcuKind != EcuKind.Unknown || checksums.Status != ChecksumStatus.Wrong)
        {
            return "";
        }
        return " RomTrace couldn't tell from the definition whether this is a 16-bit or 32-bit ECU, so it checked the checksums as a 32-bit one's.";
    }

    protected override void FixChecksumsIn(byte[] bytes)
    {
        foreach (TableDefinition table in ChecksumTables(bytes))
        {
            SubaruChecksum.Fix(bytes, table);
        }
    }

    protected override ChecksumReport CheckChecksumsOf(byte[] bytes, bool justFixed)
    {
        // The found table was only proved right with the ranges it had when the ROM was opened.
        // With different ranges it may not be a checksum table at all, so it isn't used.
        TableDefinition? found = FoundChecksumTableInUse;
        if (found is not null && FoundTableRangesWereEdited(bytes))
        {
            return new ChecksumReport(ChecksumStatus.NoTable,
                $"An edit changed the checksum table RomTrace found in the ROM (at 0x{found.SwitchAddress:X}), so RomTrace didn't check or fix the checksums. Your flashing tool must fix them.");
        }

        ChecksumReport report = SubaruChecksum.Check(bytes, ChecksumTables(bytes));

        // A tuner flashing the ROM should know the table didn't come from its definition, and
        // that only the one table found was checked.
        if (found is not null && report.Status == ChecksumStatus.Good)
        {
            int checksums = found.SwitchSize / SubaruChecksum.EntrySize;
            string foundOne = $"This ROM's definition doesn't say where the checksum table is, so RomTrace looked in the ROM and found one (at 0x{found.SwitchAddress:X}, {checksums} checksums).";
            if (justFixed)
            {
                return new ChecksumReport(ChecksumStatus.Good, $"{foundOne} RomTrace fixed the checksums in that table.");
            }
            return new ChecksumReport(ChecksumStatus.Good, $"{foundOne} The checksums in that table are good, and RomTrace fixes them on saving.");
        }

        // Some definitions name the flashing tool's own checksum code instead of saying where
        // the checksum table is. When RomTrace can't find the table in the ROM for certain, it
        // doesn't guess, so the user is told the checksums are the flashing tool's job.
        if (report.Status == ChecksumStatus.NoTable && ChecksumModule is not null)
        {
            return new ChecksumReport(ChecksumStatus.NoTable,
                $"This ROM's definition leaves its checksums to the flashing tool (checksum module \"{ShortenedForMessage(ChecksumModule)}\"){WhyNoTableWasFound()}. Your flashing tool must fix them.");
        }
        return report;
    }

    /// <summary>
    /// The end of the sentence saying the checksums weren't checked, after the checksum module:
    /// what looking in the ROM for the table came to, if it was looked for.
    /// </summary>
    private string WhyNoTableWasFound()
    {
        if (FoundChecksumTables is null)
        {
            return ", so RomTrace didn't check or fix them";
        }
        if (FoundChecksumTables.Count == 0)
        {
            return ", and RomTrace couldn't find its checksum table in the ROM (it can't when they're wrong or turned off), so RomTrace didn't check or fix them";
        }

        var addresses = new List<string>();
        foreach (TableDefinition table in FoundChecksumTables.Take(FoundTablesNamed))
        {
            addresses.Add($"0x{table.SwitchAddress:X}");
        }
        string firstFew = FoundChecksumTables.Count > FoundTablesNamed ? $"; the first {FoundTablesNamed}" : "";
        return $", and RomTrace found {FoundChecksumTables.Count} tables in the ROM that could be its checksum table (at {string.Join(", ", addresses)}{firstFew}), so it didn't check or fix them rather than guess";
    }

    /// <summary>
    /// Text from a definition, cut to its first 40 characters with "..." after if it's longer.
    /// A definition can hold text of any length, and pages of it would hide what the message says.
    /// </summary>
    private static string ShortenedForMessage(string text)
    {
        const int longest = 40;
        return text.Length <= longest ? text : text[..longest] + "...";
    }

    /// <summary>
    /// The tables whose checksums are checked and fixed in these bytes: the definition's, or
    /// failing that, the one found in the ROM, as long as no edit has changed its ranges.
    /// </summary>
    private List<TableDefinition> ChecksumTables(byte[] bytes)
    {
        List<TableDefinition> fromDefinition = DefinitionChecksumTables();
        TableDefinition? found = FoundChecksumTableInUse;
        if (fromDefinition.Count == 0 && found is not null && !FoundTableRangesWereEdited(bytes))
        {
            return [found];
        }
        return fromDefinition;
    }

    /// <summary>
    /// True when any start or end of a range in the found table differs in these bytes from the
    /// ROM as opened. Its stored numbers may differ: those are put right on saving.
    /// </summary>
    private bool FoundTableRangesWereEdited(byte[] bytes)
    {
        TableDefinition? found = FoundChecksumTableInUse;
        if (found is null || _foundTableAsOpened is null)
        {
            return false;
        }

        for (int entry = 0; entry + SubaruChecksum.EntrySize <= found.SwitchSize; entry += SubaruChecksum.EntrySize)
        {
            // The start and end are the first 8 of the entry's 12 bytes.
            ReadOnlySpan<byte> rangeNow = bytes.AsSpan(found.SwitchAddress + entry, 8);
            ReadOnlySpan<byte> rangeAsOpened = _foundTableAsOpened.AsSpan(entry, 8);
            if (!rangeNow.SequenceEqual(rangeAsOpened))
            {
                return true;
            }
        }
        return false;
    }

    private List<TableDefinition> DefinitionChecksumTables() =>
        Tables.Where(t => t.IsChecksum && t.Kind == TableKind.Switch).ToList();
}
