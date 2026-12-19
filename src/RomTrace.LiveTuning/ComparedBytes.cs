namespace RomTrace.LiveTuning;

/// <summary>
/// A run of bytes that are both in the open ROM and in the car, like a table's cells or an axis:
/// the ROM's, as they are now, and what has been read of the car's.
/// </summary>
/// <remarks>
/// The car's are read in pieces, one request each. An answer's checksum is only one byte, so now
/// and then a bad answer looks like a good one. A piece that isn't the same as the ROM is
/// therefore read again, and only counts as different once two answers agree.
///
/// It has no lock of its own: whoever uses it sees to that.
/// </remarks>
internal sealed class ComparedBytes
{
    /// <summary>
    /// The most bytes asked for at once. A block to write changes part of one piece, so it's as
    /// big as the biggest block.
    /// </summary>
    public const int PieceSize = BlockToSend.MostBytes;

    // A bad answer is asked for once more. After that it's left until the user asks.
    private const int MostBadAnswers = 2;

    private readonly byte[]?[] _pieces; // what the car has in each piece, or null when that isn't known
    private readonly bool[] _isSure;    // the piece needn't be read again, even if it differs from the ROM
    private int _badAnswersInARow;

    /// <param name="address">where the car has them, in full</param>
    /// <param name="inRom">the bytes in the ROM now</param>
    public ComparedBytes(uint address, byte[] inRom)
    {
        Address = address;
        InRom = inRom;
        int pieceCount = (inRom.Length + PieceSize - 1) / PieceSize;
        _pieces = new byte[]?[pieceCount];
        _isSure = new bool[pieceCount];
    }

    public uint Address { get; }

    /// <summary>
    /// The bytes in the ROM. Always replaced whole, never changed in place.
    /// </summary>
    public byte[] InRom { get; private set; }

    public int Length => InRom.Length;

    public int PieceCount => _pieces.Length;

    /// <summary>
    /// True once the car has given no good answer twice in a row. It isn't asked again until
    /// <see cref="ForgetCar"/>.
    /// </summary>
    public bool GaveUp { get; private set; }

    /// <summary>
    /// How many of the bytes the car has given so far.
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
    /// True once all of the car's bytes are known for certain, the same as the ROM's or not.
    /// </summary>
    public bool IsChecked => !GaveUp && NextPiece() is null;

    public bool IsTheSame => IsChecked && !AnyPieceDiffers();

    public void UseRomBytes(byte[] inRom) => InRom = inRom;

    /// <summary>
    /// Forgets everything the car gave, so it's read from the start.
    /// </summary>
    public void ForgetCar()
    {
        Array.Clear(_pieces);
        Array.Clear(_isSure);
        _badAnswersInARow = 0;
        GaveUp = false;
    }

    /// <summary>
    /// Forgets one piece, so only that is read again.
    /// </summary>
    public void ForgetPiece(int piece)
    {
        _pieces[piece] = null;
        _isSure[piece] = false;
    }

    /// <summary>
    /// The piece to read next, or null when there's nothing more to find out. The ones that
    /// aren't known come first, then the ones that differ, once more.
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
            if (!_isSure[piece] && Differs(piece))
            {
                return piece;
            }
        }
        return null;
    }

    public int OffsetOf(int piece) => piece * PieceSize;

    public int LengthOf(int piece) => Math.Min(PieceSize, Length - OffsetOf(piece));

    /// <summary>
    /// What the car has in this piece, as far as was read, or null. Not a copy: don't change it.
    /// </summary>
    public byte[]? InCar(int piece) => _pieces[piece];

    /// <summary>
    /// Keeps the car's answer for a piece.
    /// </summary>
    public void UseAnswer(int piece, byte[] answer)
    {
        byte[]? before = _pieces[piece];
        _pieces[piece] = answer;
        bool agrees = before is not null && answer.AsSpan().SequenceEqual(before);
        _isSure[piece] = agrees;

        if (before is not null && !agrees && Differs(piece))
        {
            // Two answers that don't agree: one of them was bad, with no telling which.
            AnswerWasBad();
            return;
        }
        _badAnswersInARow = 0;
    }

    /// <summary>
    /// Keeps what a piece is known to hold from now on, as the car read back what was written.
    /// </summary>
    public void UseWritten(int piece, byte[] bytes)
    {
        _pieces[piece] = bytes;
        _isSure[piece] = true;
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
    /// Counts what's known of the car as certain, so that a change of the ROM doesn't make it be
    /// read again. Only once <see cref="IsChecked"/>.
    /// </summary>
    public void BeSure() => Array.Fill(_isSure, true);

    private bool AnyPieceDiffers()
    {
        for (int piece = 0; piece < _pieces.Length; piece++)
        {
            if (Differs(piece))
            {
                return true;
            }
        }
        return false;
    }

    private bool Differs(int piece)
    {
        ReadOnlySpan<byte> inRom = InRom.AsSpan(OffsetOf(piece), LengthOf(piece));
        return !inRom.SequenceEqual(_pieces[piece]);
    }
}
