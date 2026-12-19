using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace RomTrace.Core;

/// <summary>
/// A connection through a real cable that doesn't wait for ever. If the cable's driver doesn't
/// come back from a call in time, the call fails instead, and so does every call after it.
/// </summary>
/// <remarks>
/// There's no safe way to interrupt a driver, or to close a connection while its driver is busy.
/// So every call runs on a thread that belongs to this connection, and the caller waits for that
/// thread only so long. When it gives up, closing the connection is put in that thread's queue,
/// behind the call that's stuck. If the driver ever comes back, the connection is closed then,
/// and nothing else is sent. If it never does, the thread waits until RomTrace closes.
/// </remarks>
public sealed class TimeLimitedEcuConnection : IEcuConnection
{
    private readonly string _cableName;
    private readonly TimeSpan _longestWait;
    private readonly ILogger _logger;
    private readonly BlockingCollection<Action> _calls = []; // what the thread does, in order
    private readonly Lock _lock = new();   // held while adding a call or closing, never while waiting
    private bool _gaveUp;                  // the driver didn't come back in time
    private volatile Task? _closed;        // closing, from when it's queued. Nothing else may be queued after it

    private IEcuConnection? _connection;   // only used on the thread

    /// <summary>
    /// Doesn't connect yet: <see cref="Open"/> does.
    /// </summary>
    /// <param name="longestWait">How long any one call may take, opening and closing too.</param>
    public TimeLimitedEcuConnection(string cableName, TimeSpan longestWait, ILogger logger)
    {
        _cableName = cableName;
        _longestWait = longestWait;
        _logger = logger;
        // In the background, so a stuck driver doesn't stop RomTrace from closing.
        var thread = new Thread(DoCalls) { IsBackground = true, Name = $"Cable {cableName}" };
        thread.Start();
    }

    /// <summary>
    /// Whether it has been closed, so nothing is using the driver any more.
    /// </summary>
    public bool IsClosed => _closed is not null && _closed.IsCompleted;

    /// <summary>
    /// Makes the real connection. If that fails, this one is closed, and can't be used again.
    /// </summary>
    /// <exception cref="IOException">the driver didn't come back in time</exception>
    public void Open(Func<IEcuConnection> open)
    {
        try
        {
            Call(() => { _connection = open(); });
        }
        catch
        {
            Dispose(); // ends the thread
            throw;
        }
    }

    public EcuInfo ReadEcuInfo() => Call(() => _connection!.ReadEcuInfo());

    public byte[] ReadAddresses(IReadOnlyList<int> addresses) => Call(() => _connection!.ReadAddresses(addresses));

    public byte[] WriteBlock(int address, byte[] bytes) => Call(() => _connection!.WriteBlock(address, bytes));

    public void StartFastPolling(IReadOnlyList<int> addresses) => Call(() => _connection!.StartFastPolling(addresses));

    public byte[] ReadNextFastPoll() => Call(() => _connection!.ReadNextFastPoll());

    public void StopFastPolling() => Call(() => _connection!.StopFastPolling());

    /// <summary>
    /// Closes the connection and waits for that, but not for ever. After giving up there's nothing
    /// to do: the thread closes it, if the driver ever comes back.
    /// </summary>
    public void Dispose()
    {
        Task closed;
        lock (_lock)
        {
            if (_closed is not null)
            {
                return;
            }
            closed = QueueClosing();
        }

        WaitFor(closed);
    }

    private void Call(Action call)
    {
        Call(() =>
        {
            call();
            return true; // nothing to return, but Func needs something
        });
    }

    /// <summary>
    /// Runs a call on the thread and waits for it. An exception from the call is thrown here.
    /// </summary>
    private T Call<T>(Func<T> call)
    {
        Task<T> result;
        lock (_lock)
        {
            if (_gaveUp)
            {
                throw DriverIsStuck();
            }
            ObjectDisposedException.ThrowIf(_closed is not null, this);
            result = Queue(call);
        }

        WaitFor(result);
        return result.Result;
    }

    /// <summary>
    /// Waits for a queued call to finish, and throws what it threw. If it doesn't finish in time,
    /// gives up on the connection.
    /// </summary>
    private void WaitFor(Task result)
    {
        // WaitAny, as it doesn't throw what the call threw wrapped in another exception.
        bool finished = Task.WaitAny([result], _longestWait) == 0;
        if (!finished)
        {
            lock (_lock)
            {
                _gaveUp = true;
                if (_closed is null)
                {
                    QueueClosing();
                }
                _ = LogWhenItComesBackAsync(_closed!);
            }
            throw DriverIsStuck();
        }

        result.GetAwaiter().GetResult();
    }

    // The user has been told by then, so this is only for the log.
    private async Task LogWhenItComesBackAsync(Task closed)
    {
        _logger.LogWarning("The driver of the cable {Cable} didn't come back in time", _cableName);
        try
        {
            await closed;
            _logger.LogInformation("The driver of the cable {Cable} came back, and the connection is closed", _cableName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The driver of the cable {Cable} came back, but the connection didn't close cleanly", _cableName);
        }
    }

    private Task QueueClosing()
    {
        Task closed = Queue(() =>
        {
            _connection?.Dispose(); // null if it never opened
            return true;
        });
        _closed = closed;
        _calls.CompleteAdding(); // the thread ends after this one
        return closed;
    }

    private Task<T> Queue<T>(Func<T> call)
    {
        var result = new TaskCompletionSource<T>();
        _calls.Add(() =>
        {
            try
            {
                result.SetResult(call());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        });
        return result.Task;
    }

    private void DoCalls()
    {
        foreach (Action call in _calls.GetConsumingEnumerable())
        {
            call();
        }
    }

    private IOException DriverIsStuck()
    {
        return new IOException($"The driver of the cable \"{_cableName}\" stopped answering. {WhatToDo}");
    }

    /// <summary>
    /// What the user can do about a driver that doesn't come back, for a message.
    /// </summary>
    public const string WhatToDo =
        "Unplug the cable from the computer, plug it in again, and connect. If that doesn't help, restart RomTrace.";
}
