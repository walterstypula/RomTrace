using SsmLogger.Core;

namespace SsmLogger.Tests;

public class SsmPacketTests
{
    [Fact]
    public void EcuInitRequest_IsTheWellKnownPacket()
    {
        Assert.Equal([0x80, 0x10, 0xF0, 0x01, 0xBF, 0x40], SsmPacket.CreateEcuInitRequest());
    }

    [Fact]
    public void ReadAddressesRequest_HasThreeBytesPerAddress()
    {
        byte[] request = SsmPacket.CreateReadAddressesRequest([0x000102, 0x000104]);

        Assert.Equal(
            [0x80, 0x10, 0xF0, 0x08, 0xA8, 0x00, 0x00, 0x01, 0x02, 0x00, 0x01, 0x04, 0x38],
            request);
    }

    [Fact]
    public void FastPollRequest_AsksTheEcuToKeepAnswering()
    {
        byte[] request = SsmPacket.CreateFastPollRequest([0x000102, 0x000104]);

        // The same as a normal read request, but 0x01 after the command, and so a checksum one higher.
        Assert.Equal(
            [0x80, 0x10, 0xF0, 0x08, 0xA8, 0x01, 0x00, 0x01, 0x02, 0x00, 0x01, 0x04, 0x39],
            request);
    }

    [Fact]
    public void ReadResponseWithoutEcho_ReadsTheAnswersOneAfterAnother()
    {
        // Fast polling: the echo of our request, then answer after answer from the ECU.
        byte[] request = SsmPacket.CreateFastPollRequest([0x000102, 0x000104]);
        var stream = new MemoryStream([.. request, .. BuildResponse(0xE8, 0x7A, 0x0B), .. BuildResponse(0xE8, 0x7B, 0x0C)]);

        SsmPacket.ReadEcho(stream, request);

        Assert.Equal([0x7A, 0x0B], SsmPacket.ReadResponseWithoutEcho(stream, request));
        Assert.Equal([0x7B, 0x0C], SsmPacket.ReadResponseWithoutEcho(stream, request));
    }

    [Fact]
    public void TakePacket_TwoPacketsTogether_TakesTheFirst_AndLeavesTheSecond()
    {
        byte[] first = BuildResponse(0xE8, 0x7A);
        byte[] second = BuildResponse(0xE8, 0x7B);
        List<byte> bytes = [.. first, .. second];

        Assert.Equal(first, SsmPacket.TakePacket(bytes));
        Assert.Equal(second, SsmPacket.TakePacket(bytes));
        Assert.Empty(bytes);
    }

    [Fact]
    public void TakePacket_PacketNotAllThereYet_WaitsForTheRest()
    {
        byte[] packet = BuildResponse(0xE8, 0x7A, 0x0B);
        List<byte> bytes = [.. packet[..5]];

        Assert.Null(SsmPacket.TakePacket(bytes));
        Assert.Equal(5, bytes.Count); // left alone

        bytes.AddRange(packet[5..]); // the rest arrives
        Assert.Equal(packet, SsmPacket.TakePacket(bytes));
    }

    [Fact]
    public void TakePacket_PacketThenStartOfTheNext_KeepsTheStartForLater()
    {
        byte[] first = BuildResponse(0xE8, 0x7A);
        byte[] second = BuildResponse(0xE8, 0x7B);
        List<byte> bytes = [.. first, .. second[..3]];

        Assert.Equal(first, SsmPacket.TakePacket(bytes));
        Assert.Equal(second[..3], bytes);
        Assert.Null(SsmPacket.TakePacket(bytes)); // not even a whole header yet
    }

    [Fact]
    public void ReadResponse_SkipsTheEchoAndReturnsTheData()
    {
        byte[] request = SsmPacket.CreateReadAddressesRequest([0x000102, 0x000104]);
        byte[] response = BuildResponse(0xE8, 0x7A, 0x0B);
        var stream = new MemoryStream([.. request, .. response]);

        byte[] data = SsmPacket.ReadResponse(stream, request);

        Assert.Equal([0x7A, 0x0B], data);
    }

    [Fact]
    public void ReadResponse_BadChecksum_Throws()
    {
        byte[] request = SsmPacket.CreateReadAddressesRequest([0x000102]);
        byte[] response = BuildResponse(0xE8, 0x7A);
        response[^1]++;
        var stream = new MemoryStream([.. request, .. response]);

        var error = Assert.Throws<InvalidDataException>(() => SsmPacket.ReadResponse(stream, request));
        Assert.Contains(SsmPacket.ToHex(response), error.Message); // so the application log shows the bad bytes
    }

    [Fact]
    public void ParseResponse_WrongCommand_ThrowsWithTheBytes()
    {
        byte[] request = SsmPacket.CreateReadAddressesRequest([0x000102]);
        byte[] response = BuildResponse(0xFF, 0x7A); // the answer to an init request, not to a read

        var error = Assert.Throws<InvalidDataException>(() => SsmPacket.ParseResponse(response, request));
        Assert.Contains(SsmPacket.ToHex(response), error.Message);
    }

    [Fact]
    public void ToHex_PutsASpaceBetweenEachByte()
    {
        Assert.Equal("80 10 F0 0A", SsmPacket.ToHex([0x80, 0x10, 0xF0, 0x0A]));
    }

    [Fact]
    public void ReadResponse_WrongEcho_Throws()
    {
        byte[] request = SsmPacket.CreateReadAddressesRequest([0x000102]);
        byte[] otherRequest = SsmPacket.CreateReadAddressesRequest([0x000103]);
        var stream = new MemoryStream([.. otherRequest, .. BuildResponse(0xE8, 0x7A)]);

        Assert.Throws<InvalidDataException>(() => SsmPacket.ReadResponse(stream, request));
    }

    [Fact]
    public void ReadResponse_MissingBytes_Throws()
    {
        byte[] request = SsmPacket.CreateEcuInitRequest();
        var stream = new MemoryStream(request); // echo only, no response

        Assert.Throws<EndOfStreamException>(() => SsmPacket.ReadResponse(stream, request));
    }

    [Fact]
    public void ParseResponse_ReturnsTheData()
    {
        byte[] request = SsmPacket.CreateReadAddressesRequest([0x000102, 0x000104]);

        Assert.Equal([0x7A, 0x0B], SsmPacket.ParseResponse(BuildResponse(0xE8, 0x7A, 0x0B), request));
    }

    [Fact]
    public void ParseResponse_WrongLength_Throws()
    {
        byte[] request = SsmPacket.CreateReadAddressesRequest([0x000102]);
        byte[] response = [.. BuildResponse(0xE8, 0x7A), 0x00];

        Assert.Throws<InvalidDataException>(() => SsmPacket.ParseResponse(response, request));
    }

    [Fact]
    public void ParseResponse_WrongCommand_Throws()
    {
        byte[] request = SsmPacket.CreateReadAddressesRequest([0x000102]);

        Assert.Throws<InvalidDataException>(() => SsmPacket.ParseResponse(BuildResponse(0xFF, 0x7A), request));
    }

    private static byte[] BuildResponse(byte command, params byte[] data)
    {
        byte[] packet = [0x80, 0xF0, 0x10, (byte)(data.Length + 1), command, .. data];
        return [.. packet, SsmPacket.Checksum(packet)];
    }
}
