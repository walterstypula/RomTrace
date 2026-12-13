namespace RomTrace.RomEditor;

/// <summary>
/// One change to the ROM's bytes: what was at <paramref name="Address"/> before, and after.
/// </summary>
public sealed record ByteEdit(int Address, byte[] Before, byte[] After);

/// <summary>
/// An open ROM: its bytes as they were opened, as they are now, and its tables.
/// </summary>
/// <remarks>
/// Every change goes through <see cref="Apply"/> as a list of byte edits, one list per thing
/// the user did, so Undo puts back exactly that much.
/// </remarks>
public sealed class RomImage
{
    private byte[] _original;           // as opened, or as last saved
    private readonly byte[] _current;   // with the user's changes
    private readonly Stack<UndoStep> _undo = new();
    private readonly Stack<UndoStep> _redo = new();

    // One thing the user did. WhatChanged is what it changed, in words, or null if it wasn't said.
    private sealed record UndoStep(IReadOnlyList<ByteEdit> Edits, string? WhatChanged);

    // The bytes of the checksum table found in the ROM, as they were when it was opened, or
    // null if none is used. Kept so an edit to the table's own ranges can be noticed: the table
    // was only proved right with the ranges it had then. Not changed by saving.
    private byte[]? _foundTableAsOpened;

    /// <param name="ecuKind">what kind of ECU the ROM is for, from its definition</param>
    /// <param name="checksumModule">the flashing tool's checksum code its definition names, like "subarudbw", or null</param>
    /// <param name="foundChecksumTables">
    /// the checksum tables found in the ROM's own bytes when it was opened, because its definition
    /// has none, or null if they weren't looked for
    /// </param>
    public RomImage(string fileName, byte[] bytes, IReadOnlyList<TableDefinition> tables, EcuKind ecuKind = EcuKind.Unknown,
        string? checksumModule = null, IReadOnlyList<TableDefinition>? foundChecksumTables = null)
    {
        FileName = fileName;
        _original = (byte[])bytes.Clone();
        _current = (byte[])bytes.Clone();
        Tables = tables;
        EcuKind = ecuKind;
        ChecksumModule = checksumModule;
        FoundChecksumTables = foundChecksumTables;

        TableDefinition? found = FoundChecksumTableInUse;
        if (found is not null)
        {
            _foundTableAsOpened = bytes.AsSpan(found.SwitchAddress, found.SwitchSize).ToArray();
        }
    }

    /// <summary>
    /// The file's name, without its folder.
    /// </summary>
    public string FileName { get; private set; }

    public IReadOnlyList<TableDefinition> Tables { get; }

    public EcuKind EcuKind { get; }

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
            if (!ChecksumsAreFixedHere || DefinitionChecksumTables().Count > 0)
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

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// True if anything differs from the file as opened or last saved.
    /// </summary>
    public bool HasUnsavedChanges => !_current.AsSpan().SequenceEqual(_original);

    public TableDefinition? FindTable(string name) => Tables.FirstOrDefault(t => t.Name == name);

    /// <summary>
    /// A copy with the bytes as they are now, the same tables and kind, and nothing to undo. For
    /// working out what a change would give before making it: changing the copy never changes
    /// this ROM. The copy counts today's bytes as "as opened", so it shows no unsaved changes:
    /// don't use it to tell whether this ROM has any.
    /// </summary>
    public RomImage CopyAsItIsNow()
    {
        var copy = new RomImage(FileName, _current, Tables, EcuKind, ChecksumModule, FoundChecksumTables);
        // The found table's bytes as they were when this ROM was opened, not as they are now,
        // so the copy still notices an edit to its ranges.
        copy._foundTableAsOpened = _foundTableAsOpened;
        return copy;
    }

    public double ReadStored(StoredValues values, int index) => values.Storage.Read(_current, values.AddressOf(index));

    public double ReadValue(StoredValues values, int index) => values.Scaling.ToValue(ReadStored(values, index));

    /// <summary>
    /// Every value, in order.
    /// </summary>
    public List<double> ReadAllValues(StoredValues values)
    {
        var numbers = new List<double>();
        for (int i = 0; i < values.Count; i++)
        {
            numbers.Add(ReadValue(values, i));
        }
        return numbers;
    }

