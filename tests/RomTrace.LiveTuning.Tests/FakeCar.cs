using RomTrace.Core;
using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// What can go wrong with a block written to the pretend car.
/// </summary>
internal enum WriteFault
{
    None,
    Refused,     // it keeps the old bytes, and says so
    AnswerLost,  // it takes the block, but its answer never comes
    NeverThere,  // the block never reaches it, so there's no answer either
    AnswerWrong, // it takes the block, but its answer is something else
    StoredWrong, // it has something nobody sent, and says so
}

/// <summary>
/// A pretend car that answers at once from its memory. A test can spoil its answers and its writes.
/// A write that should never have been sent fails the test.
/// </summary>
internal sealed class FakeCar : IEcuConnection
{
    private readonly Dictionary<int, byte> _ram = [];

    /// <summary>
    /// The addresses of each request so far.
    /// </summary>
    public List<int[]> Requests { get; } = [];

    /// <summary>
    /// What to do to the next answers, the first for the next one. Each can also throw.
    /// </summary>
    public Queue<Func<byte[], byte[]>> Spoilers { get; } = new();

    /// <summary>
    /// Each block written so far, with its full address.
    /// </summary>
    public List<(uint Address, byte[] Bytes)> Writes { get; } = [];

    /// <summary>
    /// What goes wrong with the next writes, the first for the next one.
    /// </summary>
    public Queue<WriteFault> WriteFaults { get; } = new();

    /// <summary>
    /// Run while a block is being written, before the car has it, if set.
    /// </summary>
    public Action? WhileWritten { get; set; }

    /// <summary>
    /// Says which reads get no answer, by their addresses, if set.
    /// </summary>
    public Func<int[], bool>? DoesntAnswer { get; set; }

    /// <summary>
    /// What the page is told about writing, which says whether a write may come at all. Without
    /// it, any write fails the test.
    /// </summary>
    public Func<LiveStateMessage>? State { get; set; }

    /// <summary>
    /// Run while the car is being asked, if set.
    /// </summary>
    public Action? WhileAsked { get; set; }

    /// <summary>
    /// Puts in the RAM what the ROM's patch does when the key is turned on.
    /// </summary>
    public void Flash(byte[] rom)
    {
        RomPatch patch = PatchRecordFinder.Find(rom).Patch!;
        Put(patch.Ram.Start, PatchMarker.AtKeyOn(patch).ToBytes());
        foreach (PatchedTable table in patch.Tables)
        {
            Put(table.RamAddress, rom.AsSpan((int)table.RomAddress, (int)table.Length).ToArray());
        }
        Put(PatchedRom.AxisAt, rom[PatchedRom.AxisAt..(PatchedRom.AxisAt + 8)]);
    }

    public void Put(uint fullAddress, params byte[] bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            _ram[(int)((fullAddress + i) & 0xFFFFFF)] = bytes[i];
        }
    }

    public byte[] Get(uint fullAddress, int count)
    {
        var bytes = new byte[count];
        for (int i = 0; i < count; i++)
        {
            bytes[i] = _ram.GetValueOrDefault((int)((fullAddress + i) & 0xFFFFFF));
        }
        return bytes;
    }

    public byte[] ReadAddresses(IReadOnlyList<int> addresses)
    {
        Requests.Add(addresses.ToArray());
        WhileAsked?.Invoke();
        if (DoesntAnswer?.Invoke(addresses.ToArray()) == true)
        {
            throw new TimeoutException("The car didn't answer.");
        }
        byte[] answer = addresses.Select(address => _ram.GetValueOrDefault(address)).ToArray();
        return Spoilers.TryDequeue(out Func<byte[], byte[]>? spoil) ? spoil(answer) : answer;
    }

    public EcuInfo ReadEcuInfo() => throw new NotSupportedException();

    public byte[] WriteBlock(int address, byte[] bytes)
    {
        uint fullAddress = 0xFF000000 | (uint)address;
        CheckWriteIsAllowed(fullAddress, bytes);
        Writes.Add((fullAddress, bytes));
        WhileWritten?.Invoke();

        byte[] wrong = bytes.Select(value => (byte)(value + 1)).ToArray();
        WriteFault fault = WriteFaults.TryDequeue(out WriteFault next) ? next : WriteFault.None;
        if (fault is WriteFault.None or WriteFault.AnswerLost or WriteFault.AnswerWrong)
        {
            Put(fullAddress, bytes);
        }
        if (fault == WriteFault.StoredWrong)
        {
            Put(fullAddress, wrong);
        }
        return fault switch
        {
            WriteFault.AnswerLost or WriteFault.NeverThere => throw new TimeoutException("The car didn't answer."),
            WriteFault.AnswerWrong => wrong,
            _ => Get(fullAddress, bytes.Length),
        };
    }

    // In every test: only the session number or the user's changes are ever written, and only
    // while the user has writing on.
    private void CheckWriteIsAllowed(uint address, byte[] bytes)
    {
        Assert.NotNull(State);
        if (address == PatchedRom.RamAt + PatchMarker.SessionNumberAt)
        {
            Assert.Equal(4, bytes.Length);
            Assert.StartsWith("Writing is being turned on", State().WritingText);
            return;
        }

        Assert.Equal("on", State().Writing);
        Assert.InRange(bytes.Length, 4, 32);
        Assert.Equal(0u, address % 4);
        Assert.Equal(0, bytes.Length % 4);
        (uint start, uint length)[] tables = [(PatchedRom.TimingRamAt, 16), (PatchedRom.FuelRamAt, 80), (PatchedRom.BoostRamAt, 32)];
        Assert.Contains(tables, table => address >= table.start && address + bytes.Length <= table.start + table.length);
        if (address + bytes.Length == PatchedRom.FuelRamAt)
        {
            Assert.Equal(0, bytes[^1]); // the filling after timing's 15 bytes
        }
    }

    public void StartFastPolling(IReadOnlyList<int> addresses) => throw new NotSupportedException();

    public byte[] ReadNextFastPoll() => throw new NotSupportedException();

    public void StopFastPolling() => throw new NotSupportedException();

    public void Dispose() => throw new NotSupportedException();
}
