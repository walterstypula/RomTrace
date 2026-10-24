namespace SsmLogger.Core;

/// <summary>
/// A connection to the ECU: either a real cable (<see cref="SerialEcuConnection"/>)
/// or a pretend ECU for testing at your desk (<see cref="SimulatedEcuConnection"/>).
/// </summary>
/// <remarks>
/// These methods BLOCK until the ECU answers, which takes 50-200 ms at 4800 baud.
/// Never call them on the UI thread. Wrap them in Task.Run, or let
/// <see cref="LiveDataReader"/> do it for you.
/// </remarks>
public interface IEcuConnection : IDisposable
{
    EcuInfo ReadEcuInfo();

    /// <summary>
    /// Reads one byte from each address. The bytes come back in the same order as the addresses.
    /// </summary>
    byte[] ReadAddresses(IReadOnlyList<int> addresses);
}
