using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.Sh.Tests;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// A patch is tried on a pretend processor before it's given. Here one thing at a time is wrong
/// with it, and each has to be found.
/// </summary>
public sealed class PatchRunCheckTests : IDisposable
{
    private const uint StartUpAt = 0x2000;
    private const uint BlockWriteAt = 0x3002;

    private static readonly ChecksumReport GoodChecksums = new(ChecksumStatus.Good, "Good.");

    private readonly string folder = Directory.CreateTempSubdirectory("romtrace-runcheck-").FullName;

    public PatchRunCheckTests()
    {
        File.WriteAllText(Path.Combine(folder, PatchDataText.InternalId + ".json"), PatchDataText.Good);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Theory]
    // The marker's loop comes before that of the tables.
    [InlineData(0x08, "D10FD210E304601622027204 43108BFAD1096111611DD209 632664266526720460342400740145108BFA41108BF4", "before the last table")]
    [InlineData(0x16, "75FF", "isn't the same as the table")]            // one byte less is copied
    [InlineData(0x04, "0009", "start-up function leaves")]               // the ECU's own function isn't called
    [InlineData(0x3A, "2420", "start-up function leaves")]               // a byte is written past the patch's RAM
    [InlineData(0x3A, "E800", "goes wrong. It came back with R8")]
    [InlineData(0x3A, "412E", "start-up function leaves 8")]             // R1, past the marker in the ROM, goes to VBR
    public void AWrongStartUpRoutine_IsRefused(int at, string hex, string expected)
    {
        var processor = new ChangedProcessor { ChangeStartUp = code => With(code, at, hex) };

        Assert.Contains(expected, WhyRefused(processor, new Sh2eRunner()));
    }

    [Theory]
    [InlineData(0x06, "CB00", "while it can be interrupted")]            // the interrupt level isn't raised
    [InlineData(0x1A, "7F04", "leaves the interrupts at level 15, not 1")]
    [InlineData(0x20, "E000", "another answer")]
    [InlineData(0x20, "E900", "goes wrong. It came back with R9")]
    [InlineData(0x20, "401E", "in the register GBR, not C0000110")]
    public void AWrongBlockWriteRoutine_IsRefused(int at, string hex, string expected)
    {
        var processor = new ChangedProcessor { ChangeBlockWrite = code => With(code, at, hex) };

        Assert.Contains(expected, WhyRefused(processor, new Sh2eRunner()));
    }

    [Fact]
    public void AWrongMarker_IsRefused()
    {
        string why = WhyRefused(afterStartUp: run =>
        {
            run.Ram[0x8004]++; // the marker is at FFFF8004, and the RAM starts at FFFF0000
            return run;
        });

        Assert.Contains("marker in RAM, which says", why);
    }

    [Fact]
    public void AnotherInterruptLevelAfterStartUp_IsRefused()
    {
        Assert.Contains("start-up function leaves the interrupts", WhyRefused(afterStartUp: run => run with { InterruptLevel = 15 }));
    }

    [Fact]
    public void AnotherWriteToTheChipsRegisters_IsRefused()
    {
        var write = new RomWrite(0xFFFFF400, 1, 1, false);

        Assert.Contains("start-up function doesn't write the same", WhyRefused(afterStartUp: run => run with { Writes = [.. run.Writes, write] }));
        Assert.Contains("block write function doesn't write the same", WhyRefused(afterBlockWrite: run => run with { Writes = [.. run.Writes, write] }));
    }

    [Fact]
    public void OtherBytesInRamAfterABlockWrite_AreRefused()
    {
        string why = WhyRefused(afterBlockWrite: run =>
        {
            run.Ram[0x1234]++;
            return run;
        });

        Assert.Contains("block write function leaves", why);
        Assert.Contains("FFFF1234", why);
    }

    [Fact]
    public void AStartUpFunctionThatCantBeRun_IsRefused()
    {
        var runner = new ChangedRunner((_, function, _, run) => function == StartUpAt ? run with { Problem = "It's made up." } : run);

        string why = WhyRefused(new Sh2eProcessor(), runner);

        Assert.Contains("couldn't run the ECU's own start-up function", why);
        Assert.EndsWith("It's made up.", why);
    }

