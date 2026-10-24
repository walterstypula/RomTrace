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

        Assert.Throws<InvalidDataException>(() => SsmPacket.ReadResponse(stream, request));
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
