namespace RomTrace.Core;

/// <summary>
/// A connection to the ECU: either through a real cable or to a pretend ECU for testing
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
    /// Writes a block of bytes to the ECU's memory, the first at <paramref name="address"/> and
    /// the rest after it. Returns the bytes the ECU read back from there afterwards, which may not
    /// be the ones sent: the caller compares them.
    /// </summary>
    /// <remarks>
    /// The block is sent once, and never again by the connection itself. After a bad answer, or
    /// none, the ECU may or may not have taken it, so the caller decides what to do. Not while
    /// fast polling.
    /// </remarks>
    /// <param name="address">at most 3 bytes long, as that's all that's sent</param>
    /// <param name="bytes">1 to <see cref="SsmPacket.MaxBytesPerWrite"/> bytes</param>
    /// <exception cref="ArgumentException">the block can't be sent, so nothing was</exception>
    /// <exception cref="InvalidDataException">the ECU's answer was bad</exception>
    /// <exception cref="TimeoutException">the ECU didn't answer</exception>
    byte[] WriteBlock(int address, byte[] bytes);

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
