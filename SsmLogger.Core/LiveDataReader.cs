using System.Diagnostics;

namespace SsmLogger.Core;

/// <summary>
/// Reads the chosen parameters from the ECU over and over, and hands each row to the UI.
/// </summary>
/// <remarks>
/// How the threading works:
///
/// 1. <see cref="RunAsync"/> starts the read loop on a background thread with Task.Run,
///    so the UI thread never sits waiting on the (slow) ECU.
/// 2. Each finished row goes to <see cref="IProgress{T}.Report"/>. When the UI creates a
///    Progress&lt;LogRow&gt;, Progress remembers the UI thread and runs the UI's callback
///    there, so the callback can safely update controls.
/// 3. To stop, the UI cancels the CancellationToken. The loop checks it before each
///    read and finishes cleanly.
///
/// This class doesn't save anything. Whoever receives the rows decides whether to write
/// them to a file, so logging can be switched on and off without stopping the reads.
/// </remarks>
public static class LiveDataReader
{
    // A single bad packet happens now and then (electrical noise). This many in a row means the ECU has gone away.
    private const int MaxErrorsInARow = 5;

    /// <summary>
    /// Reads until <paramref name="cancellationToken"/> is cancelled. The returned task
    /// fails if the ECU stops answering.
    /// </summary>
    public static Task RunAsync(
        IEcuConnection ecu,
        IReadOnlyList<Parameter> parameters,
        IProgress<LogRow> progress,
        CancellationToken cancellationToken)
    {
        return Task.Run(() => Run(ecu, parameters, progress, cancellationToken));
    }

    // Everything in here runs on a background thread. Don't touch any UI controls in here!
    private static void Run(
        IEcuConnection ecu,
        IReadOnlyList<Parameter> parameters,
        IProgress<LogRow> progress,
        CancellationToken cancellationToken)
    {
        // Every address we need, without duplicates. (Coolant Temperature in F and in C read the same byte.)
        int[] addresses = parameters.SelectMany(p => p.Addresses).Distinct().ToArray();

        var stopwatch = Stopwatch.StartNew();
        int errorsInARow = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            byte[] bytes;
            try
            {
                bytes = ecu.ReadAddresses(addresses);
                errorsInARow = 0;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or InvalidDataException)
            {
                errorsInARow++;
                if (errorsInARow >= MaxErrorsInARow)
                {
                    throw;
                }

                // Give any stray bytes time to arrive, so the next request can throw them away.
                Thread.Sleep(100);
                continue;
            }

            // Remember which byte came from which address, so each parameter can pick out its own.
            var byteAtAddress = new Dictionary<int, byte>();
            for (int i = 0; i < addresses.Length; i++)
            {
                byteAtAddress[addresses[i]] = bytes[i];
            }

            double[] values = new double[parameters.Count];
            for (int i = 0; i < parameters.Count; i++)
            {
                byte[] raw = parameters[i].Addresses.Select(address => byteAtAddress[address]).ToArray();
                values[i] = parameters[i].Convert(raw);
            }

            progress.Report(new LogRow(DateTime.Now, stopwatch.Elapsed, values));
        }
    }
}
