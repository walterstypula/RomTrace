using System.Runtime.InteropServices;

namespace J2534.Tests;

/// <summary>
/// There's no J2534 cable on a build machine, so these check what can be checked without one.
/// </summary>
public class PassThruTests
{
    [Fact]
    public void Structures_MatchTheSizesInTheJ2534Header()
    {
        // PASSTHRU_MSG: six 4-byte numbers and 4128 data bytes.
        Assert.Equal(6 * 4 + 4128, Marshal.SizeOf<PassThruMsg>());

        // SCONFIG: two 4-byte numbers.
        Assert.Equal(8, Marshal.SizeOf<SConfig>());

        // SCONFIG_LIST: a 4-byte count and a pointer. In 64-bit programs the pointer is
        // 8 bytes and starts on an 8-byte boundary, so there are 4 bytes of padding.
        Assert.Equal(Environment.Is64BitProcess ? 16 : 8, Marshal.SizeOf<SConfigList>());
    }

    [Fact]
    public void PassThruMsg_Create_CopiesTheData()
    {
        PassThruMsg message = PassThruMsg.Create(Protocol.Iso9141, [0x80, 0x10, 0xF0]);

        Assert.Equal(Protocol.Iso9141, message.ProtocolId);
        Assert.Equal(3u, message.DataSize);
        Assert.Equal(4128, message.Data.Length);
        Assert.Equal([0x80, 0x10, 0xF0], message.GetData().ToArray());
    }

    [Fact]
    public void FindInstalled_DoesNotThrow()
    {
        // Returns whatever drivers this PC has (often none).
        Assert.NotNull(PassThruDevice.FindInstalled());
    }

    [Fact]
    public void PassThruApi_MissingDriver_Throws()
    {
        Assert.Throws<DllNotFoundException>(() => new PassThruApi(@"C:\does\not\exist\j2534.dll"));
    }
}