    [Fact]
    public void AStartUpFunctionThatUsesItsCallersStack_IsRefused()
    {
        byte[] rom = Rom();
        MadeUpRom.Put(rom, (int)StartUpAt, "60F2 000B 0009"); // mov.l @R15,R0; rts; nop

        Assert.Contains("own start-up function uses its caller's stack", WhyRefused(new Sh2eProcessor(), new Sh2eRunner(), rom));
    }

    [Fact]
    public void ABlockWriteFunctionThatUsesItsCallersStack_IsRefused_AlsoWhenItRarelyDoes()
    {
        byte[] rom = Rom();
        // After its start, which puts 12 bytes on the stack:
        // mov.l @(3024),R2; mov.b @R2,R3; mov R3,R0; cmp/eq #7,R0; bf past the next;
        // mov.l @(12,R15),R1, which is its caller's; mov.b R3,@R2; the stack back; rts; mov #0x42,R0
        MadeUpRom.Put(rom, 0x300C, "D205 6320 6033 8807 8B00 51F3 2230 6CF6 6DF6 6EF6 000B E042 FFFF7000");
        int goodRuns = 0;
        var runner = new ChangedRunner((_, function, _, run) =>
        {
            if (function == BlockWriteAt && run.Problem is null)
            {
                goodRuns++;
            }
            return run;
        });

        Assert.Contains("own block write function uses its caller's stack", WhyRefused(new Sh2eProcessor(), runner, rom));
        Assert.NotEqual(0, goodRuns); // so it was found on the way, and not because it always does
    }

    [Theory]
    [InlineData(0xFFFE0000u, 0x100u, 0xFFFF8010u, "The patch's RAM would be at FFFE0000")]
    [InlineData(0xFFFFD000u, 0x2000u, 0xFFFFD010u, "The patch's RAM would be at FFFFD000")]   // it ends too far on
    [InlineData(0xFFFFDFF8u, 0x8u, 0xFFFF8010u, "The marker would be at FFFFDFF8")]
    [InlineData(0xFFFF8000u, 0x100u, 0xFFFE0000u, "The copy of the table at 5030 would be at FFFE0000")]
    [InlineData(0xFFFF8000u, 0x100u, 0xFFFFDFFEu, "The copy of the table at 5030 would be at FFFFDFFE")]
    public void APatchOutsideTheRam_IsRefused(uint ramStart, uint ramLength, uint tableAt, string expected)
    {
        var patch = new RomPatch(
            "0102030405", 1, new MemoryRange(ramStart, ramLength), new MemoryRange(0x8002, 0x100),
            [new PatchedTable(0x5030, tableAt, 4, 4)], []);
        PatchData data = PatchDataReader.Read(folder, PatchDataText.InternalId);
        var check = new PatchRunCheck(Rom(), Rom(), data, patch, new Sh2eRunner());

        string why = Assert.Throws<PatchRefusedException>(check.Run).Message;

        Assert.Contains(expected, why);
        Assert.Contains("isn't all in the RAM", why);
    }

    [Fact]
    public void ABlockWriteFunctionThatHardlyEverWorks_IsRefused()
    {
        var runner = new ChangedRunner((_, function, seed, run) =>
            function == BlockWriteAt && seed > 49 ? run with { Problem = "It's made up." } : run);

        string why = WhyRefused(new Sh2eProcessor(), runner);

        Assert.Contains("came back and wrote to RAM in only 49 of 4000 runs", why);
        Assert.EndsWith("It's made up.", why);
    }

    [Fact]
    public void ABlockWriteFunctionThatNeverWritesToRam_IsRefused()
    {
        var runner = new ChangedRunner((_, function, _, run) => function == BlockWriteAt ? run with { Writes = [] } : run);

        Assert.Contains("came back and wrote to RAM in only 0 of 4000 runs", WhyRefused(new Sh2eProcessor(), runner));
    }

    [Fact]
    public void RunsWhereTheEcusOwnFunctionGoesWrong_AreSkipped()
    {
        var runner = new ChangedRunner((_, function, seed, run) =>
            function == BlockWriteAt && seed % 2 == 1 ? run with { Problem = "It's made up." } : run);

        PatchRunCheck check = CheckGoodPatch(runner);

        Assert.Equal((1000, 500), (check.Pairs, check.UsefulPairs));
    }

