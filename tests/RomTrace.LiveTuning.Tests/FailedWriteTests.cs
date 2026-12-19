using RomTrace.RomEditor;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// What happens when the car doesn't take a write, or its answer is lost or wrong.
/// </summary>
public sealed class FailedWriteTests : IDisposable
{
    private const string InStep = LiveTableStates.InStep;
    private const string Differs = LiveTableStates.Differs;
    private const string NotChecked = LiveTableStates.NotChecked;

    private readonly LiveSetup _setup = new(putBackWait: TimeSpan.FromMilliseconds(50));
    private readonly FakeCar _car;

    public FailedWriteTests()
    {
        _car = _setup.Car;
    }

    public void Dispose() => _setup.Dispose();

    private LiveTableInfo Timing => _setup.Table(PatchedRom.Timing);

    private byte[] TimingInRom(int count) => _setup.Rom.ReadBytes(PatchedRom.TimingAt, count);

    private async Task ChangeAndSendAsync(params WriteFault[] faults)
    {
        await _setup.OpenAndWriteAsync();
        foreach (WriteFault fault in faults)
        {
            _car.WriteFaults.Enqueue(fault);
        }
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.SendAll();
    }

    // Returns once the ROM is busy, as while an Open window is showing, until `close` is set.
    private Task KeepTheRomBusy(ManualResetEventSlim close)
    {
        using var opened = new ManualResetEventSlim();
        Task busy = Task.Run(() => _setup.RomSession.EditOpenRomAsync(1, null, TimeSpan.FromSeconds(5), _ =>
        {
            opened.Set();
            Assert.True(close.Wait(TimeSpan.FromSeconds(20)));
            return new RomEdit<bool>(true);
        }));
        Assert.True(opened.Wait(TimeSpan.FromSeconds(20)));
        return busy;
    }

    // A good change of the second cell, then 99 in the first, which the car refuses twice.
    private async Task HaveAValueRefusedTwiceAsync()
    {
        await _setup.OpenAndWriteAsync();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 1, 98);
        _setup.SendAll();
        _car.WriteFaults.Enqueue(WriteFault.Refused);
        _car.WriteFaults.Enqueue(WriteFault.Refused);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.SendAll();
        await LiveSetup.WaitUntilAsync(() => Timing.State == InStep);

