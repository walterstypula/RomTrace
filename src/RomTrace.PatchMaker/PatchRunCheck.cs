using System.Buffers.Binary;
using RomTrace.PatchRecord;

namespace RomTrace.PatchMaker;

/// <summary>
/// Runs the two functions a patch changes on a pretend processor, as they were and as they are in
/// the patched ROM, and refuses the patch if they don't do the same, but for what the patch is for.
/// </summary>
/// <remarks>
/// It can't show how long anything takes, what a real interrupt does, how the engine's program
/// uses the tables, or that the data file names the right places.
/// </remarks>
public sealed class PatchRunCheck
{
    // Generous: an ECU's start-up took about 170,000 instructions, and a block write far fewer
    // than its limit here. A function that goes round for ever is stopped by these.
    private const int MostStartUpSteps = 5_000_000;
    private const int MostBlockWriteSteps = 100_000;

    // The patch's own instructions come on top of what the ECU's function takes.
    private const int PatchedStepsFactor = 2;

    // The runs of the block write function are in pairs: without the patch and with it. A pair is
    // useful when the function as it was came back and wrote to RAM.
    private const int EnoughUsefulPairs = 500;
    private const int FewestUsefulPairs = 50;
    private const int MostPairs = 4_000;

    private const int StartUpSeed = 1;

    private readonly byte[] _clean;
    private readonly byte[] _patched;
    private readonly PatchData _data;
    private readonly RomPatch _patch;
    private readonly IRomRunner _runner;

    /// <param name="clean">the ROM without the patch</param>
    /// <param name="patched">the same ROM with it</param>
    /// <param name="data">what's known about the ROM</param>
    /// <param name="patch">what the patch's record says</param>
    /// <param name="runner">the pretend processor</param>
    public PatchRunCheck(byte[] clean, byte[] patched, PatchData data, RomPatch patch, IRomRunner runner)
    {
        _clean = clean;
        _patched = patched;
        _data = data;
        _patch = patch;
        _runner = runner;
    }

    /// <summary>
    /// How many pairs of block writes were run.
    /// </summary>
    public int Pairs { get; private set; }

    /// <summary>
    /// How many of them showed something: the function as it was came back and wrote to RAM.
    /// </summary>
    public int UsefulPairs { get; private set; }

    /// <summary>
    /// Runs everything. The seeds are fixed, so the same ROMs always give the same result. It can
    /// take seconds.
    /// </summary>
    /// <exception cref="PatchRefusedException">the patch can't be trusted; the message is for the user</exception>
    public void Run()
    {
        CheckPatchIsInRam();
        RunStartUp();
        RunBlockWrites();
    }

    // The patch's addresses come from a data file, and the runner's RAM may not reach that far.
    private void CheckPatchIsInRam()
    {
        CheckIsInRam("The patch's RAM", _patch.Ram.Start, _patch.Ram.End);
        CheckIsInRam("The marker", _patch.Ram.Start, (long)_patch.Ram.Start + PatchMarker.Size);
        foreach (PatchedTable table in _patch.Tables)
        {
            CheckIsInRam($"The copy of the table at {HexText.Show(table.RomAddress)}", table.RamAddress, (long)table.RamAddress + table.Length);
        }
    }

    private void CheckIsInRam(string what, long start, long end)
    {
        if (start < _runner.RamStart || end > RamEnd)
        {
            throw new PatchRefusedException($"{what} would be at {HexText.Show(start)}, which isn't all in the RAM of RomTrace's pretend processor, so it can't check the patch, and nothing was changed.");
        }
    }

