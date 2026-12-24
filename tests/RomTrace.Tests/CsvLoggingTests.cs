using Microsoft.Extensions.Logging;
using RomTrace.Core;
using RomTrace.Session;

namespace RomTrace.Tests;

public sealed class CsvLoggingTests : IDisposable
{
    // A made-up parameter, like the ones in TestData/sample-logger.json.
    private static readonly Parameter TestSpeed = new("P103", "Test Speed", "rpm", 0x104, 2, false, null, "x/8", "0");

    // Each test gets a folder of its own. The log folder inside it isn't made yet, so the tests
    // also show that starting a file makes it.
    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceCsvLogging").FullName;
    private readonly string _logFolder;
    private readonly TestLoggerFactory _logs = new();
    private readonly CsvLogging _logging;

    public CsvLoggingTests()
    {
        _logFolder = Path.Combine(_folder, "logs");
        _logging = new CsvLogging(_logs.CreateLogger("test"));
    }

    public void Dispose()
    {
        _logging.Stop(); // so a failed test doesn't leave the file open, and the folder can go
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Start_MakesTheFolder_AndANewFileNamedForTheTime()
    {
        string? path = _logging.Start(_logFolder, [TestSpeed]);

        Assert.NotNull(path);
        Assert.Equal(_logFolder, Path.GetDirectoryName(path));
        Assert.Matches(@"^romtrace-\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.csv$", Path.GetFileName(path));
        Assert.True(File.Exists(path));
        Assert.True(_logging.IsOpen);
    }

    [Fact]
    public void Start_WhenAFileWithThatNameIsThere_AddsANumber()
    {
        // Files named for this second, as if logging had just started one. The next two seconds
        // are taken too, so the test still works if the clock ticks over while it runs.
        Directory.CreateDirectory(_logFolder);
        var taken = new List<string>();
        for (int second = 0; second < 3; second++)
        {
            // Formatted the same way the code names its files, so the two always agree.
            string stamp = $"{DateTime.Now.AddSeconds(second):yyyy-MM-dd_HH-mm-ss}";
            string takenPath = Path.Combine(_logFolder, $"romtrace-{stamp}.csv");
            File.WriteAllText(takenPath, "keep me");
            taken.Add(takenPath);
        }

        string? path = _logging.Start(_logFolder, [TestSpeed]);

        Assert.NotNull(path);
        Assert.Matches(@"^romtrace-\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}-2\.csv$", Path.GetFileName(path));
        foreach (string takenPath in taken)
        {
            Assert.Equal("keep me", File.ReadAllText(takenPath));
        }
    }

    [Fact]
    public void Start_WhenAnotherProgramTakesTheNameJustBeforeTheFileIsMade_UsesTheNextNumber()
    {
        var triedPaths = new List<string>();
        _logging.CreateLogFile = (path, parameters) =>
        {
            triedPaths.Add(path);
            if (triedPaths.Count == 1)
            {
                // The name was free when it was checked, and is taken now.
                File.WriteAllText(path, "keep me");
            }

            return CsvLogWriter.CreateNew(path, parameters);
        };

        string? path = _logging.Start(_logFolder, [TestSpeed]);

        Assert.Equal(2, triedPaths.Count);
        Assert.Equal(triedPaths[1], path);
        Assert.Matches(@"^romtrace-\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}-2\.csv$", Path.GetFileName(path));
        Assert.Equal("keep me", File.ReadAllText(triedPaths[0]));
        Assert.True(_logging.IsOpen);
    }

    [Fact]
    public void Start_WhenEveryNameKeepsGettingTaken_GivesUp_AndLeavesTheFilesAlone()
    {
        var triedPaths = new List<string>();
        _logging.CreateLogFile = (path, parameters) =>
        {
            triedPaths.Add(path);
            File.WriteAllText(path, "keep me");
            return CsvLogWriter.CreateNew(path, parameters);
        };

        Assert.Throws<IOException>(() => _logging.Start(_logFolder, [TestSpeed]));

        Assert.Equal(10, triedPaths.Count);
        Assert.False(_logging.IsOpen);
        foreach (string triedPath in triedPaths)
        {
            Assert.Equal("keep me", File.ReadAllText(triedPath));
        }
    }

    [Fact]
    public void Start_WhenTheHeaderCantBeWritten_ClosesTheFile_AndDeletesIt()
    {
        Assert.Throws<IOException>(() => _logging.Start(_logFolder, [new NameCantBeRead()]));

        // On Windows an open file can't be deleted, so the file being gone shows it was closed
        // as well. On other systems it shows only that it was deleted.
        Assert.Empty(Directory.GetFiles(_logFolder));
        Assert.False(_logging.IsOpen);
    }

    [Fact]
    public void Start_WhileAFileIsOpen_ReturnsNull_AndKeepsTheFirstFile()
    {
        string? first = _logging.Start(_logFolder, [TestSpeed]);

        string? second = _logging.Start(_logFolder, [TestSpeed]);

        Assert.Null(second);
        _logging.Write(new LogRow(DateTime.Now, TimeSpan.Zero, [3000]));
        StoppedLog? stopped = _logging.Stop();
        Assert.NotNull(stopped);
        Assert.Equal(first, stopped.Path);
        Assert.Single(Directory.GetFiles(_logFolder));
    }

    [Fact]
    public void Stop_SaysHowManyRowsWentWhere()
    {
        string? path = _logging.Start(_logFolder, [TestSpeed]);
        for (int i = 0; i < 3; i++)
        {
            Assert.Null(_logging.Write(new LogRow(DateTime.Now, TimeSpan.FromMilliseconds(i * 100), [3000 + i])));
        }

        StoppedLog? stopped = _logging.Stop();

        Assert.Equal(new StoppedLog(3, path!, ClosedCleanly: true), stopped);
        Assert.False(_logging.IsOpen);
        Assert.Equal(4, File.ReadAllLines(path!).Length); // the header and three rows
    }

    [Fact]
    public void RowCount_StartsAgainForEachFile()
    {
        _logging.Start(_logFolder, [TestSpeed]);
        _logging.Write(new LogRow(DateTime.Now, TimeSpan.Zero, [3000]));
        _logging.Write(new LogRow(DateTime.Now, TimeSpan.Zero, [3000]));
        _logging.Stop();

        _logging.Start(_logFolder, [TestSpeed]);
        _logging.Write(new LogRow(DateTime.Now, TimeSpan.Zero, [3000]));
        StoppedLog? stopped = _logging.Stop();

        Assert.Equal(1, stopped!.Rows);
    }

    [Fact]
    public void WriteAndStop_WithNoFileOpen_DoNothing()
    {
        Assert.Null(_logging.Write(new LogRow(DateTime.Now, TimeSpan.Zero, [3000])));
        Assert.Null(_logging.Stop());
        Assert.False(Directory.Exists(_logFolder));
    }

    public static TheoryData<Exception> WaysTheDiskFails => new()
    {
        new IOException("The disk failed."),
        new UnauthorizedAccessException("The disk failed."),
    };

    [Theory]
    [MemberData(nameof(WaysTheDiskFails))]
    public void WriteThatFails_ClosesTheFile_AndSaysWhichFileAndWhy(Exception error)
    {
        _logging.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsAfterTheHeader(error), parameters);
        string? path = _logging.Start(_logFolder, [TestSpeed]);

        FailedWrite? failed = _logging.Write(new LogRow(DateTime.Now, TimeSpan.Zero, [3000]));

        Assert.NotNull(failed);
        Assert.Equal(path, failed.Path);
        Assert.Same(error, failed.Error);
        Assert.False(_logging.IsOpen);
        Assert.Null(_logging.Stop()); // already closed, so nothing to say
    }

