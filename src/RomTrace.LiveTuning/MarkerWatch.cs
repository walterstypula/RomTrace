using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning;

internal enum MarkerVerdict
{
    Right,
    NotBelievedYet, // it's another one, but that may be a bad answer
    OtherPatch,     // the car hasn't got the open ROM's patch
    OtherSession,   // it has, but the ECU was restarted or it's another car
}

/// <summary>
/// Looks at each marker the car gives, and says whether it's still the car with the open ROM's
/// patch, and the same one as before.
/// </summary>
/// <remarks>
/// The marker's session number is zero when the ECU starts, and a random one once writing was
/// turned on. So while it stays the same, the car still has what was read from it or written to it.
/// </remarks>
internal sealed class MarkerWatch
{
    // Another marker isn't believed the first time, as it may be a bad answer.
    private const int MarkersToBelieve = 2;

    // With nothing else to do, how often to make sure it's still the same car.
    private static readonly TimeSpan TimeBetweenChecks = TimeSpan.FromSeconds(10);

    // Each check leaves a gap in a log file's rows, so there are fewer while one is written. Not
    // none: a restart would go unseen, and the page would go on saying the tables are the same.
    private static readonly TimeSpan TimeBetweenChecksWhileLogging = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _clock;
    private int _othersInARow;
    private bool _answerFailed;   // the car's last answer was bad or lost, so it may be gone
    private long _lastSeen;

    public MarkerWatch(TimeProvider clock)
    {
        _clock = clock;
    }

    /// <summary>
    /// The session number the car has, or null before its first marker.
    /// </summary>
    public uint? SessionNumber { get; private set; }

    /// <summary>
    /// Why the car's marker isn't this ROM's, or "" as far as is known.
    /// </summary>
    public string Problem { get; private set; } = "";

    /// <summary>
    /// True once the right marker was seen, until anything else is.
    /// </summary>
    public bool IsSeen { get; private set; }

    /// <summary>
    /// True when it isn't sure that it's still the same car.
    /// </summary>
    public bool IsInDoubt => !IsSeen || _answerFailed;

    /// <summary>
    /// True when the marker wasn't read for so long that it's time to make sure.
    /// </summary>
    public bool IsCheckDue(bool logFileIsOpen) =>
        _clock.GetElapsedTime(_lastSeen) >= (logFileIsOpen ? TimeBetweenChecksWhileLogging : TimeBetweenChecks);

    /// <param name="marker">the marker's bytes, as the car gave them</param>
    /// <param name="numberBeingWritten">a session number that may have reached the car already, or null</param>
    public MarkerVerdict Look(ReadOnlySpan<byte> marker, RomPatch patch, uint? numberBeingWritten)
    {
        _answerFailed = false;
        MarkerCheck check = PatchMarker.Check(marker, patch);
        bool isThisPatch = check.Match == MarkerMatch.Matches;
        uint? number = check.Marker?.SessionNumber;
        bool isThisSession = SessionNumber is null || number == SessionNumber || number == numberBeingWritten;
        if (isThisPatch && isThisSession)
        {
            SessionNumber = number;
            _othersInARow = 0;
            IsSeen = true;
            _lastSeen = _clock.GetTimestamp();
            return MarkerVerdict.Right;
        }

        IsSeen = false;
        _othersInARow++;
        if (_othersInARow < MarkersToBelieve)
        {
            return MarkerVerdict.NotBelievedYet;
        }
        SessionNumber = null; // whichever it has now is the one to go by from here
        Problem = check.Problem; // "" for another session, as that car can be read all the same
        return isThisPatch ? MarkerVerdict.OtherSession : MarkerVerdict.OtherPatch;
    }

    /// <summary>
    /// The car has this session number from now on, as it read it back.
    /// </summary>
    public void NumberWasWritten(uint number) => SessionNumber = number;

    public void AnswerFailed() => _answerFailed = true;

    /// <summary>
    /// Starts anew, as for a car not seen before.
    /// </summary>
    public void Forget()
    {
        Problem = "";
        IsSeen = false;
        SessionNumber = null;
        _othersInARow = 0;
        _answerFailed = false;
    }
}
