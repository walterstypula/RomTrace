using Microsoft.Extensions.Logging;
using RomTrace.Core;
using RomTrace.PluginApi;

namespace RomTrace.Tests;

public class LiveDataReaderTests
{
    // Made-up parameters, like the ones in TestData/sample-logger.json.
    private static readonly Parameter TestSpeed = new("P103", "Test Speed", "rpm", 0x104, 2, false, null, "x/8", "0");
    private static readonly Parameter TestTempF = new("P102", "Test Temperature", "F", 0x102, 1, false, null, "(x-50)*9/5+32", "0");
    private static readonly Parameter TestTempC = new("P102", "Test Temperature", "C", 0x102, 1, false, null, "x-50", "0");

    [Fact]
    public async Task RunAsync_ReportsRowsUntilCancelled()
    {
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        await LiveDataReader.RunAsync(new SimulatedEcuConnection(), [TestSpeed, TestTempF], fastPolling: false, progress, stop.Token);

        Assert.True(progress.Rows.Count > 1);
        Assert.All(progress.Rows, row => Assert.Equal(2, row.Values.Length));
    }

    [Fact]
    public async Task RunAsync_ReadsEachAddressOnce()
    {
        var ecu = new FakeEcu(addresses => [0x0F, 0xA0, 0x8C]);
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ => stop.Cancel();

        await LiveDataReader.RunAsync(ecu, [TestSpeed, TestTempF, TestTempC], fastPolling: false, progress, stop.Token);

        Assert.Equal([0x104, 0x105, 0x102], ecu.LastAddresses); // 0x102 only once, though two parameters use it
        Assert.Equal([500, 194, 90], progress.Rows[0].Values);
    }

    [Fact]
    public async Task RunAsync_EcuStopsAnswering_Throws()
    {
        var ecu = new FakeEcu(addresses => throw new TimeoutException());

        await Assert.ThrowsAsync<TimeoutException>(() =>
            LiveDataReader.RunAsync(ecu, [TestSpeed], fastPolling: false, new RowCollector(), CancellationToken.None));
    }

    [Fact]
    public async Task RunAsync_OneBadPacket_KeepsReading()
    {
        int calls = 0;
        var ecu = new FakeEcu(addresses => ++calls == 1 ? throw new InvalidDataException() : [0x0F, 0xA0]);
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ => stop.Cancel();

        await LiveDataReader.RunAsync(ecu, [TestSpeed], fastPolling: false, progress, stop.Token);

        Assert.Single(progress.Rows);
    }

