using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// Reading the car's tables and saying how they compare: what counts as a difference, and what a
/// bad answer does.
/// </summary>
public sealed class LiveTunerTests : IDisposable
{
    private const string InStep = LiveTableStates.InStep;
    private const string Differs = LiveTableStates.Differs;
    private const string NotChecked = LiveTableStates.NotChecked;

    private readonly LiveSetup _setup = new();
    private readonly LiveTuner _tuner;
    private readonly FakeCar _car;

    public LiveTunerTests()
    {
        _tuner = _setup.Tuner;
        _car = _setup.Car;
    }

    public void Dispose() => _setup.Dispose();

    // Changes an answer's last byte, which is one of the table's.
    private static Func<byte[], byte[]> WithLastByte(byte value) => answer =>
    {
        answer[^1] = value;
        return answer;
    };

    private static byte[] NoAnswer(byte[] answer) => throw new TimeoutException("The car didn't answer.");

    private static byte[] CutShort(byte[] answer) => answer[..^1];

    private static byte[] WithOtherMarker(byte[] answer)
    {
        answer[0] ^= 0xFF;
        return answer;
    }

    [Fact]
    public async Task TheSameInBoth_IsInStep_AndThenTheresNoMoreWork()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        Assert.Equal("Not read from the car yet.", _setup.Table(PatchedRom.Timing).Text);

        _setup.ReadAll();

