using RomTrace.Core;

namespace RomTrace.Tests;

/// <summary>
/// A pretend ECU behind a cable whose driver can be told not to come back from its calls, until
/// it's let go.
/// </summary>
internal sealed class StuckCable : IEcuConnection
{
    private readonly SimulatedEcuConnection _simulator = new();
    private readonly ManualResetEventSlim _comesBack = new(initialState: true);
    private int _writes;

    public bool StuckWhenClosing { get; set; }

    public int Writes => Volatile.Read(ref _writes);

    public ManualResetEventSlim Closed { get; } = new();

    public void GetStuck() => _comesBack.Reset();

    public void LetGo() => _comesBack.Set();

    /// <summary>
    /// Connects, like a cable in the Cable list does.
    /// </summary>
    public IEcuConnection Open()
    {
        _comesBack.Wait();
        return this;
    }

    public EcuInfo ReadEcuInfo()
    {
        _comesBack.Wait();
        return _simulator.ReadEcuInfo();
    }

    public byte[] ReadAddresses(IReadOnlyList<int> addresses)
    {
        _comesBack.Wait();
        return _simulator.ReadAddresses(addresses);
    }

    public byte[] WriteBlock(int address, byte[] bytes)
    {
        _comesBack.Wait();
        Interlocked.Increment(ref _writes);
        return bytes;
    }

    public void StartFastPolling(IReadOnlyList<int> addresses)
    {
        _comesBack.Wait();
        _simulator.StartFastPolling(addresses);
    }

    public byte[] ReadNextFastPoll()
    {
        _comesBack.Wait();
        return _simulator.ReadNextFastPoll();
    }

    public void StopFastPolling()
    {
        _comesBack.Wait();
        _simulator.StopFastPolling();
    }

    public void Dispose()
    {
        if (StuckWhenClosing)
        {
            _comesBack.Reset();
        }
        _comesBack.Wait();
        Closed.Set();
    }
}
