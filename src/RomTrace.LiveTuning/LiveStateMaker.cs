using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning;

/// <summary>
/// Puts what's known of the patch and the tables in the words the page is sent.
/// </summary>
internal static class LiveStateMaker
{
    public static string PatchWord(FoundPatchRecord? found)
    {
        if (found is null || found.Status == PatchRecordStatus.None)
        {
            return "none";
        }
        return found.Status == PatchRecordStatus.Ok ? "ok" : "damaged";
    }

    /// <param name="markerProblem">what's wrong with the car's marker, or ""</param>
    public static string Problem(FoundPatchRecord? found, string markerProblem)
    {
        if (found is null)
        {
            return ""; // no ROM is open, which the page shows already
        }
        if (found.Status == PatchRecordStatus.None)
        {
            return $"{found.Problem} Live tuning needs one.";
        }
        return found.Status == PatchRecordStatus.Ok ? markerProblem : found.Problem;
    }

    public static string WritingWord(bool isOn, bool isBeingTurnedOn, bool canBeTurnedOn)
    {
        if (isOn)
        {
            return "on";
        }
        if (isBeingTurnedOn)
        {
            return "turningOn";
        }
        return canBeTurnedOn ? "ask" : "off";
    }

    /// <summary>
    /// The table under each of its names.
    /// </summary>
    public static List<LiveTableInfo> Describe(LiveTable table, bool writingIsOn, bool hasPatch, bool waitsForLogFile)
    {
        string state = table.State;
        bool differs = state == LiveTableStates.Differs;
        int differing = differs ? table.CountDifferingCells() : 0;
        int pastLimits = differs ? table.CountDifferingPastLimits() : 0;
        bool canStartFromTable = LiveRules.WhyNotStartFromTable(table, table.Names[0].Name, writingIsOn) is null;
        string text = LiveTableText.For(table, writingIsOn, hasPatch, waitsForLogFile);

        var infos = new List<LiveTableInfo>();
        foreach (NamedCells named in table.Names)
        {
            infos.Add(new LiveTableInfo(named.Name, state, text, differing, pastLimits, table.WaitingCells, canStartFromTable));
        }
        return infos;
    }
}
