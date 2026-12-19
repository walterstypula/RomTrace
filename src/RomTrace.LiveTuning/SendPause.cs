namespace RomTrace.LiveTuning;

/// <summary>
/// The short wait after a table is changed, so that quick changes, like a key held down, are
/// sent as one.
/// </summary>
internal sealed class SendPause
{
    private static readonly TimeSpan AfterTheLastChange = TimeSpan.FromSeconds(0.3);

    // So the car still follows while the changes go on and on.
    private static readonly TimeSpan AfterTheFirstChange = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _clock;
    private long? _firstChange; // null when there's nothing to wait for
    private long _lastChange;

    public SendPause(TimeProvider clock)
    {
        _clock = clock;
    }

    public void Changed()
    {
        _lastChange = _clock.GetTimestamp();
        _firstChange ??= _lastChange;
    }

    /// <summary>
    /// Ends the wait: the changes so far are being sent, or there are none any more.
    /// </summary>
    public void End() => _firstChange = null;

    public bool IsOver =>
        _firstChange is null
        || _clock.GetElapsedTime(_lastChange) >= AfterTheLastChange
        || _clock.GetElapsedTime(_firstChange.Value) >= AfterTheFirstChange;
}
