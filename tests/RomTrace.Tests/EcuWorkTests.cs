using RomTrace.Core;
using RomTrace.PluginApi;

namespace RomTrace.Tests;

/// <summary>
/// Other work getting its turns on the ECU connection: between rows of live values, and on a
/// thread of its own.
/// </summary>
public class EcuWorkTests
{
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(20);

    // A made-up parameter, like the ones in TestData/sample-logger.json.
    private static readonly Parameter TestSpeed = new("P103", "Test Speed", "rpm", 0x104, 2, false, null, "x/8", "0");

    private readonly WatchedEcu _ecu = new();
    private readonly TestEcuWork _work = new();
    private readonly ManualClock _clock = new();

    // What happened, in order: "row" and "turn". Only the reader's thread adds to it.
    private readonly List<string> _events = [];

    // Reads until there are this many rows, with the clock going on this far at each.
    private async Task ReadRowsAsync(int rows, TimeSpan timePerRow, bool fastPolling, IReadOnlyList<ILogParameter>? parameters = null)
    {
        Action<IEcuConnection> turn = _work.Turn;
        _work.Turn = ecu =>
        {
            _events.Add("turn");
            turn(ecu);
        };
        using var stop = new CancellationTokenSource();
        var progress = new RowAction(() =>
        {
            _events.Add("row");
            _clock.GoOn(timePerRow);
            if (_events.Count(e => e == "row") == rows)
            {
                stop.Cancel();
            }
        });

        await LiveDataReader.RunAsync(_ecu, parameters ?? [TestSpeed], fastPolling, progress, stop.Token, work: _work, clock: _clock)
            .WaitAsync(LongWait);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhileReading_ATurnComesAfterARow_AtLeastASecondAfterTheLast(bool fastPolling)
    {
        await ReadRowsAsync(rows: 8, TimeSpan.FromMilliseconds(400), fastPolling);

        // 1.2 seconds is the first whole row past a second. None after the last row: it was told to stop.
        Assert.Equal(["row", "turn", "row", "row", "row", "turn", "row", "row", "row", "turn", "row"], _events);
        Assert.Empty(_ecu.Mistakes);
        Assert.Equal(fastPolling ? 4 : 0, _ecu.FastPollStarts); // at the start, and after each turn
    }

    [Fact]
    public async Task WhileReading_WithNothingToDo_FastPollingIsLeftAlone()
    {
        _work.Wanted = false;

        await ReadRowsAsync(rows: 5, TimeSpan.FromSeconds(2), fastPolling: true);

        Assert.Equal(0, _work.Turns);
        Assert.Equal(1, _ecu.FastPollStarts);
    }

    [Fact]
    public async Task WhileReadingOnlyDeviceValues_TheReaderGivesNoTurns()
    {
        var afr = new DeviceParameter(new TestDevice(_ => 14.7), new ExternalParameter("afr", "Test AFR", "AFR"));

        await ReadRowsAsync(rows: 3, TimeSpan.FromSeconds(2), fastPolling: false, [afr]);

        Assert.Equal(0, _work.Turns);
    }

    public static TheoryData<Exception> BadAnswers => [new TimeoutException(), new IOException(), new InvalidDataException()];

    [Theory]
    [MemberData(nameof(BadAnswers))]
    public async Task WhileReading_BadAnswers_AreTold_AndTheRowsCarryOn(Exception badAnswer)
    {
        _work.Turn = _ => throw badAnswer;

        // More turns than the bad answers in a row that end the reading when they're the rows' own.
        await ReadRowsAsync(rows: 8, TimeSpan.FromSeconds(2), fastPolling: true);

        Assert.Equal(7, _work.Turns);
        Assert.Equal(7, _work.AnswersFailed);
    }

    // A FormatException from the reader itself means a value can't be worked out, with the
    // connection still good. From a turn it mustn't look like that.
    public static TheoryData<Exception> LostConnections => [new InvalidOperationException("The port is closed."), new FormatException("made up")];

    [Theory]
    [MemberData(nameof(LostConnections))]
    public async Task WhileReading_AnythingElseThrown_EndsTheReading(Exception lost)
    {
        _work.Turn = _ => throw lost;

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadRowsAsync(rows: 3, TimeSpan.Zero, fastPolling: true));

        Assert.Same(lost, failure.InnerException);
        Assert.Equal(["row", "turn"], _events);
        Assert.Equal(0, _work.AnswersFailed);
    }

    [Fact]
    public async Task OnItsOwnThread_FiveBadAnswersInARow_MeanTheConnectionIsLost()
    {
        _work.Turn = _ => throw new TimeoutException("No answer.");

        var failure = await Assert.ThrowsAsync<IOException>(() =>
            EcuWorkRunner.RunAsync(_ecu, _work, CancellationToken.None).WaitAsync(LongWait));

        Assert.Equal("No answer.", failure.Message);
        Assert.Equal(5, _work.Turns);
        Assert.Equal(5, _work.AnswersFailed);
    }

    [Fact]
    public async Task OnItsOwnThread_AGoodAnswer_StartsTheCountAgain()
    {
        using var stop = new CancellationTokenSource();
        int turns = 0;
        _work.Turn = _ =>
        {
            turns++;
            if (turns == 10)
            {
                stop.Cancel();
            }
            else if (turns != 5)
            {
                throw new InvalidDataException();
            }
        };

        await EcuWorkRunner.RunAsync(_ecu, _work, stop.Token).WaitAsync(LongWait); // doesn't throw

        Assert.Equal(10, turns);
        Assert.Equal(8, _work.AnswersFailed);
    }

    /// <summary>
    /// Runs the action for each row, on the reader's thread.
    /// </summary>
    private sealed class RowAction(Action onRow) : IProgress<LogRow>
    {
        public void Report(LogRow value) => onRow();
    }

    /// <summary>
    /// A clock that only moves when the test says. Used on the reader's thread only.
    /// </summary>
    private sealed class ManualClock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now;

        public void GoOn(TimeSpan time) => _now += time.Ticks;
    }
}
