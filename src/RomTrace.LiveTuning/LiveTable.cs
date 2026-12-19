using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// One patched table: how the car's copy compares with the open ROM, and which changes are still
/// to go to the car.
/// </summary>
/// <remarks>
/// Changes only go to the car while the table is "joined": the two were seen to be the same, or
/// the user chose to start from the ROM's, so any difference since is a change the user made.
///
/// A definition can have the same cells under two names. They're one table here, so one write
/// serves both.
///
/// It has no lock of its own: whoever uses it sees to that.
/// </remarks>
internal sealed class LiveTable
{
    private readonly MemoryRange _inRam; // its own part of the patch's RAM, the filling too
    private readonly TableCells _definedCells;
    private readonly RefusedValues _refused = new();
    private readonly SendPause _pause;
    private SentAndUnknown? _unknown; // a block that went wrong, until it's known what the car has there

    /// <param name="names">one or more, all with the same cells</param>
    /// <param name="patched">where the patch put it</param>
    /// <param name="inRom">the cells' bytes in the ROM now</param>
    public LiveTable(IReadOnlyList<NamedCells> names, PatchedTable patched, TableAxes axes, byte[] inRom, TimeProvider clock)
    {
        Names = names;
        Axes = axes;
        RomAddress = (int)patched.RomAddress;
        Cells = new ComparedBytes(patched.RamAddress, inRom);
        _inRam = new MemoryRange(patched.RamAddress, (uint)patched.LengthInRam);
        _definedCells = new TableCells(names);
        _pause = new SendPause(clock);
    }

    public IReadOnlyList<NamedCells> Names { get; }

    public int RomAddress { get; }

    public ComparedBytes Cells { get; }

    public TableAxes Axes { get; }

    public int CellCount => Cells.Length / _definedCells.Size;

    /// <summary>
    /// True while the user's changes to it are to go to the car.
    /// </summary>
    public bool IsJoined { get; private set; }

    /// <summary>
    /// True from a write that went wrong until it's known what the car has there.
    /// </summary>
    public bool IsCheckingAWrite => _unknown is not null;

    /// <summary>
    /// How it compares with the car now: one of <see cref="LiveTableStates"/>.
    /// </summary>
    public string State
    {
        get
        {
            if (!Cells.IsChecked)
            {
                return LiveTableStates.NotChecked;
            }
            if (CountDifferingCells() == 0)
            {
                return LiveTableStates.InStep;
            }
            // What differs in a joined table is on its way to the car, or is past the limits. Only
            // values the car refuses for good just differ, as nothing more happens to them.
            bool justDiffers = !IsJoined || DifferingCells().TrueForAll(_refused.IsLeft);
            return justDiffers ? LiveTableStates.Differs : LiveTableStates.NotChecked;
        }
    }

    /// <summary>
    /// How many values the car refused that are still to be put back in the ROM.
    /// </summary>
    public int RefusedCells => _refused.ToPutBack.Count;

    /// <summary>
    /// How many values stay in the ROM although the car refused them, as it did so before.
    /// </summary>
    public int RefusedForGoodCells => _refused.LeftCount;

    /// <summary>
    /// How many changed cells haven't reached the car but still may, or wait to be put back, or
    /// aren't sent as they're past the limits.
    /// </summary>
    public int WaitingCells => CellsStillToSend + WaitingPastLimits + RefusedCells;

    /// <summary>
    /// How many of the waiting cells are to be sent.
    /// </summary>
    public int CellsStillToSend => IsJoined ? CountCellsThatMayBeSent() : 0;

    /// <summary>
    /// How many of the waiting cells aren't sent, as their values are past the table's limits.
    /// </summary>
    public int WaitingPastLimits => IsJoined ? CountDifferingPastLimits() : 0;

    public bool Has(string? name) => Names.Any(named => named.Name == name);

    /// <summary>
    /// How many cells differ, as far as the car's are known.
    /// </summary>
    public int CountDifferingCells() => DifferingCells().Count;

    /// <summary>
    /// How many of those have a value in the ROM that's past the table's limits.
    /// </summary>
    public int CountDifferingPastLimits() => DifferingCells().Count(IsPastLimits);

