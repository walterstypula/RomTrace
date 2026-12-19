using System.Buffers.Binary;
using RomTrace.Core;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// Keeps the car's copy of each table the open ROM's patch covers the same as the ROM. It reads
/// the copies, a piece at a time, and says how each compares. While the user has writing on, it
/// also sends the changes made to them to the car.
/// </summary>
/// <remarks>
/// Each table is read once and kept. It isn't read again by itself: once every table has been
/// read, there's little more work and the live values run at full speed.
///
/// The engine is running on what's written, so whenever it isn't certain what the car has, or
/// which car it is, nothing is sent until that's found out.
///
/// It's used from several threads: the one reading the car, the ones the ROM is changed on, and
/// the pages' own. One lock guards everything. It's never held while asking the car or raising
/// <see cref="Changed"/>, so nobody waits long for it.
/// </remarks>
public sealed class LiveTuner : IEcuWork
{
    private readonly Lock _lock = new();
    private readonly TimeProvider _clock;

    // The open ROM.
    private LiveRom _rom = LiveRom.None;

    // True from when a change of the ROM is allowed while writing is off until the change is seen.
    // Writing may be turned on in between, and that change mustn't be sent.
    private bool _changeOnItsWay;

    // About the car.
    private readonly MarkerWatch _marker;
    private readonly WritingSwitch _writing = new();
    private LiveTurn? _lastTurn;     // what the last turn was for
    private BlockToSend? _blockSent; // what was sent in it, until the car's answer is used

    // Goes up whenever something read from the car is forgotten. An answer that was asked for
    // before that isn't used: it may be from another car.
    private int _timesForgotten;

    // About what the user is doing.
    private string? _tableOnScreen;
    private bool _logFileOpen;

    /// <param name="clock">the time to go by; the computer's own unless a test gives another</param>
    public LiveTuner(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _marker = new MarkerWatch(_clock);
    }

    /// <summary>
    /// Raised after <see cref="State"/> may have changed. Two can come at once from different
    /// threads, so a handler must read the state for how it is now, and not count on the order. It
    /// must be quick, and not throw.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// How everything is now, for the page.
    /// </summary>
    public LiveStateMessage State
    {
        get
        {
            lock (_lock)
            {
                var tables = new List<LiveTableInfo>();
                foreach (LiveTable table in _rom.Tables)
                {
                    bool waitsForLogFile = _logFileOpen && !table.Has(_tableOnScreen);
                    tables.AddRange(LiveStateMaker.Describe(table, _writing.IsOn, hasPatch: _marker.Problem == "", waitsForLogFile));
                }
                return new LiveStateMessage(
                    _rom.Number,
                    _rom.Patch?.RomId,
                    _rom.Patch?.PatchNumber,
                    LiveStateMaker.PatchWord(_rom.Found),
                    LiveStateMaker.Problem(_rom.Found, _marker.Problem),
                    LiveStateMaker.WritingWord(_writing.IsOn, isBeingTurnedOn: _writing.NumberToWrite is not null, canBeTurnedOn: _marker.IsSeen),
                    _writing.Text,
                    tables);
            }
        }
    }

    /// <summary>
    /// Looks at the open ROM, which may have changed or be another one. It only reads the ROM,
    /// and doesn't keep it.
    /// </summary>
    /// <param name="romNumber">different for each ROM opened</param>
    public void LookAtRom(int romNumber, RomImage rom)
    {
        lock (_lock)
        {
            if (romNumber != _rom.Number)
            {
                StartAgain(romNumber, rom, "Writing was turned off, as another ROM was opened.");
            }
            else if (!_rom.HasSamePatchAs(rom))
            {
                StartAgain(romNumber, rom, "Writing was turned off, as the patch in the open ROM was changed.");
            }
            else
            {
                foreach (LiveTable table in _rom.Tables)
                {
                    table.LookAtRom(rom);
                }
            }
            _changeOnItsWay = false;
            JoinTables();
        }
        Changed?.Invoke();
    }

    // Forgets everything about the ROM and the patch there was, and looks at what's open now.
    private void StartAgain(int romNumber, RomImage rom, string whyWritingStops)
    {
        _writing.ClearText(); // why it was turned off before was about the old ROM or patch
        StopWriting(whyWritingStops);
        _rom = LiveRom.Look(romNumber, rom, _clock);
        _timesForgotten++; // the old tables are gone, with what was read for them
        _marker.Forget();
    }

