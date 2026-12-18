using RomTrace.Definitions.Json;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// The session telling other code that the open ROM may have changed, so that code can look at it.
/// </summary>
/// <remarks>
/// Sample Timing's first cell is 0 degrees in the test ROM.
/// </remarks>
public sealed class RomMayHaveChangedTests : IDisposable
{
    private const string Timing = "Sample Timing";
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(5);

    private readonly TestRom _testRom = new();
    private readonly RomSession _session;

    // Each time the session told: the ROM's number, and the first cell as it was then.
    private readonly List<(int RomNumber, double FirstCell)> _told = [];

    public RomMayHaveChangedTests()
    {
        _testRom.Write("test.bin");
        _testRom.Write("other.bin");
        _session = new RomSession(() => _testRom.DefinitionFolder, [new JsonDefinitionFormat()]);
        _session.RomMayHaveChanged += (number, rom) => _told.Add((number, rom.ReadValue(rom.FindTable(Timing)!.Cells!, 0)));
    }

    public void Dispose() => _testRom.Dispose();

    private string PathOf(string name) => Path.Combine(_testRom.Folder, name);

    private Task OpenRomAsync(string name = "test.bin") => _session.RunAsync(new RomCommand("rom.open", File: PathOf(name)));

    private Task UserSetsFirstCellAsync(string value) =>
        _session.RunAsync(new RomCommand("rom.set", Table: Timing, Part: "cells", Indexes: [0], Value: value));

    private static void SetFirstCell(RomToEdit rom, double value) =>
        ValueEditor.Set(rom.Rom, rom.Rom.FindTable(Timing)!.Cells!, [0], value, tableName: Timing);

    private Task<bool> OtherCodeSetsFirstCellAsync(double value) =>
        _session.EditOpenRomAsync(_session.OpenRomNumber, null, LongWait, rom =>
        {
            SetFirstCell(rom, value);
            return new RomEdit<bool>(true, Timing);
        });

    [Fact]
    public async Task EachKindOfChange_IsToldOnce_WithTheRomAsItIsAfterIt()
    {
        await OpenRomAsync();
        await UserSetsFirstCellAsync("3");
        await _session.RunAsync(new RomCommand("rom.undo"));
        await _session.RunAsync(new RomCommand("rom.redo"));
        await OtherCodeSetsFirstCellAsync(7);
        await _session.RunAsync(new RomCommand("rom.saveAs", File: PathOf("saved.bin")));
        await _session.SaveOpenRomAsync(1, LongWait, _ => new RomSave(PathOf("saved 2.bin")));
        await OpenRomAsync("other.bin");

        Assert.Equal([(1, 0), (1, 3), (1, 0), (1, 3), (1, 7), (1, 7), (1, 7), (2, 0)], _told);
    }

    [Fact]
    public async Task AFailedEditThatWasPutBack_IsTold_WithTheOldValue()
    {
        await OpenRomAsync();
        await UserSetsFirstCellAsync("3");
        _told.Clear();

        await Assert.ThrowsAsync<InvalidDataException>(() => _session.EditOpenRomAsync<bool>(1, null, LongWait, rom =>
        {
            SetFirstCell(rom, 9);
            throw new InvalidDataException("made up");
        }));

        Assert.Equal([(1, 3)], _told);
    }

    [Fact]
    public async Task ACommandThatFails_IsTold()
    {
        await OpenRomAsync();
        _told.Clear();

        await UserSetsFirstCellAsync("not a number");

        Assert.Equal([(1, 0)], _told);
    }

    [Fact]
    public async Task WithNoRomOpen_NothingIsTold()
    {
        await OpenRomAsync("not there.bin");
        await _session.RunAsync(new RomCommand("rom.undo"));

        Assert.Empty(_told);
    }

    [Fact]
    public async Task ItIsTold_WhileNothingElseCanChangeTheRom()
    {
        int refused = 0;
        _session.RomMayHaveChanged += (number, _) =>
        {
            // With no time to wait, work on the ROM is refused when the session is busy.
            Assert.Throws<RomEditRefusedException>(() =>
                _session.EditOpenRomAsync(number, null, TimeSpan.Zero, _ => new RomEdit<bool>(true)).GetAwaiter().GetResult());
            refused++;
        };

        await OpenRomAsync();
        await OtherCodeSetsFirstCellAsync(7);
        await _session.SaveOpenRomAsync(1, LongWait, _ => new RomSave(PathOf("saved.bin")));

        Assert.Equal(3, refused);
    }

    [Fact]
    public async Task AHandlerThatThrows_BreaksNeitherTheChangeNorTheSession()
    {
        int openedNumber = 0;
        _session.RomOpened += number => openedNumber = number;
        _session.RomMayHaveChanged += (_, _) => throw new InvalidOperationException("made up");
        var errors = new List<RomErrorMessage>();
        _session.Send += message =>
        {
            if (message is RomErrorMessage error)
            {
                errors.Add(error);
            }
        };

        await OpenRomAsync();
        await UserSetsFirstCellAsync("3");
        bool answer = await OtherCodeSetsFirstCellAsync(7).WaitAsync(LongWait);
        SavedRom saved = await _session.SaveOpenRomAsync(1, LongWait, _ => new RomSave(PathOf("saved.bin"))).WaitAsync(LongWait);

        Assert.Equal(1, openedNumber);
        Assert.True(answer);
        Assert.True(File.Exists(saved.Path));
        Assert.Empty(errors);
        Assert.Equal([(1, 0), (1, 3), (1, 7), (1, 7)], _told);
    }
}
