using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// What's sent to the car while writing is on. The pretend car itself fails a test that writes
/// anything outside the patch's tables, or while writing is off.
/// </summary>
public sealed class WritingTests : IDisposable
{
    private const string InStep = LiveTableStates.InStep;
    private const string Differs = LiveTableStates.Differs;
    private const string NotChecked = LiveTableStates.NotChecked;

    private readonly LiveSetup _setup = new();
    private readonly LiveTuner _tuner;
    private readonly FakeCar _car;

    public WritingTests()
    {
        _tuner = _setup.Tuner;
        _car = _setup.Car;
    }

    public void Dispose() => _setup.Dispose();

    private LiveTableInfo Timing => _setup.Table(PatchedRom.Timing);

    private void StartFromTable(string table, int? cells) =>
        _tuner.StartFromTable(_setup.Command("live.startFrom", table, from: "table") with { Cells = cells });

    private void AssertOneWrite(uint address, params byte[] bytes)
    {
        var write = Assert.Single(_car.Writes);
        Assert.Equal(address, write.Address);
        Assert.Equal(bytes, write.Bytes);
    }

    [Fact]
    public async Task AChange_WaitsThenGoesToTheCar_InAWholeGroup()
    {
        await _setup.OpenAndWriteAsync();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 1, 99);
        Assert.Equal((NotChecked, 1), (Timing.State, Timing.WaitingCells));
        Assert.StartsWith("Waiting for the car", Timing.Text);
        Assert.False(_tuner.HasWork); // more changes may be coming
        _setup.SendAll();

