using System.Text.Json.Nodes;
using RomTrace.Mcp.Protocol;
using RomTrace.Profiles;
using RomTrace.RomEditor;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The only tool that writes files: it saves a changed ROM as a new one, with a list of the
/// changes beside it, and only if the user has allowed saving.
/// </summary>
public sealed class RomSaveTool
{
    private const string NotFixed = "The checksums were NOT fixed, so the flashing tool must fix them, or the car may not start.";

    private readonly AllowedFolders _folders;
    private readonly RomDrafts _drafts;
    private readonly bool _allowSave;

    /// <param name="allowSave">whether the user lets the agent save ROMs</param>
    public RomSaveTool(AllowedFolders folders, RomDrafts drafts, bool allowSave)
    {
        _folders = folders;
        _drafts = drafts;
        _allowSave = allowSave;
    }

    public McpTool Tool() =>
        new("save_rom",
            "Saves an open ROM with its changes as a new file in the original's folder, with a text file beside it that lists the changes, then closes it. Never overwrites a file. Works only if the user has turned saving on. Show the user the changes and ask before using it.",
            [
                RomTools.RomId,
                new ToolArgument("fileName", "string", "The new file's name, without a folder, ending in .bin or .hex. If not given, the original's name with \"-changed\" after it."),
            ],
            ReadOnly: false, Destructive: true, arguments => Save(new ToolArguments(arguments)));

    private JsonObject Save(ToolArguments arguments)
    {
        if (!_allowSave)
        {
            throw new ToolException("Saving is turned off. Only the user can turn it on, by adding --allow-save to the options RomTrace.Mcp is started with, in the agent app's MCP settings.");
        }

        RomDraft draft = _drafts.Get(arguments.RequiredText("romId"));
        ThrowIfShouldntBeSaved(draft);
        string romPath = NewRomPath(draft, arguments.Text("fileName"));
        string listPath = Path.ChangeExtension(romPath, ".changes.txt");
        ThrowIfTaken(romPath);
        ThrowIfTaken(listPath);

        // Found now, as once the ROM is saved there are no changes left to find.
        List<ChangedValue> changes = ChangeList.Of(draft.Rom);
        int changesInRom = draft.CountChanges();
        List<string> warnings = Warnings(draft);

        ChecksumReport report = WriteRom(draft, romPath);
        _drafts.Remove(draft);

        bool areFixed = report.Status == ChecksumStatus.Good;
        string checksums = areFixed ? report.Text : $"{report.Text} {NotFixed}";
        JsonObject answer = RomTools.AboutRom(draft);
        answer["savedAs"] = romPath;
        answer["changesInRom"] = changesInRom;
        answer["checksumsFixed"] = areFixed;
        answer["checksums"] = checksums;
        if (warnings.Count > 0)
        {
            answer["warnings"] = Answer.TextArray(warnings);
        }
        WriteChangeList(answer, listPath, ChangeList.ToText(draft, changes, romPath, checksums, warnings), changes);
        answer["closed"] = true;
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
        warnings.AddRange(RomTools.DefinitionWarnings(draft));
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
    private string NewRomPath(RomDraft draft, string? fileName)
    {
        fileName ??= Path.GetFileName(RomFiles.SuggestedSavePath(draft.Path));
        ThrowIfNotAPlainName(fileName);
        return _folders.Check(Path.Combine(Path.GetDirectoryName(draft.Path)!, fileName));
    }

    // The rules are Windows' on every system, as the file may be copied to a Windows laptop to be
    // flashed.
    private static void ThrowIfNotAPlainName(string fileName)
    {
        const string notInNames = "/\\:*?\"<>|";
        if (fileName.Any(c => char.IsControl(c) || notInNames.Contains(c)))
        {
            throw new ToolException("\"fileName\" must be only a name, like \"stage 1.bin\". The file goes in the original's folder.");
        }
        if (Path.GetExtension(fileName).ToLowerInvariant() is not (".bin" or ".hex"))
        {
            throw new ToolException("\"fileName\" must end in .bin or .hex.");
        }

        string withoutExtension = Path.GetFileNameWithoutExtension(fileName);
        bool startsOrEndsOddly = withoutExtension != withoutExtension.Trim(' ', '.');
        if (withoutExtension.Length == 0 || startsOrEndsOddly || AllowedFolders.IsDeviceName(fileName))
        {
            throw new ToolException($"\"{fileName}\" can't be used as a file's name. Pick another.");
        }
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
    private static void WriteChangeList(JsonObject answer, string path, string text, List<ChangedValue> changes)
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

        string howMany = changes.Count > RomChangeTools.ChangesAtOnce
            ? $"There are {changes.Count}, and only the first {RomChangeTools.ChangesAtOnce} are given here: show the user those, and say that comparing the new ROM with the original in RomTrace shows them all."
            : "Show the user the changes given here.";
        answer["changeListProblem"] = $"The ROM was saved, but without the text file that lists its changes. {problem} {howMany}";
        answer["changesTotal"] = changes.Count;
        var described = new JsonArray();
        foreach (ChangedValue change in changes.Take(RomChangeTools.ChangesAtOnce))
        {
            described.Add(RomChangeTools.DescribeChange(change));
        }
        answer["changes"] = described;
    }
}
