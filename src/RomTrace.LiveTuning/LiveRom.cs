using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// The open ROM as far as live tuning needs it: its patch, the tables that covers, and which of
/// them to read or send next.
/// </summary>
/// <remarks>
/// It has no lock of its own: whoever uses it sees to that.
/// </remarks>
internal sealed class LiveRom
{
    private LiveRom(int number, FoundPatchRecord? found, IReadOnlyList<LiveTable> tables, IReadOnlyList<MemoryBytes> memoryAtKeyOn)
    {
        Number = number;
        Found = found;
        Tables = tables;
        MemoryAtKeyOn = memoryAtKeyOn;
    }

    /// <summary>
    /// Stands for no ROM, before the first is opened.
    /// </summary>
    public static LiveRom None { get; } = new(0, null, [], []);

    /// <summary>
    /// Different for each ROM opened; 0 for none.
    /// </summary>
    public int Number { get; }

    /// <summary>
    /// What was found when looking for its patch, or null when no ROM is open.
    /// </summary>
    public FoundPatchRecord? Found { get; }

    public RomPatch? Patch => Found?.Patch;

    /// <summary>
    /// The tables the patch covers, in the definition's order.
    /// </summary>
    public IReadOnlyList<LiveTable> Tables { get; }

    /// <summary>
    /// What's in the memory of a car flashed with it, as it was when this was made. Never changed.
    /// </summary>
    public IReadOnlyList<MemoryBytes> MemoryAtKeyOn { get; }

    public static LiveRom Look(int number, RomImage rom, TimeProvider clock)
    {
        FoundPatchRecord found = PatchRecordFinder.Find(rom.ReadBytes(0, rom.Length));
        if (found.Patch is null)
        {
            return new LiveRom(number, found, [], []);
        }
        List<LiveTable> tables = TablesCoveredBy(found.Patch, rom, clock);
        return new LiveRom(number, found, tables, EcuMemory.AtKeyOn(found.Patch, rom, tables));
    }

    /// <summary>
    /// Whether the patch in the ROM is still the one found when this was made. A patch can be put
    /// in the open ROM, taken out, or changed, also by undo and redo.
    /// </summary>
    public bool HasSamePatchAs(RomImage rom)
    {
        FoundPatchRecord now = PatchRecordFinder.Find(rom.ReadBytes(0, rom.Length));
        return now.Status == Found?.Status
            && now.Address == Found.Address
            && now.Problem == Found.Problem
            && now.Patch?.RomId == Patch?.RomId
            && now.Patch?.PatchNumber == Patch?.PatchNumber;
    }

    /// <exception cref="InvalidOperationException">the command isn't about this ROM; the message is for the user</exception>
    public void CheckNumbers(LiveCommand command)
    {
        if (Patch is null || command.RomNumber != Number || command.PatchNumber != Patch.PatchNumber)
        {
            throw new InvalidOperationException("That was for another ROM or patch than the one open now, so nothing was done.");
        }
    }

    /// <exception cref="InvalidOperationException">there's none, or the command isn't about this ROM; the message is for the user</exception>
    public LiveTable FindTable(LiveCommand command)
    {
        CheckNumbers(command);
        return Find(command.Table)
            ?? throw new InvalidOperationException($"The patch doesn't cover a table called \"{command.Table}\".");
    }

    public LiveTable? Find(string? name) => Tables.FirstOrDefault(table => table.Has(name));

    public void ForgetCar()
    {
        foreach (LiveTable table in Tables)
        {
            table.ForgetCar();
        }
    }

    public void UnjoinTables()
    {
        foreach (LiveTable table in Tables)
        {
            table.Unjoin();
        }
    }

    /// <summary>
    /// Only while writing is on: from now on, the changes of a table go to the car once the two
    /// were seen to be the same, and never while its axes are known to differ.
    /// </summary>
    public void JoinTablesInStep()
    {
        foreach (LiveTable table in Tables)
        {
            if (table.Axes.Problem != "")
            {
                table.Unjoin();
            }
            else if (!table.IsJoined && table.State == LiveTableStates.InStep)
            {
                table.Join();
            }
        }
    }

    /// <summary>
    /// The table to send a block of now, the one on screen first, or null.
    /// </summary>
    public LiveTable? NextTableToSend(string? onScreen)
    {
        if (Find(onScreen) is LiveTable shown && shown.HasBlockReady)
        {
            return shown;
        }
        return Tables.FirstOrDefault(table => table.HasBlockReady);
    }

