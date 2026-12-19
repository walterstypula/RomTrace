using RomTrace.Profiles;
using RomTrace.Trace;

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
    // Who was the last to change a byte, by its address. Only for the bytes whose change had a
    // name: the user's own changes have none.
    private readonly Dictionary<int, string> _changedBy = [];
    private readonly Stack<UndoStep> _undo = new();
    private readonly Stack<UndoStep> _redo = new();

    // One change made. WhatChanged is what it changed, in words, or null if it wasn't said.
    // ChangedBy is who made it, or null for the user. NamesBefore has, for each edit, its bytes'
    // names in _changedBy from before it, for Undo.
    internal sealed record UndoStep(IReadOnlyList<ByteEdit> Edits, string? WhatChanged, string? ChangedBy, IReadOnlyList<string?[]> NamesBefore);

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
    /// How many steps can be undone.
    /// </summary>
    public int UndoSteps => _undo.Count;

    /// <summary>
    /// What the last step that can be undone changed, or null if there's none or no name was kept.
    /// </summary>
    public string? LastChange => _undo.TryPeek(out UndoStep? step) ? step.WhatChanged : null;

    /// <summary>
    /// Who makes the changes from now on, to mark the values changed with; null for the user.
    /// </summary>
    internal string? WhoIsChanging { get; set; }

    /// <summary>
    /// Asked before a change, an undo or a redo touches anything: gets the edits as they'd be made
    /// and who makes them (null for the user), and gives the reason they may not be, or null if
    /// they may. Null when nobody needs asking. A copy of this ROM never asks.
    /// </summary>
    internal Func<IReadOnlyList<ByteEdit>, string?, string?>? CheckChange { get; set; }

    /// <summary>
    /// The steps that can be redone now, the next one first, for <see cref="TakeBackTo"/>.
    /// </summary>
    internal IReadOnlyList<UndoStep> RedoSteps => _redo.ToArray();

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

    /// <summary>
    /// What's needed to follow the car along a table's axis, with the axis's values as they are
    /// now. One with fixed labels has no values. Null when the table has no such axis.
    /// </summary>
    public TracedAxis? ReadTracedAxis(Axis? axis)
    {
        if (axis is null)
        {
            return null;
        }
        List<double> values = axis.Values is null ? [] : ReadAllValues(axis.Values);
        // The name goes too, for an axis whose definition doesn't say which logged value it is.
        return new TracedAxis(axis.LogParam, axis.Name, axis.Units, values);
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
    /// How many bytes the ROM has.
    /// </summary>
    public int Length => _current.Length;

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
    /// The name of who was the last to change this cell, or null if that was the user or nobody.
    /// Stays the same after saving.
    /// </summary>
    public string? ChangedBy(StoredValues values, int index)
    {
        int address = values.AddressOf(index);
        for (int i = 0; i < values.Storage.Size; i++)
        {
            if (_changedBy.TryGetValue(address + i, out string? name))
            {
                return name;
            }
        }
        return null;
    }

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
    /// <exception cref="RomEditRefusedException">the change isn't allowed, so nothing was changed</exception>
    public void Apply(IReadOnlyList<ByteEdit> edits, string? whatChanged)
    {
        if (edits.Count == 0)
        {
            return;
        }
        ThrowIfNotAllowed(edits);

        var namesBefore = new List<string?[]>();
        foreach (ByteEdit edit in edits)
        {
            namesBefore.Add(NamesAt(edit.Address, edit.After.Length));
            Make(edit, WhoIsChanging);
        }
        _undo.Push(new UndoStep(edits, whatChanged, WhoIsChanging, namesBefore));
        _redo.Clear(); // a new change replaces whatever could have been redone
    }

    /// <summary>
    /// Undoes the last step. Nothing happens if there's nothing to undo.
    /// </summary>
    /// <returns>What the step had changed, or null if there was nothing to undo or no name was kept.</returns>
    /// <exception cref="RomEditRefusedException">undoing it isn't allowed, so nothing was changed</exception>
    public string? Undo()
    {
        if (!_undo.TryPeek(out UndoStep? step))
        {
            return null;
        }
        ThrowIfNotAllowed(EditsToUndo(step));

        _undo.Pop();
        PutBack(step);
        _redo.Push(step);
        return step.WhatChanged;
    }

    /// <summary>
    /// Undoes the last steps until only this many are left, for a change that failed after all.
    /// Nobody is asked whether it's allowed: a failed change must never stay half made.
    /// </summary>
    /// <param name="redoSteps">what could be redone before the change, which can be redone again</param>
    internal void TakeBackTo(int steps, IReadOnlyList<UndoStep> redoSteps)
    {
        while (_undo.Count > steps)
        {
            PutBack(_undo.Pop());
        }

        _redo.Clear();
        // The last one first, so the next one to redo ends up on top.
        for (int i = redoSteps.Count - 1; i >= 0; i--)
        {
            _redo.Push(redoSteps[i]);
        }
    }

    private void ThrowIfNotAllowed(IReadOnlyList<ByteEdit> edits)
    {
        string? reason = CheckChange?.Invoke(edits, WhoIsChanging);
        if (reason is not null)
        {
            throw new RomEditRefusedException(reason);
        }
    }

    // The edits that undo a step, in the order they're made: the last one first, and each from
    // what it left to what was there before it.
    private static List<ByteEdit> EditsToUndo(UndoStep step)
    {
        var edits = new List<ByteEdit>();
        for (int i = step.Edits.Count - 1; i >= 0; i--)
        {
            ByteEdit edit = step.Edits[i];
            edits.Add(new ByteEdit(edit.Address, Before: edit.After, After: edit.Before));
        }
        return edits;
    }

    private string?[] NamesAt(int address, int count)
    {
        var names = new string?[count];
        for (int i = 0; i < count; i++)
        {
            names[i] = _changedBy.GetValueOrDefault(address + i);
        }
        return names;
    }

    private void SetName(int address, string? name)
    {
        if (name is null)
        {
            _changedBy.Remove(address);
        }
        else
        {
            _changedBy[address] = name;
        }
    }

    private void Make(ByteEdit edit, string? changedBy)
    {
        edit.After.CopyTo(_current, edit.Address);
        for (int i = 0; i < edit.After.Length; i++)
        {
            SetName(edit.Address + i, changedBy);
        }
    }

    private void PutBack(UndoStep step)
    {
        // Backwards, in case two edits in one step touched the same bytes.
        for (int i = step.Edits.Count - 1; i >= 0; i--)
        {
            int address = step.Edits[i].Address;
            step.Edits[i].Before.CopyTo(_current, address);
            string?[] names = step.NamesBefore[i];
            for (int j = 0; j < names.Length; j++)
            {
                SetName(address + j, names[j]);
            }
        }
    }

    /// <summary>
    /// Makes the last step undone again. Nothing happens if there's nothing to redo.
    /// </summary>
    /// <returns>What the step changed, or null if there was nothing to redo or no name was kept.</returns>
    /// <exception cref="RomEditRefusedException">redoing it isn't allowed, so nothing was changed</exception>
    public string? Redo()
    {
        if (!_redo.TryPeek(out UndoStep? step))
        {
            return null;
        }
        ThrowIfNotAllowed(step.Edits);

        _redo.Pop();
        foreach (ByteEdit edit in step.Edits)
        {
            Make(edit, step.ChangedBy);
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

        // This is the file that gets flashed to the car, so a short one must never be left under
        // its name, even by a power cut, and no other file may be lost to it.
        if (!SafeFile.WriteNewBytes(path, bytes, "ROM"))
        {
            throw new IOException($"The file '{Path.GetFullPath(path)}' already exists.");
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