    [Fact]
    public async Task RunAsync_OneBadPacket_IsLoggedAsAWarning()
    {
        int calls = 0;
        var ecu = new FakeEcu(addresses => ++calls == 1 ? throw new InvalidDataException("Bad bytes 80 F0") : [0x0F, 0xA0]);
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ => stop.Cancel();
        var logs = new TestLoggerFactory();

        await LiveDataReader.RunAsync(ecu, [TestSpeed], fastPolling: false, progress, stop.Token, logs.CreateLogger("test"));

        TestLoggerFactory.Entry entry = Assert.Single(logs.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Bad answer from the ECU (1 in a row): Bad bytes 80 F0", entry.Message);
    }

    [Fact]
    public async Task RunAsync_EcuAndDeviceValues_GoInTheSameRow()
    {
        var ecu = new FakeEcu(addresses => [0x0F, 0xA0]);
        var afr = new DeviceParameter(new TestDevice(id => id == "afr" ? 14.7 : null), new ExternalParameter("afr", "Test AFR", "AFR"));
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ => stop.Cancel();

        await LiveDataReader.RunAsync(ecu, [TestSpeed, afr], fastPolling: false, progress, stop.Token);

        Assert.Equal([0x104, 0x105], ecu.LastAddresses); // the device value doesn't add anything to the ECU request
        Assert.Equal([500, 14.7], progress.Rows[0].Values);
    }

    [Fact]
    public async Task RunAsync_DeviceValuesOnly_NeedNoEcu()
    {
        var afr = new DeviceParameter(new TestDevice(_ => 14.7), new ExternalParameter("afr", "Test AFR", "AFR"));
        var noReading = new DeviceParameter(new TestDevice(_ => null), new ExternalParameter("egt", "Test EGT", "C"));
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ =>
        {
            if (progress.Rows.Count == 3)
            {
                stop.Cancel();
            }
        };

        await LiveDataReader.RunAsync(null, [afr, noReading], fastPolling: false, progress, stop.Token);

        Assert.Equal(3, progress.Rows.Count);
        Assert.All(progress.Rows, row => Assert.Equal(14.7, row.Values[0]));
        Assert.All(progress.Rows, row => Assert.True(double.IsNaN(row.Values[1]))); // no reading yet
    }

    [Fact]
    public async Task RunAsync_EcuParametersWithoutAnEcu_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            LiveDataReader.RunAsync(null, [TestSpeed], fastPolling: false, new RowCollector(), CancellationToken.None));
    }

    [Fact]
    public async Task RunAsync_FastPolling_SendsTheRequestOnce_AndStopsAtTheEnd()
    {
        var ecu = new FakeEcu(addresses => [0x0F, 0xA0]);
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ =>
        {
            if (progress.Rows.Count == 3)
            {
                stop.Cancel();
            }
        };

        await LiveDataReader.RunAsync(ecu, [TestSpeed], fastPolling: true, progress, stop.Token);

        Assert.Equal(3, progress.Rows.Count);
        Assert.All(progress.Rows, row => Assert.Equal(500, row.Values[0]));
        Assert.Equal(1, ecu.FastPollStarts);
        Assert.Equal(0, ecu.ReadAddressesCalls);
        Assert.Equal(1, ecu.FastPollStops); // so the line is quiet for whatever comes next
    }

    [Fact]
    public async Task RunAsync_FastPolling_BadAnswer_StopsAndStartsAgain()
    {
        int answers = 0;
        var ecu = new FakeEcu(addresses => ++answers == 2 ? throw new InvalidDataException() : [0x0F, 0xA0]);
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ =>
        {
            if (progress.Rows.Count == 2)
            {
                stop.Cancel();
            }
        };

        await LiveDataReader.RunAsync(ecu, [TestSpeed], fastPolling: true, progress, stop.Token);

        Assert.Equal(2, progress.Rows.Count);
        Assert.Equal(2, ecu.FastPollStarts); // a fresh request after the bad answer
        Assert.Equal(2, ecu.FastPollStops);  // once after the bad answer, once at the end
    }

    [Fact]
    public async Task RunAsync_FastPolling_EcuStopsAnswering_Throws()
    {
        var ecu = new FakeEcu(addresses => throw new TimeoutException());

        await Assert.ThrowsAsync<TimeoutException>(() =>
            LiveDataReader.RunAsync(ecu, [TestSpeed], fastPolling: true, new RowCollector(), CancellationToken.None));

        Assert.Equal(ecu.FastPollStarts, ecu.FastPollStops); // every start was stopped again
    }

    [Fact]
    public async Task RunAsync_FastPolling_StartFails_IsStillStopped()
    {
        // Starting can fail after the request reached the ECU (its echo came back garbled, say).
        // Then the ECU may be sending, so every start must be followed by a stop.
        var ecu = new FakeEcu(addresses => [0x0F, 0xA0]) { StartFails = true };

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            LiveDataReader.RunAsync(ecu, [TestSpeed], fastPolling: true, new RowCollector(), CancellationToken.None));

        Assert.True(ecu.FastPollStarts > 0);
        Assert.Equal(ecu.FastPollStarts, ecu.FastPollStops);
    }

    [Fact]
    public async Task RunAsync_FastPolling_MoreAddressesThanOneRequestHolds_ReadsTheNormalWay()
    {
        // One more one-byte parameter than fits in a request, each at an address of its own.
        List<ILogParameter> parameters = [];
        for (int i = 0; i <= SsmPacket.MaxAddressesPerRequest; i++)
        {
            parameters.Add(new Parameter($"P{i}", $"Test {i}", "", 0x1000 + i, 1, false, null, "x", "0"));
        }

        var ecu = new FakeEcu(addresses => new byte[addresses.Count]);
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ => stop.Cancel();

        await LiveDataReader.RunAsync(ecu, parameters, fastPolling: true, progress, stop.Token);

        Assert.Single(progress.Rows);
        Assert.Equal(0, ecu.FastPollStarts);
        Assert.Equal(1, ecu.ReadAddressesCalls);
    }

    [Fact]
    public async Task RunAsync_FastPollingTheSimulator_ReportsRows()
    {
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        await LiveDataReader.RunAsync(new SimulatedEcuConnection(), [TestSpeed, TestTempF], fastPolling: true, progress, stop.Token);

        Assert.True(progress.Rows.Count > 1);
        Assert.All(progress.Rows, row => Assert.Equal(2, row.Values.Length));
    }

    /// <summary>
    /// Collects rows right away on the reader's thread (unlike Progress, which posts them to another thread).
    /// </summary>
    private sealed class RowCollector : IProgress<LogRow>
    {
        public List<LogRow> Rows { get; } = [];

        public Action<LogRow>? OnRow { get; set; }

        public void Report(LogRow value)
        {
            Rows.Add(value);
            OnRow?.Invoke(value);
        }
    }

    /// <summary>
    /// A pretend ECU that answers every read, normal or fast polling, with whatever
    /// <paramref name="answer"/> says, and counts what it was asked to do.
    /// </summary>
    private sealed class FakeEcu(Func<IReadOnlyList<int>, byte[]> answer) : IEcuConnection
    {
        private IReadOnlyList<int>? _fastPollAddresses; // null unless fast polling

        public IReadOnlyList<int> LastAddresses { get; private set; } = [];

        public int ReadAddressesCalls { get; private set; }

        public int FastPollStarts { get; private set; }

        public int FastPollStops { get; private set; }

        // StartFastPolling throws, as if the request went out but its echo came back garbled.
        public bool StartFails { get; init; }

        public EcuInfo ReadEcuInfo() => throw new NotSupportedException();

        public byte[] ReadAddresses(IReadOnlyList<int> addresses)
        {
            ReadAddressesCalls++;
            LastAddresses = addresses;
            return answer(addresses);
        }

        public byte[] WriteBlock(int address, byte[] bytes) => throw new NotSupportedException();

        public void StartFastPolling(IReadOnlyList<int> addresses)
        {
            FastPollStarts++;
            LastAddresses = addresses;
            if (StartFails)
            {
                throw new InvalidDataException("Garbled echo.");
            }

            _fastPollAddresses = addresses;
        }

        public byte[] ReadNextFastPoll()
        {
            if (_fastPollAddresses is null)
            {
                throw new InvalidOperationException("Not fast polling.");
            }

            return answer(_fastPollAddresses);
        }

        public void StopFastPolling()
        {
            FastPollStops++;
            _fastPollAddresses = null;
        }

        public void Dispose()
        {
        }
    }
}
