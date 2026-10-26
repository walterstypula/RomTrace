using System.Diagnostics;

namespace SsmLogger.Core;

/// <summary>
/// A pretend ECU, so you can run and debug the app without a car.
/// </summary>
public sealed class SimulatedEcuConnection : IEcuConnection
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int[]? _fastPollAddresses; // null unless fast polling

    public EcuInfo ReadEcuInfo()
    {
        // A real SSM ID and ROM ID (2F12785206 has extended parameters in logger.json), then every "supported" bit set.
        byte[] data = [0xA2, 0x10, 0x11, 0x2F, 0x12, 0x78, 0x52, 0x06, .. Enumerable.Repeat((byte)0xFF, 48)];
        return EcuInfo.FromInitResponse(data);
    }

    public byte[] ReadAddresses(IReadOnlyList<int> addresses)
    {
        // Be about as slow as the real thing: at 4800 baud each byte takes ~2 ms, and a
        // request plus its response is about 13 bytes plus 4 per address.
        Thread.Sleep(2 * (13 + 4 * addresses.Count));
        return MakeValues(addresses);
    }

    public void StartFastPolling(IReadOnlyList<int> addresses)
    {
        _fastPollAddresses = addresses.ToArray();
    }

    public byte[] ReadNextFastPoll()
    {
        int[] addresses = _fastPollAddresses ?? throw new InvalidOperationException("Call StartFastPolling first.");

        // Only the ECU's answer travels now: about 6 bytes plus 1 per address, ~2 ms each.
        Thread.Sleep(2 * (6 + addresses.Length));
        return MakeValues(addresses);
    }

    public void StopFastPolling()
    {
        _fastPollAddresses = null;
    }

    public void Dispose()
    {
    }

    private byte[] MakeValues(IReadOnlyList<int> addresses)
    {
        double seconds = _clock.Elapsed.TotalSeconds;
        var values = new byte[addresses.Count];
        for (int i = 0; i < values.Length; i++)
        {
            // A slow wave between 32 and 96, different for each address, so the numbers move
            // on screen. That range gives believable values, e.g. 2000-6000 rpm.
            values[i] = (byte)(64 + 32 * Math.Sin(seconds + addresses[i]));
        }

        return values;
    }
}