    [Theory]
    [MemberData(nameof(WaysTheDiskFails))]
    public void FileThatCantBeClosed_SaysSo_AndLogsWhy(Exception error)
    {
        _logging.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsWhenClosed(error), parameters);
        string? path = _logging.Start(_logFolder, [TestSpeed]);
        _logging.Write(new LogRow(DateTime.Now, TimeSpan.Zero, [3000]));

        StoppedLog? stopped = _logging.Stop();

        Assert.Equal(new StoppedLog(1, path!, ClosedCleanly: false), stopped);
        Assert.False(_logging.IsOpen);
        TestLoggerFactory.Entry entry = Assert.Single(_logs.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal($"Couldn't close {path}", entry.Message);
    }

    /// <summary>
    /// A parameter whose column name fails, so the header can't be written once the file is open.
    /// </summary>
    private sealed class NameCantBeRead : ILogParameter
    {
        public string Name => "Test Broken";
        public string Units => "";
        public string DisplayName => throw new IOException("The name couldn't be read.");
        public string FormatValue(double value) => "";
    }

    /// <summary>
    /// Stands in for a log file on a disk that fails just after the header.
    /// </summary>
    private sealed class FailsAfterTheHeader(Exception error) : StringWriter
    {
        private bool _headerWritten;

        public override void WriteLine(string? value)
        {
            if (_headerWritten)
            {
                throw error;
            }

            _headerWritten = true;
            base.WriteLine(value);
        }
    }

    /// <summary>
    /// Stands in for a log file whose last rows can't be written when it's closed.
    /// </summary>
    private sealed class FailsWhenClosed(Exception error) : StringWriter
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            throw error;
        }
    }
}