    [Fact]
    public void AGoodPatch_IsTriedWithEnoughUsefulRuns()
    {
        PatchRunCheck check = CheckGoodPatch(new Sh2eRunner());

        Assert.Equal((500, 500), (check.Pairs, check.UsefulPairs));
    }

    [Fact]
    public void WithNothingToTryItOn_NoPatchIsMade()
    {
        var patcher = new RomPatcher(folder, [new Sh2eProcessor()], []);
        PatchData data = patcher.ReadData(PatchDataText.InternalId);

        Assert.Contains("can't check a patch for the processor \"SH-2E\"", patcher.WhyNotMake(Rom(), data, GoodChecksums));
        Assert.Throws<PatchRefusedException>(() => patcher.Make(Rom(), data, GoodChecksums, MadeUpTables.Defined(), [MadeUpRom.Idle]));
    }

    [Fact]
    public void JunkRam_IsTheSameForTheSameSeed_AndOftenHasSmallNumbers()
    {
        int allRandom = 0;
        for (int seed = 1; seed <= 100; seed++)
        {
            byte[] ram = JunkRam.MakeWithSmallNumbers(1000, seed);
            Assert.Equal(ram, JunkRam.MakeWithSmallNumbers(1000, seed));
            if (ram.Count(value => value > 15) > 900) // about 938 are, when any byte can be anything
            {
                allRandom++;
            }
        }
        Assert.InRange(allRandom, 15, 50);
    }

    // Why the patch is refused when the patched ROM's functions do something else as well.
    private string WhyRefused(Func<RomRun, RomRun>? afterStartUp = null, Func<RomRun, RomRun>? afterBlockWrite = null)
    {
        var runner = new ChangedRunner((rom, function, _, run) =>
        {
            bool isPatched = PatchRecordFinder.Find(rom).Patch is not null;
            Func<RomRun, RomRun>? change = function == BlockWriteAt ? afterBlockWrite : afterStartUp;
            return isPatched && change is not null ? change(run) : run;
        });
        return WhyRefused(new Sh2eProcessor(), runner);
    }

    // With only the table of one cell: it's the last thing in the patch's RAM.
    private string WhyRefused(IPatchProcessor processor, IRomRunner runner) => WhyRefused(processor, runner, Rom());

    private string WhyRefused(IPatchProcessor processor, IRomRunner runner, byte[] rom)
    {
        var patcher = new RomPatcher(folder, [processor], [runner]);
        PatchData data = patcher.ReadData(PatchDataText.InternalId);
        var ex = Assert.Throws<PatchRefusedException>(() => patcher.Make(rom, data, GoodChecksums, MadeUpTables.Defined(), [MadeUpRom.Idle]));
        return ex.Message;
    }

    private PatchRunCheck CheckGoodPatch(IRomRunner runner)
    {
        var patcher = new RomPatcher(folder, [new Sh2eProcessor()], [new Sh2eRunner()]);
        PatchData data = patcher.ReadData(PatchDataText.InternalId);
        byte[] patched = patcher.Make(Rom(), data, GoodChecksums, MadeUpTables.Defined(), MadeUpRom.All);
        var check = new PatchRunCheck(Rom(), patched, data, PatchRecordFinder.Find(patched).Patch!, runner);
        check.Run();
        return check;
    }

    // Its start-up function clears the free RAM and what's before it, from FFFF7F00 to FFFF9000. No byte
    // of the table is 0, or one that isn't copied would look the same as one that was cleared.
    private static byte[] Rom()
    {
        byte[] rom = MadeUpRom.Make();
        MadeUpFunctions.RamClearingFunction(0xFFFF7F00, 0x1100).CopyTo(rom, (int)StartUpAt);
        MadeUpRom.Put(rom, 0x5030, "3F812345");
        return rom;
    }

    private static byte[] With(byte[] code, int at, string hex)
    {
        byte[] changed = [.. code];
        MadeUpRom.Put(changed, at, hex);
        return changed;
    }
}
