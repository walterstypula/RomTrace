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
    private readonly Stack<IReadOnlyList<ByteEdit>> _undo = new();
    private readonly Stack<IReadOnlyList<ByteEdit>> _redo = new();

    /// <param name="ecuKind">what kind of ECU the ROM is for, from its definition</param>
    /// <param name="checksumModule">the flashing tool's checksum code its definition names, like "subarudbw", or null</param>
    public RomImage(string fileName, byte[] bytes, IReadOnlyList<TableDefinition> tables, EcuKind ecuKind = EcuKind.Unknown,
        string? checksumModule = null)
    {
        FileName = fileName;
        _original = (byte[])bytes.Clone();
        _current = (byte[])bytes.Clone();
        Tables = tables;
        EcuKind = ecuKind;
        ChecksumModule = checksumModule;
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
    public RomImage CopyAsItIsNow() => new(FileName, _current, Tables, EcuKind, ChecksumModule);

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
    public void Apply(IReadOnlyList<ByteEdit> edits)
    {
        if (edits.Count == 0)
        {
            return;
        }

        foreach (ByteEdit edit in edits)
        {
            edit.After.CopyTo(_current, edit.Address);
        }
        _undo.Push(edits);
        _redo.Clear(); // a new change replaces whatever could have been redone
    }

    public void Undo()
    {
        if (_undo.TryPop(out IReadOnlyList<ByteEdit>? edits))
        {
            // Backwards, in case two edits in one step touched the same bytes.
            for (int i = edits.Count - 1; i >= 0; i--)
            {
                edits[i].Before.CopyTo(_current, edits[i].Address);
            }
            _redo.Push(edits);
        }
    }

    public void Redo()
    {
        if (_redo.TryPop(out IReadOnlyList<ByteEdit>? edits))
        {
            foreach (ByteEdit edit in edits)
            {
                edit.After.CopyTo(_current, edit.Address);
            }
            _undo.Push(edits);
        }
    }

    /// <summary>
    /// The ROM's checksums now, as they'd be if it were written out as it is.
    /// </summary>
    public ChecksumReport CheckChecksums() => CheckChecksumsOf(_current);

    /// <summary>
    /// Writes the ROM to a new file, with its checksums fixed. Never overwrites a file. From
    /// then on, that's the file being edited, and there's nothing to undo.
    /// </summary>
    /// <returns>The checksums of the file written.</returns>
    public ChecksumReport SaveAs(string path)
    {
        // Fix the checksums on a copy, so nothing changes here if writing fails.
        byte[] bytes = (byte[])_current.Clone();
        foreach (TableDefinition table in ChecksumTables())
        {
            SubaruChecksum.Fix(bytes, table);
        }

        // If a checksum covers another checksum table, fixing them in the wrong order would
        // leave one wrong. Check, rather than trust it, before anything is written.
        ChecksumReport report = CheckChecksumsOf(bytes);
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
    private ChecksumReport CheckChecksumsOf(byte[] bytes)
    {
        if (!ChecksumsAreFixedHere)
        {
            return NotForThisEcu;
        }
        ChecksumReport report = SubaruChecksum.Check(bytes, ChecksumTables());

        // Some definitions name the flashing tool's own checksum code instead of saying where
        // the checksum table is. RomTrace never guesses where the table is, so the user is told
        // the checksums are the flashing tool's job.
        if (report.Status == ChecksumStatus.NoTable && ChecksumModule is not null)
        {
            return new ChecksumReport(ChecksumStatus.NoTable,
                $"This ROM's definition leaves its checksums to the flashing tool (checksum module \"{ShortenedForMessage(ChecksumModule)}\"), so RomTrace didn't check or fix them. Your flashing tool must fix them.");
        }
        return report;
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
    /// The tables whose checksums are checked and fixed. None on a 16-bit ECU, even if its
    /// definition has one: the table stays in the list, read only, but isn't used.
    /// </summary>
    private List<TableDefinition> ChecksumTables()
    {
        if (!ChecksumsAreFixedHere)
        {
            return [];
        }
        return Tables.Where(t => t.IsChecksum && t.Kind == TableKind.Switch).ToList();
    }

    // The one rule for whether RomTrace checks and fixes this ROM's checksums: always, unless
    // the definition says it's a 16-bit ECU. One RomTrace can't tell is treated as 32-bit, as
    // before the kind was known.
    private bool ChecksumsAreFixedHere => EcuKind != EcuKind.SixteenBit;
}