    /// <summary>
    /// How many of those have a value that the car may be sent.
    /// </summary>
    public int CountCellsThatMayBeSent() => DifferingCells().Count(MaySend);

    /// <summary>
    /// A copy of the car's bytes. Only once all of them have been read.
    /// </summary>
    public byte[] CarBytes()
    {
        var inCar = new byte[Cells.Length];
        for (int piece = 0; piece < Cells.PieceCount; piece++)
        {
            byte[] bytes = Cells.InCar(piece)
                ?? throw new InvalidOperationException($"\"{Names[0].Name}\" hasn't all been read from the car yet.");
            bytes.CopyTo(inCar, Cells.OffsetOf(piece));
        }
        return inCar;
    }

    /// <summary>
    /// Takes the table's bytes from the ROM, which may have changed.
    /// </summary>
    public void LookAtRom(RomImage rom)
    {
        Axes.LookAtRom(rom);

        byte[] inRom = rom.ReadBytes(RomAddress, Cells.Length);
        if (inRom.SequenceEqual(Cells.InRom))
        {
            return;
        }
        Cells.UseRomBytes(inRom);
        _refused.UseRomBytes(inRom);
        SettleWrite();
        if (IsJoined && DifferingCells().Exists(MaySend))
        {
            _pause.Changed();
        }
        else
        {
            _pause.End(); // changed back, say
        }
    }

    /// <summary>
    /// From now on the user's changes to it are to go to the car, and so is what differs now.
    /// Only once all of the car's bytes are known.
    /// </summary>
    public void Join()
    {
        IsJoined = true;
        Cells.BeSure();
        _refused.Clear();
        _pause.End();
    }

    /// <summary>
    /// Nothing more goes to the car. What still differs is then just a difference.
    /// </summary>
    public void Unjoin()
    {
        IsJoined = false;
        _unknown = null;
        _refused.ForgetEarlierRefusals();
        _pause.End();
    }

    /// <summary>
    /// Forgets everything read from the car. Values it refused are kept, as they still have to be
    /// put back in the ROM.
    /// </summary>
    public void ForgetCar()
    {
        Unjoin();
        Cells.ForgetCar();
        Axes.ForgetCar();
    }

    public void ForgetRefusedValues() => _refused.Clear();

    /// <summary>
    /// What to read of it next, or null when nothing more is needed.
    /// </summary>
    /// <param name="axesToo">the axes only matter when changes are to go to the car</param>
    public PieceToRead? NextPieceToRead(bool axesToo)
    {
        ComparedBytes? bytes = Cells;
        if (bytes.NextPiece() is null && axesToo)
        {
            bytes = Axes.NextToRead();
        }
        int? piece = bytes?.NextPiece();
        return bytes is null || piece is null ? null : new PieceToRead(this, bytes, piece.Value);
    }

    public void UseAnswer(PieceToRead read, byte[] answer)
    {
        read.Bytes.UseAnswer(read.Piece, answer);
        LookAtWhatWasRead();
    }

    public void AnswerWasBad(PieceToRead read)
    {
        read.Bytes.AnswerWasBad();
        LookAtWhatWasRead();
    }

    /// <summary>
    /// Whether there's something to send, and it has waited long enough.
    /// </summary>
    public bool HasBlockReady => _pause.IsOver && NextBlock() is not null;

    /// <summary>
    /// The next block to send, with the newest values, or null if there's nothing to send. It's
    /// taken as about to be sent: the next change waits anew.
    /// </summary>
    public BlockToSend? TakeNextBlock()
    {
        BlockToSend? block = NextBlock();
        _pause.End();
        return block;
    }

    /// <summary>
    /// Uses the car's answer to a block: what it read back.
    /// </summary>
    public void UseReadBack(BlockToSend block, CellsToSend sent, byte[] readBack)
    {
        if (readBack.SequenceEqual(block.Bytes))
        {
            Cells.UseWritten(sent.Piece, sent.After);
            return;
        }
        bool isWhole = readBack.Length == block.Bytes.Length;
        WriteFailed(sent, isWhole ? readBack : null);
    }

