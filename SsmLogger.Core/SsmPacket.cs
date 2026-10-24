namespace SsmLogger.Core;

/// <summary>
/// Builds and reads SSM (Subaru Select Monitor) packets.
/// </summary>
/// <remarks>
/// Every SSM packet looks like this:
///
///     0x80  destination  source  length  command  data...  checksum
///
/// - destination / source: 0x10 = the ECU, 0xF0 = us (the "tester")
/// - length:   number of bytes from 'command' up to, but not including, the checksum
/// - checksum: the low byte of the sum of every byte before it
///
/// The cable and the ECU share a single wire (the K-line), so every request we
/// send is echoed straight back to us before the ECU's response arrives.
/// </remarks>
public static class SsmPacket
{
    private const byte Header = 0x80;
    private const byte Ecu = 0x10;
    private const byte Tester = 0xF0;

    private const byte EcuInitCommand = 0xBF;
    private const byte ReadAddressesCommand = 0xA8;

    /// <summary>
    /// The most addresses one read request can hold. Each address takes 3 bytes and
    /// the length byte can't go past 255.
    /// </summary>
    public const int MaxAddressesPerRequest = 84;

    /// <summary>
    /// "Who are you?" The ECU answers with its ID and a list of what it supports.
    /// </summary>
    public static byte[] CreateEcuInitRequest() => Create(EcuInitCommand, []);

    /// <summary>
    /// Asks the ECU for one byte from each of the given memory addresses.
    /// </summary>
    public static byte[] CreateReadAddressesRequest(IReadOnlyList<int> addresses)
    {
        if (addresses.Count == 0 || addresses.Count > MaxAddressesPerRequest)
        {
            throw new ArgumentOutOfRangeException(nameof(addresses), $"A request must have 1 to {MaxAddressesPerRequest} addresses.");
        }

        // 0x00 means "answer once". (0x01 would make the ECU repeat the answer until interrupted.)
        var data = new List<byte> { 0x00 };
        foreach (int address in addresses)
        {
            // Addresses are 3 bytes, most significant byte first.
            data.Add((byte)(address >> 16));
            data.Add((byte)(address >> 8));
            data.Add((byte)address);
        }

        return Create(ReadAddressesCommand, data);
    }

    /// <summary>
    /// Reads the echo of <paramref name="request"/>, then the ECU's response, from the stream.
    /// Returns the response data: everything after the command byte, without the checksum.
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes were not a valid response to the request.</exception>
    /// <exception cref="TimeoutException">The stream timed out waiting for bytes.</exception>
    public static byte[] ReadResponse(Stream stream, byte[] request)
    {
        // 1. Our own request comes back first. Check it, then ignore it.
        byte[] echo = new byte[request.Length];
        stream.ReadExactly(echo);
        if (!echo.AsSpan().SequenceEqual(request))
        {
            throw new InvalidDataException($"Expected an echo of our request but got {Convert.ToHexString(echo)}.");
        }

        // 2. The response header: 0x80, destination (us), source (the ECU), length.
        byte[] header = new byte[4];
        stream.ReadExactly(header);
        CheckHeader(header);

        // 3. The rest of the response: command, data..., checksum.
        byte[] rest = new byte[header[3] + 1];
        stream.ReadExactly(rest);

        return ParseResponse([.. header, .. rest], request);
    }

    /// <summary>
    /// Checks a complete response packet (from 0x80 to the checksum) and returns its data:
    /// everything after the command byte, without the checksum.
    /// </summary>
    /// <exception cref="InvalidDataException">The packet was not a valid response to the request.</exception>
    public static byte[] ParseResponse(byte[] packet, byte[] request)
    {
        CheckHeader(packet);
        if (packet.Length != 4 + packet[3] + 1)
        {
            throw new InvalidDataException($"Response {Convert.ToHexString(packet)} is the wrong length.");
        }

        if (packet[^1] != Checksum(packet[..^1]))
        {
            throw new InvalidDataException("Response checksum is wrong.");
        }

        // The ECU answers a command by adding 0x40 to it: 0xA8 -> 0xE8, 0xBF -> 0xFF.
        byte expectedCommand = (byte)(request[4] | 0x40);
        if (packet[4] != expectedCommand)
        {
            throw new InvalidDataException($"Expected response command {expectedCommand:X2} but got {packet[4]:X2}.");
        }

        return packet[5..^1];
    }

    /// <summary>
    /// The low byte of the sum of all the bytes.
    /// </summary>
    public static byte Checksum(IEnumerable<byte> bytes) => (byte)bytes.Sum(b => b);

    // 0x80, to us, from the ECU, and a length of at least 1 (the command byte).
    private static void CheckHeader(byte[] packet)
    {
        if (packet.Length < 4 || packet[0] != Header || packet[1] != Tester || packet[2] != Ecu || packet[3] == 0)
        {
            throw new InvalidDataException($"Unexpected response header {Convert.ToHexString(packet.AsSpan(0, Math.Min(4, packet.Length)))}.");
        }
    }

    private static byte[] Create(byte command, IReadOnlyCollection<byte> data)
    {
        var packet = new List<byte> { Header, Ecu, Tester, (byte)(data.Count + 1), command };
        packet.AddRange(data);
        packet.Add(Checksum(packet));
        return packet.ToArray();
    }
}