    public double ReadOriginalValue(StoredValues values, int index) =>
        values.Scaling.ToValue(values.Storage.Read(_original, values.AddressOf(index)));

    /// <summary>
    /// Every value as it is in the file (as opened or last saved), in order.
    /// </summary>
    public List<double> ReadAllOriginalValues(StoredValues values)
    {
        var numbers = new List<double>();
        for (int i = 0; i < values.Count; i++)
        {
            numbers.Add(ReadOriginalValue(values, i));
        }
        return numbers;
    }

    /// <summary>
    /// A copy of the bytes now, from <paramref name="address"/>.
    /// </summary>
    public byte[] ReadBytes(int address, int count) => _current.AsSpan(address, count).ToArray();

    /// <summary>
    /// True if this cell differs from the file as opened or last saved.
    /// </summary>
    public bool IsChanged(StoredValues values, int index) => IsChanged(values.AddressOf(index), values.Storage.Size);

    public bool IsChanged(int address, int count) =>
        !_current.AsSpan(address, count).SequenceEqual(_original.AsSpan(address, count));

    /// <summary>
    /// True if any of the table's cells, axes or switch bytes have unsaved changes.
    /// </summary>
    public bool IsModified(TableDefinition table)
    {
        if (table.Kind == TableKind.Switch)
        {
            return IsChanged(table.SwitchAddress, table.SwitchSize);
        }

        foreach (StoredValues? values in new[] { table.Cells, table.XAxis?.Values, table.YAxis?.Values })
        {
            if (values is not null && IsChanged(values.Address, values.ByteCount))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The name of the state the switch is in, or null if its bytes match none of them.
    /// </summary>
    public string? SwitchState(TableDefinition table)
    {
        foreach (SwitchState state in table.States)
        {
            if (state.Data.Length <= table.SwitchSize && _current.AsSpan(table.SwitchAddress, state.Data.Length).SequenceEqual(state.Data))
            {
                return state.Name;
            }
        }
        return null;
    }

    /// <summary>
    /// Makes the changes, as one step for Undo. Nothing happens if there aren't any.
    /// </summary>
    /// <param name="whatChanged">
    /// what the user would say they changed, like the table's name. Kept with the step, so
    /// undoing or redoing it can say what it changed. Null if there's no name for it.
    /// </param>
    public void Apply(IReadOnlyList<ByteEdit> edits, string? whatChanged)
    {
        if (edits.Count == 0)
        {
            return;
        }

        foreach (ByteEdit edit in edits)
        {
            edit.After.CopyTo(_current, edit.Address);
        }
        _undo.Push(new UndoStep(edits, whatChanged));
        _redo.Clear(); // a new change replaces whatever could have been redone
    }

    /// <summary>
    /// Undoes the last step. Nothing happens if there's nothing to undo.
    /// </summary>
    /// <returns>What the step had changed, or null if there was nothing to undo or no name was kept.</returns>
    public string? Undo()
    {
        if (!_undo.TryPop(out UndoStep? step))
        {
            return null;
        }

        // Backwards, in case two edits in one step touched the same bytes.
        for (int i = step.Edits.Count - 1; i >= 0; i--)
        {
            step.Edits[i].Before.CopyTo(_current, step.Edits[i].Address);
        }
        _redo.Push(step);
        return step.WhatChanged;
    }

    /// <summary>
    /// Makes the last step undone again. Nothing happens if there's nothing to redo.
    /// </summary>
    /// <returns>What the step changed, or null if there was nothing to redo or no name was kept.</returns>
    public string? Redo()
    {
        if (!_redo.TryPop(out UndoStep? step))
        {
            return null;
        }

        foreach (ByteEdit edit in step.Edits)
        {
            edit.After.CopyTo(_current, edit.Address);
        }
        _undo.Push(step);
        return step.WhatChanged;
    }

    /// <summary>
    /// The ROM's checksums now, as they'd be if it were written out as it is.
    /// </summary>
    public ChecksumReport CheckChecksums() => CheckChecksumsOf(_current, justFixed: false);

    /// <summary>
    /// Writes the ROM to a new file, with its checksums fixed. Never overwrites a file. From
    /// then on, that's the file being edited, and there's nothing to undo.
    /// </summary>
    /// <returns>The checksums of the file written.</returns>
    public ChecksumReport SaveAs(string path)
    {
        // Fix the checksums on a copy, so nothing changes here if writing fails.
        byte[] bytes = (byte[])_current.Clone();
        foreach (TableDefinition table in ChecksumTables(bytes))
        {
            SubaruChecksum.Fix(bytes, table);
        }

        // If a checksum covers another checksum table, fixing them in the wrong order would
        // leave one wrong. Check, rather than trust it, before anything is written.
        ChecksumReport report = CheckChecksumsOf(bytes, justFixed: true);
        if (report.Status == ChecksumStatus.Wrong)
        {
            throw new InvalidDataException($"The checksums were still wrong after fixing them, so the ROM wasn't saved. {report.Text}");
        }

        // CreateNew throws if the file is already there, so a file it makes is always a new one.
        var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (file)
            {
                file.Write(bytes);
                // This is the file that gets flashed to the car. Make sure it's on the disk, not
                // just in memory, before saying it's saved: a power cut could otherwise leave a
                // short file.
                file.Flush(flushToDisk: true);
            }

            // Check it's all there: a short file must never look like a good ROM.
            long written = new FileInfo(path).Length;
            if (written != bytes.Length)
            {
                throw new IOException($"Only {written} of the ROM's {bytes.Length} bytes were saved.");
            }
        }
        catch
        {
            // A half-written file (the disk was full, say) would look like a saved ROM, and
            // stop the user saving again with the same name. It's the new file made just above,
            // so deleting it can't lose anything.
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Something else has it open, say. The error the user needs to see is the
                // one from writing, below, not this one.
            }
            throw;
        }

        _original = bytes;
        bytes.CopyTo(_current, 0);
        _undo.Clear();
        _redo.Clear();
        FileName = Path.GetFileName(path);
        return report;
    }

