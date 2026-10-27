using SsmLogger.Core;

namespace SsmLogger.Tests;

public class J2534EcuConnectionTests
{
    [Fact]
    public void MissingDriver_Throws()
    {
        Assert.Throws<DllNotFoundException>(() => new J2534EcuConnection(@"C:\does\not\exist\j2534.dll"));
    }

    [Fact]
    public void FindDevices_DoesNotThrow()
    {
        // Returns whatever SSM-capable J2534 drivers this PC has (often none).
        Assert.NotNull(J2534EcuConnection.FindDevices());
    }
}