    private void RunStartUp()
    {
        const string function = "start-up function";
        byte[] ram = JunkRam.Make(_runner.RamLength, StartUpSeed);
        RomRun before = _runner.Run(_clean, StartUpFunctionOf(_clean), ram, StartUpSeed, MostStartUpSteps);
        CheckLeavesCallersStack(before, function);
        if (before.Problem is not null)
        {
            throw new PatchRefusedException($"RomTrace couldn't run the ECU's own start-up function on its pretend processor, so it can't check the patch, and nothing was changed. {before.Problem}");
        }
        RomRun after = _runner.Run(_patched, StartUpFunctionOf(_patched), ram, StartUpSeed, MostStartUpSteps * PatchedStepsFactor);

        CheckCameBack(after, function);
        CheckInterruptLevel(before, after, function);
        CheckOtherRegisters(before, after, function);
        CheckRegisterWrites(before, after, function);
        CheckSameRam(before, after, _runner.RamStart, _patch.Ram.Start, function);
        CheckSameRam(before, after, _patch.Ram.End, RamEnd, function);
        CheckTables(after);
        CheckMarker(after);
    }

    private uint StartUpFunctionOf(byte[] rom) =>
        BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan((int)_data.StartUpPointer.Address, 4));

    private void RunBlockWrites()
    {
        const string function = "block write function";
        string lastProblem = "";
        while (Pairs < MostPairs && UsefulPairs < EnoughUsefulPairs)
        {
            Pairs++;
            int seed = Pairs;
            byte[] ram = JunkRam.MakeWithSmallNumbers(_runner.RamLength, seed);
            RomRun before = _runner.Run(_clean, _data.BlockWrite.Address, ram, seed, MostBlockWriteSteps);
            CheckLeavesCallersStack(before, function);
            if (before.Problem is not null)
            {
                // With this RAM the ECU's own function goes wrong, so it says nothing of the patch.
                lastProblem = before.Problem;
                continue;
            }

            RomRun after = _runner.Run(_patched, _data.BlockWrite.Address, ram, seed, MostBlockWriteSteps * PatchedStepsFactor);
            CheckBlockWrite(before, after, function);
            if (before.Writes.Any(IsInRam))
            {
                UsefulPairs++;
            }
        }

        if (UsefulPairs < FewestUsefulPairs)
        {
            throw new PatchRefusedException($"The ECU's own block write function came back and wrote to RAM in only {UsefulPairs} of {Pairs} runs on RomTrace's pretend processor, so it can't check the patch, and nothing was changed. {lastProblem}".TrimEnd());
        }
    }

    private void CheckBlockWrite(RomRun before, RomRun after, string function)
    {
        CheckCameBack(after, function);
        CheckInterruptLevel(before, after, function);
        CheckOtherRegisters(before, after, function);
        CheckRegisterWrites(before, after, function);
        CheckSameRam(before, after, _runner.RamStart, RamEnd, function);
        // Without an answer, the function left the register for it alone. A caller expects nothing
        // there then, as any function is free to change that register.
        if (before.Answer is not null && before.Answer != after.Answer)
        {
            throw Refuse("The block write function gives another answer.");
        }
        foreach (RomWrite write in after.Writes)
        {
            if (IsInRam(write) && !write.InterruptsHeldOff)
            {
                throw Refuse($"The block write function writes to RAM at {HexText.Show(write.Address)} while it can be interrupted.");
            }
        }
    }

    // The patch's routines put something of their own on the stack before they run the ECU's
    // function, so it would find that where it looks for what its caller put there.
    private static void CheckLeavesCallersStack(RomRun before, string function)
    {
        if (before.UsedCallersStack)
        {
            throw new PatchRefusedException($"The ECU's own {function} uses its caller's stack, which wouldn't work any more with the patch, so nothing was changed.");
        }
    }

    private static void CheckCameBack(RomRun after, string function)
    {
        if (after.Problem is not null)
        {
            throw Refuse($"The {function} goes wrong. {after.Problem}");
        }
    }

    private static void CheckInterruptLevel(RomRun before, RomRun after, string function)
    {
        if (before.InterruptLevel != after.InterruptLevel)
        {
            throw Refuse($"The {function} leaves the interrupts at level {after.InterruptLevel}, not {before.InterruptLevel}.");
        }
    }

    private static void CheckOtherRegisters(RomRun before, RomRun after, string function)
    {
        for (int i = 0; i < before.OtherRegisters.Count; i++)
        {
            RomRegister expected = before.OtherRegisters[i];
            RomRegister actual = after.OtherRegisters[i];
            if (expected != actual)
            {
                throw Refuse($"The {function} leaves {HexText.Show(actual.Value)} in the register {expected.Name}, not {HexText.Show(expected.Value)}.");
            }
        }
    }

    // The chip does something at each write to its registers, so they all have to be the same, in
    // the same order.
    private void CheckRegisterWrites(RomRun before, RomRun after, string function)
    {
        List<RomWrite> expected = RegisterWrites(before);
        List<RomWrite> actual = RegisterWrites(after);
        bool areTheSame = expected.Count == actual.Count;
        for (int i = 0; areTheSame && i < expected.Count; i++)
        {
            areTheSame = expected[i].Address == actual[i].Address
                && expected[i].Size == actual[i].Size
                && expected[i].Value == actual[i].Value;
        }
        if (!areTheSame)
        {
            throw Refuse($"The {function} doesn't write the same to the chip's own registers.");
        }
    }

    private List<RomWrite> RegisterWrites(RomRun run) => run.Writes.Where(write => !IsInRam(write)).ToList();

    private void CheckSameRam(RomRun before, RomRun after, long start, long end, string function)
    {
        for (long address = start; address < end; address++)
        {
            int at = (int)(address - _runner.RamStart);
            if (before.Ram[at] != after.Ram[at])
            {
                throw Refuse($"The {function} leaves {after.Ram[at]:X2} in RAM at {HexText.Show(address)}, not {before.Ram[at]:X2}.");
            }
        }
    }

    private void CheckTables(RomRun after)
    {
        foreach (PatchedTable table in _patch.Tables)
        {
            ReadOnlySpan<byte> inRom = _patched.AsSpan((int)table.RomAddress, (int)table.Length);
            if (!RamAt(after, table.RamAddress, (int)table.Length).SequenceEqual(inRom))
            {
                throw Refuse($"The copy in RAM of the table at {HexText.Show(table.RomAddress)} isn't the same as the table.");
            }
        }
    }

    // Once the marker is there, the copies are trusted, so it has to come after all of them.
    private void CheckMarker(RomRun after)
    {
        byte[] marker = PatchMarker.AtKeyOn(_patch).ToBytes();
        if (!RamAt(after, _patch.Ram.Start, marker.Length).SequenceEqual(marker))
        {
            throw Refuse("The marker in RAM, which says which patch the car has, isn't right.");
        }

        var written = new bool[marker.Length]; // which of the marker's bytes were, since the last write to a table
        foreach (RomWrite write in after.Writes)
        {
            if (_patch.Tables.Any(table => Touches(write, table.RamAddress, table.Length)))
            {
                Array.Clear(written);
            }
            for (int i = 0; i < marker.Length; i++)
            {
                written[i] |= Touches(write, _patch.Ram.Start + i, 1);
            }
        }
        if (written.Contains(false))
        {
            throw Refuse("The marker is written to RAM before the last table is there.");
        }
    }

    private static bool Touches(RomWrite write, long start, long length) =>
        write.Address < start + length && (long)write.Address + write.Size > start;

    private ReadOnlySpan<byte> RamAt(RomRun run, uint address, int length) =>
        run.Ram.AsSpan((int)(address - _runner.RamStart), length);

    private long RamEnd => (long)_runner.RamStart + _runner.RamLength;

    private bool IsInRam(RomWrite write) => write.Address >= _runner.RamStart && write.Address < RamEnd;

    private static PatchRefusedException Refuse(string what) =>
        new($"The patch that was made doesn't do what it should on RomTrace's pretend processor, so nothing was changed. {what}");
}
