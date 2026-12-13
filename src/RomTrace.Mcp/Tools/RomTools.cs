using System.Text.Json.Nodes;
using RomTrace.Mcp.Protocol;
using RomTrace.RomEditor;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// The tools for ROMs: list the files, open one, and read its tables.
/// </summary>
public sealed class RomTools
{
    private const int RomsAtOnce = 100;
    private const int TablesAtOnce = 200;

    // Keeps a full answer to about 60 KB, even for a table one cell wide, which has as many axis
    // values as cells. Agent apps cut off or refuse one much longer.
    private const int MostCells = 1500;

    private const int MostProblems = 20;
    private const int MostNearNames = 5;

    internal static readonly ToolArgument RomId = new("romId", "string", "The ROM's romId, as open_rom gives it.", Required: true);

    private readonly SettingsFile _settingsFile;
    private readonly AllowedFolders _folders;
    private readonly RomDrafts _drafts;

    // Kept for the whole run, as it remembers the definition files it has read, and reading them
    // all can take a while.
    private readonly RomDefinitionFinder _finder;

    /// <param name="formats">the formats of definition file to read, the preferred one first</param>
    public RomTools(SettingsFile settingsFile, AllowedFolders folders, RomDrafts drafts, IReadOnlyList<IRomDefinitionFormat> formats)
    {
        _settingsFile = settingsFile;
        _folders = folders;
        _drafts = drafts;
        _finder = new RomDefinitionFinder(formats);
    }

    public IReadOnlyList<McpTool> Tools() =>
    [
        new McpTool("list_roms",
            $"Lists the ROM files (.bin and .hex) in the folders the user allows, and their subfolders, by full path, {RomsAtOnce} at a time.",
            [
                new ToolArgument("search", "string", "Only the ROMs with this in their path, ignoring capitals."),
                Answer.From,
            ],
            ReadOnly: true, Destructive: false, arguments => ListRoms(new ToolArguments(arguments))),

        new McpTool("open_rom",
            $"Opens a ROM, so its tables can be read: finds its definition and checks its checksums. Gives the romId the other tools need. Up to {RomDrafts.MostOpen} can be open at once. Opening one that's open gives the same romId, with any changes made to it. If the file has changed on disk since, it's read again under a new romId, or if there are changes to lose, a warning says so.",
            [new ToolArgument("path", "string", "The ROM's full path, just as list_roms gives it.", Required: true)],
            ReadOnly: true, Destructive: false, arguments => OpenRom(new ToolArguments(arguments))),

        new McpTool("list_tables",
            $"Lists an open ROM's categories, with how many tables each has, and its tables, {TablesAtOnce} at a time.",
            [
                RomId,
                new ToolArgument("category", "string", "Only the tables in this category."),
                new ToolArgument("search", "string", "Only the tables with this in their name, ignoring capitals."),
                Answer.From,
            ],
            ReadOnly: true, Destructive: false, arguments => ListTables(new ToolArguments(arguments))),

        new McpTool("read_table",
            $"Reads a table of an open ROM: its axes, units, the min and max its definition allows, and its values, row by row, with any changes made. Cells count from 1 at the top left: x goes across and y goes down. A table of more than {MostCells} cells needs a range.",
            [
                RomId,
                new ToolArgument("table", "string", "The table's name, as list_tables gives it.", Required: true),
                CellRange.Argument,
            ],
            ReadOnly: true, Destructive: false, arguments => ReadTable(new ToolArguments(arguments))),
    ];

