using RomTrace.Core;
using RomTrace.Session;
using RomTrace.PluginApi;

namespace RomTrace.Tests;

public class CsvLogWriterTests : IDisposable
{
    // Made-up parameters, like the ones in TestData/sample-logger.json.
    private static readonly Parameter TestSpeed = new("P103", "Test Speed", "rpm", 0x104, 2, false, null, "x/8", "0");
    private static readonly Parameter TestValue = new("E101", "Test Value, Stored", "%", 0x120, 1, false, null, "x", "0.00");

    // Each test gets a folder of its own. The file isn't made yet, as the writer makes it.
    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceCsvLogWriter").FullName;
    private readonly string _csvPath;

    public CsvLogWriterTests()
    {
        _csvPath = Path.Combine(_folder, "test.csv");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void CreateNew_WhenTheFileIsThere_ReturnsNull_AndLeavesItAlone()
    {
        File.WriteAllText(_csvPath, "keep me");

        CsvLogWriter? writer = CsvLogWriter.CreateNew(_csvPath, [TestSpeed]);

        Assert.Null(writer);
        Assert.Equal("keep me", File.ReadAllText(_csvPath));
    }

    [Fact]
    public void CreateNew_WhenTheFolderIsMissing_Throws_NotNull()
    {
        string path = Path.Combine(_folder, "missing", "test.csv");

        Assert.ThrowsAny<IOException>(() => CsvLogWriter.CreateNew(path, [TestSpeed]));
    }

    [Fact]
    public void CreateNew_WritesTheHeaderAtOnce_WithNoByteOrderMark_AndCanBeReadWhileOpen()
    {
        using CsvLogWriter writer = CsvLogWriter.CreateNew(_csvPath, [TestSpeed])!;

        using var reader = new FileStream(_csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        byte[] bytes = new byte[reader.Length];
        reader.ReadExactly(bytes);
        Assert.Equal((byte)'T', bytes[0]);
        Assert.StartsWith("Time,Elapsed (ms),Test Speed (rpm)", System.Text.Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void HeaderThatCantBeWritten_ClosesTheWriter()
    {
        var writer = new FailsOnFirstLine();

        Assert.Throws<IOException>(() => new CsvLogWriter(writer, [TestSpeed]));

        Assert.True(writer.Disposed);
    }

    [Fact]
    public void HeaderThatCantBeWritten_WhenClosingFailsToo_PassesOnTheHeadersError()
    {
        var writer = new FailsOnFirstLineAndWhenClosed();

        IOException error = Assert.Throws<IOException>(() => new CsvLogWriter(writer, [TestSpeed]));

        Assert.Equal("The disk is full.", error.Message);
    }

    [Fact]
    public void WritesHeaderAndRows()
    {
        var time = new DateTime(2026, 10, 23, 14, 30, 5, 250);

        using (var writer = CsvLogWriter.CreateNew(_csvPath, [TestSpeed, TestValue])!)
        {
            writer.Write(new LogRow(time, TimeSpan.Zero, [3000, 1.5]));
        }

        string[] lines = File.ReadAllLines(_csvPath);
        Assert.Equal("Time,Elapsed (ms),Test Speed (rpm),\"Test Value, Stored (%)\"", lines[0]);
        Assert.Equal("2026-10-23 14:30:05.250,0,3000,1.50", lines[1]);
    }

    [Fact]
    public void AValueWithACommaInIt_IsInQuotes()
    {
        // "#,##0" writes 1234.5 as "1,235". Without quotes, every later column would shift.
        var withThousands = new Parameter("P103", "Test Speed", "rpm", 0x104, 2, false, null, "x", "#,##0");

        using (var writer = CsvLogWriter.CreateNew(_csvPath, [withThousands, TestValue])!)
        {
            writer.Write(new LogRow(DateTime.Now, TimeSpan.Zero, [1234.5, 1.5]));
        }

        string[] lines = File.ReadAllLines(_csvPath);
        Assert.EndsWith(",0,\"1,235\",1.50", lines[1]);
    }

    [Fact]
    public void ElapsedStartsAtZero_WhenLoggingStartsPartWayThrough()
    {
        using (var writer = CsvLogWriter.CreateNew(_csvPath, [TestSpeed])!)
        {
            // These rows were read 10 seconds after the reader started.
            writer.Write(new LogRow(DateTime.Now, TimeSpan.FromSeconds(10), [3000]));
            writer.Write(new LogRow(DateTime.Now, TimeSpan.FromSeconds(10.1), [3100]));
        }

        string[] lines = File.ReadAllLines(_csvPath);
        Assert.Equal("0", lines[1].Split(',')[1]);
        Assert.Equal("100", lines[2].Split(',')[1]);
    }

    [Fact]
    public void DeviceValues_AreColumnsToo_AndAMissingValueIsLeftEmpty()
    {
        var afr = new DeviceParameter(new TestDevice(_ => null), new ExternalParameter("afr", "Test AFR", "AFR", "0.00"));
        var time = new DateTime(2026, 10, 23, 14, 30, 5, 250);

        using (var writer = CsvLogWriter.CreateNew(_csvPath, [TestSpeed, afr])!)
        {
            writer.Write(new LogRow(time, TimeSpan.Zero, [3000, 14.7]));
            writer.Write(new LogRow(time, TimeSpan.Zero, [3000, double.NaN])); // the device had no recent reading
        }

        string[] lines = File.ReadAllLines(_csvPath);
        Assert.Equal("Time,Elapsed (ms),Test Speed (rpm),Test AFR (AFR)", lines[0]);
        Assert.Equal("2026-10-23 14:30:05.250,0,3000,14.70", lines[1]);
        Assert.Equal("2026-10-23 14:30:05.250,0,3000,", lines[2]);
    }

    /// <summary>
    /// Stands in for a log file on a full disk: even the header can't be written.
    /// </summary>
    private sealed class FailsOnFirstLine : StringWriter
    {
        public bool Disposed { get; private set; }

        public override void WriteLine(string? value) => throw new IOException("The disk is full.");

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Stands in for a log file on a full disk that can't even be closed, as closing writes too.
    /// </summary>
    private sealed class FailsOnFirstLineAndWhenClosed : StringWriter
    {
        public override void WriteLine(string? value) => throw new IOException("The disk is full.");

        protected override void Dispose(bool disposing) => throw new IOException("Couldn't close the file.");
    }
}
