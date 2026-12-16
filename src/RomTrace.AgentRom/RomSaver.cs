using System.Text.Json.Nodes;
using RomTrace.Profiles;
using RomTrace.RomEditor;

namespace RomTrace.AgentRom;

/// <summary>
/// A save that has passed its checks, with what must be found before the ROM is written: after
/// that, there are no changes left to find.
/// </summary>
/// <param name="RomPath">the new ROM's full path</param>
/// <param name="ListPath">the full path of the list of changes beside it</param>
/// <param name="Changes">the values that differ</param>
/// <param name="SwitchesChanged">the switches that differ, each in words</param>
/// <param name="ChangesInRom">how many values and switches differ, each counted once</param>
public sealed record PlannedSave(RomDraft Draft, string RomPath, string ListPath, List<ChangedValue> Changes, List<string> SwitchesChanged,
    int ChangesInRom, List<string> Warnings);

/// <summary>
/// Saves a ROM the agent has changed as a new file, with a list of the changes beside it. Whether
/// the user allows that is for the caller to check first.
/// </summary>
public static class RomSaver
{
    private const string NotFixed = "The checksums were NOT fixed, so the flashing tool must fix them, or the car may not start.";

    /// <param name="checkPath">throws if the agent may not save to this full path; gives it back ready to use</param>
    /// <param name="close">closes the ROM, once its new file is written</param>
    public static JsonObject Save(RomDraft draft, ToolArguments arguments, Func<string, string> checkPath, Action<RomDraft> close)
    {
        PlannedSave plan = Plan(draft, arguments, checkPath);
        ChecksumReport report = WriteRom(draft, plan.RomPath);
        close(draft);
        return Finish(plan, report);
    }

    /// <summary>
    /// Checks that the ROM can be saved, and finds its changes. Writes nothing.
    /// </summary>
    /// <param name="checkPath">throws if the agent may not save to this full path; gives it back ready to use</param>
    public static PlannedSave Plan(RomDraft draft, ToolArguments arguments, Func<string, string> checkPath)
    {
        ThrowIfShouldntBeSaved(draft);
        string romPath = NewRomPath(draft, arguments.Text("fileName"), checkPath);
        string listPath = Path.ChangeExtension(romPath, ".changes.txt");
        ThrowIfTaken(romPath);
        ThrowIfTaken(listPath);

        return new PlannedSave(draft, romPath, listPath, ChangeList.Of(draft.Rom), ChangeList.DescribeSwitchesChanged(draft.Rom),
            draft.CountChanges(), Warnings(draft));
    }

    /// <summary>
    /// Writes the list of changes beside the ROM just saved, and gives the agent's answer.
    /// </summary>
    /// <param name="report">the new ROM's checksums</param>
    public static JsonObject Finish(PlannedSave plan, ChecksumReport report)
    {
        bool areFixed = report.Status == ChecksumStatus.Good;
        string checksums = areFixed ? report.Text : $"{report.Text} {NotFixed}";
        JsonObject answer = RomAnswer.AboutRom(plan.Draft);
        answer["savedAs"] = plan.RomPath;
        answer["changesInRom"] = plan.ChangesInRom;
        answer["checksumsFixed"] = areFixed;
        answer["checksums"] = checksums;
        if (plan.Warnings.Count > 0)
        {
            answer["warnings"] = Answer.TextArray(plan.Warnings);
        }
        string list = ChangeList.ToText(plan.Draft, plan.Changes, plan.SwitchesChanged, plan.RomPath, checksums, plan.Warnings, plan.Draft.IsOpenInRomTrace);
        WriteChangeList(answer, plan.ListPath, list, TableChanger.DescribeChanges(plan.Changes, plan.SwitchesChanged));
        if (plan.Draft.IsOpenInRomTrace)
        {
            answer["note"] = "The new file is now the ROM open in RomTrace, and undo starts again from there.";
        }
        else
        {
            answer["closed"] = true;
        }
        answer["important"] = ChangeList.DontFlashYet;
        return answer;
    }

    // What was said when the ROM was opened is said again, as the user may read only the list of
    // changes. No folders are named, as these go in that list.
    private static List<string> Warnings(RomDraft draft)
    {
        var warnings = new List<string>();
        if (draft.FileHasChanged())
        {
            warnings.Add("The original file has changed on disk, or is gone, since it was opened. The new ROM was made from it as it was when opened.");
        }
        warnings.AddRange(RomAnswer.DefinitionWarnings(draft));
        if (draft.Found.Unreadable.Count > 0)
        {
            List<string> names = draft.Found.Unreadable.Select(file => Path.GetFileName(file.File)).ToList();
            warnings.Add($"Some definition files couldn't be read or used, so one that fits this ROM better may have been missed: {RomDefinitionFinder.NameSome(names)}.");
        }
        return warnings;
    }

    private static void ThrowIfShouldntBeSaved(RomDraft draft)
    {
        if (draft.ChecksumsAsOpened.Status == ChecksumStatus.Wrong)
        {
            throw new ToolException("The ROM wasn't saved. Its checksums were wrong when it was opened, so the file may be a bad read, and fixing them would hide that. The user should look at it in RomTrace.");
        }
        if (draft.CountChanges() == 0)
        {
            throw new ToolException("Nothing has been changed in this ROM, so there's nothing to save.");
        }
    }

    // The full path to save as, always in the original's folder.
    private static string NewRomPath(RomDraft draft, string? fileName, Func<string, string> checkPath)
    {
        fileName ??= Path.GetFileName(RomFiles.SuggestedSavePath(draft.Path));
        NewFileName.ThrowIfNotPlain(fileName);
        return checkPath(Path.Combine(Path.GetDirectoryName(draft.Path)!, fileName));
    }

    private static void ThrowIfTaken(string path)
    {
        if (Path.Exists(path))
        {
            throw new ToolException($"The ROM wasn't saved: {path} is there already, and nothing is ever overwritten. Give another \"fileName\".");
        }
    }

    private static ChecksumReport WriteRom(RomDraft draft, string path)
    {
        try
        {
            return draft.Rom.SaveAs(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new ToolException($"The ROM wasn't saved. It's still open, with its changes. {ex.Message}", ex);
        }
    }

    // The ROM is saved by now, so a list that can't be written isn't an error: the agent must know
    // the ROM is there. The changes go in the answer instead, as many as fit in one an agent app
    // will take.
    private static void WriteChangeList(JsonObject answer, string path, string text, List<JsonNode?> changes)
    {
        string problem;
        try
        {
            if (SafeFile.WriteNewText(path, text))
            {
                answer["changeList"] = path;
                return;
            }
            problem = $"{path} is there already.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = ex.Message;
        }

        string howMany = changes.Count > TableChanger.ChangesAtOnce
            ? $"There are {changes.Count}, and only the first {TableChanger.ChangesAtOnce} are given here: show the user those, and say that comparing the new ROM with the original in RomTrace shows them all."
            : "Show the user the changes given here.";
        answer["changeListProblem"] = $"The ROM was saved, but without the text file that lists its changes. {problem} {howMany}";
        answer["changesTotal"] = changes.Count;
        var firstChanges = new JsonArray();
        foreach (JsonNode? change in changes.Take(TableChanger.ChangesAtOnce))
        {
            firstChanges.Add(change);
        }
        answer["changes"] = firstChanges;
    }
}
