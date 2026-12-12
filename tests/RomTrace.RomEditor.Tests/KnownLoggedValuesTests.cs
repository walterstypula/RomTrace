using RomTrace.Core;

namespace RomTrace.RomEditor.Tests;

public sealed class KnownLoggedValuesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("KnownLoggedValuesTests").FullName;
    private readonly string _path;
    private readonly LogLines _log = new();
    private readonly KnownLoggedValues _known;

    public KnownLoggedValuesTests()
    {
        _path = Path.Combine(_folder, "logger.json");
        _known = new KnownLoggedValues(() => _path, _log);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // Writes a made-up logger.json with one value, saying it was last changed at this minute,
    // so two written straight after each other still have different times.
    private void WriteFile(string name, int minute)
    {
        File.WriteAllText(_path, $$"""
            { "formatVersion": 1, "protocols": [ { "id": "SSM", "parameters": [
              { "id": "P1", "name": "{{name}}", "ecuByteIndex": 9, "ecuBit": 3, "addresses": ["0x000101"],
                "conversions": [ { "units": "g/rev", "expression": "x", "format": "0" } ] }
            ] } ] }
            """);
        File.SetLastWriteTimeUtc(_path, new DateTime(2026, 1, 1, 10, minute, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void Read_ReadsTheFileAgain_OnlyWhenItHasChanged()
    {
        WriteFile("Load A", minute: 0);
        IReadOnlyList<LoggableValue>? first = _known.Read();
        Assert.Equal([new LoggableValue("P1", "Load A", "g/rev")], first);
        Assert.Same(first, _known.Read());

        WriteFile("Load B", minute: 1);
        Assert.Equal([new LoggableValue("P1", "Load B", "g/rev")], _known.Read());
        Assert.Empty(_log.Lines);
    }

    [Fact]
    public void Read_WithNoFile_GivesNull_UntilThereIsOne()
    {
        Assert.Null(_known.Read());
        Assert.Null(new KnownLoggedValues(() => null, _log).Read());
        Assert.Empty(_log.Lines); // no file is normal before the settings are filled in

        WriteFile("Load A", minute: 0);
        Assert.Single(_known.Read()!);

        File.Delete(_path);
        Assert.Null(_known.Read());
    }

    [Fact]
    public void Read_ABrokenFile_GivesNull_AndWarnsOnce_WithoutTheFolder()
    {
        File.WriteAllText(_path, "{ this isn't JSON");

        Assert.Null(_known.Read());
        Assert.Null(_known.Read());

        string line = Assert.Single(_log.Lines);
        Assert.StartsWith("Warning: Couldn't read logger.json", line);
        Assert.DoesNotContain(_folder, line);

        // Mended, it's read.
        WriteFile("Load A", minute: 5);
        Assert.Single(_known.Read()!);
    }

    [Fact]
    public void Read_ALockedFile_IsTriedAgain()
    {
        WriteFile("Load A", minute: 0);
        using (new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(_known.Read());
            Assert.Null(_known.Read());
        }

        Assert.DoesNotContain(_folder, Assert.Single(_log.Lines));
        Assert.Single(_known.Read()!);
    }

    [Fact]
    public void Read_WhenLookingForTheFileFails_GivesNull()
    {
        var known = new KnownLoggedValues(() => throw new IOException(_path), _log);

        Assert.Null(known.Read());
        Assert.DoesNotContain(_folder, Assert.Single(_log.Lines));
    }
}
