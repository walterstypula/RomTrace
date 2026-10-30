namespace SsmLogger.RomEditor.Tests;

public sealed class RomFilesTests : IDisposable
{
    private readonly TestRom _testRom = new();

    public void Dispose() => _testRom.Dispose();

    [Theory]
    [InlineData(512 * 1024, "512kb", "")]
    [InlineData(1024 * 1024, "1mb", "")]
    [InlineData(1024 * 1024, "1024KB", "")]
    [InlineData(512 * 1024, "1mb", " This file is 512 KB, but the definition says 1mb, so it may not be the ROM the definition is for.")]
    [InlineData(512 * 1024, "", "")]
    [InlineData(512 * 1024, "big", "")]
    public void SizeWarning_ReadsKilobytesAndMegabytes(int length, string fileSize, string expected)
    {
        Assert.Equal(expected, RomFiles.SizeWarning(length, fileSize));
    }

    [Fact]
    public void Read_GivesTheFilesBytes()
    {
        string path = _testRom.Write("test.bin", [1, 2, 3]);

        Assert.Equal([1, 2, 3], RomFiles.Read(path));
    }

    [Fact]
    public void Read_AMissingFile_SaysSo()
    {
        string path = Path.Combine(_testRom.Folder, "missing.bin");

        FileNotFoundException error = Assert.Throws<FileNotFoundException>(() => RomFiles.Read(path));
        Assert.Equal($"There's no file {path}.", error.Message);
    }

    [Fact]
    public void CleanTypedPath_TakesOffTheQuotes()
    {
        string path = Path.Combine(_testRom.Folder, "my rom.bin");

        Assert.Equal(path, RomFiles.CleanTypedPath($"  \"{path}\" "));
    }

    [Fact]
    public void CleanTypedPath_RefusesAPathThatIsntWhole()
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => RomFiles.CleanTypedPath("roms\\my rom.bin"));
        Assert.StartsWith("\"roms\\my rom.bin\" isn't a whole path.", error.Message);
    }

    [Theory]
    [InlineData("new", "new.bin")]
    [InlineData("new.bin", "new.bin")]
    [InlineData("new.HEX", "new.HEX")]
    [InlineData("new.rom", "new.rom.bin")]
    public void SavePathFor_GivesItABinExtensionIfItNeedsOne(string name, string expected)
    {
        string path = RomFiles.SavePathFor(Path.Combine(_testRom.Folder, name));

        Assert.Equal(Path.Combine(_testRom.Folder, expected), path);
    }

    [Fact]
    public void SavePathFor_RefusesAFileThatsThere()
    {
        string path = _testRom.Write("there.bin", [1]);

        Assert.Throws<IOException>(() => RomFiles.SavePathFor(path));
    }

    [Fact]
    public void SuggestedSavePath_IsNextToTheRom()
    {
        string romPath = Path.Combine(_testRom.Folder, "my rom.bin");

        Assert.Equal(Path.Combine(_testRom.Folder, "my rom-changed.bin"), RomFiles.SuggestedSavePath(romPath));
    }

    [Fact]
    public void Car_JoinsTheWordsItHas()
    {
        var romId = new DefinitionRomId { XmlId = "TEST0001", Year = "2005", Make = "Subaru", Model = "Forester" };

        Assert.Equal("2005 Subaru Forester", RomFiles.Car(romId));
    }

    [Fact]
    public void Car_WithNoWords_IsTheRomsId()
    {
        Assert.Equal("TEST0001", RomFiles.Car(new DefinitionRomId { XmlId = "TEST0001" }));
        Assert.Equal("an unknown car", RomFiles.Car(new DefinitionRomId()));
    }
}
