namespace RomTrace.PatchDataFinder.Tests;

public class FunctionFinderTests
{
    // Where the function is at a multiple of 4, the jump replaces 12 bytes, not 10.
    [Fact]
    public void TheOldestEcusBlockWrite_IsFoundToo()
    {
        var bytes = new byte[0x100];
        MadeUpRom.WriteHex(bytes, 0x40, "2FE6E3002FD62FC62FB6EB03");

        var found = FunctionFinder.FindBlockWrite(new Rom(bytes));

        Assert.Equal(0x40u, found!.Address);
        Assert.Equal("2FE6E3002FD62FC62FB6EB03", Convert.ToHexString(found.Holds));
    }
}
