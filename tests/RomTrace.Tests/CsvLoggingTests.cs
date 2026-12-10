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

    [Fact]
    public void WriteThatFails_ClosesTheFile_AndSaysWhichFileAndWhy()
    {
        _logging.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsAfterTheHeader(), parameters);
        string? path = _logging.Start(_logFolder, [TestSpeed]);

        FailedWrite? failed = _logging.Write(new LogRow(DateTime.Now, TimeSpan.Zero, [3000]));

        Assert.NotNull(failed);
        Assert.Equal(path, failed.Path);
        Assert.Equal("The disk is full.", failed.Error.Message);
        Assert.False(_logging.IsOpen);
        Assert.Null(_logging.Stop()); // already closed, so nothing to say
    }

    [Fact]
    public void FileThatCantBeClosed_SaysSo_AndLogsWhy()
    {
        _logging.CreateLogFile = (_, parameters) => new CsvLogWriter(new FailsWhenClosed(), parameters);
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
    /// Stands in for a log file on a disk that fills up just after the header.
    /// </summary>
    private sealed class FailsAfterTheHeader : StringWriter
    {
        private bool _headerWritten;

        public override void WriteLine(string? value)
        {
            if (_headerWritten)
            {
                throw new IOException("The disk is full.");
            }

            _headerWritten = true;
            base.WriteLine(value);
        }
    }

    /// <summary>
    /// Stands in for a log file whose last rows can't be written when it's closed.
    /// </summary>
    private sealed class FailsWhenClosed : StringWriter
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            throw new IOException("The USB drive was pulled out.");
        }
    }
}
