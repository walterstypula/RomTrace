namespace SsmLogger.Core;

/// <summary>
/// A connection to the ECU: either a real cable (serial or J2534) or a pretend ECU for testing
/// at your desk.
/// </summary>
/// <remarks>
/// These methods BLOCK until the ECU answers, which takes 50-200 ms at 4800 baud.
/// Run them on a background thread, with Task.Run.
/// </remarks>
public interface IEcuConnection : IDisposable
{
    EcuInfo ReadEcuInfo();

    /// <summary>
    /// Reads one byte from each address. The bytes come back in the same order as the addresses.
    /// </summary>
    byte[] ReadAddresses(IReadOnlyList<int> addresses);

    /// <summary>
    /// Starts fast polling: asks the ECU to keep sending these addresses, over and over, until
    /// <see cref="StopFastPolling"/>. Get each answer with <see cref="ReadNextFastPoll"/>.
    /// At most <see cref="SsmPacket.MaxAddressesPerRequest"/> addresses.
    /// </summary>
    void StartFastPolling(IReadOnlyList<int> addresses);

    /// <summary>
    /// While fast polling, waits for the ECU's next answer. The bytes come back in the same
    /// order as the addresses given to <see cref="StartFastPolling"/>.
    /// </summary>
    byte[] ReadNextFastPoll();

    /// <summary>
    /// Tells the ECU to stop fast polling, and throws away the answers it already sent, so the
    /// line is quiet for the next request.
    /// </summary>
    void StopFastPolling();
}