        await _setup.UndoAsync(); // undoes putting it back
        _setup.SendAll();
    }

    [Fact]
    public async Task AValueRefusedTwice_StaysInTheTable_SoUndoGoesOnToEarlierSteps()
    {
        await HaveAValueRefusedTwiceAsync();

        Assert.Equal((Differs, 1, 0, false), (Timing.State, Timing.CellsDiffering, Timing.WaitingCells, Timing.CanStartFromTable));
        Assert.Contains("The car doesn't take the value of 1 changed cell", Timing.Text);
        _setup.SendAll();
        await Task.Delay(200); // longer than putting it back would take
        Assert.Equal(3, _car.Writes.Count); // the good one, and the refused one twice
        Assert.Equal([99, 98], TimingInRom(2));
        Assert.Equal(2, _setup.Rom.UndoSteps);

        await _setup.UndoAsync();
        Assert.Equal((InStep, 1), (Timing.State, _setup.Rom.UndoSteps));
        await _setup.UndoAsync();
        _setup.SendAll();
        Assert.Equal([40, 41], TimingInRom(2));
        Assert.Equal([40, 41], _car.Get(PatchedRom.TimingRamAt, 2));
    }

    [Fact]
    public async Task NextToAValueRefusedTwice_OtherChangesAreStillSent()
    {
        await HaveAValueRefusedTwiceAsync();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 2, 97);
        Assert.Equal((NotChecked, 1), (Timing.State, Timing.WaitingCells));
        _setup.SendAll();

        Assert.Equal([40, 98, 97, 43], _car.Writes[^1].Bytes);
        Assert.Equal((Differs, 1), (Timing.State, Timing.CellsDiffering));

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 96); // another value for the cell itself
        _setup.SendAll();
        Assert.Equal(96, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task AValueRefusedTwice_CanBeSentAgain_OnceWritingWasTurnedOff()
    {
        await HaveAValueRefusedTwiceAsync();

        _setup.Tuner.TurnOffWriting("");
        Assert.DoesNotContain("doesn't take", Timing.Text);
        _setup.TurnOnWriting();
        Assert.True(Timing.CanStartFromTable);
        _setup.Tuner.StartFromTable(_setup.Command("live.startFrom", PatchedRom.Timing, "table") with { Cells = 1 });
        _setup.SendAll();

        Assert.Equal(99, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
    }

    [Fact]
    public async Task PutBackAfterTheCarIsGone_SaysItsWhatTheCarHadThen()
    {
        await _setup.OpenAndWriteAsync();
        _car.WriteFaults.Enqueue(WriteFault.Refused);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        using var close = new ManualResetEventSlim();
        Task busy = KeepTheRomBusy(close);
        _setup.SendAll();

        _setup.Tuner.Disconnected();
        Assert.Equal(99, TimingInRom(1)[0]);
        close.Set();
        await busy;
        await LiveSetup.WaitUntilAsync(() => _setup.Status.Contains("The car didn't take 1 cell"));

        Assert.Equal(40, TimingInRom(1)[0]);
        Assert.EndsWith("put back to what the car had when it refused it.", _setup.Status);
    }

    [Fact]
    public async Task ARefusedValue_IsPutBackOnce_AsOneStep_AndNotSentAgain()
    {
        await _setup.OpenAndWriteAsync();
        _car.WriteFaults.Enqueue(WriteFault.Refused);
        await _setup.RomSession.EditOpenRomAsync(1, null, TimeSpan.FromSeconds(5), open =>
        {
            open.Rom.Apply([new ByteEdit(PatchedRom.TimingAt, [40, 41], [99, 98])], "a test");
            return new RomEdit<bool>(true);
        });

        _setup.SendAll();
        await LiveSetup.WaitUntilAsync(() => Timing.State == InStep);

        Assert.Equal([40, 41], TimingInRom(2));
        Assert.Equal(2, _setup.Rom.UndoSteps); // the change, and putting it back
        Assert.Contains("The car didn't take 2 cells", _setup.Status);
        _setup.SendAll();
        Assert.Single(_car.Writes);
    }

    [Fact]
    public async Task ARefusedValueSetAgain_IsSentAgain()
    {
        await ChangeAndSendAsync(WriteFault.Refused);
        await LiveSetup.WaitUntilAsync(() => Timing.State == InStep);

        await _setup.UndoAsync(); // undoes putting it back, so the value is there again
        _setup.SendAll();

        Assert.Equal(2, _car.Writes.Count);
        Assert.Equal(99, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task WhileTheRomIsBusy_ARefusedValueStays_IsSaid_AndIsPutBackAfter()
    {
        await _setup.OpenAndWriteAsync();
        _car.WriteFaults.Enqueue(WriteFault.Refused);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        using var close = new ManualResetEventSlim();
        Task busy = KeepTheRomBusy(close);

        _setup.SendAll(); // it doesn't wait for the ROM
        Assert.Equal((NotChecked, 1), (Timing.State, Timing.WaitingCells));
        Assert.StartsWith("The car didn't take 1 changed cell", Timing.Text);
        await Task.Delay(200); // longer than putting it back waits, so that has given up
        Assert.StartsWith("The car didn't take 1 changed cell", Timing.Text);
        _setup.SendAll();
        Assert.Single(_car.Writes);

        close.Set();
        await busy;
        await LiveSetup.WaitUntilAsync(() => Timing.State == InStep);
        Assert.Equal(40, TimingInRom(1)[0]);
    }

    [Fact]
    public async Task ACellChangedSinceItWasRefused_IsLeftAlone_AndSent()
    {
        await _setup.OpenAndWriteAsync();
        _car.WriteFaults.Enqueue(WriteFault.Refused);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _car.WhileWritten = () =>
        {
            _car.WhileWritten = null;
            _setup.ChangeRomAsync(PatchedRom.TimingAt, 97).Wait();
        };

        _setup.SendAll();
        _setup.SendAll();

        Assert.Equal(97, TimingInRom(1)[0]);
        Assert.Equal(97, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
        Assert.Equal(InStep, Timing.State);
    }

    [Theory]
    [InlineData(nameof(WriteFault.AnswerLost))]
    [InlineData(nameof(WriteFault.AnswerWrong))]
    public async Task AWriteThatDidArrive_IsFoundByReading_AndNotSentAgain(string fault)
    {
        await ChangeAndSendAsync(Enum.Parse<WriteFault>(fault));

        Assert.Equal(InStep, Timing.State);
        Assert.Single(_car.Writes);
        Assert.Equal(99, TimingInRom(1)[0]);
    }

    [Fact]
    public async Task AWriteThatNeverArrived_IsSentOnceMore()
    {
        await ChangeAndSendAsync(WriteFault.NeverThere);

        Assert.Equal(2, _car.Writes.Count);
        Assert.Equal(InStep, Timing.State);
        Assert.Equal(99, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
    }

    [Fact]
    public async Task AWriteThatNeverArrivesTwice_CountsAsRefused()
    {
        await ChangeAndSendAsync(WriteFault.NeverThere, WriteFault.NeverThere);
        await LiveSetup.WaitUntilAsync(() => Timing.State == InStep);

        Assert.Equal(2, _car.Writes.Count);
        Assert.Equal(40, TimingInRom(1)[0]);
    }

    [Fact]
    public async Task SomethingElseInTheCar_IsAskedAbout_AndTheRomIsntChanged()
    {
        await ChangeAndSendAsync(WriteFault.StoredWrong);

        Assert.Equal((Differs, true), (Timing.State, Timing.CanStartFromTable));
        Assert.Equal(99, TimingInRom(1)[0]);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 98);
        _setup.SendAll();
        Assert.Single(_car.Writes);
    }

    [Fact]
    public async Task ABadReadAfterALostAnswer_ChangesNothing()
    {
        await _setup.OpenAndWriteAsync();
        _car.WriteFaults.Enqueue(WriteFault.AnswerLost);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.Clock.Advance(TimeSpan.FromSeconds(1));
        _setup.Turn();
        _car.Spoilers.Enqueue(answer =>
        {
            answer[16] = 40; // as if the car still had the old value
            return answer;
        });

        _setup.Turn();
        Assert.Equal(NotChecked, Timing.State);
        Assert.StartsWith("Waiting for the car", Timing.Text);
        _setup.ReadAll();

        Assert.Equal(InStep, Timing.State);
        Assert.Equal(99, TimingInRom(1)[0]);
        Assert.Single(_car.Writes);
    }

    [Fact]
    public async Task WhenTheCarStopsAnsweringAfterAWrite_NothingMoreIsSent_AndTheRomIsntChanged()
    {
        await _setup.OpenAndWriteAsync();
        _car.WriteFaults.Enqueue(WriteFault.AnswerLost);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.Clock.Advance(TimeSpan.FromSeconds(1));
        _setup.Turn();
        _car.DoesntAnswer = _ => true;

        for (int i = 0; i < 5; i++)
        {
            _setup.Turn(); // there's always something to ask, so that the connection is found to be lost
        }

        Assert.Single(_car.Writes);
        Assert.Equal(NotChecked, Timing.State);
        Assert.Equal(99, TimingInRom(1)[0]);
    }

    [Fact]
    public async Task ADoubtIsCleared_EvenWhileALogFileIsWritten()
    {
        await _setup.OpenAndWriteAsync();
        _setup.Tuner.SayIfLogFileIsOpen(true);
        _car.WriteFaults.Enqueue(WriteFault.AnswerLost);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);

        _setup.SendAll();

        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task ReadAgain_WithAChangeWaiting_AsksTheUser()
    {
        await _setup.OpenAndWriteAsync();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.Tuner.ReadAgain(_setup.Command("live.readAgain", PatchedRom.Timing));

        _setup.SendAll();

        Assert.Equal((Differs, true), (Timing.State, Timing.CanStartFromTable));
        Assert.Empty(_car.Writes);
    }
}
