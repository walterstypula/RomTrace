namespace RomTrace.Core;

/// <summary>
/// Asks the ECU to read or write its memory, and checks that the answer is as long as it should be.
/// Every kind of cable asks the same way: only how a packet is sent differs, so each gives its own
/// way of sending one.
/// </summary>
public static class SsmRequests
{
    /// <summary>
    /// Reads one byte from each address. The bytes come back in the same order as the addresses.
    /// </summary>
    /// <param name="sendRequest">sends one request packet, and returns the data in the ECU's answer</param>
    /// <exception cref="InvalidDataException">the ECU's answer was bad</exception>
    public static byte[] ReadAddresses(Func<byte[], byte[]> sendRequest, IReadOnlyList<int> addresses)
    {
        // One request can only hold so many addresses, so a long list is split into several requests.
        var values = new List<byte>(addresses.Count);
        foreach (int[] chunk in addresses.Chunk(SsmPacket.MaxAddressesPerRequest))
        {
            byte[] request = SsmPacket.CreateReadAddressesRequest(chunk);
            values.AddRange(SendAndCheckLength(sendRequest, request, chunk.Length));
        }

        return values.ToArray();
    }

    /// <summary>
    /// Writes the bytes to the ECU's memory, and returns what the ECU read back, whether or not
    /// it's the same.
    /// </summary>
    /// <remarks>
    /// The request is sent once, whatever happens. After a bad answer, or none, nobody knows
    /// whether the ECU took the bytes, so only the caller can say what to do next.
    /// </remarks>
    /// <param name="sendRequest">sends one request packet, and returns the data in the ECU's answer</param>
    /// <exception cref="ArgumentException">the block can't be sent, so nothing was</exception>
    /// <exception cref="InvalidDataException">the ECU's answer was bad</exception>
    public static byte[] WriteBlock(Func<byte[], byte[]> sendRequest, int address, byte[] bytes)
    {
        byte[] request = SsmPacket.CreateWriteBlockRequest(address, bytes);
        return SendAndCheckLength(sendRequest, request, bytes.Length);
    }

    private static byte[] SendAndCheckLength(Func<byte[], byte[]> sendRequest, byte[] request, int expectedLength)
    {
        byte[] response = sendRequest(request);
        if (response.Length != expectedLength)
        {
            throw new InvalidDataException($"Expected {expectedLength} bytes but the ECU sent {response.Length}.");
        }
        return response;
    }
}
