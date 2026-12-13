namespace RomTrace.RomEditor;

/// <summary>
/// One change to the ROM's bytes: what was at <paramref name="Address"/> before, and after.
/// </summary>
public sealed record ByteEdit(int Address, byte[] Before, byte[] After);

/// <summary>
/// What to say about a ROM's checksums when it's opened: <paramref name="First"/> straight after
/// the sentence saying it was opened, <paramref name="Last"/> after what's said about its
/// definition. Each starts with a space, or is "" when there's nothing to say.
/// </summary>
public sealed record ChecksumSentences(string First, string Last);

/// <summary>
/// An open ROM: its bytes as they were opened, as they are now, and its tables.
/// </summary>
/// <remarks>
/// Every change goes through <see cref="Apply"/> as a list of byte edits, one list per thing
/// the user did, so Undo puts back exactly that much.
///
/// What's done about the checksums depends on the kind of ECU, so each kind of ROM has its own
/// class for that. Everything else is the same for them all, and is here.
/// </remarks>
public abstract class RomImage
{
    private byte[] _original;           // as opened, or as last saved
    private readonly byte[] _current;   // with the user's changes
    private readonly Stack<UndoStep> _undo = new();
    private readonly Stack<UndoStep> _redo = new();

    // One thing the user did. WhatChanged is what it changed, in words, or null if it wasn't said.
    private sealed record UndoStep(IReadOnlyList<ByteEdit> Edits, string? WhatChanged);

    /// <param name="ecuKind">what kind of ECU the ROM is for, from its definition</param>
    protected RomImage(string fileName, byte[] bytes, IReadOnlyList<TableDefinition> tables, EcuKind ecuKind)
    {
        FileName = fileName;
        _original = (byte[])bytes.Clone();
        _current = (byte[])bytes.Clone();
        Tables = tables;
        EcuKind = ecuKind;
    }

    /// <summary>
    /// Makes the right class of ROM for the kind of ECU. This is the only place that picks it.
    /// </summary>
    /// <param name="ecuKind">what kind of ECU the ROM is for, from its definition</param>
    /// <param name="checksumModule">the flashing tool's checksum code its definition names, like "subarudbw", or null</param>
    public static RomImage Create(string fileName, byte[] bytes, IReadOnlyList<TableDefinition> tables, EcuKind ecuKind, string? checksumModule)
    {
        if (ecuKind == EcuKind.SixteenBit)
        {
            return new SixteenBitRom(fileName, bytes, tables);
        }

        // A ROM whose kind isn't known is treated as a 32-bit one.
        IReadOnlyList<TableDefinition>? foundChecksumTables = ThirtyTwoBitRom.FindChecksumTablesIfNeeded(bytes, tables, checksumModule);
        return new ThirtyTwoBitRom(fileName, bytes, tables, ecuKind, checksumModule, foundChecksumTables);
    }

    /// <summary>
    /// The file's name, without its folder.
    /// </summary>
    public string FileName { get; private set; }

    public IReadOnlyList<TableDefinition> Tables { get; }

    public EcuKind EcuKind { get; }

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
    public RomImage CopyAsItIsNow() => MakeCopy(_current);

    /// <summary>
    /// A new ROM of the same class with these bytes, and everything else as this one has it.
    /// </summary>
    protected abstract RomImage MakeCopy(byte[] bytes);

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
        FixChecksumsIn(bytes);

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

    /// <summary>
    /// Why a checksum table can't be changed or copied by hand, for the message that refuses it.
    /// </summary>
    /// <param name="theyArent">what isn't done, like "They aren't copied.", where the checksums are fixed on saving</param>
    public abstract string WhyChecksumsArentEdited(string theyArent);

    /// <summary>
    /// What to say about the checksums when the ROM is opened.
    /// </summary>
    /// <param name="checksums">what the ROM's checksums are like, as just checked</param>
    public abstract ChecksumSentences SayOnOpening(ChecksumReport checksums);

    /// <summary>
    /// What the checksums in these bytes are like.
    /// </summary>
    /// <param name="justFixed">true when the bytes are the ones being saved, with their checksums just fixed</param>
    protected abstract ChecksumReport CheckChecksumsOf(byte[] bytes, bool justFixed);

    /// <summary>
    /// Puts the checksums in these bytes right, where RomTrace fixes them for this kind of ROM.
    /// </summary>
    protected abstract void FixChecksumsIn(byte[] bytes);
}
