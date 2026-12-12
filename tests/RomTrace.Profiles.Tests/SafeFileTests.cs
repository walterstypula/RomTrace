namespace RomTrace.Profiles.Tests;

public sealed class SafeFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceSafeFile").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void WriteNewText_WritesAFileThatIsntThere_AndLeavesNoTemporaryFile()
    {
        string path = Path.Combine(_folder, "new.json");

        bool written = SafeFile.WriteNewText(path, "made-up text");

        Assert.True(written);
        Assert.Equal("made-up text", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    [Fact]
    public void WriteNewText_NeverReplacesAFileThatsThere_AndLeavesNoTemporaryFile()
    {
        string path = Path.Combine(_folder, "kept.json");
        File.WriteAllText(path, "the user's own");

        bool written = SafeFile.WriteNewText(path, "made-up text");

        Assert.False(written);
        Assert.Equal("the user's own", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    [Fact]
    public void WriteNewText_ToAFolderThatIsntThere_Throws_AndWritesNothing()
    {
        string path = Path.Combine(_folder, "gone", "new.json");

        Assert.Throws<DirectoryNotFoundException>(() => SafeFile.WriteNewText(path, "made-up text"));
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }
}