    /// <summary>
    /// Why these changes of the open ROM may not be made now, for the user to read, or null if
    /// they may. The ROM must be shown to <see cref="LookAtRom"/> afterwards, changed or not.
    /// </summary>
    /// <param name="changedBy">who makes them, or null for the user</param>
    public string? WhyNotChange(IReadOnlyList<ByteEdit> edits, string? changedBy)
    {
        lock (_lock)
        {
            if (_writing.IsOn)
            {
                return LiveRules.WhyNotChangePatch(_rom.Patch, edits) ?? LiveRules.WhyNotChange(_rom.Tables, edits, changedBy);
            }
            _changeOnItsWay = true;
            return null;
        }
    }

    /// <summary>
    /// Says which table the user is looking at, as it comes first. Null for none.
    /// </summary>
    public void ShowTable(string? name)
    {
        lock (_lock)
        {
            if (name == _tableOnScreen)
            {
                return;
            }
            _tableOnScreen = name;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Says whether a log file is being written. Reading leaves gaps in its rows, so meanwhile
    /// only the table on screen and the ones being changed are read.
    /// </summary>
    public void SayIfLogFileIsOpen(bool isOpen)
    {
        lock (_lock)
        {
            if (isOpen == _logFileOpen)
            {
                return;
            }
            _logFileOpen = isOpen;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Forgets what was read of a table, so it's read again. If the car had another patch, the
    /// other tables are tried again too.
    /// </summary>
    /// <exception cref="InvalidOperationException">it can't be done; the message is for the user</exception>
    public void ReadAgain(LiveCommand command)
    {
        lock (_lock)
        {
            LiveTable table = _rom.FindTable(command);
            table.ForgetCar();
            table.ForgetRefusedValues();
            if (_marker.Problem != "")
            {
                // Only then: while writing is on, the car must go on giving the same marker.
                _marker.Forget();
            }
            _timesForgotten++;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Starts turning on writing: from then on, the user's changes go to the car. It's on once
    /// the car has taken a session number, and <see cref="State"/> says so.
    /// </summary>
    /// <exception cref="InvalidOperationException">it can't be done; the message is for the user</exception>
    public void TurnOnWriting(LiveCommand command)
    {
        lock (_lock)
        {
            _rom.CheckNumbers(command);
            if (_writing.IsOn || _writing.NumberToWrite is not null)
            {
                return;
            }
            if (!_marker.IsSeen)
            {
                throw new InvalidOperationException("RomTrace hasn't seen this ROM's patch in the car, so nothing is sent to it.");
            }
            _writing.Start();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Turns writing off at once. Nothing more is sent, and changes still waiting are then just
    /// differences.
    /// </summary>
    /// <param name="why">what the user is told, or "" when they asked for it</param>
    public void TurnOffWriting(string why)
    {
        lock (_lock)
        {
            if (!_writing.IsOn && _writing.NumberToWrite is null)
            {
                return;
            }
            StopWriting(why);
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Sends what differs in a table to the car, and from then on its changes too.
    /// </summary>
    /// <exception cref="InvalidOperationException">it can't be done; the message is for the user</exception>
    public void StartFromTable(LiveCommand command)
    {
        lock (_lock)
        {
            LiveTable table = _rom.FindTable(command);
            string? problem = LiveRules.WhyNotStartFromTable(table, command.Table, _writing.IsOn)
                ?? LiveRules.WhyAskAgain(table, command.Table, command.Cells);
            if (problem is not null)
            {
                throw new InvalidOperationException($"{problem} Nothing was sent to the car.");
            }
            table.Join();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// The car's copy of a table, once all of it has been read and checked.
    /// </summary>
    /// <exception cref="InvalidOperationException">it can't be started from; the message is for the user</exception>
    internal CarCopy CopyToStartFrom(LiveCommand command)
    {
        lock (_lock)
        {
            LiveTable table = _rom.FindTable(command);
            if (table.WaitingCells > 0)
            {
                throw new InvalidOperationException(
                    $"\"{command.Table}\" has changes that haven't reached the car, so nothing was changed. Undo them to have the car's values.");
            }
            if (table.State == LiveTableStates.NotChecked)
            {
                throw new InvalidOperationException(
                    $"\"{command.Table}\" hasn't all been read from the car and checked yet, so nothing was changed.");
            }
            NamedCells named = table.Names.First(name => name.Name == command.Table);
            return new CarCopy(named.Name, named.Values, table.CarBytes());
        }
    }

    /// <summary>
    /// The tables with values the car refused that can be put back in the ROM now. A table that
    /// still has changes to send isn't one yet, so all of its refused values go back in one step.
    /// </summary>
    internal RefusedTables TablesToPutBack()
    {
        lock (_lock)
        {
            var names = new List<string>();
            foreach (LiveTable table in _rom.Tables)
            {
                if (table.RefusedCells > 0 && !table.IsCheckingAWrite && table.CellsStillToSend == 0)
                {
                    names.Add(table.Names[0].Name);
                }
            }
            return new RefusedTables(_rom.Number, names);
        }
    }

    /// <summary>
    /// The edits that put back the values of a table the car refused, for the cells that still
    /// have them.
    /// </summary>
    internal List<ByteEdit> EditsToPutBack(string tableName, RomImage rom)
    {
        lock (_lock)
        {
            return _rom.Find(tableName)?.EditsToPutBack(rom) ?? [];
        }
    }

    /// <summary>
    /// Makes the simulator look like a car just flashed with the open ROM, as it was when it was
    /// opened: changes made since aren't in it. Without a patched ROM, nothing is put in it.
    /// </summary>
    public void FillSimulator(SimulatedEcuConnection simulator)
    {
        IReadOnlyList<MemoryBytes> memory;
        lock (_lock)
        {
            memory = _rom.MemoryAtKeyOn;
        }
        foreach (MemoryBytes part in memory)
        {
            simulator.PutInMemory(part.Address, part.Bytes);
        }
    }

    public bool HasWork
    {
        get
        {
            lock (_lock)
            {
                return NextTurn() is not null;
            }
        }
    }

    public void DoOneTurn(IEcuConnection ecu)
    {
        LiveTurn? turn;
        lock (_lock)
        {
            turn = NextTurn();
            _lastTurn = turn;
            _blockSent = null;
        }
        if (turn is null)
        {
            return; // another ROM was opened, say, since it was asked whether there's work
        }

        byte[] answer = turn.Read(ecu);
        BlockToSend? block;
        lock (_lock)
        {
            if (turn.TimesForgotten != _timesForgotten)
            {
                return;
            }
            block = UseAnswer(turn, answer);
            _blockSent = block;
        }
        if (block is not null)
        {
            byte[] readBack = block.Send(ecu);
            lock (_lock)
            {
                UseReadBack(turn, block, readBack);
            }
        }
        Changed?.Invoke();
    }

    public void AnswerFailed()
    {
        lock (_lock)
        {
            if (_blockSent?.Cells is CellsToSend sent)
            {
                // It may have reached the car all the same, with only the answer lost.
                sent.Table.WriteFailed(sent, readBack: null);
            }
            if (_lastTurn is null || _lastTurn.TimesForgotten != _timesForgotten)
            {
                return;
            }

            _marker.AnswerFailed();
            if (_lastTurn.Kind == TurnKind.SendSessionNumber)
            {
                _writing.TryFailed();
            }
            else if (_lastTurn.Piece is PieceToRead piece)
            {
                piece.Table.AnswerWasBad(piece);
            }
        }
        Changed?.Invoke();
    }

    public void Disconnected()
    {
        lock (_lock)
        {
            StopWriting("Writing was turned off, as the connection to the car was lost or closed.");
            ForgetCar();
            _marker.Forget();
        }
        Changed?.Invoke();
    }

    // Everything below is only used while holding the lock.

    private void ForgetCar()
    {
        _rom.ForgetCar();
        _timesForgotten++;
    }

    private void StopWriting(string why)
    {
        _writing.TurnOff(why);
        _rom.UnjoinTables();
    }

    private void JoinTables()
    {
        if (_writing.IsOn && !_changeOnItsWay)
        {
            _rom.JoinTablesInStep();
        }
    }

    // What to do next, or null when there's nothing to do. Changes go first, so the engine has
    // them as soon as it can.
    private LiveTurn? NextTurn()
    {
        if (_rom.Patch is not RomPatch patch || _marker.Problem != "")
        {
            return null;
        }
        if (_writing.NumberToWrite is not null)
        {
            return new LiveTurn(TurnKind.SendSessionNumber, patch, Piece: null, _timesForgotten);
        }
        if (_writing.IsOn && _rom.NextTableToSend(_tableOnScreen) is not null)
        {
            return new LiveTurn(TurnKind.SendCells, patch, Piece: null, _timesForgotten);
        }
        if (_rom.NextPieceToRead(_tableOnScreen, axesToo: _writing.IsOn, onlyWhatTheUserNeeds: _logFileOpen) is PieceToRead piece)
        {
            return new LiveTurn(TurnKind.ReadPiece, patch, piece, _timesForgotten);
        }
        if (_writing.IsOn && (_marker.IsInDoubt || _marker.IsCheckDue(_logFileOpen)))
        {
            return new LiveTurn(TurnKind.CheckMarker, patch, Piece: null, _timesForgotten);
        }
        return null;
    }

    // Uses the marker, and what was read with it. Returns the block to send now, if any.
    private BlockToSend? UseAnswer(LiveTurn turn, byte[] answer)
    {
        MarkerVerdict verdict = _marker.Look(answer.AsSpan(0, PatchMarker.Size), turn.Patch, _writing.NumberToWrite);
        if (verdict != MarkerVerdict.Right)
        {
            UseOtherMarker(verdict);
            return null;
        }

        BlockToSend? block = null;
        switch (turn.Kind)
        {
            case TurnKind.ReadPiece:
                turn.Piece!.Table.UseAnswer(turn.Piece, answer[PatchMarker.Size..]);
                break;

            // Looked up again in both cases: while the marker was read, writing may have been
            // turned off, or the values changed once more.
            case TurnKind.SendCells when _writing.IsOn:
                block = _rom.NextTableToSend(_tableOnScreen)?.TakeNextBlock();
                break;

            case TurnKind.SendSessionNumber when _writing.NumberToWrite is uint number:
                if (_marker.SessionNumber == number)
                {
                    UseNumberInCar(number); // it was written before, with only the answer lost
                }
                else
                {
                    block = WritingSwitch.BlockFor(number, turn.Patch);
                }
                break;
        }
        JoinTables();
        return block;
    }

    private void UseOtherMarker(MarkerVerdict verdict)
    {
        // It may be another car now, so what was read before may not be this one's. With that
        // forgotten, nothing can be sent either until it has all been read again.
        ForgetCar();
        if (verdict == MarkerVerdict.OtherSession)
        {
            StopWriting("Writing was turned off, as the car was restarted or it's another one. Its tables are being read again.");
        }
        else if (verdict == MarkerVerdict.OtherPatch)
        {
            StopWriting("Writing was turned off, as the car hasn't got this ROM's patch any more.");
        }
    }

    private void UseReadBack(LiveTurn turn, BlockToSend block, byte[] readBack)
    {
        _blockSent = null;
        if (turn.TimesForgotten != _timesForgotten)
        {
            if (block.Cells is CellsToSend lost)
            {
                // Its answer can't be used, but the car may well have what was sent.
                lost.Table.WriteFailed(lost, readBack: null);
            }
            return;
        }
        if (block.Cells is CellsToSend sent)
        {
            sent.Table.UseReadBack(block, sent, readBack);
        }
        else if (readBack.SequenceEqual(block.Bytes))
        {
            UseNumberInCar(BinaryPrimitives.ReadUInt32BigEndian(readBack));
        }
        else
        {
            _writing.TryFailed();
        }
        JoinTables();
    }

    private void UseNumberInCar(uint number)
    {
        _marker.NumberWasWritten(number);
        if (!_writing.TurnOnWith(number))
        {
            return; // it was turned off again meanwhile
        }
        // What was read before may be from another car with the same patch, as only now does this
        // one have a number of its own. With that forgotten, no table's changes are sent until
        // it has been read again from this car.
        ForgetCar();
    }
}

/// <summary>
/// The tables with values the car refused, each by one of its names.
/// </summary>
internal sealed record RefusedTables(int RomNumber, IReadOnlyList<string> Names);
