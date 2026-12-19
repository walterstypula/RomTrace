using System.Buffers.Binary;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// The odd cases of writing: turning it on while other things happen, undo while a block is on
/// its way, one change spread over several tables, and saving the ROM while writing is on.
/// </summary>
public sealed class WritingEdgeTests : IDisposable
{
    private const string InStep = LiveTableStates.InStep;
    private const string Differs = LiveTableStates.Differs;
    private const string NotChecked = LiveTableStates.NotChecked;
    private const uint SessionNumberAt = PatchedRom.RamAt + PatchMarker.SessionNumberAt;
    private const int IdleAt = 0x3320;

    private readonly LiveSetup _setup = new();
    private readonly LiveTuner _tuner;
    private readonly FakeCar _car;

    public WritingEdgeTests()
    {
        _tuner = _setup.Tuner;
        _car = _setup.Car;
    }

    public void Dispose() => _setup.Dispose();

    private LiveTableInfo Timing => _setup.Table(PatchedRom.Timing);

    private IEnumerable<(uint Address, byte[] Bytes)> TableWrites => _car.Writes.Where(write => write.Address != SessionNumberAt);

    // One edit of the ROM, from an address, as one step.
    private Task ApplyAsync(int address, Func<byte[], byte[]> change, string? changedBy = null) =>
        _setup.RomSession.EditOpenRomAsync(_setup.RomSession.OpenRomNumber, changedBy, TimeSpan.FromSeconds(10), open =>
        {
            byte[] before = open.Rom.ReadBytes(address, 0x400);
            byte[] after = change((byte[])before.Clone());
            open.Rom.Apply([new ByteEdit(address, before, after)], "a test");
            return new RomEdit<bool>(true);
        });

    private async Task<byte[]> RomBytesAsync(int address, int count) =>
        await _setup.RomSession.EditOpenRomAsync(_setup.RomSession.OpenRomNumber, null, TimeSpan.FromSeconds(10),
            open => new RomEdit<byte[]>(open.Rom.ReadBytes(address, count)));

    private async Task OpenAndSeeThePatchAsync()
    {
        await _setup.OpenWithTheSameInTheCarAsync();
        _setup.ReadAll();
    }

    [Fact]
    public async Task AChangeMadeWhileWritingIsBeingTurnedOn_IsntSent_AndTheUserChoosesWhatToDo()
    {
        await OpenAndSeeThePatchAsync();
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        Assert.Equal("turningOn", _tuner.State.Writing);

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _setup.ReadAll();
        _setup.SendAll();

        Assert.Equal("on", _tuner.State.Writing);
        Assert.Empty(TableWrites);
        Assert.Equal((Differs, true), (Timing.State, Timing.CanStartFromTable));
    }

    [Fact]
    public async Task TurningOnTwice_WritesOneNumber()
    {
        await OpenAndSeeThePatchAsync();

        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        _setup.ReadAll();
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting")); // and once it's on

        Assert.Equal("on", _tuner.State.Writing);
        Assert.Single(_car.Writes);
        Assert.False(_tuner.HasWork);
    }

