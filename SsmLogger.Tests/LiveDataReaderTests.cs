using SsmLogger.Core;
using SsmLogger.PluginApi;

namespace SsmLogger.Tests;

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

        await LiveDataReader.RunAsync(new SimulatedEcuConnection(), [TestSpeed, TestTempF], progress, stop.Token);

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

        await LiveDataReader.RunAsync(ecu, [TestSpeed, TestTempF, TestTempC], progress, stop.Token);

        Assert.Equal([0x104, 0x105, 0x102], ecu.LastAddresses); // 0x102 only once, though two parameters use it
        Assert.Equal([500, 194, 90], progress.Rows[0].Values);
    }

    [Fact]
    public async Task RunAsync_EcuStopsAnswering_Throws()
    {
        var ecu = new FakeEcu(addresses => throw new TimeoutException());

        await Assert.ThrowsAsync<TimeoutException>(() =>
            LiveDataReader.RunAsync(ecu, [TestSpeed], new RowCollector(), CancellationToken.None));
    }

    [Fact]
    public async Task RunAsync_OneBadPacket_KeepsReading()
    {
        int calls = 0;
        var ecu = new FakeEcu(addresses => ++calls == 1 ? throw new InvalidDataException() : [0x0F, 0xA0]);
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ => stop.Cancel();

        await LiveDataReader.RunAsync(ecu, [TestSpeed], progress, stop.Token);

        Assert.Single(progress.Rows);
    }

    [Fact]
    public async Task RunAsync_EcuAndDeviceValues_GoInTheSameRow()
    {
        var ecu = new FakeEcu(addresses => [0x0F, 0xA0]);
        var afr = new DeviceParameter(new TestDevice(id => id == "afr" ? 14.7 : null), new ExternalParameter("afr", "Test AFR", "AFR"));
        var progress = new RowCollector();
        using var stop = new CancellationTokenSource();
        progress.OnRow = _ => stop.Cancel();

        await LiveDataReader.RunAsync(ecu, [TestSpeed, afr], progress, stop.Token);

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

        await LiveDataReader.RunAsync(null, [afr, noReading], progress, stop.Token);

        Assert.Equal(3, progress.Rows.Count);
        Assert.All(progress.Rows, row => Assert.Equal(14.7, row.Values[0]));
        Assert.All(progress.Rows, row => Assert.True(double.IsNaN(row.Values[1]))); // no reading yet
    }

    [Fact]
    public async Task RunAsync_EcuParametersWithoutAnEcu_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            LiveDataReader.RunAsync(null, [TestSpeed], new RowCollector(), CancellationToken.None));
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

    private sealed class FakeEcu(Func<IReadOnlyList<int>, byte[]> readAddresses) : IEcuConnection
    {
        public IReadOnlyList<int> LastAddresses { get; private set; } = [];

        public EcuInfo ReadEcuInfo() => throw new NotSupportedException();

        public byte[] ReadAddresses(IReadOnlyList<int> addresses)
        {
            LastAddresses = addresses;
            return readAddresses(addresses);
        }

        public void Dispose()
        {
        }
    }
}