    /// <summary>
    /// A block wasn't read back as it was sent, so what the car has there has to be read again.
    /// </summary>
    /// <param name="readBack">what the car read back, or null when it gave no good answer</param>
    public void WriteFailed(CellsToSend sent, byte[]? readBack)
    {
        Cells.ForgetPiece(sent.Piece);
        if (IsJoined) // writing may have been turned off while the car was asked
        {
            _unknown = new SentAndUnknown(sent, readBack);
        }
    }

    /// <summary>
    /// The edits that put back the values the car refused, for the cells that still have them.
    /// </summary>
    public List<ByteEdit> EditsToPutBack(RomImage rom)
    {
        var edits = new List<ByteEdit>();
        foreach (RefusedValue refused in _refused.ToPutBack)
        {
            int address = RomAddress + refused.At;
            if (rom.ReadBytes(address, refused.Value.Length).SequenceEqual(refused.Value))
            {
                edits.Add(new ByteEdit(address, refused.Value, refused.InCar));
            }
        }
        return edits;
    }

    /// <summary>
    /// Whether any of these edits changes a byte of its cells.
    /// </summary>
    public bool IsTouchedBy(IReadOnlyList<ByteEdit> edits) => TableAxes.Touches(edits, RomAddress, Cells.Length);

    // Where each differing cell starts. A piece that went wrong in a write counts as what it had
    // before. Any other piece that isn't known is left out.
    private List<int> DifferingCells()
    {
        var differing = new List<int>();
        for (int at = 0; at < Cells.Length; at += _definedCells.Size)
        {
            int piece = at / ComparedBytes.PieceSize;
            byte[]? inCar = Cells.InCar(piece);
            if (inCar is null && _unknown?.Sent.Piece == piece)
            {
                inCar = _unknown.Sent.Before;
            }
            if (inCar is null)
            {
                continue;
            }
            ReadOnlySpan<byte> cellInCar = inCar.AsSpan(at - Cells.OffsetOf(piece), _definedCells.Size);
            if (!cellInCar.SequenceEqual(Cells.InRom.AsSpan(at, _definedCells.Size)))
            {
                differing.Add(at);
            }
        }
        return differing;
    }

    private bool IsPastLimits(int at) => _definedCells.IsPastLimits(Cells.InRom, at);

    private bool MaySend(int at) => !_refused.Has(at) && !IsPastLimits(at);

    private BlockToSend? NextBlock()
    {
        if (!IsJoined || IsCheckingAWrite || !Cells.IsChecked || !Axes.AreTheSame)
        {
            return null;
        }
        for (int piece = 0; piece < Cells.PieceCount; piece++)
        {
            BlockToSend? block = BlockMaker.Make(this, _inRam, piece, _definedCells.Size, MaySend);
            if (block is not null)
            {
                return block;
            }
        }
        return null;
    }

    private void LookAtWhatWasRead()
    {
        if (Cells.GaveUp)
        {
            Unjoin(); // nothing is known of the car's copy any more
            return;
        }
        SettleWrite();
    }

    // After a write that went wrong, once it's known what the car has there.
    private void SettleWrite()
    {
        if (_unknown is null || !Cells.IsChecked)
        {
            return;
        }

        int piece = _unknown.Sent.Piece;
        List<NotTaken>? notTaken = _unknown.Compare(Cells.InCar(piece)!, Cells.OffsetOf(piece), _definedCells);
        _unknown = null;
        if (notTaken is null)
        {
            Unjoin(); // the car has something nobody asked for, so the user must choose again
            return;
        }

        Cells.BeSure();
        foreach (NotTaken cell in notTaken)
        {
            // A cell changed since then has a new value to send, so the old one doesn't matter.
            if (Cells.InRom.AsSpan(cell.Value.At, _definedCells.Size).SequenceEqual(cell.Value.Value))
            {
                _refused.CarHasntGot(cell.Value, cell.CarSaidSo);
            }
        }
    }
}

/// <summary>
/// One piece of a table's cells or of one of its axes, to read from the car.
/// </summary>
internal sealed record PieceToRead(LiveTable Table, ComparedBytes Bytes, int Piece)
{
    public uint Address => Bytes.Address + (uint)Bytes.OffsetOf(Piece);

    public int Length => Bytes.LengthOf(Piece);
}