    [Fact]
    public async Task AnotherRomOpenedWhileTurningOn_NothingIsWritten_AndWritingStaysOff()
    {
        await OpenAndSeeThePatchAsync();
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));

        await _setup.OpenAsync(PatchedRom.Make());
        _setup.ReadAll();

        Assert.Equal("ask", _tuner.State.Writing);
        Assert.Empty(_car.Writes);
        Assert.Contains("ROM", _tuner.State.WritingText);
    }

    [Fact]
    public async Task DisconnectedWhileTurningOn_NothingIsWritten_AndWritingIsOff()
    {
        await OpenAndSeeThePatchAsync();
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));

        _tuner.Disconnected();
        _setup.ReadAll();

        Assert.Equal("ask", _tuner.State.Writing);
        Assert.Empty(_car.Writes);
    }

    [Fact]
    public async Task TurnedOffWhileTheNumberIsWritten_WritingStaysOff_AndCanBeTurnedOnAgain()
    {
        await OpenAndSeeThePatchAsync();
        _tuner.TurnOnWriting(_setup.Command("live.allowWriting"));
        _car.WhileWritten = () =>
        {
            _car.WhileWritten = null;
            _tuner.TurnOffWriting("");
        };

        _setup.ReadAll();
        Assert.Equal("ask", _tuner.State.Writing);

        _setup.TurnOnWriting();
        Assert.Equal("on", _tuner.State.Writing);
    }

    [Fact]
    public async Task UndoWhileTheFirstChangeIsOnItsWay_SendsTheOldValueAfterIt()
    {
        await _setup.OpenAndWriteAsync();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 90);
        _car.WhileWritten = () =>
        {
            _car.WhileWritten = null;
            _setup.UndoAsync().Wait();
        };

        _setup.SendAll();
        _setup.SendAll();

        Assert.Equal([90, 40], _car.Writes.Select(write => write.Bytes[0]));
        Assert.Equal(40, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task AChangeAndItsUndoWithinTheGatheringTime_SendNothing()
    {
        await _setup.OpenAndWriteAsync();

        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 90);
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 91);
        await _setup.UndoAsync();
        await _setup.UndoAsync();
        _setup.SendAll();

        Assert.Empty(_car.Writes);
        Assert.Equal(InStep, Timing.State);
    }

    [Fact]
    public async Task ARestartBetweenTheMarkerAndTheWrite_IsFoundBeforeTheNextWrite()
    {
        await _setup.OpenAndWriteAsync();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        _car.Spoilers.Enqueue(answer =>
        {
            _car.Flash(PatchedRom.Make()); // after the marker was read, before the write
            return answer;
        });
        _setup.SendAll();
        Assert.Single(_car.Writes);

        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 1, 98);
        _setup.SendAll();

        Assert.Single(_car.Writes);
        Assert.Equal("ask", _tuner.State.Writing);
        Assert.Contains("restarted", _tuner.State.WritingText);
    }

    [Fact]
    public async Task ACombinedChange_WithOneCellPastTheLimits_SendsTheOtherCells()
    {
        await _setup.OpenAndWriteAsync();

        await ApplyAsync(PatchedRom.TimingAt, bytes =>
        {
            bytes[0] = 99;
            bytes[1] = 255; // past the table's limit
            return bytes;
        });
        _setup.SendAll();

        var write = Assert.Single(_car.Writes);
        Assert.Equal([99, 41, 42, 43], write.Bytes);
        Assert.Equal((NotChecked, 1), (Timing.State, Timing.WaitingCells));
        Assert.Contains("past the table's limits", Timing.Text);
    }

    [Fact]
    public async Task OneEditAcrossTwoLiveTables_SendsTheOneWithinLimits_AndNotTheOtherPastThem()
    {
        await _setup.OpenAndWriteAsync();

        // From timing's last cell to fuel's first one, and all the unused bytes between.
        await ApplyAsync(PatchedRom.TimingAt + 14, bytes =>
        {
            bytes[0] = 255; // timing's last cell, past its limit
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(PatchedRom.FuelAt - (PatchedRom.TimingAt + 14)), 12000);
            return bytes;
        });
        _setup.SendAll();

        var write = Assert.Single(_car.Writes);
        Assert.Equal(PatchedRom.FuelRamAt, write.Address);
        Assert.Equal(12000, BinaryPrimitives.ReadUInt16BigEndian(write.Bytes));
        Assert.Equal((InStep, 0), (_setup.Table(PatchedRom.Fuel).State, _setup.Table(PatchedRom.Fuel).WaitingCells));
        Assert.Equal((NotChecked, 1), (Timing.State, Timing.WaitingCells));
        Assert.Equal(54, _car.Get(PatchedRom.TimingRamAt + 14, 1)[0]);
    }

    [Fact]
    public async Task OneEditAcrossALiveAndAnOrdinaryTable_SendsOnlyTheLiveOne()
    {
        await _setup.OpenAndWriteAsync();
        int from = PatchedRom.BoostAt + 28; // boost's last cell, up to idle's first bytes

        await ApplyAsync(from, bytes =>
        {
            BinaryPrimitives.WriteSingleBigEndian(bytes, 3.0f);
            bytes[IdleAt - from] = 7;
            return bytes;
        });
        _setup.SendAll();

        var write = Assert.Single(_car.Writes);
        Assert.Equal(PatchedRom.BoostRamAt + 28, write.Address + (uint)(write.Bytes.Length - 4));
        Assert.Equal(3.0f, BinaryPrimitives.ReadSingleBigEndian(write.Bytes.AsSpan(write.Bytes.Length - 4)));
        Assert.Equal(InStep, _setup.Table(PatchedRom.Boost).State);
        Assert.DoesNotContain(_tuner.State.Tables, table => table.Name == PatchedRom.Idle);
        Assert.Equal(7, (await RomBytesAsync(IdleAt, 1))[0]);
    }

    [Fact]
    public async Task AnAgentsEditAcrossALiveAndAnOrdinaryTable_IsRefusedWhole()
    {
        await _setup.OpenAndWriteAsync();
        int from = PatchedRom.BoostAt + 28;

        await Assert.ThrowsAsync<RomEditRefusedException>(() => ApplyAsync(from, bytes =>
        {
            bytes[0] ^= 1;
            bytes[IdleAt - from] = 7;
            return bytes;
        }, changedBy: "an agent"));

        Assert.Equal(100, (await RomBytesAsync(IdleAt, 1))[0]);
        _setup.SendAll();
        Assert.Empty(_car.Writes);
    }

    [Fact]
    public async Task AnEditAcrossAnAxisAndATable_IsRefusedWhole_WhileWritingIsOn()
    {
        await _setup.OpenAndWriteAsync();

        await Assert.ThrowsAsync<RomEditRefusedException>(() => ApplyAsync(PatchedRom.AxisAt, bytes =>
        {
            bytes[0] = 99; // an axis
            bytes[PatchedRom.TimingAt - PatchedRom.AxisAt] = 99; // and a cell
            return bytes;
        }));

        Assert.Equal(40, (await RomBytesAsync(PatchedRom.TimingAt, 1))[0]);
        _setup.SendAll();
        Assert.Empty(_car.Writes);
    }

    [Fact]
    public async Task SavingTheRom_WhileAChangeWaits_DoesntLoseIt_AndWritingGoesOn()
    {
        await _setup.OpenAndWriteAsync();
        await _setup.ChangeRomAsync(PatchedRom.TimingAt, 99);
        string path = Path.Combine(_setup.Folder, "saved.bin");

        await _setup.RomSession.RunAsync(new RomCommand("rom.saveAs", File: path));

        Assert.True(File.Exists(path));
        Assert.Equal(99, File.ReadAllBytes(path)[PatchedRom.TimingAt]);
        Assert.Equal("on", _tuner.State.Writing);
        Assert.Equal((NotChecked, 1), (Timing.State, Timing.WaitingCells));
        Assert.Empty(_car.Writes);

        _setup.SendAll();
        Assert.Equal(99, _car.Get(PatchedRom.TimingRamAt, 1)[0]);
        Assert.Equal(InStep, Timing.State);

        await _setup.ChangeRomAsync(PatchedRom.TimingAt + 1, 98); // changes after the saving go on being sent
        _setup.SendAll();
        Assert.Equal(98, _car.Get(PatchedRom.TimingRamAt + 1, 1)[0]);
        Assert.Equal(InStep, Timing.State);
    }
}
