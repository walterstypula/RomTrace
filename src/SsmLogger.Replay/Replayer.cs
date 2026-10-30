using SsmLogger.Trace;

namespace SsmLogger.Replay;

/// <summary>
/// Plays a log like a video: play, pause, a speed, and a place to jump to. It has no clock of
/// its own: whoever uses it says how much time has passed (<see cref="Advance"/>), so it can be
/// tested without waiting.
/// </summary>
/// <remarks>
/// It isn't safe to use from two threads at once.
/// </remarks>
public sealed class Replayer
{
    public const double SlowestSpeed = 0.5;
    public const double FastestSpeed = 8;

    public Replayer(LoggedRun run)
    {
        Run = run;
    }

    public LoggedRun Run { get; }

    /// <summary>
    /// How far into the log it is.
    /// </summary>
    public TimeSpan Position { get; private set; }

    /// <summary>
    /// How fast it plays: 1 is as fast as the log was made, 2 is twice as fast.
    /// </summary>
    public double Speed { get; private set; } = 1;

    public bool Playing { get; private set; }

    /// <summary>
    /// Plays from where it is, or from the start if it got to the end.
    /// </summary>
    public void Play()
    {
        if (Position >= Run.Duration)
        {
            Position = TimeSpan.Zero;
        }
        Playing = true;
    }

    public void Pause()
    {
        Playing = false;
    }

    /// <summary>
    /// Sets the speed, kept between <see cref="SlowestSpeed"/> and <see cref="FastestSpeed"/>.
    /// </summary>
    public void SetSpeed(double speed)
    {
        Speed = Math.Clamp(speed, SlowestSpeed, FastestSpeed);
    }

    /// <summary>
    /// Jumps to a place in the log, kept between its start and its end.
    /// </summary>
    public void Seek(TimeSpan position)
    {
        Position = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, Run.Duration.Ticks));
    }

    /// <summary>
    /// Moves on by this much real time, at the speed, while playing. It stops at the end.
    /// </summary>
    public void Advance(TimeSpan realTime)
    {
        if (!Playing)
        {
            return;
        }

        Position += realTime * Speed;
        if (Position >= Run.Duration)
        {
            Position = Run.Duration;
            Playing = false;
        }
    }

    /// <summary>
    /// The row at the place it's at: the last one read by then. Null for a log with no rows.
    /// </summary>
    public IReadOnlyList<LiveValue>? CurrentRow()
    {
        IReadOnlyList<LiveValue>? current = null;
        for (int i = 0; i < Run.Rows.Count; i++)
        {
            if (Run.Times[i] > Position)
            {
                break;
            }
            current = Run.Rows[i];
        }

        // Before the first row's time, show the first row.
        if (current is null && Run.Rows.Count > 0)
        {
            current = Run.Rows[0];
        }
        return current;
    }
}