        AssertOneWrite(PatchedRom.TimingRamAt, 40, 99, 42, 43);
        Assert.Equal((InStep, 0), (Timing.State, Timing.WaitingCells));
        Assert.False(_tuner.HasWork);
    }

    [Fact]
    public async Task OnlyTheLastOfQuickChanges_IsSent()
    {
        await _setup.OpenAndWriteAsync();

        for (byte value = 90; value < 93; value++)
        {
            await _setup.ChangeRomAsync(PatchedRom.TimingAt, value);
            _setup.Clock.Advance(TimeSpan.FromSeconds(0.2));
            Assert.False(_tuner.HasWork);
        }
        _setup.SendAll();

        AssertOneWrite(PatchedRom.TimingRamAt, 92, 41, 42, 43);
    }

    [Fact]
    public async Task ChangesThatGoOn_AreStillSentAfterASecond()
    {
        await _setup.OpenAndWriteAsync();

        for (byte value = 90; value < 95; value++)
        {
            Assert.False(_tuner.HasWork);
            await _setup.ChangeRomAsync(PatchedRom.TimingAt, value);
            _setup.Clock.Advance(TimeSpan.FromSeconds(0.2));
        }

        _setup.Turn();
        AssertOneWrite(PatchedRom.TimingRamAt, 94, 41, 42, 43);
    }

    [Fact]
    public async Task AChangeWhileTheMarkerIsRead_IsTheOneSent()
    {
        await _setup.OpenAndWriteAsync();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 90);
        _car.WhileAsked = () =>
        {
            _car.WhileAsked = null;
            _setup.ChangeRomAsync(PatchedRom.TimingAt, 91).Wait();
        };

        _setup.SendAll();
        _setup.SendAll();

        Assert.DoesNotContain(_car.Writes, write => write.Bytes[0] == 90);
        Assert.Equal(91, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task AChangeWhileABlockIsWritten_IsSentAfterIt()
    {
        await _setup.OpenAndWriteAsync();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 90);
        _car.WhileWritten = () =>
        {
            _car.WhileWritten = null;
            _setup.ChangeRomAsync(PatchedRom.TimingAt, 91).Wait();
        };

        _setup.SendAll();
        _setup.SendAll();

        Assert.Equal([90, 91], _car.Writes.Select(write => write.Bytes[0]));
        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task ChangedAndChangedBack_SendsNothing()
    {
        await _setup.OpenAndWriteAsync();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 40);
        _setup.SendAll();

        Assert.Empty(_car.Writes);
        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task UndoAndRedo_GoToTheCarToo()
    {
        await _setup.OpenAndWriteAsync();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.SendAll();

        await _setup.UndoAsync();
        _setup.SendAll();
        Assert.Equal(40, _car.Get(PatchedRom.TimingRamAt, 1)[0]);

        await _setup.RomSession.RunAsync(new RomCommand("rom.redo"));
        _setup.SendAll();
        Assert.Equal(99, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
    }

    [Fact]
    public async Task ChangesFarApart_GoInBlocksOf32AtMost_AndAllArrive()
    {
        await _setup.OpenAndWriteAsync();

        await _setup.ChangeRomAsync(PatchedRom.FuelAt, 1);
        await _setup.ChangeRomAsync(PatchedRom.FuelAt + 31, 1);
        await _setup.ChangeRomAsync(PatchedRom.FuelAt + 78, 1);
        _setup.SendAll();

        Assert.All(_car.Writes, write => Assert.InRange(write.Bytes.Length, 4, 32));
        Assert.Equal(_setup.Rom.ReadBytes(PatchedRom.FuelAt, 80), _car.Get(PatchedRom.FuelRamAt, 80));
        Assert.Equal(InStep, _setup.Table(PatchedRom.Fuel).State);
    }

    [Fact]
    public async Task WritesComeBeforeReads_AndTheTableOnScreenFirst()
    {
        await _setup.OpenAndWriteAsync();
        _tuner.ReadAgain(_setup.Command("live.readAgain", PatchedRom.Fuel));
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        await _setup.ChangeRomAsync(PatchedRom.BoostAt + 3, 1);
        _tuner.ShowTable(PatchedRom.Boost);
        _setup.Clock.Advance(TimeSpan.FromSeconds(1));

        _setup.Turn();
        _setup.Turn();

        Assert.Equal([PatchedRom.BoostRamAt, PatchedRom.TimingRamAt], _car.Writes.Select(write => write.Address));
        Assert.Equal(NotChecked, _setup.Table(PatchedRom.Fuel).State);
    }

    [Fact]
    public async Task ATableChangedWhileWritingWasOff_IsOnlySentOnceTheUserChooses()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        Assert.False(Timing.CanStartFromTable);
        Assert.Throws<InvalidOperationException>(() => StartFromTable(PatchedRom.Timing, 1)); // writing is off
        _setup.TurnOnWriting();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 1, 98);
        _setup.SendAll();
        Assert.Empty(_car.Writes);
        Assert.Equal((Differs, 2, 0, true), (Timing.State, Timing.CellsDiffering, Timing.WaitingCells, Timing.CanStartFromTable));

        Assert.Throws<InvalidOperationException>(() => StartFromTable(PatchedRom.Timing, 1)); // 2 differ now
        Assert.Throws<InvalidOperationException>(() => StartFromTable(PatchedRom.Timing, null));
        Assert.Throws<InvalidOperationException>(() => StartFromTable(PatchedRom.Fuel, 99)); // doesn't differ
        StartFromTable(PatchedRom.Timing, 2);
        _setup.SendAll();

        AssertOneWrite(PatchedRom.TimingRamAt, 99, 98, 42, 43);
        Assert.Equal(InStep, Timing.State);

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 97); // and from now on its changes go too
        _setup.SendAll();
        Assert.Equal(97, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
    }

    [Fact]
    public async Task StartingFromTheTable_CountsAndSends_OnlyTheCellsInsideTheLimits()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 255);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 1, 99);
        _setup.TurnOnWriting();

        Assert.Equal((Differs, 2, 1, true), (Timing.State, Timing.CellsDiffering, Timing.CellsPastLimits, Timing.CanStartFromTable));
        Assert.Contains("1 of them can't be sent to the car", Timing.Text);
        Assert.Throws<InvalidOperationException>(() => StartFromTable(PatchedRom.Timing, 0));
        StartFromTable(PatchedRom.Timing, 1);
        _setup.SendAll();

        AssertOneWrite(PatchedRom.TimingRamAt, 40, 99, 42, 43);
        Assert.Equal((NotChecked, 1, 0), (Timing.State, Timing.WaitingCells, Timing.CellsPastLimits));
    }

    [Fact]
    public async Task StartingFromTheTable_IsntOffered_WhenNoCellCanBeSent()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 255);
        _setup.TurnOnWriting();

        Assert.Equal((Differs, 1, 1, false), (Timing.State, Timing.CellsDiffering, Timing.CellsPastLimits, Timing.CanStartFromTable));
        Assert.Contains("It can't be sent to the car", Timing.Text);
        Assert.DoesNotContain("from this table", Timing.Text);
        var error = Assert.Throws<InvalidOperationException>(() => StartFromTable(PatchedRom.Timing, 1));
        Assert.Contains("None of the cells", error.Message);
    }

    // The README says so: only the agent's own changes are refused while writing is on.
    [Fact]
    public async Task AnAgentsEarlierChange_IsSent_WhenTheUserRedoesIt()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99, changedBy: "an agent");
        await _setup.UndoAsync();
        _setup.TurnOnWriting();
        Assert.Equal(InStep, Timing.State);

        await _setup.RomSession.RunAsync(new RomCommand("rom.redo"));
        _setup.SendAll();

        AssertOneWrite(PatchedRom.TimingRamAt, 99, 41, 42, 43);
    }

    [Fact]
    public async Task AfterStartingFromTheCar_ChangesAreSent()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _car.Put(PatchedRom.TimingRamAt, 50);
        _setup.ReadAll();
        _setup.TurnOnWriting();

        await new StartFromCar(_tuner, _setup.RomSession).RunAsync(_setup.Command("live.startFrom", PatchedRom.Timing, "car"));
        _setup.SendAll();
        Assert.Empty(_car.Writes);

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.SendAll();
        AssertOneWrite(PatchedRom.TimingRamAt, 99, 41, 42, 43);
    }

    [Fact]
    public async Task AChangeAllowedJustBeforeWritingCameOn_IsntSent()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));

        await _setup.RomSession.EditOpenRomAsync(1, "an agent", TimeSpan.FromSeconds(5), open =>
        {
            open.Rom.Apply([new ByteEdit(PatchedRom.TimingAt, [40], [99])], "a test");
            _setup.ReadAll(); // writing comes on before the change is seen
            return new RomEdit<bool>(true);
        });
        _car.Writes.Clear();
        _setup.SendAll();

        Assert.Equal(("on", Differs), (_tuner.State.Writing, Timing.State));
        Assert.Empty(_car.Writes);
    }

    [Fact]
    public async Task ValuesPastTheLimits_ArentSent_ButTheOthersAre()
    {
        await _setup.OpenAndWriteAsync();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 255);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 1, 99);
        _setup.SendAll();

        AssertOneWrite(PatchedRom.TimingRamAt, 40, 99, 42, 43);
        Assert.Equal((NotChecked, 1), (Timing.State, Timing.WaitingCells));
        Assert.Contains("past the table's limits", Timing.Text);
        Assert.False(_tuner.HasWork);

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 120); // exactly the limit
        _setup.SendAll();
        Assert.Equal(120, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task BytesThatArentANumber_ArentSent()
    {
        await _setup.OpenAndWriteAsync();

        await _setup.ChangeRomAsync(PatchedRom.BoostAt, 0x7F);
        await _setup.ChangeRomAsync(PatchedRom.BoostAt + 1, 0xC0); // a float that's "not a number"
        _setup.SendAll();

        Assert.Empty(_car.Writes);
        Assert.Equal(1, _setup.Table(PatchedRom.Boost).WaitingCells);
    }

    [Fact]
    public async Task AValuePastTheLimits_ThatTheCarHasToo_IsInStep()
    {
        byte[] rom = PatchedRom.Make();
        rom[PatchedRom.TimingAt] = 255;
        _car.Flash(rom);
        await _setup.OpenAsync(rom);
        _setup.ReadAll();
        _setup.TurnOnWriting();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 1, 99);
        _setup.SendAll();

        AssertOneWrite(PatchedRom.TimingRamAt, 255, 99, 42, 43);
        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task ATableWithTwoNames_IsSentOnce_WithinTheLimitsOfBoth()
    {
        using var setup = new LiveSetup(fuelTwice: true);
        await setup.OpenAndWriteAsync();

        await setup.ChangeRomAsync(PatchedRom.FuelAt + 1, 1);
        setup.SendAll();
        Assert.Single(setup.Car.Writes);
        Assert.Equal(InStep, setup.Table(PatchedRom.Fuel).State);
        Assert.Equal(InStep, setup.Table(PatchedRom.FuelToo).State);

        await setup.ChangeRomAsync(PatchedRom.FuelAt, 0x44); // about 17.4: past the limit of the second only
        setup.SendAll();
        Assert.Single(setup.Car.Writes);
        Assert.Equal(1, setup.Table(PatchedRom.Fuel).WaitingCells);
    }

    [Fact]
    public async Task AxesThatDiffer_LeaveTheTableReadOnly()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _car.Put(PatchedRom.AxisAt, 99);
        _setup.ReadAll();
        _setup.TurnOnWriting();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.SendAll();

        Assert.Empty(_car.Writes);
        Assert.Equal((Differs, false), (Timing.State, Timing.CanStartFromTable));
        Assert.Contains("its axes in the car aren't the ones in this ROM", Timing.Text);
        Assert.Throws<InvalidOperationException>(() => StartFromTable(PatchedRom.Timing, 99));
    }

    [Fact]
    public async Task OneBadReadOfAnAxis_IsntBelieved()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        _setup.Turn(); // the session number
        _setup.Turn(); // timing's cells
        _car.Writes.Clear();
        _car.Spoilers.Enqueue(answer =>
        {
            answer[^1] ^= 1;
            return answer;
        });
        _setup.Turn();
        Assert.Contains(PatchedRom.AxisAt, _car.Requests[^1]);
        _setup.ReadAll();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.SendAll();

        AssertOneWrite(PatchedRom.TimingRamAt, 99, 41, 42, 43);
    }

    [Fact]
    public async Task AxesThatCantBeRead_LeaveTheTableReadOnly()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        _car.DoesntAnswer = addresses => addresses.Contains(PatchedRom.AxisAt);
        _setup.TurnOnWriting();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.SendAll();

        Assert.Empty(_car.Writes);
        Assert.Equal(Differs, Timing.State);
        Assert.Contains("its axes couldn't be read from the car", Timing.Text);
    }

    [Fact]
    public async Task AChangeBeforeTheAxesAreCompared_WaitsForThem_EvenWhileALogFileIsWritten()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
        _tuner.SayIfLogFileIsOpen(true);
        _tuner.ShowTable(PatchedRom.Timing);
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        _setup.Turn(); // the session number
        _setup.Turn(); // the table's cells
        Assert.Equal(InStep, Timing.State);
        _tuner.ShowTable(null);
        Assert.False(_tuner.HasWork); // the table isn't on screen any more, so its axes can wait
        _car.Writes.Clear();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.Clock.Advance(TimeSpan.FromSeconds(1));
        _setup.Turn();
        Assert.Contains(PatchedRom.AxisAt, _car.Requests[^1]);
        Assert.Empty(_car.Writes);

        _setup.ReadAll();
        AssertOneWrite(PatchedRom.TimingRamAt, 99, 41, 42, 43);
    }

    [Fact]
    public async Task WhileOn_AnAgentCantChangeALiveTable_AndNobodyItsAxes()
    {
        await _setup.OpenAndWriteAsync();

        await Assert.ThrowsAsync<RomEditRefusedException>(() => _setup.ChangeRomAsync(PatchedRom.TimingAt, 99, changedBy: "an agent"));
        await Assert.ThrowsAsync<RomEditRefusedException>(() => _setup.ChangeRomAsync(PatchedRom.AxisAt, 99, changedBy: "an agent"));
        await Assert.ThrowsAsync<RomEditRefusedException>(() => _setup.ChangeRomAsync(PatchedRom.AxisAt, 99));
        _setup.SendAll();
        Assert.Empty(_car.Writes);

        _tuner.TurnOffWriting("");
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99, changedBy: "an agent");
        await _setup.ChangeRomAsync(PatchedRom.AxisAt, 99);
    }

    [Fact]
    public void ABlockOutsideItsTable_IsNeverSent()
    {
        var table = new MemoryRange(PatchedRom.TimingRamAt, 16);
        var largeTable = new MemoryRange(PatchedRom.TimingRamAt, 80);

        Assert.Throws<InvalidOperationException>(() => new BlockToSend(PatchedRom.TimingRamAt - 4, new byte[8], table).Send(_car));
        Assert.Throws<InvalidOperationException>(() => new BlockToSend(PatchedRom.TimingRamAt + 12, new byte[8], table).Send(_car));
        Assert.Throws<InvalidOperationException>(() => new BlockToSend(PatchedRom.TimingRamAt + 1, new byte[4], table).Send(_car));
        Assert.Throws<InvalidOperationException>(() => new BlockToSend(PatchedRom.TimingRamAt, new byte[3], table).Send(_car));
        Assert.Throws<InvalidOperationException>(() => new BlockToSend(PatchedRom.TimingRamAt, new byte[36], largeTable).Send(_car));
        Assert.Empty(_car.Writes);
    }
}
