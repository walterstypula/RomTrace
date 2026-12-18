namespace RomTrace.Core;

/// <summary>
/// Work that needs the ECU now and then, done in short turns on the connection the live values
/// are read over. An ECU can only be asked one thing at a time, so the work never uses the
/// connection except in a turn.
/// </summary>
/// <remarks>
/// <see cref="HasWork"/>, <see cref="DoOneTurn"/> and <see cref="AnswerFailed"/> are called on the
/// thread that's using the connection, one at a time, but it isn't always the same thread.
/// <see cref="Disconnected"/> comes once that thread is done with the connection. They must be
/// quick, and must never wait for a command to finish: a command may be waiting for that thread
/// to stop. Only <see cref="DoOneTurn"/> may throw.
/// </remarks>
public interface IEcuWork
{
    /// <summary>
    /// Whether there's anything to ask the ECU now. Asked often, so it must be cheap.
    /// </summary>
    bool HasWork { get; }

    /// <summary>
    /// Does one small piece of the work, like one request and its answer. Live values wait for it.
    /// </summary>
    /// <param name="ecu">The connection, with nothing else using it. Only for this turn: don't keep it.</param>
    /// <remarks>
    /// What it throws says what went wrong:
    /// - <see cref="TimeoutException"/>, <see cref="IOException"/> or <see cref="InvalidDataException"/>
    ///   is a bad answer, as it is when reading live values. <see cref="AnswerFailed"/> is called,
    ///   and everything carries on. While no ECU values are read, five in a row mean the
    ///   connection is lost. While they are, their own reads find that out.
    /// - Anything else, like the port being closed, means the connection is lost straight away.
    /// </remarks>
    void DoOneTurn(IEcuConnection ecu);

    /// <summary>
    /// The last turn got no answer, or a bad one, so nothing may be taken from it.
    /// </summary>
    void AnswerFailed();

    /// <summary>
    /// The connection has been closed, on purpose or because it was lost. The next turn may be
    /// with another car.
    /// </summary>
    void Disconnected();
}
