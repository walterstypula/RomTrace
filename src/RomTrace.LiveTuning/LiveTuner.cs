using RomTrace.Core;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// Reads the car's copy of each table the open ROM's patch covers, a piece at a time, and says
/// how each compares with the ROM. It only reads: nothing here writes to the car.
/// </summary>
/// <remarks>
/// Each table is read once and kept. It isn't read again by itself: once every table has been
/// read, there's no more work and the live values run at full speed.
///
/// It's used from several threads: the one reading the car, the ones the ROM is changed on, and
/// the pages' own. One lock guards everything. It's never held while asking the car or raising
/// <see cref="Changed"/>, so nobody waits long for it.
/// </remarks>
public sealed class LiveTuner : IEcuWork
{
    // Another marker isn't believed the first time, as it may be a bad answer.
    private const int MarkersToBelieve = 2;

    private readonly Lock _lock = new();

    // About the open ROM.
    private int _romNumber;                  // 0 until a ROM is opened
    private FoundPatchRecord? _found;        // what was found when looking for its patch
    private List<LiveTable> _tables = [];    // the ones the patch covers, in the definition's order
    private List<RamBytes> _ramAtKeyOn = []; // what a car flashed with it, as it was opened, has in RAM

    // About the car.
    private string _markerProblem = "";      // why the car's marker isn't this ROM's, or "" as far as is known
    private int _otherMarkersInARow;
    private Request? _lastRequest;           // what the car was last asked for

    // Goes up whenever something read from the car is forgotten. An answer that was asked for
    // before that isn't used: it may be from another car.
    private int _timesForgotten;

    // About what the user is doing.
    private string? _tableOnScreen;
    private bool _logFileOpen;