    /// <summary>
    /// What to read from the car next, or null when there's nothing to read now.
    /// </summary>
    /// <param name="axesToo">the axes only matter while writing is on</param>
    /// <param name="onlyWhatTheUserNeeds">leave the tables that are neither on screen nor being changed</param>
    public PieceToRead? NextPieceToRead(string? onScreen, bool axesToo, bool onlyWhatTheUserNeeds)
    {
        // What holds up a change comes first, so the engine has it as soon as it can.
        foreach (LiveTable table in Tables)
        {
            if ((table.CellsStillToSend > 0 || table.IsCheckingAWrite) && table.NextPieceToRead(axesToo) is PieceToRead heldUpBy)
            {
                return heldUpBy;
            }
        }
        if (Find(onScreen)?.NextPieceToRead(axesToo) is PieceToRead piece)
        {
            return piece;
        }
        if (onlyWhatTheUserNeeds)
        {
            return null;
        }
        foreach (LiveTable table in Tables)
        {
            if (table.NextPieceToRead(axesToo) is PieceToRead other)
            {
                return other;
            }
        }
        return null;
    }

    /// <summary>
    /// One for each table of the patch that the definition has, in the definition's order. They're
    /// matched by their cells' place in the ROM. Their names don't count: another definition can
    /// call them something else. One that can't be compared safely counts as not covered.
    /// </summary>
    private static List<LiveTable> TablesCoveredBy(RomPatch patch, RomImage rom, TimeProvider clock)
    {
        var tables = new List<LiveTable>();
        var done = new HashSet<PatchedTable>();
        foreach (TableDefinition definition in rom.Tables)
        {
            PatchedTable? patched = patch.Tables.FirstOrDefault(table => HasTheCellsOf(table, definition));
            if (patched is null || !done.Add(patched))
            {
                continue; // not covered, or another name for one that was added already
            }
            List<TableDefinition> sameCells = rom.Tables.Where(other => HasTheCellsOf(patched, other)).ToList();
            if (sameCells.TrueForAll(other => CanBeCompared(patched, other)))
            {
                tables.Add(CreateTable(patched, sameCells, rom, clock));
            }
        }
        return tables;
    }

    private static bool HasTheCellsOf(PatchedTable patched, TableDefinition definition)
    {
        // A table without cells of numbers, like a switch, has none.
        StoredValues? cells = definition.Cells;
        return cells is not null && patched.RomAddress == cells.Address && patched.Length == cells.ByteCount;
    }

    // If the patch and the definition don't agree on how big a value is, one of them is wrong about
    // the table, and what's sent could mean something else to the engine. The axes have to be where
    // the ECU can be asked for them, as nothing may be sent before they're compared.
    private static bool CanBeCompared(PatchedTable patched, TableDefinition definition) =>
        definition.Cells!.Storage.Size == patched.ValueSize && CanBeRead(definition.XAxis) && CanBeRead(definition.YAxis);

    private static bool CanBeRead(Axis? axis)
    {
        StoredValues? values = axis?.Values;
        return values is null || EcuMemory.CanBeSent((uint)(values.Address + values.ByteCount - 1));
    }

    private static LiveTable CreateTable(PatchedTable patched, List<TableDefinition> definitions, RomImage rom, TimeProvider clock)
    {
        var names = new List<NamedCells>();
        var axes = new List<ComparedBytes>();
        foreach (TableDefinition definition in definitions)
        {
            names.Add(new NamedCells(definition.Name, definition.Cells!));
            AddAxis(axes, definition.XAxis, rom);
            AddAxis(axes, definition.YAxis, rom);
        }
        byte[] inRom = rom.ReadBytes((int)patched.RomAddress, (int)patched.Length);
        return new LiveTable(names, patched, new TableAxes(axes), inRom, clock);
    }

    // Two names for the same cells usually have the same axes, which are then only added once.
    private static void AddAxis(List<ComparedBytes> axes, Axis? axis, RomImage rom)
    {
        StoredValues? values = axis?.Values;
        if (values is null || axes.Exists(added => added.Address == values.Address && added.Length == values.ByteCount))
        {
            return;
        }
        axes.Add(new ComparedBytes((uint)values.Address, rom.ReadBytes(values.Address, values.ByteCount)));
    }
}