        LiveStateMessage state = _tuner.State;
        Assert.Equal((1, PatchedRom.PatchNumber, "ok", "", "ask"), (state.RomNumber, state.PatchNumber, state.Patch, state.Problem, state.Writing));
        Assert.Equal([PatchedRom.Timing, PatchedRom.Fuel, PatchedRom.Boost], state.Tables.Select(table => table.Name));
        foreach (LiveTableInfo table in state.Tables)
        {
            Assert.Equal(new LiveTableInfo(table.Name, InStep, "The same in the car and in this ROM.", 0, 0, 0, false), table);
        }
        Assert.Equal(5, _car.Requests.Count); // each piece once
        Assert.False(_tuner.HasWork);
    }

    [Fact]
    public async Task ADifference_CountsOnlyOnceASecondReadAgrees()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _car.Put(PatchedRom.TimingRamAt, 1, 2, 3);

        _setup.Turn();
        Assert.Equal(new LiveTableInfo(PatchedRom.Timing, NotChecked, "Reading part of it once more, to be sure it differs.", 0, 0, 0, false),
            _setup.Table(PatchedRom.Timing));
        _setup.Turn();

        LiveTableInfo timing = _setup.Table(PatchedRom.Timing);
        Assert.Equal((Differs, 3), (timing.State, timing.CellsDiffering));
        Assert.StartsWith("3 of 15 cells differ between the car and this ROM. Start from the car", timing.Text);
        Assert.Contains("Switching the car off puts its tables back to what was flashed.", timing.Text);
    }

    [Fact]
    public async Task CellsAreCounted_NotBytes()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _car.Put(PatchedRom.BoostRamAt + 4, 1, 2, 3, 4);

        _setup.ReadAll();

        Assert.Equal(1, _setup.Table(PatchedRom.Boost).CellsDiffering);
        Assert.StartsWith("1 of 8 cells differs between", _setup.Table(PatchedRom.Boost).Text);
    }

    [Fact]
    public async Task ABadRead_NeverLooksLikeADifference()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        var statesSeen = new List<string>();
        _tuner.Changed += () => statesSeen.AddRange(_tuner.State.Tables.Select(table => table.State));
        _car.Spoilers.Enqueue(WithLastByte(1));
        _car.Spoilers.Enqueue(WithLastByte(2)); // the second read doesn't agree with the first

        _setup.ReadAll();

        Assert.DoesNotContain(Differs, statesSeen);
        Assert.Equal(InStep, _setup.Table(PatchedRom.Timing).State);
    }

    [Fact]
    public async Task ReadsThatNeverAgree_LeaveTheTableNotChecked()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _car.Spoilers.Enqueue(WithLastByte(1));
        _car.Spoilers.Enqueue(WithLastByte(2));
        _car.Spoilers.Enqueue(WithLastByte(3));

        _setup.ReadAll();

        Assert.Equal(NotChecked, _setup.Table(PatchedRom.Timing).State);
        Assert.StartsWith("Couldn't be read", _setup.Table(PatchedRom.Timing).Text);
        Assert.Equal(InStep, _setup.Table(PatchedRom.Fuel).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABadAnswer_IsRetriedOnce_ThenTheTableIsLeft_AndTheOthersAreRead(bool cutShort)
    {
        Func<byte[], byte[]> spoil = cutShort ? CutShort : NoAnswer;
        await _setup.OpenWithTheSameInTheCarAsync();
        _car.Spoilers.Enqueue(spoil);
        _setup.Turn();
        _setup.Turn();
        Assert.Equal(InStep, _setup.Table(PatchedRom.Timing).State); // the retry was good

        _car.Spoilers.Enqueue(spoil);
        _car.Spoilers.Enqueue(spoil);
        _setup.ReadAll();

        Assert.Equal(NotChecked, _setup.Table(PatchedRom.Fuel).State);
        Assert.StartsWith("Couldn't be read", _setup.Table(PatchedRom.Fuel).Text);
        Assert.Equal(InStep, _setup.Table(PatchedRom.Boost).State);

        _tuner.ReadAgain(_setup.Command("live.readAgain", PatchedRom.Fuel));
        _setup.ReadAll();
        Assert.Equal(InStep, _setup.Table(PatchedRom.Fuel).State);
    }

    [Fact]
    public async Task ACarWithoutThePatch_IsSaid_AndNothingFromItIsUsed()
    {
        await _setup.OpenAsync(PatchedRom.Make()); // the car's RAM is all zeros

        _setup.ReadAll();

        Assert.Equal(2, _car.Requests.Count); // asked again, in case the first answer was a bad one
        Assert.StartsWith("The car has no RomTrace patch marker", _tuner.State.Problem);
        foreach (LiveTableInfo table in _tuner.State.Tables)
        {
            Assert.Equal((NotChecked, "Not read, as the car hasn't got this ROM's patch."), (table.State, table.Text));
        }
    }

    [Fact]
    public async Task ACarWithAnotherPatchOrRom_IsSaid()
    {
        await _setup.OpenAsync(PatchedRom.Make());
        _car.Flash(PatchedRom.Make(patchNumber: 99));
        _setup.ReadAll();
        Assert.StartsWith("The car has another patch of this ROM", _tuner.State.Problem);

        _tuner.Disconnected();
        Assert.Equal("", _tuner.State.Problem);
        _car.Put(PatchedRom.RamAt, new PatchMarker(RomPatch.Version, "1122334455", PatchedRom.PatchNumber, 0).ToBytes());
        _setup.ReadAll();
        Assert.StartsWith("The car's patch is for ROM ID 1122334455", _tuner.State.Problem);
    }

    [Fact]
    public async Task AnotherMarkerPartWay_ForgetsWhatWasRead()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.Turn();
        Assert.Equal(InStep, _setup.Table(PatchedRom.Timing).State);

        _car.Flash(PatchedRom.Make(patchNumber: 99));
        _setup.Turn();

        Assert.Equal(NotChecked, _setup.Table(PatchedRom.Timing).State);
    }

    [Fact]
    public async Task OneBadMarker_IsNotBelieved_ButItsAnswerIsNotUsed()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _car.Spoilers.Enqueue(WithOtherMarker);

        _setup.Turn();
        Assert.Equal(("", NotChecked), (_tuner.State.Problem, _setup.Table(PatchedRom.Timing).State));

        _setup.ReadAll();
        Assert.Equal("", _tuner.State.Problem);
        Assert.All(_tuner.State.Tables, table => Assert.Equal(InStep, table.State));
    }

    [Fact]
    public async Task ReadAgain_AfterAnotherMarker_TriesTheCarAgain()
    {
        await _setup.OpenAsync(PatchedRom.Make());
        _setup.ReadAll();
        _car.Flash(PatchedRom.Make());

        _tuner.ReadAgain(_setup.Command("live.readAgain", PatchedRom.Timing));
        _setup.ReadAll();

        Assert.Equal("", _tuner.State.Problem);
        Assert.All(_tuner.State.Tables, table => Assert.Equal(InStep, table.State));
    }

    [Fact]
    public async Task ReadAgain_SeesWhatChangedInTheCar()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        _car.Put(PatchedRom.TimingRamAt, 1);

        _tuner.ReadAgain(_setup.Command("live.readAgain", PatchedRom.Timing));

        Assert.Equal(NotChecked, _setup.Table(PatchedRom.Timing).State);
        _setup.ReadAll();
        Assert.Equal(Differs, _setup.Table(PatchedRom.Timing).State);
    }

    [Fact]
    public async Task ReadAgain_WithOldNumbersOrAnUnknownTable_IsRefused()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        LiveCommand good = _setup.Command("live.readAgain", PatchedRom.Timing);

        Assert.Throws<InvalidOperationException>(() => _tuner.ReadAgain(good with { RomNumber = 0 }));
        Assert.Throws<InvalidOperationException>(() => _tuner.ReadAgain(good with { PatchNumber = 99 }));
        Assert.Throws<InvalidOperationException>(() => _tuner.ReadAgain(good with { PatchNumber = null }));
        Assert.Throws<InvalidOperationException>(() => _tuner.ReadAgain(good with { Table = PatchedRom.Idle }));
        Assert.False(_tuner.HasWork);
    }

    [Fact]
    public async Task Disconnecting_OrOpeningAnotherRom_ForgetsTheCar()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();

        _tuner.Disconnected();
        Assert.All(_tuner.State.Tables, table => Assert.Equal(NotChecked, table.State));
        _setup.ReadAll();

        await _setup.OpenAsync(PatchedRom.Make());
        Assert.Equal(2, _tuner.State.RomNumber);
        Assert.All(_tuner.State.Tables, table => Assert.Equal(NotChecked, table.State));
    }

    [Fact]
    public async Task AnAnswerAskedForBeforeTheCarWasForgotten_IsNotUsed()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _car.WhileAsked = _tuner.Disconnected;

        _setup.Turn();

        Assert.Equal("Not read from the car yet.", _setup.Table(PatchedRom.Timing).Text);
    }

    [Fact]
    public async Task WhileTheCarIsAsked_NothingWaits()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        bool stateGiven = false;
        _car.WhileAsked = () => stateGiven = Task.Run(() => _tuner.State).Wait(TimeSpan.FromSeconds(5));

        _setup.Turn();

        Assert.True(stateGiven);
    }

    [Fact]
    public async Task ARomChangeWhileATableIsRead_IsComparedWithTheNewBytes()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _tuner.ShowTable(PatchedRom.Fuel);
        _car.Put(PatchedRom.FuelRamAt, 1);

        _setup.Turn();
        Assert.Equal("Being read from the car: 32 of 80 bytes so far.", _setup.Table(PatchedRom.Fuel).Text);
        await _setup.ChangeRomAsync(PatchedRom.FuelAt, 1);
        _setup.Turn();
        _setup.Turn();

        Assert.Equal(InStep, _setup.Table(PatchedRom.Fuel).State);
    }

    [Fact]
    public async Task ARomChangeAfterATableWasRead_DiffersOnceThatPartIsReadAgain()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        int requestsBefore = _car.Requests.Count;

        await _setup.ChangeRomAsync(PatchedRom.FuelAt, 1);
        _setup.ReadAll();

        Assert.Equal((Differs, 1), (_setup.Table(PatchedRom.Fuel).State, _setup.Table(PatchedRom.Fuel).CellsDiffering));
        Assert.Equal(requestsBefore + 1, _car.Requests.Count);
    }

    [Fact]
    public async Task TheTableOnScreen_IsReadFirst_ThenTheRest()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _tuner.ShowTable(PatchedRom.Boost);

        _setup.Turn();

        Assert.Equal(InStep, _setup.Table(PatchedRom.Boost).State);
        Assert.Equal(NotChecked, _setup.Table(PatchedRom.Timing).State);
        _setup.ReadAll();
        Assert.Equal(InStep, _setup.Table(PatchedRom.Timing).State);
    }

    [Fact]
    public async Task WhileALogFileIsWritten_OnlyTheTableOnScreenIsRead()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _tuner.SayIfLogFileIsOpen(true);
        Assert.False(_tuner.HasWork); // no table is on screen

        _tuner.ShowTable(PatchedRom.Boost);
        _setup.ReadAll();
        Assert.Equal(InStep, _setup.Table(PatchedRom.Boost).State);
        LiveTableInfo timing = _setup.Table(PatchedRom.Timing);
        Assert.Equal((NotChecked, "Waiting: while a log file is being written, only the table on screen is read."), (timing.State, timing.Text));

        _tuner.SayIfLogFileIsOpen(false);
        _setup.ReadAll();
        Assert.Equal(InStep, _setup.Table(PatchedRom.Timing).State);
    }

    [Fact]
    public async Task EachRequest_IsTheMarkerAndUpTo32Bytes_AsThreeByteAddresses()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _tuner.ShowTable(PatchedRom.Fuel);

        _setup.ReadAll();

        foreach (int[] request in _car.Requests)
        {
            Assert.Equal(Enumerable.Range(0xFF8000, 16), request[..16]);
            Assert.InRange(request.Length, 17, 48);
        }
        Assert.Equal(Enumerable.Range(0xFF8020, 32), _car.Requests[0][16..]);
        Assert.Equal(Enumerable.Range(0xFF8040, 32), _car.Requests[1][16..]);
        Assert.Equal(Enumerable.Range(0xFF8060, 16), _car.Requests[2][16..]);
    }

    [Fact]
    public async Task WithNoPatchThatCanBeUsed_TheresNoWork_AndItsSaidWhy()
    {
        Assert.Equal((0, "none", ""), (_tuner.State.RomNumber, _tuner.State.Patch, _tuner.State.Problem));
        Assert.False(_tuner.HasWork);

        await _setup.OpenAsync(PatchedRom.WithoutPatch());
        Assert.Equal(("none", "This ROM has no RomTrace patch. Live tuning needs one."), (_tuner.State.Patch, _tuner.State.Problem));
        Assert.Null(_tuner.State.PatchNumber);
        Assert.False(_tuner.HasWork);

        await _setup.OpenAsync(PatchedRom.WithDamagedPatch());
        Assert.Equal("damaged", _tuner.State.Patch);
        Assert.NotEqual("", _tuner.State.Problem);
        Assert.Empty(_tuner.State.Tables);
        Assert.False(_tuner.HasWork);

        _tuner.DoOneTurn(_car); // the ROM can change between asking for work and the turn
        Assert.Empty(_car.Requests);
    }
}
