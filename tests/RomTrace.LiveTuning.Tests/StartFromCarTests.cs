using RomTrace.RomEditor;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// Copying the car's values of a table into the open ROM.
/// </summary>
public sealed class StartFromCarTests : IDisposable
{
    private readonly LiveSetup _setup = new();
    private readonly StartFromCar _startFromCar;

    public StartFromCarTests()
    {
        _startFromCar = new StartFromCar(_setup.Tuner, _setup.RomSession);
    }

    public void Dispose() => _setup.Dispose();

    private LiveCommand FromCar(string table) => _setup.Command("live.startFrom", table, from: "car");

    private byte[] TimingInRom() => _setup.Rom.ReadBytes(PatchedRom.TimingAt, 15);

    private async Task OpenWithOtherTimingInTheCarAsync()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.Car.Put(PatchedRom.TimingRamAt, 1, 255); // 255 is 117.5 degrees, and the most allowed is 50
        _setup.ReadAll();
    }

    private async Task<string> StatusAfterCopyingAsync(string table)
    {
        string status = "";
        _setup.RomSession.Send += message =>
        {
            if (message is RomStateMessage state)
            {
                status = state.Status;
            }
        };
        await _startFromCar.RunAsync(FromCar(table));
        return status;
    }

    private async Task AssertRefusedAsync(LiveCommand command, string why)
    {
        byte[] before = TimingInRom();
        int stepsBefore = _setup.Rom.UndoSteps;

        Exception? refused = await Record.ExceptionAsync(() => _startFromCar.RunAsync(command));

        Assert.True(refused is InvalidOperationException or RomEditRefusedException, $"It gave {refused}.");
        Assert.Contains(why, refused.Message);
        Assert.Equal(before, TimingInRom());
        Assert.Equal(stepsBefore, _setup.Rom.UndoSteps);
    }

    [Fact]
    public async Task TheCarsBytesGoInAsTheyAre_AsOneUndoStep()
    {
        await OpenWithOtherTimingInTheCarAsync();
        byte[] before = TimingInRom();

        await _startFromCar.RunAsync(FromCar(PatchedRom.Timing));

        Assert.Equal([1, 255, .. before[2..]], TimingInRom());
        Assert.Equal(1, _setup.Rom.UndoSteps);
        Assert.Equal(LiveTableStates.InStep, _setup.Table(PatchedRom.Timing).State);

        await _setup.RomSession.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal(before, TimingInRom());
        Assert.Equal(LiveTableStates.Differs, _setup.Table(PatchedRom.Timing).State);
    }

    [Fact]
    public async Task WiderCells_GoInWhole()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.Car.Put(PatchedRom.FuelRamAt + 79, 9); // the last cell's second byte
        _setup.ReadAll();

        await _startFromCar.RunAsync(FromCar(PatchedRom.Fuel));

        byte[] expected = PatchedRom.Make()[PatchedRom.FuelAt..(PatchedRom.FuelAt + 80)];
        expected[79] = 9;
        Assert.Equal(expected, _setup.Rom.ReadBytes(PatchedRom.FuelAt, 80));
    }

    [Theory]
    [InlineData(new byte[] { 1 }, "(1 cell changed).")]
    [InlineData(new byte[] { 1, 255 }, "(2 cells changed). 1 of them is past the table's limits.")]
    [InlineData(new byte[] { 255, 1, 255 }, "(3 cells changed). 2 of them are past the table's limits.")]
    public async Task TheStatusSaysHowManyCopiedCellsArePastTheLimits(byte[] inCar, string end)
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.Car.Put(PatchedRom.TimingRamAt, inCar);
        _setup.ReadAll();

        Assert.Equal($"Copied the car's values into \"{PatchedRom.Timing}\" {end}", await StatusAfterCopyingAsync(PatchedRom.Timing));
    }

    [Fact]
    public async Task AWiderCellPastTheLimits_IsCounted()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.Car.Put(PatchedRom.FuelRamAt + 78, 255, 255); // the last cell: 65.535, and the most allowed is 20
        _setup.ReadAll();

        Assert.EndsWith("(1 cell changed). It's past the table's limits.", await StatusAfterCopyingAsync(PatchedRom.Fuel));
    }

    [Fact]
    public async Task OldNumbers_AreRefused()
    {
        await OpenWithOtherTimingInTheCarAsync();
        LiveCommand old = FromCar(PatchedRom.Timing);
        await AssertRefusedAsync(old with { PatchNumber = 99 }, "another ROM or patch");
        await AssertRefusedAsync(old with { PatchNumber = null }, "another ROM or patch");
        await AssertRefusedAsync(old with { RomNumber = null }, "doesn't say which ROM");

        await _setup.OpenAsync(PatchedRom.Make());
        _setup.ReadAll();

        await AssertRefusedAsync(old, "isn't open in RomTrace any more");
    }

    [Fact]
    public async Task ATableNotReadAndChecked_IsRefused()
    {
        await OpenWithOtherTimingInTheCarAsync();
        _setup.Tuner.Disconnected();
        await AssertRefusedAsync(FromCar(PatchedRom.Timing), "hasn't all been read");

        _setup.Turn(); // all of it read once, but the difference isn't sure yet
        await AssertRefusedAsync(FromCar(PatchedRom.Timing), "hasn't all been read");
    }

    [Fact]
    public async Task WhatCantBeDone_IsRefusedPlainly()
    {
        await OpenWithOtherTimingInTheCarAsync();
        LiveCommand good = FromCar(PatchedRom.Timing);

        await AssertRefusedAsync(good with { From = "table" }, "can't write to the car yet");
        await AssertRefusedAsync(good with { From = null }, "doesn't say to start from the car");
        await AssertRefusedAsync(good with { Table = PatchedRom.Idle }, "doesn't cover");
        await AssertRefusedAsync(good with { Table = PatchedRom.Boost }, "is the same in the car already");
    }
}
