using System.Text.Json;
using System.Text.Json.Nodes;
using RomTrace.AgentRom;
using RomTrace.Mcp.Protocol;
using RomTrace.RomEditor;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The tools for ROMs: list the files, open one, and read its tables.
/// </summary>
public sealed class RomTools
{
    private const int RomsAtOnce = 100;

    private const int MostProblems = 20;

    private readonly SettingsFile _settingsFile;
    private readonly AllowedFolders _folders;
    private readonly RomDrafts _drafts;
    private readonly RomInRomTrace _inRomTrace;

    // Kept for the whole run, as it remembers the definition files it has read, and reading them
    // all can take a while.
    private readonly RomDefinitionFinder _finder;

    /// <param name="formats">the formats of definition file to read, the preferred one first</param>
    public RomTools(SettingsFile settingsFile, AllowedFolders folders, RomDrafts drafts, RomInRomTrace inRomTrace,
        IReadOnlyList<IRomDefinitionFormat> formats)
    {
        _settingsFile = settingsFile;
        _folders = folders;
        _drafts = drafts;
        _inRomTrace = inRomTrace;
        _finder = new RomDefinitionFinder(formats);
    }

    public IReadOnlyList<McpTool> Tools() =>
    [
        new McpTool("list_roms",
            $"Lists the ROM files (.bin and .hex) in the folders the user allows, and their subfolders, by full path, {RomsAtOnce} at a time. \"openInRomTrace\" in the answer says whether the user lets you work on the ROM open in RomTrace itself, and which it is.",
            [
                new ToolArgument("search", "string", "Only the ROMs with this in their path, ignoring capitals."),
                SharedArguments.From,
            ],
            ReadOnly: true, Destructive: false, arguments => ListRoms(new ToolArguments(arguments))),

        new McpTool("open_rom",
            $"Opens a ROM, so its tables can be read: finds its definition and checks its checksums. Gives the romId the other tools need. Up to {RomDrafts.MostOpen} can be open at once. Opening one that's open gives the same romId, with any changes made to it. If the file has changed on disk since, it's read again under a new romId, or if there are changes to lose, a warning says so. With openInRomTrace it's the ROM the user has open in RomTrace instead of a copy of a file: they see each change at once. While that's available, no copy can be opened.",
            [
                new ToolArgument("path", "string", "The ROM's full path, just as list_roms gives it. A copy of it is opened."),
                new ToolArgument("openInRomTrace", "boolean", "Give true, and no path, to work on the ROM open in RomTrace itself."),
            ],
            ReadOnly: true, Destructive: false, arguments => OpenRom(new ToolArguments(arguments))),

        new McpTool("list_tables",
            $"Lists an open ROM's categories, with how many tables each has, and its tables, {TableReader.TablesAtOnce} at a time.",
            [
                SharedArguments.RomId,
                new ToolArgument("category", "string", "Only the tables in this category."),
                new ToolArgument("search", "string", "Only the tables with this in their name, ignoring capitals."),
                SharedArguments.From,
            ],
            ReadOnly: true, Destructive: false, ListTables),

        new McpTool("read_table",
            $"Reads a table of an open ROM: its axes, units, the min and max its definition allows, and its values, row by row, with any changes made. Cells count from 1 at the top left: x goes across and y goes down. A table of more than {TableReader.MostCells} cells needs a range.",
            [
                SharedArguments.RomId,
                new ToolArgument("table", "string", "The table's name, as list_tables gives it.", Required: true),
                SharedArguments.Range,
            ],
            ReadOnly: true, Destructive: false, ReadTable),
    ];

