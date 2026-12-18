using RomTrace.Core;

namespace RomTrace.Tests;

/// <summary>
/// Stands in for work that needs the ECU: each turn does what the test says (reading one address,
/// unless it says otherwise), and it counts what it was told.
/// </summary>
internal sealed class TestEcuWork : IEcuWork
{
    private int _turns;
    private int _answersFailed;
    private int _timesDisconnected;

    // Set by the test, read on the thread that gives the turns.
    public volatile bool Wanted = true;
    public volatile Action<IEcuConnection> Turn = ecu => ecu.ReadAddresses([0x9000]);

    /// <summary>
    /// Thrown when it's told the connection was closed, if set.
    /// </summary>
    public Exception? DisconnectedFailure { get; init; }

    public int Turns => Volatile.Read(ref _turns);

    public int AnswersFailed => Volatile.Read(ref _answersFailed);

    public int TimesDisconnected => Volatile.Read(ref _timesDisconnected);

    public bool HasWork => Wanted;

    public void DoOneTurn(IEcuConnection ecu)
    {
        // Counted first, so turns that fail are too.
        Interlocked.Increment(ref _turns);
        Turn(ecu);
    }

    public void AnswerFailed() => Interlocked.Increment(ref _answersFailed);

    public void Disconnected()
    {
        Interlocked.Increment(ref _timesDisconnected);
        if (DisconnectedFailure is not null)
        {
            throw DisconnectedFailure;
        }
    }
}
