using RomTrace.Definitions.Json;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// The open ROM's patch where it meets other things happening to the ROM: edits before and after,
/// commands at once, and odd commands.
/// </summary>
public sealed class OpenRomPatchEdgeTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("romtrace-patchedge-").FullName;
    private readonly RomSession romSession;
    private readonly OpenRomPatch patch;
    private RomImage rom = null!;

    public OpenRomPatchEdgeTests()
    {
        File.WriteAllText(Path.Combine(folder, "definition.json"), MadeUpRom.Definition);
        string dataFolder = Path.Combine(folder, "patch-data");
        Directory.CreateDirectory(dataFolder);
        File.WriteAllText(Path.Combine(dataFolder, "MADEUP01.json"), PatchDataText.Good);
        romSession = new RomSession(() => folder, [new JsonDefinitionFormat()]);
        romSession.RomMayHaveChanged += (_, opened) => rom = opened;
        patch = new OpenRomPatch(romSession, new RomPatcher(dataFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));
    }

    public void Dispose() => TestFolder.Delete(folder);

    [Fact]
    public async Task AnEditedValue_IsKeptByMakingThePatch_AndByUndoingIt()
    {
        await OpenAsync();
        await romSession.RunAsync(new RomCommand("rom.set", Table: MadeUpRom.Timing, Part: "cells", Indexes: [0], Value: "20"));
        byte[] edited = Bytes();
        Assert.Equal(20, edited[MadeUpRom.TimingAt]);

        await patch.MakeAsync(Make(MadeUpRom.Timing, MadeUpRom.TimingB));

        Assert.Equal(20, Bytes()[MadeUpRom.TimingAt]);
        Assert.Equal(2, rom.UndoSteps); // the edit, and the patch as one step
        await romSession.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal(edited, Bytes());  // only the patch went
        await romSession.RunAsync(new RomCommand("rom.redo"));
        Assert.Equal(20, Bytes()[MadeUpRom.TimingAt]);
        Assert.Equal(edited, RomPatcher.TakeOut(Bytes()));
    }

    [Fact]
    public async Task AValueEditedAfterThePatch_IsKeptByTakingItOut_AndByMakingItAgain()
    {
        await OpenAsync();
        await patch.MakeAsync(Make(MadeUpRom.Timing, MadeUpRom.TimingB));
        await romSession.RunAsync(new RomCommand("rom.set", Table: MadeUpRom.Timing, Part: "cells", Indexes: [3], Value: "99"));

        await patch.TakeOutAsync(Command("patch.takeOut"));
        Assert.Equal(99, Bytes()[MadeUpRom.TimingAt + 3]);
        await patch.MakeAsync(Make(MadeUpRom.Fuel));

        Assert.Equal(99, Bytes()[MadeUpRom.TimingAt + 3]);
        Assert.Equal([0x5020u], PatchRecordFinder.Find(Bytes()).Patch!.Tables.Select(table => table.RomAddress));
    }

    [Fact]
    public async Task AnEditDuringTheCheck_IsntHeldUp_AndIsKept_AndThePatchIsRefused()
    {
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var goOn = new ManualResetEventSlim();
        var runner = new ChangedRunner((_, _, _, run) =>
        {
            checking.TrySetResult();
            goOn.Wait(TimeSpan.FromSeconds(30)); // once it's set, the later runs don't wait
            return run;
        });
        var slowPatch = new OpenRomPatch(romSession, new RomPatcher(Path.Combine(folder, "patch-data"), [new Sh2eProcessor()], [runner]));
        await OpenAsync();

        // On a thread of its own, as the check holds up the one it's on.
        Task making = Task.Run(() => slowPatch.MakeAsync(Make(MadeUpRom.Fuel)));
        try
        {
            await checking.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await romSession.RunAsync(new RomCommand("rom.set", Table: MadeUpRom.Timing, Part: "cells", Indexes: [0], Value: "20"))
                .WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(making.IsCompleted);
        }
        finally
        {
            goOn.Set();
        }

        var ex = await Assert.ThrowsAsync<PatchRefusedException>(() => making);
        Assert.Equal("The ROM was changed while the patch was being checked. Try again.", ex.Message);
        byte[] expected = MadeUpRom.Make();
        expected[MadeUpRom.TimingAt] = 20;
        Assert.Equal(expected, Bytes());
        Assert.Equal(1, rom.UndoSteps);
    }

    [Fact]
    public async Task TwoMakesAtOnce_LeaveOneGoodPatch_AndEveryStepCanBeUndone()
    {
        await OpenAsync();
        var refused = new List<Exception>();

        async Task TryAsync(PatchCommand command)
        {
            try
            {
                await patch.MakeAsync(command);
            }
            catch (Exception ex) when (ex is PatchRefusedException or RomEditRefusedException)
            {
                lock (refused)
                {
                    refused.Add(ex);
                }
            }
        }
        await Task.WhenAll(TryAsync(Make(MadeUpRom.Fuel)), TryAsync(Make(MadeUpRom.Idle)));

        // One or both were done, one after the other: never a mixture.
        FoundPatchRecord found = PatchRecordFinder.Find(Bytes());
        Assert.Equal(PatchRecordStatus.Ok, found.Status);
        Assert.Single(found.Patch!.Tables);
        Assert.Equal(2 - refused.Count, rom.UndoSteps);
        Assert.Equal(MadeUpRom.Make(), RomPatcher.TakeOut(Bytes()));
        while (rom.UndoSteps > 0)
        {
            await romSession.RunAsync(new RomCommand("rom.undo"));
        }
        Assert.Equal(MadeUpRom.Make(), Bytes());
    }

    [Fact]
    public async Task ATableNamedTwice_IsPatchedOnce()
    {
        await OpenAsync();
        await patch.MakeAsync(Make(MadeUpRom.Fuel, MadeUpRom.Fuel));

        FoundPatchRecord found = PatchRecordFinder.Find(Bytes());
        Assert.Equal(PatchRecordStatus.Ok, found.Status);
        Assert.Single(found.Patch!.Tables);
    }

    [Theory]
    [InlineData("test fuel")]     // another case
    [InlineData(" Test Fuel")]    // a space too many
    [InlineData("Test Fuel\0")]   // an odd character
    [InlineData("")]
    public async Task ANameThatIsntExactlyATables_IsRefused_AndNothingChanges(string name)
    {
        await OpenAsync();

        await Assert.ThrowsAsync<PatchRefusedException>(() => patch.MakeAsync(Make(name)));

        Assert.Equal(MadeUpRom.Make(), Bytes());
        Assert.Equal(0, rom.UndoSteps);
    }

    [Fact]
    public async Task APatchThatsTakenOutAndMadeAgain_HasAnotherNumber_AndTheSameSpace()
    {
        await OpenAsync();
        await patch.MakeAsync(Make(MadeUpRom.Fuel));
        RomPatch first = PatchRecordFinder.Find(Bytes()).Patch!;

        await patch.TakeOutAsync(Command("patch.takeOut"));
        await patch.MakeAsync(Make(MadeUpRom.Fuel));
        RomPatch second = PatchRecordFinder.Find(Bytes()).Patch!;

        Assert.NotEqual(first.PatchNumber, second.PatchNumber);
        Assert.Equal(first.RomSpace, second.RomSpace);
        Assert.Equal(first.Ram, second.Ram);
    }

    [Fact]
    public async Task AFileOfADifferentSize_IsRefusedNotCrashed_WhenItsTheDataFilesRom()
    {
        // Cut short before the end of the free ROM that the data file names.
        byte[] cut = MadeUpRom.Make()[..0x9000];
        string path = Path.Combine(folder, "cut.bin");
        File.WriteAllBytes(path, cut);
        await romSession.RunAsync(new RomCommand("rom.open", File: path));
        Assert.NotEqual(0, romSession.OpenRomNumber);

        var ex = await Assert.ThrowsAsync<PatchRefusedException>(() => patch.MakeAsync(Make(MadeUpRom.Fuel)));

        Assert.Contains("past the end", ex.Message);
        Assert.Equal(cut, Bytes());
    }

    private PatchCommand Command(string type) => new(type, romSession.OpenRomNumber);

    private PatchCommand Make(params string[] tables) => new("patch.make", romSession.OpenRomNumber, tables);

    private byte[] Bytes() => rom.ReadBytes(0, rom.Length);

    private async Task OpenAsync()
    {
        string path = Path.Combine(folder, "test.bin");
        File.WriteAllBytes(path, MadeUpRom.Make());
        await romSession.RunAsync(new RomCommand("rom.open", File: path));
        Assert.NotEqual(0, romSession.OpenRomNumber);
    }
}
