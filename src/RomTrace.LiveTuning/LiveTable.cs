using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// One patched table: its bytes in the open ROM, and what has been read of the car's copy.
/// </summary>
/// <remarks>
/// The car's copy is read in pieces, one request each. An answer's checksum is only one byte, so
/// now and then a bad answer looks like a good one. A piece that isn't the same as the ROM is
/// therefore read again, and only counts as different once two answers agree.
///
/// It has no lock of its own: whoever uses it sees to that.
/// </remarks>
internal sealed class LiveTable
{
    /// <summary>
    /// The most bytes of a table asked for at once. More would hold up the live values for longer.
    /// </summary>
    public const int PieceSize = 32;

    // A bad answer is asked for once more. After that the table is left until the user asks.
    private const int MostBadAnswers = 2;

    private readonly int _cellSize;
    private readonly byte[]?[] _pieces; // the last answer for each piece, or null for none yet
    private readonly bool[] _readTwice; // two answers in a row for the piece agreed
    private byte[] _inRom;
    private int _badAnswersInARow;

    /// <param name="cells">where the table's cells are in the ROM</param>
    /// <param name="ramAddress">where the car's copy of them is, in full</param>
    /// <param name="inRom">the cells' bytes in the ROM now</param>
    public LiveTable(string name, StoredValues cells, uint ramAddress, byte[] inRom)
    {
        Name = name;
        Cells = cells;
        RamAddress = ramAddress;
        _cellSize = cells.Storage.Size;
        _inRom = inRom;
        int pieceCount = (inRom.Length + PieceSize - 1) / PieceSize;
        _pieces = new byte[]?[pieceCount];
        _readTwice = new bool[pieceCount];
    }

    public string Name { get; }

    public StoredValues Cells { get; }

    public uint RamAddress { get; }

    /// <summary>
    /// True once the car has given no good answer twice in a row. It isn't asked again until
    /// <see cref="ForgetCar"/>.
    /// </summary>
    public bool GaveUp { get; private set; }

    public int Length => _inRom.Length;

    public int CellCount => Length / _cellSize;

    /// <summary>
    /// How many of its bytes the car has given so far.
    /// </summary>
    public int BytesRead
    {
        get
        {
            int count = 0;
            foreach (byte[]? piece in _pieces)
            {
                count += piece?.Length ?? 0;
            }
            return count;
        }
    }

    /// <summary>
    /// The table's bytes in the ROM, as they are now.
    /// </summary>
    public void UseRomBytes(byte[] inRom) => _inRom = inRom;

    /// <summary>
    /// Forgets everything the car gave, so it's read from the start.
    /// </summary>
    public void ForgetCar()
    {
        Array.Clear(_pieces);
        Array.Clear(_readTwice);
        _badAnswersInARow = 0;
        GaveUp = false;
    }

    /// <summary>
    /// The piece to read next, or null when there's nothing more to find out. All of the table
    /// comes first, then the pieces that differ, once more.
    /// </summary>
    public int? NextPiece()
    {
        if (GaveUp)
        {
            return null;
        }

        for (int piece = 0; piece < _pieces.Length; piece++)
        {
            if (_pieces[piece] is null)
            {
                return piece;
            }
        }
        for (int piece = 0; piece < _pieces.Length; piece++)
        {
            if (!_readTwice[piece] && DiffersFromRom(piece))
            {
                return piece;
            }
        }
        return null;
    }

    public int OffsetOf(int piece) => piece * PieceSize;

    public int LengthOf(int piece) => Math.Min(PieceSize, Length - OffsetOf(piece));

    /// <summary>
    /// Keeps the car's answer for a piece.
    /// </summary>
    public void UseAnswer(int piece, byte[] answer)
    {
        byte[]? before = _pieces[piece];
        _pieces[piece] = answer;
        bool agrees = before is not null && answer.AsSpan().SequenceEqual(before);
        _readTwice[piece] = agrees;

        if (before is not null && !agrees && DiffersFromRom(piece))
        {
            // Two answers that don't agree: one of them was bad, with no telling which.
            AnswerWasBad();
            return;
        }
        _badAnswersInARow = 0;
    }

    /// <summary>
    /// The car gave no answer, or a bad one.
    /// </summary>
    public void AnswerWasBad()
    {
        _badAnswersInARow++;
        if (_badAnswersInARow >= MostBadAnswers)
        {
            ForgetCar();
            GaveUp = true;
        }
    }

    /// <summary>
    /// How it compares with the car now: one of <see cref="LiveTableStates"/>.
    /// </summary>
    public string State
    {
        get
        {
            if (GaveUp || NextPiece() is not null)
            {
                return LiveTableStates.NotChecked;
            }
            return CountDifferingCells() > 0 ? LiveTableStates.Differs : LiveTableStates.InStep;
        }
    }

    /// <summary>
    /// How many cells differ. Only once all of the car's bytes have been read.
    /// </summary>
    public int CountDifferingCells()
    {
        byte[] inCar = CarBytes();
        int count = 0;
        for (int at = 0; at < Length; at += _cellSize)
        {
            if (!inCar.AsSpan(at, _cellSize).SequenceEqual(_inRom.AsSpan(at, _cellSize)))
            {
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// A copy of the car's bytes. Only once all of them have been read.
    /// </summary>
    public byte[] CarBytes()
    {
        var inCar = new byte[Length];
        for (int piece = 0; piece < _pieces.Length; piece++)
        {
            byte[] answer = _pieces[piece]
                ?? throw new InvalidOperationException($"\"{Name}\" hasn't all been read from the car yet.");
            answer.CopyTo(inCar, OffsetOf(piece));
        }
        return inCar;
    }

    private bool DiffersFromRom(int piece)
    {
        ReadOnlySpan<byte> inRom = _inRom.AsSpan(OffsetOf(piece), LengthOf(piece));
        return !inRom.SequenceEqual(_pieces[piece]);
    }
}
