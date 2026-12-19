using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// Turning writing on, and everything that turns it off again: nothing is sent after that.
/// </summary>
public sealed class WritingOnAndOffTests : IDisposable
{
    private const string InStep = LiveTableStates.InStep;
    private const string Differs = LiveTableStates.Differs;
    private const string NotChecked = LiveTableStates.NotChecked;
    private const uint SessionNumberAt = PatchedRom.RamAt + PatchMarker.SessionNumberAt;

    private readonly LiveSetup _setup = new();
    private readonly LiveTuner _tuner;
    private readonly FakeCar _car;

    public WritingOnAndOffTests()
    {
        _tuner = _setup.Tuner;
        _car = _setup.Car;
    }

    public void Dispose() => _setup.Dispose();

    private LiveTableInfo Timing => _setup.Table(PatchedRom.Timing);

    private void RestartTheCar() => _car.Flash(PatchedRom.Make());

    private async Task OpenAndSeeThePatchAsync()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
    }

    private async Task OpenWriteAndChangeAsync()
    {
        await _setup.OpenAndWriteAsync();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
    }

    [Fact]
    public async Task TurningOn_WritesOnlyASessionNumber_AndThenReadsTheTablesAgain_AndTheirAxes()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        Assert.Equal("off", _tuner.State.Writing); // the car's patch hasn't been seen yet
        _setup.ReadAll();
        Assert.Equal("ask", _tuner.State.Writing);

        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        Assert.Equal("turningOn", _tuner.State.Writing);
        Assert.NotEqual("", _tuner.State.WritingText);
        _setup.Turn();

        Assert.Equal(("on", ""), (_tuner.State.Writing, _tuner.State.WritingText));
        Assert.False(string.IsNullOrEmpty(_tuner.State.RomId));
        var write = Assert.Single(_car.Writes);
        Assert.Equal(SessionNumberAt, write.Address);
        Assert.Equal(4, write.Bytes.Length);
        Assert.NotEqual(new byte[4], write.Bytes);
        Assert.All(_tuner.State.Tables, table => Assert.Equal(NotChecked, table.State));

        int requests = _car.Requests.Count;
        _setup.ReadAll();
        Assert.Contains(_car.Requests.Skip(requests), request => request.Contains(PatchedRom.AxisAt));
        Assert.Equal(InStep, Timing.State);
        Assert.Single(_car.Writes);
    }

    [Fact]
    public async Task AnotherCarWithTheSamePatch_PluggedInBeforeTurningOn_IsReadBeforeAnythingIsSent()
    {
        await OpenAndSeeThePatchAsync();
        Assert.Equal(InStep, Timing.State); // the first car's
        byte[] otherRom = PatchedRom.Make();
        otherRom[PatchedRom.TimingAt + 2] = 77;
        _car.Flash(otherRom); // the second car, which the marker can't tell from the first
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        _setup.Turn();
        _car.Writes.Clear();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.SendAll();

        Assert.Empty(_car.Writes);
        Assert.Equal(("on", Differs, 2), (_tuner.State.Writing, Timing.State, Timing.CellsDiffering));
    }

    [Fact]
    public async Task TurningOn_IsRefused_ForOldNumbers_OrBeforeThePatchIsSeen()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        LiveCommand good = _setup.Command("live.allowWriting");
        Assert.Throws<InvalidOperationException>(() => _tuner.TurnOnWriting(good));

        _setup.ReadAll();
        Assert.Throws<InvalidOperationException>(() => _tuner.TurnOnWriting(good with { RomNumber = 0 }));
        Assert.Throws<InvalidOperationException>(() => _tuner.TurnOnWriting(good with { PatchNumber = 99 }));
        Assert.False(_tuner.HasWork);
    }

    [Fact]
    public async Task WhenTheNumbersAnswerIsLost_ItsTriedAgain()
    {
        await OpenAndSeeThePatchAsync();
        _car.WriteFaults.Enqueue(WriteFault.AnswerLost);

        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        _setup.ReadAll();

        Assert.Equal("on", _tuner.State.Writing);
        Assert.InRange(_car.Writes.Count, 1, 2);
    }

    [Fact]
    public async Task ACarThatNeverTakesTheNumber_LeavesWritingOff()
    {
        await OpenAndSeeThePatchAsync();
        _car.WriteFaults.Enqueue(WriteFault.Refused);
        _car.WriteFaults.Enqueue(WriteFault.NeverThere);
        _car.WriteFaults.Enqueue(WriteFault.Refused);

        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        _setup.ReadAll();

        Assert.Equal("ask", _tuner.State.Writing);
        Assert.Contains("couldn't be turned on", _tuner.State.WritingText);
        Assert.Equal(3, _car.Writes.Count);
    }

    [Fact]
    public async Task TurnedOffBeforeTheNumberWasSent_NothingIsSent()
    {
        await OpenAndSeeThePatchAsync();
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        _car.WhileAsked = () => _tuner.TurnOffWriting("");

        _setup.Turn();

        Assert.Equal("ask", _tuner.State.Writing);
        Assert.Empty(_car.Writes);
    }

    [Fact]
    public async Task ANumberLeftFromBefore_IsStillThisPatch()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _car.Put(SessionNumberAt, 1, 2, 3, 4); // RomTrace was started again while the car ran

        _setup.ReadAll();
        Assert.Equal(InStep, Timing.State);

        _setup.TurnOnWriting();
        Assert.Equal("on", _tuner.State.Writing);
    }

    [Fact]
    public async Task TheMarkerIsChecked_EveryTenSeconds_OrEveryThirtyWhileALogFileIsWritten()
    {
        await _setup.OpenAndWriteAsync();
        _setup.Clock.Advance(TimeSpan.FromSeconds(9));
        Assert.False(_tuner.HasWork);

        _setup.Clock.Advance(TimeSpan.FromSeconds(1));
        _tuner.SayIfLogFileIsOpen(true);
        Assert.False(_tuner.HasWork);
        _tuner.SayIfLogFileIsOpen(false);
        _setup.Turn();
        Assert.Equal(16, _car.Requests[^1].Length);
        Assert.False(_tuner.HasWork);

        _tuner.SayIfLogFileIsOpen(true);
        _setup.Clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(_tuner.HasWork);
        _setup.Clock.Advance(TimeSpan.FromSeconds(1));
        _setup.Turn();
        Assert.Equal(16, _car.Requests[^1].Length);
        Assert.False(_tuner.HasWork);
    }

    [Fact]
    public async Task ARestartWhileALogFileIsWritten_IsNoticed()
    {
        await _setup.OpenAndWriteAsync();
        _tuner.ShowTable(PatchedRom.Timing);
        _tuner.SayIfLogFileIsOpen(true);
        RestartTheCar();

        _setup.Clock.Advance(TimeSpan.FromSeconds(30));
        _setup.ReadAll();

        Assert.Equal("ask", _tuner.State.Writing);
        Assert.Contains("restarted", _tuner.State.WritingText);
        Assert.Equal(NotChecked, _setup.Table(PatchedRom.Fuel).State); // only the one on screen is read again now
    }

    [Fact]
    public async Task ARestartFoundByACheck_TurnsWritingOff_AndReadsEverythingAgain()
    {
        await OpenWriteAndChangeAsync();
        _setup.SendAll();
        RestartTheCar();
        _setup.Clock.Advance(TimeSpan.FromSeconds(10));

        _setup.Turn();
        Assert.Equal("on", _tuner.State.Writing); // it may have been a bad answer
        Assert.All(_tuner.State.Tables, table => Assert.Equal(NotChecked, table.State));
        _setup.ReadAll();

        Assert.Equal(("ask", ""), (_tuner.State.Writing, _tuner.State.Problem));
        Assert.Contains("restarted", _tuner.State.WritingText);
        Assert.Equal((Differs, 1), (Timing.State, Timing.CellsDiffering));
        Assert.Single(_car.Writes);
    }

    [Fact]
    public async Task AfterARestart_AWaitingChangeIsntSent()
    {
        await OpenWriteAndChangeAsync();
        RestartTheCar();

        _setup.SendAll();

        Assert.Empty(_car.Writes);
        Assert.Equal(("ask", Differs), (_tuner.State.Writing, Timing.State));
    }

    [Fact]
    public async Task ARestartDuringAWrite_IsFoundBeforeTheNext()
    {
        await OpenWriteAndChangeAsync();
        _car.WhileWritten = RestartTheCar;
        _setup.SendAll();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 1, 98);

        _setup.SendAll();

        Assert.Single(_car.Writes);
        Assert.Equal(("ask", Differs), (_tuner.State.Writing, Timing.State));
    }

    [Fact]
    public async Task OneBadMarker_LeavesWritingOn_ButNothingIsSentOnIt()
    {
        await OpenWriteAndChangeAsync();
        _car.Spoilers.Enqueue(answer =>
        {
            answer[0] ^= 0xFF;
            return answer;
        });

        _setup.SendAll();

        Assert.Equal("on", _tuner.State.Writing);
        Assert.Empty(_car.Writes);
        Assert.Equal(Differs, Timing.State); // what the car has had to be forgotten, so the user chooses
        Assert.Equal(InStep, _setup.Table(PatchedRom.Fuel).State);
    }

    [Fact]
    public async Task AnotherPatch_TurnsWritingOff()
    {
        await OpenWriteAndChangeAsync();
        _car.Put(PatchedRom.RamAt, 1, 2, 3, 4);

        _setup.SendAll();

        Assert.Equal("off", _tuner.State.Writing);
        Assert.NotEqual("", _tuner.State.WritingText);
        Assert.Empty(_car.Writes);
    }

    [Fact]
    public async Task ARestartWhileWritingIsOff_IsNoticedToo()
    {
        await OpenWriteAndChangeAsync();
        _setup.SendAll();
        _tuner.TurnOffWriting("");
        RestartTheCar(); // so it has what was flashed, and not the 99

        _tuner.ReadAgain(_setup.Command("live.readAgain", PatchedRom.Boost));
        _setup.ReadAll();

        Assert.Equal(Differs, Timing.State);
    }

    [Fact]
    public async Task TurnedOff_WaitingChangesJustDiffer()
    {
        await OpenWriteAndChangeAsync();

        _tuner.TurnOffWriting("Because.");
        _setup.SendAll();

        Assert.Equal(("ask", "Because."), (_tuner.State.Writing, _tuner.State.WritingText));
        Assert.Equal((Differs, 0), (Timing.State, Timing.WaitingCells));
        Assert.Empty(_car.Writes);
    }

    [Fact]
    public async Task TurnedOffWhileTheMarkerIsRead_NothingIsSent()
    {
        await OpenWriteAndChangeAsync();
        _car.WhileAsked = () => _tuner.TurnOffWriting("");

        _setup.SendAll();

        Assert.Empty(_car.Writes);
    }

    [Fact]
    public async Task TurnedOffWhileABlockIsWritten_ItsAnswerIsStillUsed()
    {
        await OpenWriteAndChangeAsync();
        _car.WhileWritten = () => _tuner.TurnOffWriting("");
        _setup.Clock.Advance(TimeSpan.FromSeconds(1));

        _setup.Turn();

        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task AnotherTableReadAgainWhileABlockIsWritten_TheBlockEndsUpInStep()
    {
        await OpenWriteAndChangeAsync();
        _car.WhileWritten = () => _tuner.ReadAgain(_setup.Command("live.readAgain", PatchedRom.Boost));

        _setup.SendAll();

        Assert.Equal(InStep, Timing.State);
        Assert.Single(_car.Writes);
    }

    [Fact]
    public async Task AnotherRomOpenedDuringATurn_NothingIsSent_AndWritingIsOff()
    {
        await OpenWriteAndChangeAsync();
        _car.WhileAsked = () =>
        {
            _car.WhileAsked = null;
            _setup.OpenAsync(PatchedRom.Make()).Wait();
        };

        _setup.SendAll();

        Assert.Equal(2, _tuner.State.RomNumber);
        Assert.Equal("ask", _tuner.State.Writing);
        Assert.Contains("ROM", _tuner.State.WritingText);
        Assert.Empty(_car.Writes);
    }

    [Fact]
    public async Task AnotherRomOpenedWhileOff_ForgetsWhyItWasTurnedOff()
    {
        await _setup.OpenAndWriteAsync();
        _tuner.TurnOffWriting("Because.");

        await _setup.OpenAsync(PatchedRom.Make());

        Assert.Equal("", _tuner.State.WritingText);
    }

    [Fact]
    public async Task Disconnecting_TurnsWritingOff()
    {
        await OpenWriteAndChangeAsync();

        _tuner.Disconnected();
        Assert.Equal("off", _tuner.State.Writing);
        Assert.Contains("connection", _tuner.State.WritingText);
        _setup.SendAll(); // connected again

        Assert.Equal(Differs, Timing.State);
        Assert.Empty(_car.Writes);
    }
}
