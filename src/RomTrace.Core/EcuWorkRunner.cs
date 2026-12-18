using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace RomTrace.Core;

/// <summary>
/// Gives <see cref="IEcuWork"/> its turns on the connection, one after another, for while no live
/// values are being read from the ECU.
/// </summary>
public static class EcuWorkRunner
{
    // As when reading live values: one bad answer happens now and then, but this many in a row
    // means the ECU has gone away.
    private const int MaxBadAnswersInARow = 5;

    // How often to ask whether there's work, while there's none.
    private static readonly TimeSpan WaitForWork = TimeSpan.FromMilliseconds(50);

    // Gives any stray bytes time to arrive, so the next request can throw them away.
    private static readonly TimeSpan WaitAfterBadAnswer = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gives turns on a background thread until <paramref name="cancellationToken"/> is cancelled.
    /// Nothing else may use the connection until the returned task has finished. It fails if the
    /// connection is lost.
    /// </summary>
    /// <param name="logger">Where bad answers from the ECU are noted. Without one, they aren't.</param>
    public static Task RunAsync(IEcuConnection ecu, IEcuWork work, CancellationToken cancellationToken, ILogger? logger = null)
    {
        ILogger loggerOrNothing = logger ?? NullLogger.Instance;
        return Task.Run(() => Run(ecu, work, cancellationToken, loggerOrNothing));
    }

    private static void Run(IEcuConnection ecu, IEcuWork work, CancellationToken cancellationToken, ILogger logger)
    {
        int badAnswersInARow = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!work.HasWork)
            {
                cancellationToken.WaitHandle.WaitOne(WaitForWork);
                continue;
            }

            Exception? badAnswer = DoOneTurn(ecu, work, logger);
            if (badAnswer is null)
            {
                badAnswersInARow = 0;
                continue;
            }

            badAnswersInARow++;
            if (badAnswersInARow >= MaxBadAnswersInARow)
            {
                throw new IOException(badAnswer.Message, badAnswer);
            }
            cancellationToken.WaitHandle.WaitOne(WaitAfterBadAnswer);
        }
    }

    /// <summary>
    /// Does one turn. Returns null if it went well, or the bad answer, which the work has then
    /// been told about. Throws if the connection is lost.
    /// </summary>
    internal static Exception? DoOneTurn(IEcuConnection ecu, IEcuWork work, ILogger logger)
    {
        try
        {
            work.DoOneTurn(ecu);
            return null;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidDataException)
        {
            logger.LogWarning("Bad answer from the ECU, to other work's request: {Message}", ex.Message);
            work.AnswerFailed();
            return ex;
        }
        catch (Exception ex)
        {
            // Always the same type, whatever the work threw. Some types, like FormatException,
            // would be taken for a live value that can't be worked out, with the connection still good.
            throw new InvalidOperationException($"Talking to the ECU failed. {ex.Message}", ex);
        }
    }
}
