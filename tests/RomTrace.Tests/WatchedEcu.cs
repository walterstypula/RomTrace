using System.Collections.Concurrent;
using RomTrace.Core;

namespace RomTrace.Tests;

/// <summary>
/// The simulator, noting every way the connection is used that a real cable couldn't take: by two
/// threads at once, after it's closed, or with a request while the ECU is fast polling.
/// </summary>
internal sealed class WatchedEcu : IEcuConnection
{
    private readonly SimulatedEcuConnection _simulator = new();
    private int _inUse; // how many calls are running now
    private volatile bool _closed;
    private volatile bool _fastPolling;
    private int _fastPollStarts;

    public ConcurrentQueue<string> Mistakes { get; } = new();

    public bool Closed => _closed;

    public int FastPollStarts => Volatile.Read(ref _fastPollStarts);

    public EcuInfo ReadEcuInfo() => Use(_simulator.ReadEcuInfo);

    public byte[] ReadAddresses(IReadOnlyList<int> addresses)
    {
        NoteARequestWhileFastPolling();
        return Use(() => _simulator.ReadAddresses(addresses));
    }

    public byte[] WriteBlock(int address, byte[] bytes)
    {
        NoteARequestWhileFastPolling();
        return Use(() => _simulator.WriteBlock(address, bytes));
    }

    public void StartFastPolling(IReadOnlyList<int> addresses) => Use(() =>
    {
        Interlocked.Increment(ref _fastPollStarts);
        _fastPolling = true;
        _simulator.StartFastPolling(addresses);
        return true;
    });

    public byte[] ReadNextFastPoll() => Use(_simulator.ReadNextFastPoll);

    public void StopFastPolling() => Use(() =>
    {
        _fastPolling = false;
        _simulator.StopFastPolling();
        return true;
    });

    public void Dispose() => Use(() => _closed = true);

    private void NoteARequestWhileFastPolling()
    {
        if (_fastPolling)
        {
            Mistakes.Enqueue("a request while fast polling");
        }
    }

    private T Use<T>(Func<T> call)
    {
        if (_closed)
        {
            Mistakes.Enqueue("used after it was closed");
        }
        if (Interlocked.Increment(ref _inUse) > 1)
        {
            Mistakes.Enqueue("used by two threads at once");
        }
        try
        {
            return call();
        }
        finally
        {
            Interlocked.Decrement(ref _inUse);
        }
    }
}
