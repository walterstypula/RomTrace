using System.Collections.Concurrent;
using RomTrace.Trace;

namespace RomTrace.Replay.Tests;

/// <summary>
/// Drives ReplaySession the way the page does, with made-up logs in a temporary folder.
/// </summary>
public sealed class ReplaySessionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("RomTraceReplay").FullName;
    private readonly ReplaySession _session;
    private readonly ConcurrentQueue<ReplayMessage> _sent = new();
    private readonly ConcurrentQueue<IReadOnlyList<LiveValue>> _rowsReplayed = new();
    private IReadOnlyList<LogRows>? _logsChanged;

    public ReplaySessionTests()
    {
        // A made-up logger.json with one parameter, after a mistake: one with no ID and no name.
        string definitions = Path.Combine(_folder, "logger.json");
        File.WriteAllText(definitions, """
            { "formatVersion": 1, "protocols": [ { "id": "SSM", "parameters": [
              { "ecuByteIndex": 9, "ecuBit": 3, "addresses": ["0x000101"], "conversions": [ { "units": "%" } ] },
              { "id": "P8", "name": "Engine Speed", "ecuByteIndex": 9, "ecuBit": 2, "addresses": ["0x000102"],
                "conversions": [ { "units": "rpm" } ] }
            ] } ] }
            """);

        WriteLog("first.csv", 1000, 2000, 3000);
        WriteLog("second.csv", 4000, 5000);

        _session = new ReplaySession(() => _folder, () => definitions);
        _session.Send += _sent.Enqueue;
        _session.RowReplayed += _rowsReplayed.Enqueue;
        _session.LogsChanged += logs => _logsChanged = logs;
    }

    public void Dispose()
    {
        _session.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // A log with a row a second, with these engine speeds.
    private void WriteLog(string name, params int[] speeds)
    {
        var lines = new List<string> { "Time,Elapsed (ms),Engine Speed (rpm)" };
        for (int i = 0; i < speeds.Length; i++)
        {
            lines.Add($"2026-10-29 10:15:0{i}.000,{i * 1000},{speeds[i]}");
        }
        File.WriteAllLines(Path.Combine(_folder, name), lines);
    }

    private ReplayStateMessage LastState => _sent.OfType<ReplayStateMessage>().Last();

    private double? LastSpeedReplayed => _rowsReplayed.Last()[0].Number;

    [Fact]
    public async Task TheLogs_AreListedFromTheStart_AndAgainOnRefresh()
    {
        _session.SendLastState(_sent.Enqueue);
        Assert.Equal(["first.csv", "second.csv"], LastState.LogFiles.Select(log => log.Name).Order());

        WriteLog("third.csv", 1000);
        await _session.RunAsync(new ReplayCommand("replay.refresh"));

        Assert.Equal(["first.csv", "second.csv", "third.csv"], LastState.LogFiles.Select(log => log.Name).Order());
    }

    [Fact]
    public void EachLog_IsListedWithItsSizeAndLength()
    {
        _session.SendLastState(_sent.Enqueue);

        LogFolderEntry first = LastState.LogFiles.Single(log => log.Name == "first.csv");
        Assert.Equal(new FileInfo(Path.Combine(_folder, "first.csv")).Length, first.Bytes);
        Assert.Equal(2000, first.LengthMs); // its last row is two seconds in
        Assert.False(first.TooBig);
    }

    [Fact]
    public async Task TheLogBeingWrittenNow_IsListedWithItsLength_WhichGrowsAsItsWritten()
    {
        // Open for writing as the logger keeps it, line by line.
        using var writer = new StreamWriter(Path.Combine(_folder, "now.csv")) { AutoFlush = true };
        writer.WriteLine("Time,Elapsed (ms),Engine Speed (rpm)");
        writer.WriteLine("2026-10-29 10:15:00.000,0,2450");
        writer.WriteLine("2026-10-29 10:15:01.000,1000,2500");
        await _session.RunAsync(new ReplayCommand("replay.refresh"));

        Assert.Equal(1000, LastState.LogFiles.Single(log => log.Name == "now.csv").LengthMs);

        writer.WriteLine("2026-10-29 10:15:03.000,3000,2550");
        await _session.RunAsync(new ReplayCommand("replay.refresh"));

        Assert.Equal(3000, LastState.LogFiles.Single(log => log.Name == "now.csv").LengthMs);
    }

    [Fact]
    public async Task ALogThatHasntChanged_IsntReadAgain()
    {
        string path = Path.Combine(_folder, "first.csv");
        await _session.RunAsync(new ReplayCommand("replay.refresh"));
        DateTime lastWritten = File.GetLastWriteTimeUtc(path);

        // A different time on the last row, in a file of the same size and write time: only
        // reading the file again would see it.
        File.WriteAllText(path, File.ReadAllText(path).Replace(",2000,", ",9000,"));
        File.SetLastWriteTimeUtc(path, lastWritten);
        await _session.RunAsync(new ReplayCommand("replay.refresh"));

        Assert.Equal(2000, LastState.LogFiles.Single(log => log.Name == "first.csv").LengthMs);
    }

    [Fact]
    public async Task ALogTooBigToRead_IsListedAsTooBig()
    {
        // Only its size matters here, so it's nothing but zeros.
        using (var file = File.Create(Path.Combine(_folder, "huge.csv")))
        {
            file.SetLength(ReplaySession.MaxLogBytes + 1);
        }
        await _session.RunAsync(new ReplayCommand("replay.refresh"));

        LogFolderEntry huge = LastState.LogFiles.Single(log => log.Name == "huge.csv");
        Assert.True(huge.TooBig);
        Assert.Null(huge.LengthMs);
    }

    [Fact]
    public async Task Open_GivesEachValueItsParameter_ThoughLoggerJsonHasAnEntryWithNoIdOrName()
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["first.csv"]));

        Assert.Empty(_sent.OfType<ReplayErrorMessage>());
        Assert.Equal("P8", _rowsReplayed.Last()[0].Id);
    }

    [Fact]
    public async Task Open_TheLogBeingWrittenNow_Works()
    {
        // Open for writing as the logger keeps it, line by line.
        using (var writer = new StreamWriter(Path.Combine(_folder, "now.csv")) { AutoFlush = true })
        {
            writer.WriteLine("Time,Elapsed (ms),Engine Speed (rpm)");
            writer.WriteLine("2026-10-29 10:15:00.000,0,2450");

            await _session.RunAsync(new ReplayCommand("replay.open", Files: ["now.csv"]));
        }

        Assert.Empty(_sent.OfType<ReplayErrorMessage>());
        Assert.Equal(2450, LastSpeedReplayed);
    }

    [Fact]
    public async Task Open_TooMuchLog_SaysSo_AndOpensNothing()
    {
        // A file just over the limit. Its contents don't matter: it's refused by its size.
        using (var big = new FileStream(Path.Combine(_folder, "big.csv"), FileMode.Create))
        {
            big.SetLength(ReplaySession.MaxLogBytes + 1);
        }

        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["big.csv"]));

        ReplayErrorMessage error = Assert.Single(_sent.OfType<ReplayErrorMessage>());
        Assert.Contains("Pick fewer, or shorter ones.", error.Text);
        Assert.False(_session.IsOpen);
    }

    [Fact]
    public async Task Open_WithAnAmount_PlaysFromThere()
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["first.csv"], Amount: 1000));

        // It's playing, so it may have moved on a little already.
        Assert.InRange(LastState.PositionMs, 1000, 1999);
        Assert.True(LastState.Playing);
    }

    [Fact]
    public async Task Analyze_SendsTheWholeLog()
    {
        await _session.RunAsync(new ReplayCommand("replay.analyze", File: "first.csv"));

        LogAnalysisMessage analysis = Assert.Single(_sent.OfType<LogAnalysisMessage>());
        Assert.Equal("first.csv", analysis.File);
        Assert.Equal([0d, 1000d, 2000d], analysis.TimesMs);
        Assert.Equal([1000d, 2000d, 3000d], Assert.Single(analysis.Columns).Values);
    }

    [Fact]
    public async Task Analyze_LeavesAReplayThatsOpen()
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["first.csv"]));

        await _session.RunAsync(new ReplayCommand("replay.analyze", File: "second.csv"));

        Assert.True(_session.IsOpen);
        Assert.Equal(["first.csv"], LastState.Open);
    }

    [Fact]
    public async Task Analyze_NeedsNoLoggerJson()
    {
        using var session = new ReplaySession(() => _folder, () => null);
        var sent = new List<ReplayMessage>();
        session.Send += sent.Add;

        await session.RunAsync(new ReplayCommand("replay.analyze", File: "first.csv"));

        Assert.Single(sent.OfType<LogAnalysisMessage>());
    }

    [Fact]
    public async Task Analyze_UsesTheKnockSettings()
    {
        File.WriteAllLines(Path.Combine(_folder, "knock.csv"),
            ["Time,Elapsed (ms),My Correction (degrees)", "a,0,0", "b,100,-1.4"]);
        using var session = new ReplaySession(() => _folder, () => null,
            knockSettings: () => new KnockSettings { FallingValues = ["My Correction"] });
        var sent = new List<ReplayMessage>();
        session.Send += sent.Add;

        await session.RunAsync(new ReplayCommand("replay.analyze", File: "knock.csv"));

        Assert.Equal("knock", Assert.Single(Assert.Single(sent.OfType<LogAnalysisMessage>()).Events).Kind);
    }

    [Theory]
    [InlineData(@"..\first.csv")]
    [InlineData("../first.csv")]
    [InlineData("missing.csv")]
    [InlineData("settings.json")]
    public async Task Analyze_ALogThatCantBeRead_SaysSo(string file)
    {
        await _session.RunAsync(new ReplayCommand("replay.analyze", File: file));

        Assert.Equal("Couldn't analyze the log", Assert.Single(_sent.OfType<ReplayErrorMessage>()).Title);
        Assert.Empty(_sent.OfType<LogAnalysisMessage>());
    }

    [Fact]
    public async Task Analyze_TooMuchLog_SaysSo()
    {
        using (var big = new FileStream(Path.Combine(_folder, "big.csv"), FileMode.Create))
        {
            big.SetLength(ReplaySession.MaxLogBytes + 1);
        }

        await _session.RunAsync(new ReplayCommand("replay.analyze", File: "big.csv"));

        Assert.Contains("Pick fewer, or shorter ones.", Assert.Single(_sent.OfType<ReplayErrorMessage>()).Text);
    }

    [Fact]
    public async Task Open_ThatFails_LeavesTheReplayThatWasOpen()
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["first.csv"]));

        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["missing.csv"]));

        Assert.True(_session.IsOpen);
        Assert.Equal(["first.csv"], LastState.Open);
        Assert.Equal("Replaying first.csv.", LastState.Status);
    }

    [Fact]
    public async Task Open_WhilePlaying_StopsTheLogBefore()
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["first.csv"]));
        await _session.RunAsync(new ReplayCommand("replay.speed", Amount: 0.5));
        await _session.RunAsync(new ReplayCommand("replay.play"));

        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["second.csv"]));
        _rowsReplayed.Clear();
        await Task.Delay(300); // a few ticks

        // Only the second log's rows come now: its engine speeds are 4000 and 5000.
        Assert.NotEmpty(_rowsReplayed);
        Assert.All(_rowsReplayed, row => Assert.True(row[0].Number >= 4000));
    }

    [Fact]
    public async Task Open_PlaysTheFirstLog_AndHandsOnEveryRowForTheHeatMap()
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["first.csv", "second.csv"]));

        Assert.True(_session.IsOpen);
        Assert.Equal(["first.csv", "second.csv"], LastState.Open);
        Assert.Equal(2000, LastState.DurationMs);
        Assert.NotNull(_logsChanged);
        Assert.Equal(2, _logsChanged.Count); // kept apart, one for each log
        Assert.Equal(5, _logsChanged.Sum(log => log.Rows.Count));
        Assert.Equal("P8", _logsChanged[0].Rows[0][0].Id);
        Assert.Equal(1000, LastSpeedReplayed); // the first row shows straight away
    }

    [Fact]
    public async Task Seek_ShowsTheRowThere()
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["first.csv"]));

        await _session.RunAsync(new ReplayCommand("replay.seek", Amount: 1500));

        Assert.Equal(1500, LastState.PositionMs);
        Assert.Equal(2000, LastSpeedReplayed);
    }

    [Fact]
    public async Task Play_MovesThroughTheLog()
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["first.csv"]));
        await _session.RunAsync(new ReplayCommand("replay.speed", Amount: 8));

        await _session.RunAsync(new ReplayCommand("replay.play"));
        Assert.True(LastState.Playing);

        // At 8 times as fast, two seconds of log take a quarter of a second.
        DateTime giveUp = DateTime.UtcNow.AddSeconds(5);
        while (LastState.Playing && DateTime.UtcNow < giveUp)
        {
            await Task.Delay(20);
        }
        Assert.False(LastState.Playing);
        Assert.Equal(2000, LastState.PositionMs);
        Assert.Equal(3000, LastSpeedReplayed);
    }

    [Fact]
    public async Task Close_GoesBackToLiveValues()
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: ["first.csv"]));

        await _session.RunAsync(new ReplayCommand("replay.close"));

        Assert.False(_session.IsOpen);
        Assert.Empty(LastState.Open);
        Assert.NotNull(_logsChanged);
        Assert.Empty(_logsChanged);
    }

    [Theory]
    [InlineData("../outside.csv")]
    [InlineData("logger.json")]
    [InlineData("missing.csv")]
    public async Task Open_OnlyReadsLogsInTheLogFolder(string file)
    {
        await _session.RunAsync(new ReplayCommand("replay.open", Files: [file]));

        Assert.Single(_sent.OfType<ReplayErrorMessage>());
        Assert.False(_session.IsOpen);
    }

    [Fact]
    public async Task PlayWithNothingOpen_SaysSo()
    {
        await _session.RunAsync(new ReplayCommand("replay.play"));

        ReplayErrorMessage error = Assert.Single(_sent.OfType<ReplayErrorMessage>());
        Assert.Equal("Open a log to replay first.", error.Text);
    }
}
