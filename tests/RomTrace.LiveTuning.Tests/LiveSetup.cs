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

    public LiveSetup()
    {
        File.WriteAllText(Path.Combine(Folder, "definition.json"), PatchedRom.Definition());
        RomSession = new RomSession(() => Folder, [new JsonDefinitionFormat()]);
        RomSession.RomMayHaveChanged += (number, rom) =>
        {
            Rom = rom;
            Tuner.LookAtRom(number, rom);
        };
    }

    public string Folder { get; } = Directory.CreateTempSubdirectory("RomTraceLive").FullName;

    public RomSession RomSession { get; }

    public LiveTuner Tuner { get; } = new();

    public FakeCar Car { get; } = new();

    /// <summary>
    /// The open ROM.
    /// </summary>
    public RomImage Rom { get; private set; } = null!;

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

    public Task ChangeRomAsync(int address, byte value) =>
        RomSession.EditOpenRomAsync(RomSession.OpenRomNumber, null, LongWait, open =>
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

    public LiveCommand Command(string type, string table, string? from = null) =>
        new(type, RomSession.OpenRomNumber, Tuner.State.PatchNumber, table, from);
}
