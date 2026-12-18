using RomTrace.Core;
using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// A pretend car that answers at once from its RAM. A test can spoil its answers. Anything but a
/// plain read fails the test.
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
    }

    public void Put(uint fullAddress, params byte[] bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            _ram[(int)((fullAddress + i) & 0xFFFFFF)] = bytes[i];
        }
    }

    public byte[] ReadAddresses(IReadOnlyList<int> addresses)
    {
        Requests.Add(addresses.ToArray());
        WhileAsked?.Invoke();
        byte[] answer = addresses.Select(address => _ram.GetValueOrDefault(address)).ToArray();
        return Spoilers.TryDequeue(out Func<byte[], byte[]>? spoil) ? spoil(answer) : answer;
    }

    public EcuInfo ReadEcuInfo() => throw new NotSupportedException();

    public void StartFastPolling(IReadOnlyList<int> addresses) => throw new NotSupportedException();

    public byte[] ReadNextFastPoll() => throw new NotSupportedException();

    public void StopFastPolling() => throw new NotSupportedException();

    public void Dispose() => throw new NotSupportedException();
}
