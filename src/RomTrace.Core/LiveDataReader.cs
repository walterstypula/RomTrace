using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace RomTrace.Core;

/// <summary>
/// Reads the chosen parameters over and over, and hands each row to whoever asked.
/// </summary>
/// <remarks>
/// How the threading works:
///
/// 1. <see cref="RunAsync"/> starts the read loop on a background thread with Task.Run,
///    so nothing else sits waiting on the (slow) ECU.
/// 2. Each finished row goes to <see cref="IProgress{T}.Report"/>, and the caller's
///    IProgress decides which thread handles each row: it can handle it straight away on the
///    reader's thread, or a desktop UI could pass a Progress&lt;LogRow&gt;, which runs its
///    callback on the UI thread.
/// 3. To stop, the caller cancels the CancellationToken. The loop checks it before each
///    read and finishes cleanly.
///
/// ECU parameters are read with fast polling (one request, then the ECU keeps answering by
/// itself) or with one request per row. Either way, the ECU's answers set the pace.
/// Values from external devices (<see cref="DeviceParameter"/>) are just each device's
/// latest reading, picked up as the row is made.
///
/// Other work that needs the ECU gets a short turn on the connection between two rows, on the
/// reader's own thread, so there's never a second thread using the connection.
///
/// This class doesn't save anything. Whoever receives the rows decides whether to write
/// them to a file, so logging can be switched on and off without stopping the reads.
/// </remarks>
public static class LiveDataReader
{
    // A single bad packet happens now and then (electrical noise). This many in a row means the ECU has gone away.
    private const int MaxErrorsInARow = 5;

    // With only device values ticked there's no ECU request to set the pace, so make about 20 rows a second.
    private static readonly TimeSpan DeviceOnlyRowInterval = TimeSpan.FromMilliseconds(50);

    // Each turn for other work leaves a gap in the rows, so there's at least this long between
    // one turn's end and the next one's start.
    private static readonly TimeSpan ShortestTimeBetweenTurns = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Reads until <paramref name="cancellationToken"/> is cancelled. The returned task
    /// fails if the ECU stops answering.
    /// </summary>
    /// <param name="ecu">The ECU connection. Can be null if none of the parameters come from the ECU.</param>
    /// <param name="fastPolling">
    /// Use fast polling: one request, then the ECU keeps answering by itself, which is several
    /// times faster. With more addresses than fit in one request, it reads the normal way anyway.
    /// </param>
    /// <param name="logger">Where bad answers from the ECU are noted. Without one, they aren't.</param>
    /// <param name="work">
    /// Other work that needs the ECU, given a turn between rows. Null for none. It gets no turns
    /// when none of the parameters come from the ECU, as then the connection isn't used here.
    /// </param>
    /// <param name="clock">What the time between turns is measured with; the computer's clock unless a test gives its own.</param>
    public static Task RunAsync(
        IEcuConnection? ecu,
        IReadOnlyList<ILogParameter> parameters,
        bool fastPolling,
        IProgress<LogRow> progress,
        CancellationToken cancellationToken,
        ILogger? logger = null,
        IEcuWork? work = null,
        TimeProvider? clock = null)
    {
        ILogger loggerOrNothing = logger ?? NullLogger.Instance;
        return Task.Run(() => Run(ecu, parameters, fastPolling, progress, cancellationToken, loggerOrNothing, work, clock ?? TimeProvider.System));
    }

