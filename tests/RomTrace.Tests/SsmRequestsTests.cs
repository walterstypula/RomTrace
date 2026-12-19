using RomTrace.Core;

namespace RomTrace.Tests;

/// <summary>
/// Asking the ECU to read and write, the way every cable does, with a pretend cable.
/// </summary>
public sealed class SsmRequestsTests
{
    private const byte ReadAnswer = 0xE8;
    private const byte WriteAnswer = 0xF0;

    private readonly List<byte[]> _sent = [];

    // Sends nothing: notes the request, and reads this packet as what the ECU answered, after the echo.
    private Func<byte[], byte[]> CableThatAnswers(byte[] packet) => request =>
    {
        _sent.Add(request);
        return SsmPacket.ReadResponse(new MemoryStream([.. request, .. packet]), request);
    };

    private static byte[] Answer(byte command, params byte[] data)
    {
        byte[] packet = [0x80, 0xF0, 0x10, (byte)(data.Length + 1), command, .. data];
        return [.. packet, SsmPacket.Checksum(packet)];
    }

    [Fact]
    public void AWrite_SendsTheAddressAndTheBytes_AndReturnsWhatTheEcuReadBack()
    {
        byte[] readBack = SsmRequests.WriteBlock(CableThatAnswers(Answer(WriteAnswer, 0x11, 0x22)), 0x123456, [0x11, 0x22]);

        Assert.Equal([0x11, 0x22], readBack);
        // Length 6: the command, 3 address bytes and 2 of data. The checksum is the low byte of the sum.
        Assert.Equal([0x80, 0x10, 0xF0, 0x06, 0xB0, 0x12, 0x34, 0x56, 0x11, 0x22, 0x05], Assert.Single(_sent));
    }

    [Fact]
    public void AReadBackThatDiffers_IsReturnedAsItIs()
    {
        byte[] readBack = SsmRequests.WriteBlock(CableThatAnswers(Answer(WriteAnswer, 0x11, 0x99)), 0x100, [0x11, 0x22]);

        Assert.Equal([0x11, 0x99], readBack);
        Assert.Single(_sent);
    }

    public static TheoryData<string, byte[]> BadAnswers()
    {
        byte[] wrongChecksum = Answer(WriteAnswer, 0x11, 0x22);
        wrongChecksum[^1]++;
        return new TheoryData<string, byte[]>
        {
            { "another command's answer", Answer(ReadAnswer, 0x11, 0x22) },
            { "a byte short", Answer(WriteAnswer, 0x11) },
            { "a byte too many", Answer(WriteAnswer, 0x11, 0x22, 0x33) },
            { "no bytes", Answer(WriteAnswer) },
            { "a wrong checksum", wrongChecksum },
        };
    }

    [Theory]
    [MemberData(nameof(BadAnswers))]
    public void ABadAnswerToAWrite_Throws_AndItsNotSentAgain(string what, byte[] answer)
    {
        Exception? thrown = Record.Exception(() => SsmRequests.WriteBlock(CableThatAnswers(answer), 0x100, [0x11, 0x22]));

        Assert.True(thrown is InvalidDataException, $"After {what} it gave {thrown}.");
        Assert.Single(_sent);
    }

    [Fact]
    public void NoAnswerToAWrite_Throws_AndItsNotSentAgain()
    {
        Func<byte[], byte[]> silentCable = request =>
        {
            _sent.Add(request);
            throw new TimeoutException("made up");
        };

        Assert.Throws<TimeoutException>(() => SsmRequests.WriteBlock(silentCable, 0x100, [0x11]));

        Assert.Single(_sent);
    }

    [Theory]
    [InlineData(0x100, 0)]
    [InlineData(0x100, 252)]
    [InlineData(-1, 1)]
    [InlineData(0x1000000, 1)]
    [InlineData(0xFFFFFF, 2)] // the second byte would be past the end
    public void ABlockThatCantBeSent_IsRefusedBeforeSending(int address, int count)
    {
        Assert.ThrowsAny<ArgumentException>(() => SsmRequests.WriteBlock(CableThatAnswers(Answer(WriteAnswer)), address, new byte[count]));

        Assert.Empty(_sent);
    }

    [Fact]
    public void TheLongestBlock_AndTheLastAddress_CanBeSent()
    {
        byte[] block = new byte[SsmPacket.MaxBytesPerWrite];
        SsmRequests.WriteBlock(CableThatAnswers(Answer(WriteAnswer, block)), 0x100, block);
        SsmRequests.WriteBlock(CableThatAnswers(Answer(WriteAnswer, 7)), 0xFFFFFF, [7]);

        Assert.Equal(255, _sent[0][3]); // the length byte is full
        Assert.Equal(2, _sent.Count);
    }

    [Fact]
    public void ALongRead_IsSplitIntoRequests_AndItsBytesKeepTheirOrder()
    {
        // Answers each address with its own low byte.
        Func<byte[], byte[]> cable = request =>
        {
            _sent.Add(request);
            var values = new List<byte>();
            for (int i = 8; i < request.Length - 1; i += 3)
            {
                values.Add(request[i]);
            }
            return values.ToArray();
        };
        int[] addresses = Enumerable.Range(0, SsmPacket.MaxAddressesPerRequest + 1).ToArray();

        byte[] bytes = SsmRequests.ReadAddresses(cable, addresses);

        Assert.Equal(addresses.Select(address => (byte)address), bytes);
        Assert.Equal(2, _sent.Count);
    }

    [Fact]
    public void AReadAnswerOfTheWrongLength_Throws()
    {
        Assert.Throws<InvalidDataException>(() => SsmRequests.ReadAddresses(CableThatAnswers(Answer(ReadAnswer, 1)), [0x100, 0x101]));
    }
}
