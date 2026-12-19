using RomTrace.Definitions.Json;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// The ROM editor with the made-up ROM's definition, in a temporary folder, joined to a tuner
/// and a pretend car.
/// </summary>
internal sealed class LiveSetup : IDisposable
{
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(10);

    private int _filesWritten;

    /// <param name="realClock">the computer's own time, for a test with other threads; otherwise <see cref="Clock"/></param>
    /// <param name="putBackWait">how long putting back a refused value waits for the ROM, or null for as long as usual</param>
    public LiveSetup(bool realClock = false, bool fuelTwice = false, TimeSpan? putBackWait = null)
    {
        Tuner = new LiveTuner(realClock ? TimeProvider.System : Clock);
        Car.State = () => Tuner.State;
        File.WriteAllText(Path.Combine(Folder, "definition.json"), PatchedRom.Definition(fuelTwice));
        RomSession = new RomSession(() => Folder, [new JsonDefinitionFormat()]);
        RomSession.RomMayHaveChanged += (number, rom) =>
        {
            Rom = rom;
            Tuner.LookAtRom(number, rom);
        };
        RomSession.CheckChange = Tuner.WhyNotChange;
        RomSession.Send += message =>
        {
            if (message is RomStateMessage state)
            {
                Status = state.Status;
            }
        };
        _ = new PutBackRefused(Tuner, RomSession, putBackWait);
    }

    public string Folder { get; } = Directory.CreateTempSubdirectory("RomTraceLive").FullName;

    public RomSession RomSession { get; }

    public LiveTuner Tuner { get; }

    public TestClock Clock { get; } = new();

    public FakeCar Car { get; } = new();

    /// <summary>
    /// The open ROM.
    /// </summary>
    public RomImage Rom { get; private set; } = null!;

    /// <summary>
    /// What the ROM editor last said it did.
    /// </summary>
    public string Status { get; private set; } = "";

    public void Dispose() => Directory.Delete(Folder, recursive: true);

    public async Task OpenAsync(byte[] rom)
    {
        _filesWritten++;
        string path = Path.Combine(Folder, $"test{_filesWritten}.bin");
        File.WriteAllBytes(path, rom);
        int before = RomSession.OpenRomNumber;
        await RomSession.RunAsync(new RomCommand("rom.open", File: path));
        Assert.NotEqual(before, RomSession.OpenRomNumber);
    }

    public async Task OpenWithTheSameInTheCarAsync()
    {
        Car.Flash(PatchedRom.Make());
        await OpenAsync(PatchedRom.Make());
    }

    /// <summary>
    /// Opens a ROM that's the same in the car, reads it all and turns writing on.
    /// </summary>
    public async Task OpenAndWriteAsync()
    {
        await OpenWithTheSameInTheCarAsync();
        ReadAll();
        TurnOnWriting();
    }

    public void TurnOnWriting()
    {
        Tuner.TurnOnWriting(Command("live.allowWriting"));
        ReadAll();
        Assert.Equal("on", Tuner.State.Writing);
        Car.Writes.Clear(); // so a test only sees its own
    }

    /// <summary>
    /// Waits until quick changes are over, then lets the tuner do all it has to.
    /// </summary>
    public void SendAll()
    {
        Clock.Advance(TimeSpan.FromSeconds(0.3));
        ReadAll();
    }

    /// <summary>
    /// Waits for what happens on another thread.
    /// </summary>
    public static async Task WaitUntilAsync(Func<bool> happened)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(20);
        while (!happened())
        {
            Assert.True(DateTime.UtcNow < giveUp, "It never happened.");
            await Task.Delay(10);
        }
    }

    public Task UndoAsync() => RomSession.RunAsync(new RomCommand("rom.undo"));

    public Task ChangeRomAsync(int address, byte value, string? changedBy = null) =>
        RomSession.EditOpenRomAsync(RomSession.OpenRomNumber, changedBy, LongWait, open =>
        {
            open.Rom.Apply([new ByteEdit(address, open.Rom.ReadBytes(address, 1), [value])], "a test");
            return new RomEdit<bool>(true);
        });

    /// <summary>
    /// Gives the tuner one turn on the car, the way it's done for a real one.
    /// </summary>
    public void Turn()
    {
        Assert.True(Tuner.HasWork);
        try
        {
            Tuner.DoOneTurn(Car);
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidDataException)
        {
            Tuner.AnswerFailed();
        }
    }

    public void ReadAll()
    {
        int turns = 0;
        while (Tuner.HasWork)
        {
            Turn();
            turns++;
            Assert.True(turns < 100, "It never stopped reading.");
        }
    }

    public LiveTableInfo Table(string name) => Tuner.State.Tables.Single(table => table.Name == name);

    public LiveCommand Command(string type, string? table = null, string? from = null) =>
        new(type, RomSession.OpenRomNumber, Tuner.State.PatchNumber, table, from);
}

/// <summary>
/// A clock that only moves when a test says so.
/// </summary>
internal sealed class TestClock : TimeProvider
{
    private long _now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _now);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _now, by.Ticks);
}
