using System.Text.Json.Nodes;
using RomTrace.RomEditor;

namespace RomTrace.AgentRom;

/// <summary>
/// What answers about a ROM have in common: which ROM it is, its units and limits, and whether its
/// definition is the right one.
/// </summary>
public static class RomAnswer
{
    // Said every time, so the agent never takes a copy for the ROM the user is looking at.
    private const string InRomTrace = "the ROM open in RomTrace";
    private const string ACopy = "a copy of the file, not the ROM open in RomTrace";

    // In every answer about a ROM, so that with several open nothing gets mixed up.
    public static JsonObject AboutRom(RomDraft draft)
    {
        return new JsonObject
        {
            ["romId"] = draft.Id,
            ["where"] = draft.IsOpenInRomTrace ? InRomTrace : ACopy,
            ["path"] = draft.Path,
            ["idInRom"] = draft.Found.RomId.InternalIdString,
        };
    }

    public static void AddUnitsAndLimits(JsonObject answer, Scaling scaling)
    {
        answer["units"] = scaling.Units;
        answer["min"] = Answer.Number(scaling.Min);
        answer["max"] = Answer.Number(scaling.Max);
        if (scaling.Min is null && scaling.Max is null)
        {
            answer["limits"] = "The definition gives no min or max, so nothing says which values are safe.";
        }
        else if (scaling.Min is null)
        {
            answer["limits"] = "The definition gives no min.";
        }
        else if (scaling.Max is null)
        {
            answer["limits"] = "The definition gives no max.";
        }
    }

    /// <summary>
    /// Why the definition may not be the right one for this ROM. They name no folders, as they
    /// also go in the text file beside a saved ROM.
    /// </summary>
    public static List<string> DefinitionWarnings(RomDraft draft)
    {
        var warnings = new List<string>();
        string sizeWarning = RomFiles.SizeWarning(draft.FileSize, draft.Found.RomId.FileSize).Trim();
        if (sizeWarning.Length > 0)
        {
            warnings.Add(sizeWarning);
        }
        int others = draft.Found.AlsoMatching.Count;
        if (others > 0)
        {
            string files = others == 1 ? "1 other definition file has" : $"{others} other definition files have";
            warnings.Add($"{files} this ROM too, and may say other things about it. {Path.GetFileName(draft.Found.File)} was used.");
        }
        return warnings;
    }
}