    private JsonObject ListRoms(ToolArguments arguments)
    {
        string search = arguments.Text("search") ?? "";
        int from = arguments.WholeNumber("from", ifNotGiven: 1, lowest: 1);

        JsonObject inRomTrace = _inRomTrace.Describe();
        List<FileInfo> roms = [];
        bool stoppedEarly = false;
        try
        {
            // With no folder allowed, the ROM in RomTrace may still be.
            if (_folders.Folders.Count > 0 || !(bool)inRomTrace["available"]!)
            {
                roms = _folders.FindRoms(out stoppedEarly);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ToolException($"The ROM folders can't be read. {ex.Message}", ex);
        }
        roms = roms.Where(rom => Has(rom.FullName, search)).ToList();

        var answer = new JsonObject
        {
            ["openInRomTrace"] = inRomTrace,
            ["folders"] = Answer.TextArray(_folders.Folders),
        };
        List<string> missing = _folders.Folders.Where(folder => !Directory.Exists(folder)).ToList();
        if (missing.Count > 0)
        {
            answer["foldersNotThere"] = Answer.TextArray(missing);
        }
        if (stoppedEarly)
        {
            answer["note"] = "There's too much in these folders to look through, so some ROMs may be missing here. The user can allow a smaller folder instead.";
        }
        Answer.AddPage(answer, "roms", roms, from, RomsAtOnce, rom => rom.FullName);
        return answer;
    }

    private JsonObject OpenRom(ToolArguments arguments)
    {
        string? path = arguments.Text("path");
        bool openInRomTrace = arguments.YesOrNo("openInRomTrace");
        if (openInRomTrace == (path is not null))
        {
            throw new ToolException("Give either \"path\", to open a copy of a file, or \"openInRomTrace\": true, for the ROM open in RomTrace.");
        }
        if (openInRomTrace)
        {
            return _inRomTrace.Open();
        }
        if (_inRomTrace.WhyNoCopy() is { } whyNot)
        {
            throw new ToolException(whyNot);
        }
        return OpenCopy(path!);
    }

    private JsonObject OpenCopy(string given)
    {
        try
        {
            string path = _folders.Check(given);
            RomDraft? alreadyOpen = _drafts.FindByPath(path);
            if (alreadyOpen is null)
            {
                _drafts.ThrowIfFull();
                return DescribeOpened(Open(path), wasAlreadyOpen: false);
            }
            if (alreadyOpen.FileHasChanged() && alreadyOpen.CountChanges() == 0)
            {
                return ReadAgain(alreadyOpen);
            }
            return DescribeOpened(alreadyOpen, wasAlreadyOpen: true);
        }
        catch (RomDefinitionException ex)
        {
            throw new ToolException(WithReasons(ex), ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new ToolException($"That ROM can't be opened. {ex.Message}", ex);
        }
    }

    // For a file that has changed on disk, when there are no changes here to lose. It gets a new
    // ID, so what was read under the old one is never taken for what's in the file now.
    private JsonObject ReadAgain(RomDraft old)
    {
        // The old one goes only once the new one is there, in case the file can't be read now.
        RomDraft draft = Open(old.Path);
        _drafts.Remove(old);

        JsonObject answer = DescribeOpened(draft, wasAlreadyOpen: false);
        answer["note"] = $"The file has changed on disk since it was opened as {old.Id}, so it was read again. {old.Id} is closed, and what was read from it may be out of date.";
        return answer;
    }

    private static JsonObject DescribeOpened(RomDraft draft, bool wasAlreadyOpen)
    {
        JsonObject answer = Describe(draft);
        answer["wasAlreadyOpen"] = wasAlreadyOpen;
        answer["changes"] = draft.CountChanges();
        return answer;
    }

    private RomDraft Open(string path)
    {
        string definitionFolder = SettingsFile.RealFolder(_settingsFile.Read().RomDefinitionFolder, "ECU definitions folder");

        // Taken before reading, so that a file written meanwhile is seen as changed next time.
        DateTime lastWrittenUtc = File.GetLastWriteTimeUtc(path);
        byte[] bytes = RomFiles.Read(path);
        FoundDefinition found = _finder.Find(definitionFolder, bytes);
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, bytes.Length);
        RomImage rom = RomImage.Create(Path.GetFileName(path), bytes, resolved.Tables, found.EcuKind, found.ChecksumModule);
        return _drafts.Add(path, lastWrittenUtc, bytes.Length, rom, found, resolved.LeftOut);
    }

    // The message, with why each file couldn't be read. Its own sentence about them says to look
    // in RomTrace's log, and nothing is written there from here.
    private static string WithReasons(RomDefinitionException ex)
    {
        if (ex.Unreadable.Count == 0)
        {
            return ex.Message;
        }
        string message = ex.Message.Replace(RomDefinitionFinder.UnreadableSentence(ex.Unreadable), "");
        IEnumerable<string> problems = ex.Unreadable.Take(MostProblems).Select(file => $"{file.File}: {file.Problem}");
        return $"{message} {ex.Unreadable.Count} definition files couldn't be read or used: {string.Join("; ", problems)}";
    }

    private static JsonObject Describe(RomDraft draft)
    {
        // As they were in the file. A change makes them wrong until the ROM is saved, and that
        // must never look like a bad read.
        ChecksumReport checksums = draft.ChecksumsAsOpened;

        JsonObject answer = RomAnswer.AboutRom(draft);
        answer["definitionId"] = draft.Found.RomId.XmlId;
        answer["car"] = RomFiles.Car(draft.Found.RomId);
        answer["ecu"] = EcuKinds.Name(draft.Rom.EcuKind) ?? "The definition doesn't say whether it's 16-bit or 32-bit.";
        answer["definition"] = $"{draft.Found.File} ({draft.Found.Format})";
        if (draft.Found.AlsoMatching.Count > 0)
        {
            answer["alsoInDefinitions"] = Answer.TextArray(draft.Found.AlsoMatching.Take(MostProblems));
        }
        answer["tables"] = draft.Rom.Tables.Count;
        if (draft.TablesLeftOut.Count > 0)
        {
            answer["tablesThatCantBeUsed"] = draft.TablesLeftOut.Count;
            answer["whyTheyCant"] = Answer.TextArray(draft.TablesLeftOut.Take(MostProblems));
        }
        answer["checksums"] = checksums.Text;

        List<string> warnings = Warnings(draft, checksums);
        if (warnings.Count > 0)
        {
            answer["warnings"] = Answer.TextArray(warnings);
        }
        return answer;
    }

    private static List<string> Warnings(RomDraft draft, ChecksumReport checksums)
    {
        var warnings = new List<string>();
        if (draft.FileHasChanged())
        {
            warnings.Add(ChangedOnDisk(draft));
        }
        if (checksums.Status == ChecksumStatus.Wrong)
        {
            // Last is there when the kind of ECU isn't known, which can be why they look wrong.
            string maybeWhy = draft.Rom.SayOnOpening(checksums).Last;
            warnings.Add($"This ROM's checksums are wrong, so the file may be a bad read. The user should look at it in RomTrace before using it.{maybeWhy}");
        }

        warnings.AddRange(RomAnswer.DefinitionWarnings(draft));
        foreach (UnreadableFile file in draft.Found.Unreadable.Take(MostProblems))
        {
            warnings.Add($"The definition file {file.File} couldn't be read or used: {file.Problem}");
        }
        return warnings;
    }

    private static string ChangedOnDisk(RomDraft draft) =>
        $"The file has changed on disk since it was opened, or is gone. {draft.Id} is still the file as it was then, with the changes made here. To read the file as it is now, close {draft.Id} with close_rom, which throws those changes away, and open it again.";

    private JsonObject ListTables(JsonElement given)
    {
        var arguments = new ToolArguments(given);
        string romId = arguments.RequiredText("romId");
        if (_inRomTrace.HasGiven(romId))
        {
            return _inRomTrace.Call(romId, "list_tables", given);
        }
        RomDraft draft = _drafts.Get(romId);
        return TableReader.ListTables(draft, arguments);
    }

    private JsonObject ReadTable(JsonElement given)
    {
        var arguments = new ToolArguments(given);
        string romId = arguments.RequiredText("romId");
        if (_inRomTrace.HasGiven(romId))
        {
            return _inRomTrace.Call(romId, "read_table", given);
        }
        RomDraft draft = _drafts.Get(romId);
        return TableReader.ReadTable(draft, arguments);
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