    // One piece of a table to ask the car for.
    private sealed record Request(RomPatch Patch, LiveTable Table, int Piece, int Offset, int Length, int TimesForgotten);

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
                foreach (LiveTable table in _tables)
                {
                    tables.Add(Describe(table));
                }
                return new LiveStateMessage(_romNumber, _found?.Patch?.PatchNumber, PatchWord(), Problem(), "off", tables);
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
            if (romNumber == _romNumber)
            {
                foreach (LiveTable table in _tables)
                {
                    table.UseRomBytes(rom.ReadBytes(table.Cells.Address, table.Length));
                }
            }
            else
            {
                StartWithRom(romNumber, rom);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Says which table the user is looking at, as it's read first. Null for none.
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
    /// only the table on screen is read.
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
            LiveTable table = FindTable(command);
            table.ForgetCar();
            ForgetMarker();
            _timesForgotten++;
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
            LiveTable table = FindTable(command);
            if (table.State == LiveTableStates.NotChecked)
            {
                throw new InvalidOperationException(
                    $"\"{table.Name}\" hasn't all been read from the car and checked yet, so nothing was changed.");
            }
            return new CarCopy(table.Name, table.Cells, table.CarBytes());
        }
    }

    /// <summary>
    /// Makes the simulator look like a car just flashed with the open ROM, as it was when it was
    /// opened: changes made since aren't in it. Without a patched ROM, nothing is put in it.
    /// </summary>
    public void FillSimulator(SimulatedEcuConnection simulator)
    {
        List<RamBytes> ramAtKeyOn;
        lock (_lock)
        {
            ramAtKeyOn = _ramAtKeyOn; // the list itself is never changed, only replaced
        }
        foreach (RamBytes ram in ramAtKeyOn)
        {
            simulator.PutInMemory(ram.Address, ram.Bytes);
        }
    }

    public bool HasWork
    {
        get
        {
            lock (_lock)
            {
                return NextTable() is not null;
            }
        }
    }

    public void DoOneTurn(IEcuConnection ecu)
    {
        Request? request;
        lock (_lock)
        {
            request = NextRequest();
            _lastRequest = request;
        }
        if (request is null)
        {
            return; // another ROM was opened, say, since it was asked whether there's work
        }

        byte[] answer = ecu.ReadAddresses(AddressesOf(request));
        int expected = PatchMarker.Size + request.Length;
        if (answer.Length != expected)
        {
            throw new InvalidDataException($"The ECU gave {answer.Length} bytes of a table, not {expected}.");
        }

        lock (_lock)
        {
            if (request.TimesForgotten != _timesForgotten)
            {
                return;
            }
            UseAnswer(request, answer);
        }
        Changed?.Invoke();
    }

    public void AnswerFailed()
    {
        lock (_lock)
        {
            if (_lastRequest is null || _lastRequest.TimesForgotten != _timesForgotten)
            {
                return;
            }
            _lastRequest.Table.AnswerWasBad();
        }
        Changed?.Invoke();
    }

    public void Disconnected()
    {
        lock (_lock)
        {
            ForgetCar();
            ForgetMarker();
        }
        Changed?.Invoke();
    }

    // Everything below is only used while holding the lock.

    private void StartWithRom(int romNumber, RomImage rom)
    {
        FoundPatchRecord found = PatchRecordFinder.Find(rom.ReadBytes(0, rom.Length));
        _romNumber = romNumber;
        _found = found;
        _tables = [];
        _ramAtKeyOn = [];
        _timesForgotten++; // the old ROM's tables are gone, with what was read for them
        ForgetMarker();
        if (found.Patch is not null)
        {
            _tables = TablesCoveredBy(found.Patch, rom);
            _ramAtKeyOn = EcuRam.AtKeyOn(found.Patch, rom);
        }
    }

    /// <summary>
    /// The definition's tables whose cells are exactly the ones the patch copies. Their names
    /// don't count: another definition can call them something else.
    /// </summary>
    private static List<LiveTable> TablesCoveredBy(RomPatch patch, RomImage rom)
    {
        var tables = new List<LiveTable>();
        foreach (TableDefinition definition in rom.Tables)
        {
            StoredValues? cells = definition.Cells;
            if (cells is null)
            {
                continue; // a table without cells of numbers, like a switch
            }
            foreach (PatchedTable patched in patch.Tables)
            {
                if (patched.RomAddress == cells.Address && patched.Length == cells.ByteCount)
                {
                    byte[] inRom = rom.ReadBytes(cells.Address, cells.ByteCount);
                    tables.Add(new LiveTable(definition.Name, cells, patched.RamAddress, inRom));
                }
            }
        }
        return tables;
    }

    private void ForgetCar()
    {
        foreach (LiveTable table in _tables)
        {
            table.ForgetCar();
        }
        _timesForgotten++;
    }

    private void ForgetMarker()
    {
        _markerProblem = "";
        _otherMarkersInARow = 0;
    }

    private LiveTable FindTable(LiveCommand command)
    {
        uint? patchNumber = _found?.Patch?.PatchNumber;
        if (patchNumber is null || command.RomNumber != _romNumber || command.PatchNumber != patchNumber)
        {
            throw new InvalidOperationException("That was for another ROM or patch than the one open now, so nothing was done.");
        }
        return _tables.Find(table => table.Name == command.Table)
            ?? throw new InvalidOperationException($"The patch doesn't cover a table called \"{command.Table}\".");
    }

    // The table to read from next, or null when there's nothing to read.
    private LiveTable? NextTable()
    {
        if (_markerProblem != "")
        {
            return null;
        }

        LiveTable? onScreen = _tables.Find(table => table.Name == _tableOnScreen);
        if (onScreen?.NextPiece() is not null)
        {
            return onScreen;
        }
        if (_logFileOpen)
        {
            return null;
        }
        return _tables.Find(table => table.NextPiece() is not null);
    }

    private Request? NextRequest()
    {
        LiveTable? table = NextTable();
        int? piece = table?.NextPiece();
        RomPatch? patch = _found?.Patch;
        if (table is null || piece is null || patch is null)
        {
            return null;
        }
        return new Request(patch, table, piece.Value, table.OffsetOf(piece.Value), table.LengthOf(piece.Value), _timesForgotten);
    }

    private void UseAnswer(Request request, byte[] answer)
    {
        MarkerCheck check = PatchMarker.Check(answer.AsSpan(0, PatchMarker.Size), request.Patch);
        if (check.Match == MarkerMatch.Matches)
        {
            _otherMarkersInARow = 0;
            request.Table.UseAnswer(request.Piece, answer[PatchMarker.Size..]);
            return;
        }

        // It may be another car now, so what was read before may not be this one's.
        ForgetCar();
        _otherMarkersInARow++;
        if (_otherMarkersInARow >= MarkersToBelieve)
        {
            _markerProblem = check.Problem;
        }
    }

    private LiveTableInfo Describe(LiveTable table)
    {
        string state = table.State;
        int differing = state == LiveTableStates.Differs ? table.CountDifferingCells() : 0;
        bool waitsForLogFile = _logFileOpen && table.Name != _tableOnScreen;
        string text = LiveTableText.For(table, hasPatch: _markerProblem == "", waitsForLogFile);
        return new LiveTableInfo(table.Name, state, text, differing, WaitingCells: 0);
    }

    private string PatchWord()
    {
        if (_found is null || _found.Status == PatchRecordStatus.None)
        {
            return "none";
        }
        return _found.Status == PatchRecordStatus.Ok ? "ok" : "damaged";
    }

    private string Problem()
    {
        if (_found is null)
        {
            return ""; // no ROM is open, which the page shows already
        }
        if (_found.Status == PatchRecordStatus.None)
        {
            return $"{_found.Problem} Live tuning needs one.";
        }
        return _found.Status == PatchRecordStatus.Ok ? _markerProblem : _found.Problem;
    }

    // These use nothing the lock guards.

    // The marker is always asked for with the table's bytes, so they're known to be from a car
    // with this ROM's patch.
    private static List<int> AddressesOf(Request request)
    {
        var addresses = new List<int>();
        AddAddresses(addresses, request.Patch.Ram.Start, PatchMarker.Size);
        AddAddresses(addresses, request.Table.RamAddress + (uint)request.Offset, request.Length);
        return addresses;
    }

    private static void AddAddresses(List<int> addresses, uint start, int count)
    {
        for (uint i = 0; i < count; i++)
        {
            addresses.Add(EcuRam.AddressToSend(start + i));
        }
    }
}
