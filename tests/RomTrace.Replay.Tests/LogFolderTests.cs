using RomTrace.Trace;

namespace RomTrace.Replay.Tests;

public sealed class LogFolderTests : IDisposable
{
    private readonly string _parent = Directory.CreateTempSubdirectory("RomTraceLogFolder").FullName;
    private readonly string _folder;
    private readonly LogFolder _logs;

    public LogFolderTests()
    {
        _folder = Path.Combine(_parent, "logs");
        Directory.CreateDirectory(_folder);
        _logs = new LogFolder(() => _folder);
    }

    public void Dispose() => Directory.Delete(_parent, recursive: true);

    // A made-up log of two rows, a second apart.
    private static void WriteLog(string path)
    {
        File.WriteAllLines(path, ["Time,Elapsed (ms),Engine Speed (rpm)", "a,0,1000", "b,1000,2000"]);
    }

    [Fact]
    public void List_GivesOnlyTheLogs_NewestFirst()
    {
        WriteLog(Path.Combine(_folder, "older.csv"));
        WriteLog(Path.Combine(_folder, "newer.csv"));
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "not a log");
        File.SetLastWriteTimeUtc(Path.Combine(_folder, "older.csv"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(Path.Combine(_folder, "newer.csv"), new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

        IReadOnlyList<LogFolderEntry> list = _logs.List();

        Assert.Equal(["newer.csv", "older.csv"], list.Select(log => log.Name));
        Assert.Equal(1000, list[0].LengthMs);
    }

    [Theory]
    [InlineData("")] // a log folder left empty in the settings
    [InlineData("gone")]
    public void List_WithNoFolder_IsEmpty(string name)
    {
        string folder = name.Length == 0 ? "" : Path.Combine(_parent, name);

        Assert.Empty(new LogFolder(() => folder).List());
    }

    [Fact]
    public void Read_GivesTheRowsOfTheLog()
    {
        WriteLog(Path.Combine(_folder, "run.csv"));

        LogRows run = _logs.Read("run.csv", known: []);

        Assert.Equal("run.csv", run.File);
        Assert.Equal([1000d, 2000d], run.Rows.Select(row => row[0].Number!.Value));
    }

    [Fact]
    public void ALogOutsideTheFolder_IsRefused_EvenByItsFullPath()
    {
        string outside = Path.Combine(_parent, "outside.csv");
        WriteLog(outside);

        foreach (string file in new[] { "../outside.csv", outside })
        {
            var error = Assert.Throws<InvalidOperationException>(() => _logs.Read(file, known: []));
            Assert.Equal($"\"{file}\" isn't a log in the log folder.", error.Message);
            Assert.Throws<InvalidOperationException>(() => _logs.CheckSizeOf([file]));
        }
    }

    [Fact]
    public void CheckSizeOf_CountsTheLogsTogether()
    {
        // Only their sizes matter here, so they're nothing but zeros.
        foreach (string name in new[] { "a.csv", "b.csv" })
        {
            using FileStream file = File.Create(Path.Combine(_folder, name));
            file.SetLength(LogFolder.MaxLogBytes / 2 + 1);
        }

        _logs.CheckSizeOf(["a.csv"]);
        var error = Assert.Throws<InvalidOperationException>(() => _logs.CheckSizeOf(["a.csv", "b.csv"]));

        Assert.Equal("That's 10 MB of logs, and RomTrace reads up to 10 MB at once. Pick fewer, or shorter ones.", error.Message);
    }

    [CanMakeLinksFact]
    public void ALink_IsListedAndRead_UnlessLinksAreLeftOut()
    {
        string outside = Path.Combine(_parent, "outside.csv");
        WriteLog(outside);
        WriteLog(Path.Combine(_folder, "real.csv"));
        File.CreateSymbolicLink(Path.Combine(_folder, "link.csv"), outside);
        var withoutLinks = new LogFolder(() => _folder, leaveOutLinks: true);

        Assert.Equal(["link.csv", "real.csv"], _logs.List().Select(log => log.Name).Order());
        Assert.Equal(2, _logs.Read("link.csv", known: []).Rows.Count);

        Assert.Equal(["real.csv"], withoutLinks.List().Select(log => log.Name));
        Assert.Equal(2, withoutLinks.Read("real.csv", known: []).Rows.Count);
        Assert.Throws<InvalidOperationException>(() => withoutLinks.Read("link.csv", known: []));
        Assert.Throws<InvalidOperationException>(() => withoutLinks.CheckSizeOf(["link.csv"]));
    }
}
