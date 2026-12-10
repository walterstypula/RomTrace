namespace RomTrace.RomEditor.Tests;

public class StorageTypeTests
{
    [Theory]
    [InlineData("uint8", "big", new byte[] { 0xFE }, 254)]
    [InlineData("int8", null, new byte[] { 0xFE }, -2)]
    [InlineData("uint16", "big", new byte[] { 0x12, 0x34 }, 0x1234)]
    [InlineData("uint16", "little", new byte[] { 0x34, 0x12 }, 0x1234)]
    [InlineData("int16", "big", new byte[] { 0xFF, 0xCE }, -50)]
    [InlineData("int16", "little", new byte[] { 0xCE, 0xFF }, -50)]
    [InlineData("uint32", "big", new byte[] { 0x5A, 0xA5, 0xA5, 0x5A }, 0x5AA5A55A)]
    [InlineData("int32", "little", new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, -1)]
    [InlineData("float", "big", new byte[] { 0x40, 0x50, 0x00, 0x00 }, 3.25)]
    [InlineData("float", "little", new byte[] { 0x40, 0x50, 0x00, 0x00 }, 3.25)] // floats are big endian whatever it says
    public void ReadAndWrite_EveryTypeInBothEndians(string type, string? endian, byte[] bytes, double number)
    {
        StorageType storage = StorageType.Parse(type, endian);

        byte[] padded = [0xAA, .. bytes, 0xAA]; // a byte either side, to check it reads in the right place
        Assert.Equal(number, storage.Read(padded, 1));
        Assert.Equal(bytes, storage.ToBytes(number));
        Assert.Equal(bytes.Length, storage.Size);
    }

    [Fact]
    public void Parse_WithNothingGiven_IsOneUnsignedByte()
    {
        StorageType storage = StorageType.Parse(null, null);

        Assert.Equal("uint8", storage.Name);
        Assert.True(storage.BigEndian);
    }

    [Theory]
    [InlineData("bloblist", null)]
    [InlineData("uint8", "middle")]
    public void Parse_UnknownTypeOrEndian_Throws(string type, string? endian)
    {
        Assert.Throws<FormatException>(() => StorageType.Parse(type, endian));
    }

    [Fact]
    public void Parse_ALongUnknownType_IsCutShortInTheMessage()
    {
        string longType = new string('t', 100);

        var ex = Assert.Throws<FormatException>(() => StorageType.Parse(longType, null));

        Assert.Equal($"storagetype=\"{new string('t', 40)}...\" isn't a type RomTrace knows.", ex.Message);
    }

    [Fact]
    public void Parse_ALongUnknownEndian_IsCutShortInTheMessage()
    {
        string longEndian = new string('e', 100);

        var ex = Assert.Throws<FormatException>(() => StorageType.Parse("uint16", longEndian));

        Assert.Equal($"endian=\"{new string('e', 40)}...\" should be big or little.", ex.Message);
    }

    [Theory]
    [InlineData("uint8", 12.5, 13, false)]
    [InlineData("uint8", 300, 255, true)]
    [InlineData("uint8", -1, 0, true)]
    [InlineData("int16", -40000, -32768, true)]
    [InlineData("int8", -2.4, -2, false)]
    public void Fit_RoundsAndClamps(string type, double number, double expected, bool expectClamped)
    {
        double fitted = StorageType.Parse(type, null).Fit(number, out bool clamped);

        Assert.Equal(expected, fitted);
        Assert.Equal(expectClamped, clamped);
    }

    [Fact]
    public void Fit_Float_RoundsToWhatAFloatHolds()
    {
        double fitted = StorageType.Parse("float", null).Fit(0.1, out bool clamped);

        Assert.Equal((double)0.1f, fitted);
        Assert.False(clamped);
    }
}
