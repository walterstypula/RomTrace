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

        var error = Assert.Throws<DirectoryNotFoundException>(() => SafeFile.WriteNewText(path, "made-up text"));
        // The name the user knows, not the temporary file's.
        Assert.Contains(path, error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void WriteNewBytes_WritesAFileThatIsntThere_AndLeavesNoTemporaryFile()
    {
        string path = Path.Combine(_folder, "new.bin");

        bool written = SafeFile.WriteNewBytes(path, [1, 2, 3], "file");

        Assert.True(written);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    [Fact]
    public void WriteNewBytes_NeverReplacesAFileThatsThere_AndLeavesNoTemporaryFile()
    {
        string path = Path.Combine(_folder, "kept.bin");
        File.WriteAllBytes(path, [9, 9]);

        bool written = SafeFile.WriteNewBytes(path, [1, 2, 3], "file");

        Assert.False(written);
        Assert.Equal([9, 9], File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    [Fact]
    public void WriteNewBytes_ManyAtOnceToOneName_OnlyOneWritesIt()
    {
        // .NET can do this in one step only on Windows. Elsewhere it looks whether the name is
        // free and then renames, so two at the very same moment could both get through.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        for (int round = 0; round < 20; round++)
        {
            string path = Path.Combine(_folder, $"round {round}.bin");
            var written = new bool[8];

            Parallel.For(0, written.Length, writer =>
            {
                written[writer] = SafeFile.WriteNewBytes(path, [(byte)writer], "file");
            });

            int theOneThatWrote = Assert.Single(Enumerable.Range(0, written.Length), writer => written[writer]);
            Assert.Equal([(byte)theOneThatWrote], File.ReadAllBytes(path));
        }
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void WriteNewBytes_ToAFolderThatIsntThere_Throws_NamingTheRealFile()
    {
        string path = Path.Combine(_folder, "gone", "new.bin");

        var error = Assert.Throws<DirectoryNotFoundException>(() => SafeFile.WriteNewBytes(path, [1, 2, 3], "file"));

        Assert.Equal($"Could not find a part of the path '{path}'.", error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    // The name can't be given after the temporary file is written, so this is the test that a
    // failure tidies that up.
    [Fact]
    public void WriteNewBytes_WhereAFolderHasTheName_Throws_AndLeavesNoTemporaryFile()
    {
        string path = Path.Combine(_folder, "folder.bin");
        Directory.CreateDirectory(path);

        var error = Assert.Throws<UnauthorizedAccessException>(() => SafeFile.WriteNewBytes(path, [1, 2, 3], "file"));

        Assert.Equal($"Access to the path '{path}' is denied.", error.Message);
        Assert.Equal([path], Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void WriteNewBytes_ToANameWindowsRefuses_Throws_NamingTheRealFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // ? is fine in a name there
        }
        string path = Path.Combine(_folder, "what?.bin");

        var error = Assert.Throws<IOException>(() => SafeFile.WriteNewBytes(path, [1, 2, 3], "file"));

        Assert.EndsWith($" : '{path}'.", error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void WriteNewBytes_ToTheLongestNameThereCanBe_Works()
    {
        string path = Path.Combine(_folder, new string('n', 251) + ".bin");

        Assert.True(SafeFile.WriteNewBytes(path, [1, 2, 3], "file"));

        Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
    }
}
