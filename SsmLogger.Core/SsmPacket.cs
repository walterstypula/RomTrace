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

    // The first data byte of a read request: how often the ECU should answer it.
    private const byte AnswerOnce = 0x00;
    private const byte KeepAnswering = 0x01;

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
    public static byte[] CreateReadAddressesRequest(IReadOnlyList<int> addresses) =>
        CreateReadAddresses(AnswerOnce, addresses);

    /// <summary>
    /// Fast polling: like <see cref="CreateReadAddressesRequest"/>, but the ECU keeps sending
    /// fresh answers, one after another, until it's interrupted (see
    /// <see cref="IEcuConnection.StopFastPolling"/>). Only the answers travel, not a request for
    /// each one, so this is several times faster.
    /// </summary>
    public static byte[] CreateFastPollRequest(IReadOnlyList<int> addresses) =>
        CreateReadAddresses(KeepAnswering, addresses);

    /// <summary>
    /// Ends fast polling through a J2534 cable: something sent on the line interrupts the ECU.
    /// RomRaider sends these through J2534: 20 zeros, which can't be mistaken for a request.
    /// (A serial cable sends a line break instead; see <see cref="SerialEcuConnection.StopFastPolling"/>.)
    /// </summary>
    public static byte[] CreateStopFastPolling() => new byte[20];

    private static byte[] CreateReadAddresses(byte answerHowOften, IReadOnlyList<int> addresses)
    {
        if (addresses.Count == 0 || addresses.Count > MaxAddressesPerRequest)
        {
            throw new ArgumentOutOfRangeException(nameof(addresses), $"A request must have 1 to {MaxAddressesPerRequest} addresses.");
        }

        var data = new List<byte> { answerHowOften };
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
        ReadEcho(stream, request);
        return ReadResponseWithoutEcho(stream, request);
    }

    /// <summary>
    /// Reads the echo of <paramref name="request"/>: our own request comes back first. Checks it.
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes weren't our request.</exception>
    /// <exception cref="TimeoutException">The stream timed out waiting for bytes.</exception>
    public static void ReadEcho(Stream stream, byte[] request)
    {
        byte[] echo = new byte[request.Length];
        stream.ReadExactly(echo);
        if (!echo.AsSpan().SequenceEqual(request))
        {
            throw new InvalidDataException($"Expected an echo of our request but got {ToHex(echo)}.");
        }
    }

    /// <summary>
    /// Reads one response to <paramref name="request"/>, with no echo in front of it: after
    /// <see cref="ReadEcho"/>, or the next answer while fast polling. Returns the response
    /// data: everything after the command byte, without the checksum.
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes were not a valid response to the request.</exception>
    /// <exception cref="TimeoutException">The stream timed out waiting for bytes.</exception>
    public static byte[] ReadResponseWithoutEcho(Stream stream, byte[] request)
    {
        // 1. The response header: 0x80, destination (us), source (the ECU), length.
        byte[] header = new byte[4];
        stream.ReadExactly(header);
        CheckHeader(header);

        // 2. The rest of the response: command, data..., checksum.
        byte[] rest = new byte[header[3] + 1];
        stream.ReadExactly(rest);

        return ParseResponse([.. header, .. rest], request);
    }

    /// <summary>
    /// If <paramref name="bytes"/> starts with a whole packet (4 header bytes, then the number
    /// of bytes in header[3], then a checksum), takes it off the front and returns it. Anything
    /// after it stays in the list. Returns null, and leaves the list alone, if the packet isn't
    /// all there yet.
    /// </summary>
    /// <remarks>
    /// For bytes that arrive in pieces that don't match the packets: one piece may hold the end
    /// of one packet and the start of the next. It doesn't check the packet; see <see cref="ParseResponse"/>.
    /// </remarks>
    public static byte[]? TakePacket(List<byte> bytes)
    {
        if (bytes.Count < 4)
        {
            return null; // not even the whole header yet
        }

        int length = 4 + bytes[3] + 1;
        if (bytes.Count < length)
        {
            return null;
        }

        byte[] packet = bytes.GetRange(0, length).ToArray();
        bytes.RemoveRange(0, length);
        return packet;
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
            throw new InvalidDataException($"Response {ToHex(packet)} is the wrong length.");
        }

        if (packet[^1] != Checksum(packet[..^1]))
        {
            throw new InvalidDataException($"Response {ToHex(packet)} checksum is wrong.");
        }

        // The ECU answers a command by adding 0x40 to it: 0xA8 -> 0xE8, 0xBF -> 0xFF.
        byte expectedCommand = (byte)(request[4] | 0x40);
        if (packet[4] != expectedCommand)
        {
            throw new InvalidDataException($"Expected response command {expectedCommand:X2} but got {packet[4]:X2}, in {ToHex(packet)}.");
        }

        return packet[5..^1];
    }

    /// <summary>
    /// The low byte of the sum of all the bytes.
    /// </summary>
    public static byte Checksum(IEnumerable<byte> bytes) => (byte)bytes.Sum(b => b);

    /// <summary>
    /// The bytes in hex with a space between each, like "80 10 F0 01 BF 40", for the application log.
    /// </summary>
    public static string ToHex(byte[] bytes) => string.Join(" ", bytes.Select(b => b.ToString("X2")));

    // 0x80, to us, from the ECU, and a length of at least 1 (the command byte).
    private static void CheckHeader(byte[] packet)
    {
        if (packet.Length < 4 || packet[0] != Header || packet[1] != Tester || packet[2] != Ecu || packet[3] == 0)
        {
            throw new InvalidDataException($"Unexpected response header {ToHex(packet[..Math.Min(4, packet.Length)])}.");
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
