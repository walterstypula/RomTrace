namespace SsmLogger.RomEditor.Tests;

public sealed class RomFileSizeTests
{
    [Theory]
    [InlineData(512 * 1024, "512kb", "")]
    [InlineData(1024 * 1024, "1mb", "")]
    [InlineData(1024 * 1024, "1024KB", "")]
    [InlineData(512 * 1024, "1mb", " This file is 512 KB, but the definition says 1mb, so it may not be the ROM the definition is for.")]
    [InlineData(512 * 1024, "", "")]
    [InlineData(512 * 1024, "big", "")]
    public void SizeWarning_ReadsKilobytesAndMegabytes(int length, string fileSize, string expected)
    {
        Assert.Equal(expected, RomFileSize.SizeWarning(length, fileSize));
    }
}