    // A 16-bit ECU doesn't use the 32-bit Subaru checksum, so running it there would write
    // numbers where the ECU doesn't want them. Its checksum is left to the flashing tool.
    private static readonly ChecksumReport NotForThisEcu = new(ChecksumStatus.NotForThisEcu,
        "Like RomRaider, RomTrace doesn't check or fix a 16-bit ECU's checksum. Your flashing tool must.");

    /// <summary>
    /// Why a checksum table can't be changed or copied by hand, for the message that refuses it.
    /// </summary>
    /// <param name="theyArent">what isn't done, like "They aren't copied.", where the checksums are fixed on saving</param>
    public string WhyChecksumsArentEdited(string theyArent)
    {
        // On a 16-bit ECU they aren't fixed on saving either, so saying they are would be wrong.
        if (!ChecksumsAreFixedHere)
        {
            return "The checksum table isn't used on a 16-bit ECU. Your flashing tool must fix the checksum.";
        }
        return $"The checksums are fixed when the ROM is saved. {theyArent}";
    }

    /// <summary>
    /// What the checksums in these bytes are like. On a 16-bit ECU they're never checked.
    /// </summary>
    /// <param name="justFixed">true when the bytes are the ones being saved, with their checksums just fixed</param>
    private ChecksumReport CheckChecksumsOf(byte[] bytes, bool justFixed)
    {
        if (!ChecksumsAreFixedHere)
        {
            return NotForThisEcu;
        }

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

    // How many found tables' addresses a message names. The log has them all.
    private const int FoundTablesNamed = 5;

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
    /// failing that, the one found in the ROM, as long as no edit has changed its ranges. None
    /// on a 16-bit ECU, even if its definition has one: the table stays in the list, read only,
    /// but isn't used.
    /// </summary>
    private List<TableDefinition> ChecksumTables(byte[] bytes)
    {
        if (!ChecksumsAreFixedHere)
        {
            return [];
        }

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

    // The one rule for whether RomTrace checks and fixes this ROM's checksums: always, unless
    // the definition says it's a 16-bit ECU. One RomTrace can't tell is treated as 32-bit, as
    // before the kind was known.
    private bool ChecksumsAreFixedHere => EcuKind != EcuKind.SixteenBit;
}