    // Everything in here runs on a background thread, so it only reads and reports. Nothing in
    // here may touch UI controls or other shared state. (The logger is fine: loggers are thread-safe.)
    private static void Run(
        IEcuConnection? ecu,
        IReadOnlyList<ILogParameter> parameters,
        bool fastPolling,
        IProgress<LogRow> progress,
        CancellationToken cancellationToken,
        ILogger logger,
        IEcuWork? work,
        TimeProvider clock)
    {
        // Every ECU address we need, without duplicates. (Coolant Temperature in F and in C read the same byte.)
        int[] addresses = parameters.OfType<Parameter>().SelectMany(p => p.Addresses).Distinct().ToArray();
        if (addresses.Length > 0 && ecu is null)
        {
            throw new ArgumentNullException(nameof(ecu), "Reading ECU parameters needs an ECU connection.");
        }

        // Null when only device values are ticked: then there's nothing to read from the ECU.
        EcuReads? ecuReads = addresses.Length > 0 ? new EcuReads(ecu!, addresses, fastPolling, logger) : null;
        if (fastPolling && addresses.Length > SsmPacket.MaxAddressesPerRequest)
        {
            logger.LogInformation("{Count} addresses don't fit in one request, so fast polling is off this time", addresses.Length);
        }

        WorkTurns? workTurns = null;
        if (ecuReads is not null && work is not null)
        {
            workTurns = new WorkTurns(ecu!, work, ecuReads, clock, logger);
        }

        var stopwatch = Stopwatch.StartNew();
        int errorsInARow = 0;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                // Remember which byte came from which address, so each parameter can pick out its own.
                var byteAtAddress = new Dictionary<int, byte>();

                if (ecuReads is not null)
                {
                    byte[] bytes;
                    try
                    {
                        bytes = ecuReads.ReadNext();
                        errorsInARow = 0;
                    }
                    catch (Exception ex) when (ex is TimeoutException or IOException or InvalidDataException)
                    {
                        // When fast polling, a bad answer means we may be out of step with the
                        // ECU's stream of answers. Stop it; the next read starts again with a fresh request.
                        ecuReads.StopFastPollingIfStarted();

                        errorsInARow++;
                        logger.LogWarning("Bad answer from the ECU ({ErrorsInARow} in a row): {Message}", errorsInARow, ex.Message);
                        if (errorsInARow >= MaxErrorsInARow)
                        {
                            throw;
                        }

                        // Give any stray bytes time to arrive, so the next request can throw them away.
                        Thread.Sleep(100);
                        continue;
                    }

                    for (int i = 0; i < addresses.Length; i++)
                    {
                        byteAtAddress[addresses[i]] = bytes[i];
                    }
                }
                else if (cancellationToken.WaitHandle.WaitOne(DeviceOnlyRowInterval))
                {
                    break; // cancelled while waiting
                }

                progress.Report(new LogRow(DateTime.Now, stopwatch.Elapsed, MakeValues(parameters, byteAtAddress)));

                // Not once it's been told to stop: whoever is waiting for that shouldn't wait for a turn too.
                if (workTurns is not null && !cancellationToken.IsCancellationRequested)
                {
                    workTurns.DoOneIfDue();
                }
            }
        }
        finally
        {
            // Stopped (or gave up): tell the ECU to stop sending, so the line is quiet for whatever comes next.
            ecuReads?.StopFastPollingIfStarted();
        }
    }

    /// <summary>
    /// Each parameter's value for one row: ECU parameters from the bytes just read, device
    /// parameters from the device's latest reading.
    /// </summary>
    private static double[] MakeValues(IReadOnlyList<ILogParameter> parameters, Dictionary<int, byte> byteAtAddress)
    {
        double[] values = new double[parameters.Count];
        for (int i = 0; i < parameters.Count; i++)
        {
            values[i] = parameters[i] switch
            {
                Parameter p => p.Convert(p.Addresses.Select(address => byteAtAddress[address]).ToArray()),
                DeviceParameter d => d.ReadLatestValue(),
                _ => throw new NotSupportedException($"Don't know how to read {parameters[i].DisplayName}."),
            };
        }

        return values;
    }

    /// <summary>
    /// Gets the ECU's bytes for each row: by fast polling when it can, or with a request each
    /// time. Remembers whether the ECU is fast polling, so it's always told to stop again.
    /// </summary>
    private sealed class EcuReads(IEcuConnection ecu, int[] addresses, bool fastPolling, ILogger logger)
    {
        // Fast polling needs all the addresses in one request. With more, read the normal way.
        private readonly bool _useFastPolling = fastPolling && addresses.Length <= SsmPacket.MaxAddressesPerRequest;
        private bool _fastPollingStarted;

        public byte[] ReadNext()
        {
            if (!_useFastPolling)
            {
                return ecu.ReadAddresses(addresses);
            }

            if (!_fastPollingStarted)
            {
                // Counted as started before the request goes: if StartFastPolling fails part way
                // (say, its echo comes back garbled), the ECU may have the request anyway, and
                // keep sending. Then it still needs telling to stop.
                _fastPollingStarted = true;
                ecu.StartFastPolling(addresses);
            }

            // The request went once. After that, the ECU sends each answer by itself.
            return ecu.ReadNextFastPoll();
        }

        public void StopFastPollingIfStarted()
        {
            if (!_fastPollingStarted)
            {
                return;
            }

            _fastPollingStarted = false;
            try
            {
                ecu.StopFastPolling();
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or InvalidDataException)
            {
                // The cable has gone, most likely. The next request clears the line anyway, so carry on.
                logger.LogWarning("Couldn't stop fast polling: {Message}", ex.Message);
            }
        }
    }

    /// <summary>
    /// Gives other work its turns between rows, far enough apart to leave most of the time for the rows.
    /// </summary>
    private sealed class WorkTurns(IEcuConnection ecu, IEcuWork work, EcuReads ecuReads, TimeProvider clock, ILogger logger)
    {
        private long? _lastTurnEnded; // a timestamp from the clock; null before the first turn

        public void DoOneIfDue()
        {
            bool tooSoon = _lastTurnEnded is not null && clock.GetElapsedTime(_lastTurnEnded.Value) < ShortestTimeBetweenTurns;
            if (tooSoon || !work.HasWork)
            {
                return;
            }

            // While fast polling, the ECU is sending all the time, and would talk over the turn's
            // answer. The next row starts it again.
            ecuReads.StopFastPollingIfStarted();

            Exception? badAnswer = EcuWorkRunner.DoOneTurn(ecu, work, logger);
            if (badAnswer is not null)
            {
                // Not counted as a bad answer of the rows' own: if the ECU has gone, the next
                // rows fail too. Give any stray bytes time to arrive, so the next request can
                // throw them away.
                Thread.Sleep(100);
            }
            _lastTurnEnded = clock.GetTimestamp();
        }
    }
}