    private JsonObject ListRoms(ToolArguments arguments)
    {
        string search = arguments.Text("search") ?? "";
        int from = arguments.WholeNumber("from", ifNotGiven: 1, lowest: 1);

        List<FileInfo> roms;
        bool stoppedEarly;
        try
        {
            roms = _folders.FindRoms(out stoppedEarly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ToolException($"The ROM folders can't be read. {ex.Message}", ex);
        }
        roms = roms.Where(rom => Has(rom.FullName, search)).ToList();

        var answer = new JsonObject { ["folders"] = Answer.TextArray(_folders.Folders) };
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
        string given = arguments.RequiredText("path");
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

        JsonObject answer = AboutRom(draft);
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

        warnings.AddRange(DefinitionWarnings(draft));
        foreach (UnreadableFile file in draft.Found.Unreadable.Take(MostProblems))
        {
            warnings.Add($"The definition file {file.File} couldn't be read or used: {file.Problem}");
        }
        return warnings;
    }

    /// <summary>
    /// Why the definition may not be the right one for this ROM. They name no folders, as they
    /// also go in the text file beside a saved ROM.
    /// </summary>
    internal static List<string> DefinitionWarnings(RomDraft draft)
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

    private static string ChangedOnDisk(RomDraft draft) =>
        $"The file has changed on disk since it was opened, or is gone. {draft.Id} is still the file as it was then, with the changes made here. To read the file as it is now, close {draft.Id} with close_rom, which throws those changes away, and open it again.";

    private JsonObject ListTables(ToolArguments arguments)
    {
        RomDraft draft = _drafts.Get(arguments.RequiredText("romId"));
        string? category = arguments.Text("category");
        string search = arguments.Text("search") ?? "";
        int from = arguments.WholeNumber("from", ifNotGiven: 1, lowest: 1);

        var categories = new JsonArray();
        foreach (var group in draft.Rom.Tables.GroupBy(table => table.Category))
        {
            categories.Add(new JsonObject { ["category"] = group.Key, ["tables"] = group.Count() });
        }

        var tables = new List<TableDefinition>();
        foreach (TableDefinition table in draft.Rom.Tables)
        {
            bool isInCategory = category is null || IsSameName(table.Category, category);
            if (isInCategory && Has(table.Name, search))
            {
                tables.Add(table);
            }
        }

        JsonObject answer = AboutRom(draft);
        answer["categories"] = categories;
        Answer.AddPage(answer, "tables", tables, from, TablesAtOnce, table => new JsonObject
        {
            ["name"] = table.Name,
            ["category"] = table.Category,
            ["kind"] = KindOf(table),
            ["sizeX"] = table.SizeX,
            ["sizeY"] = table.SizeY,
            ["units"] = table.Cells?.Scaling.Units,
        });
        return answer;
    }

    private JsonObject ReadTable(ToolArguments arguments)
    {
        RomDraft draft = _drafts.Get(arguments.RequiredText("romId"));
        TableDefinition table = FindTable(draft.Rom, arguments.RequiredText("table"), out int sameName);

        JsonObject answer = AboutRom(draft);
        answer["table"] = table.Name;
        answer["category"] = table.Category;
        answer["kind"] = KindOf(table);
        if (table.Description.Length > 0)
        {
            answer["description"] = table.Description;
        }
        answer["changed"] = draft.Rom.IsModified(table);
        if (sameName > 1)
        {
            answer["warning"] = $"This ROM's definition has {sameName} tables with this name, and this is only one of them.";
        }

        if (table.Cells is null)
        {
            AddSwitch(answer, draft.Rom, table);
        }
        else
        {
            AddCells(answer, draft.Rom, table, table.Cells, CellRange.Read(arguments.Parts("range"), table.SizeX, table.SizeY));
        }
        return answer;
    }

    private static void AddSwitch(JsonObject answer, RomImage rom, TableDefinition table)
    {
        if (table.IsChecksum)
        {
            answer["note"] = "This table holds the ROM's checksums. It can't be changed by hand.";
            return;
        }
        // Null when the ROM has none of them.
        answer["state"] = rom.SwitchState(table);
        answer["states"] = Answer.TextArray(table.States.Select(state => state.Name));
        answer["note"] = "This is a switch. It can be read here, but only changed in RomTrace.";
    }

    private static void AddCells(JsonObject answer, RomImage rom, TableDefinition table, StoredValues cells, CellRange range)
    {
        (int fromX, int toX, int fromY, int toY) = range;
        if (range.Count > MostCells)
        {
            throw new ToolException($"That's {range.Count} cells, and up to {MostCells} can be read at once. \"{table.Name}\" is {table.SizeX} across and {table.SizeY} down: give a \"range\" with fromX, toX, fromY and toY.");
        }

        AddUnitsAndLimits(answer, cells.Scaling);
        answer["sizeX"] = table.SizeX;
        answer["sizeY"] = table.SizeY;
        answer["fromX"] = fromX;
        answer["toX"] = toX;
        answer["fromY"] = fromY;
        answer["toY"] = toY;
        answer["xAxis"] = DescribeAxis(rom, table.XAxis, fromX, toX);
        answer["yAxis"] = DescribeAxis(rom, table.YAxis, fromY, toY);

        var rows = new JsonArray();
        for (int y = fromY; y <= toY; y++)
        {
            var row = new JsonArray();
            for (int x = fromX; x <= toX; x++)
            {
                int index = (y - 1) * table.SizeX + (x - 1);
                row.Add(Answer.Number(rom.ReadValue(cells, index)));
            }
            rows.Add(row);
        }
        answer["rows"] = rows;
    }

    // The axis beside the cells in the range, or null if the table has none there.
    private static JsonObject? DescribeAxis(RomImage rom, Axis? axis, int from, int to)
    {
        if (axis is null)
        {
            return null;
        }

        var answer = new JsonObject { ["name"] = axis.Name };
        if (axis.Values is null)
        {
            // A definition can have fewer labels than the table has cells.
            answer["units"] = axis.Units;
            answer["labels"] = Answer.TextArray((axis.Labels ?? []).Skip(from - 1).Take(to - from + 1));
            return answer;
        }

        AddUnitsAndLimits(answer, axis.Values.Scaling);
        var values = new JsonArray();
        for (int i = from; i <= to && i <= axis.Values.Count; i++)
        {
            values.Add(Answer.Number(rom.ReadValue(axis.Values, i - 1)));
        }
        answer["values"] = values;
        return answer;
    }

    internal static void AddUnitsAndLimits(JsonObject answer, Scaling scaling)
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
    /// The table with this name, ignoring capitals and spaces round it. Throws if there's none,
    /// naming a few that are close.
    /// </summary>
    /// <param name="sameName">how many tables have the name</param>
    internal static TableDefinition FindTable(RomImage rom, string name, out int sameName)
    {
        List<TableDefinition> named = rom.Tables.Where(table => IsSameName(table.Name, name)).ToList();
        sameName = named.Count;
        if (named.Count == 0)
        {
            List<string> near = NearNames(rom, name);
            string hint = near.Count == 0
                ? "list_tables gives their names."
                : $"Close ones are: {string.Join(", ", near.Select(close => $"\"{close}\""))}.";
            throw new ToolException($"This ROM has no table \"{name}\". {hint}");
        }
        // Two can differ only by a space at the end, so the one written just the same comes first.
        return named.Find(table => table.Name == name) ?? named[0];
    }

    // The names that share the most words with this one.
    private static List<string> NearNames(RomImage rom, string name)
    {
        string[] words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return rom.Tables
            .Select(table => (table.Name, Shared: words.Count(word => Has(table.Name, word))))
            .Where(candidate => candidate.Shared > 0)
            .OrderByDescending(candidate => candidate.Shared)
            .Take(MostNearNames)
            .Select(candidate => candidate.Name)
            .ToList();
    }

    // In every answer about a ROM, so that with several open nothing gets mixed up.
    internal static JsonObject AboutRom(RomDraft draft)
    {
        return new JsonObject
        {
            ["romId"] = draft.Id,
            ["path"] = draft.Path,
            ["idInRom"] = draft.Found.RomId.InternalIdString,
        };
    }

    private static string KindOf(TableDefinition table)
    {
        if (table.IsChecksum)
        {
            return "checksums";
        }
        return table.Kind switch
        {
            TableKind.Table3D => "3D",
            TableKind.Table2D => "2D",
            _ => "switch",
        };
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static bool IsSameName(string name, string other) =>
        string.Equals(name.Trim(), other.Trim(), StringComparison.OrdinalIgnoreCase);
}
