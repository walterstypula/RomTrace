using System.Globalization;
using System.Text.Json;
using RomTrace.Definitions.EcuFlash;
using RomTrace.Definitions.Json;
using RomTrace.Definitions.RomRaider;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// What checking a folder of ROMs found. Each line starts with the file's name.
/// </summary>
public sealed class RealRomReport
{
    /// <summary>The files that were checked and were right, each with what was checked.</summary>
    public List<string> Checked { get; } = [];

    /// <summary>The files that couldn't be checked, each with why. These aren't failures.</summary>
    public List<string> Skipped { get; } = [];

    /// <summary>Everything that was wrong.</summary>
    public List<string> Failures { get; } = [];

    /// <summary>
    /// True when no ROM had a change file beside it, so nothing was compared with RomRaider's.
    /// </summary>
    public bool NoChangeFiles { get; set; }

    /// <summary>
    /// The temporary folder the saved files went in, which is deleted at the end. Left out of
    /// the summary, as it's a folder on the user's computer.
    /// </summary>
    internal string SaveFolder { get; set; } = "";

    /// <summary>
    /// All of it as text: the failures first, as they matter most.
    /// </summary>
    public string Summary()
    {
        var lines = new List<string> { $"{Checked.Count} checked, {Skipped.Count} skipped, {Failures.Count} wrong." };
        if (NoChangeFiles)
        {
            // Said loudly, as a run with no change file checks only half of what it could.
            lines.Add("NO ROM HAD A CHANGE FILE BESIDE IT, SO NOTHING WAS COMPARED WITH ROMRAIDER'S.");
        }
        AddLines(lines, "Wrong:", Failures);
        AddLines(lines, "Skipped:", Skipped);
        AddLines(lines, "Checked:", Checked);
        return string.Join(Environment.NewLine, lines);
    }

    private static void AddLines(List<string> lines, string title, List<string> items)
    {
        if (items.Count == 0)
        {
            return;
        }
        lines.Add(title);
        foreach (string item in items)
        {
            lines.Add("  " + item);
        }
    }
}

/// <summary>
/// One change made in RomRaider, as written by hand in the ".change.json" file beside the file
/// RomRaider saved. Anything the file leaves out is null.
/// </summary>
/// <param name="Original">the ROM RomRaider started from: a file name, in the same folder</param>
/// <param name="Part">"cells", "xAxis" (the axis across the top) or "yAxis" (the one down the side)</param>
/// <param name="X">counted from 1, from the left</param>
/// <param name="Y">counted from 1, from the top</param>
/// <param name="Value">what was typed in RomRaider</param>
public sealed record RomChange(string? Original, string? Table, string? Part, int? X, int? Y, double? Value);

/// <summary>
/// Checks that RomTrace saves the ROMs in a folder as it should: an unchanged ROM just as it
/// was, and a changed one just as RomRaider saved it with the same change.
/// </summary>
/// <remarks>
/// A ROM file (.bin or .hex) with a ".change.json" file beside it was saved by RomRaider; every
/// other ROM file is an original. Subfolders are looked in too.
///
/// Opening, changing and saving all go through a <see cref="RomSession"/>, with the same
/// commands the page sends, so it's the app's own saving that is checked. The saved files go in
/// a temporary folder, which is deleted afterwards. Nothing in the two folders is changed.
/// </remarks>
public sealed class RealRomChecker
{
    public const string ChangeFileEnding = ".change.json";

    /// <summary>What the name of the temporary folder for the saved files starts with.</summary>
    public const string SaveFolderPrefix = "RealRomCheck";

    // Enough to see a pattern, without filling the screen when two files are nothing alike.
    private const int DifferencesShown = 8;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // The formats of definition file the real ones may be in.
    private static readonly IReadOnlyList<IRomDefinitionFormat> DefinitionFormats =
        [new JsonDefinitionFormat(), new RomRaiderDefinitionFormat(), new EcuFlashDefinitionFormat()];

    private readonly string _romFolder;
    private readonly string _definitionFolder;
    private readonly string _saveFolder;
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];   // what the session said after the last command
    private readonly RomDefinitionFinder _finder = new(DefinitionFormats);
    private readonly Dictionary<string, RomLookup> _lookups = new(StringComparer.OrdinalIgnoreCase);
    private readonly RealRomReport _report;
    private int _romNumber;     // the session's number for the ROM it has open
    private int _savedFiles;    // how many files have been saved, so each gets a name of its own

    private RealRomChecker(string romFolder, string definitionFolder, string saveFolder, RealRomReport report)
    {
        _romFolder = romFolder;
        _definitionFolder = definitionFolder;
        _saveFolder = saveFolder;
        _report = report;
        // With no file of the user's own combined tables, and no logger, the session reads and
        // writes nothing but the files it's told to.
        _session = new RomSession(() => definitionFolder, DefinitionFormats);
        _session.Send += _sent.Add;
    }

    /// <summary>
    /// Checks every ROM in <paramref name="romFolder"/>, with the definitions (JSON) in
    /// <paramref name="definitionFolder"/>.
    /// </summary>
    public static async Task<RealRomReport> CheckAsync(string romFolder, string definitionFolder)
    {
        string saveFolder = Directory.CreateTempSubdirectory(SaveFolderPrefix).FullName;
        var report = new RealRomReport { SaveFolder = saveFolder };
        try
        {
            var checker = new RealRomChecker(Path.GetFullPath(romFolder), Path.GetFullPath(definitionFolder), saveFolder, report);
            await checker.CheckEveryRomAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Something no one file's check covers, like a subfolder that can't be listed. It
            // goes in the report with what was found so far, rather than stopping the run. The
            // type only: the message can name a folder, and the report may be shown to others.
            report.Failures.Add($"The check stopped part way: a folder or file couldn't be read ({ex.GetType().Name}).");
        }
        finally
        {
            DeleteSaveFolder(saveFolder, report);
        }
        return report;
    }

    /// <summary>
    /// Deletes the temporary folder of saved files. If it can't be, that's a failure in the
    /// report, rather than an error that would hide an error from the check itself.
    /// </summary>
    private static void DeleteSaveFolder(string saveFolder, RealRomReport report)
    {
        try
        {
            // The saved files are real ROMs with a change, so they aren't left lying about.
            Directory.Delete(saveFolder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Its name, but not where it is: the report may be shown to others.
            report.Failures.Add($"The temporary folder of saved ROMs, {Path.GetFileName(saveFolder)}, couldn't be deleted ({ex.GetType().Name}). "
                + "Delete it by hand: it holds real ROMs.");
        }
    }

    private async Task CheckEveryRomAsync()
    {
        List<string> romFiles = RomFilesIn(_romFolder);
        if (romFiles.Count == 0)
        {
            // A check that looked at nothing mustn't look like a check that passed.
            _report.Failures.Add("There are no ROM files (.bin or .hex) in the ROM folder.");
            return;
        }

        foreach (string romFile in romFiles)
        {
            if (File.Exists(romFile + ChangeFileEnding))
            {
                continue; // saved by RomRaider: checked with its change file, below
            }
            await CheckOneFileAsync(romFile, CheckOriginalAsync);
        }

        List<string> changeFiles = ChangeFilesIn(_romFolder);
        _report.NoChangeFiles = changeFiles.Count == 0;
        foreach (string changeFile in changeFiles)
        {
            await CheckOneFileAsync(changeFile, CheckChangeAsync);
        }

        if (_report.Checked.Count == 0)
        {
            // Every ROM skipped (the definitions folder is the wrong one, say) must not pass.
            _report.Failures.Add("Nothing was checked: every ROM was skipped or wrong.");
        }
    }

    /// <summary>
    /// Checks one file. Anything wrong with it goes in the report against its name, and the
    /// check carries on with the next file.
    /// </summary>
    private async Task CheckOneFileAsync(string file, Func<string, Task> check)
    {
        try
        {
            await check(file);
        }
        catch (RealRomCheckFailure failure)
        {
            _report.Failures.Add($"{NameOf(file)}: {failure.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A locked or unreadable file. The type only: the message can name a folder.
            _report.Failures.Add($"{NameOf(file)}: it couldn't be read ({ex.GetType().Name}).");
        }
    }

    // Every .bin and .hex file in the folder and its subfolders, in name order, so the report
    // is in the same order every time.
    internal static List<string> RomFilesIn(string folder)
    {
        var romFiles = new List<string>();
        foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            string extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension is ".bin" or ".hex")
            {
                romFiles.Add(file);
            }
        }
        romFiles.Sort(StringComparer.OrdinalIgnoreCase);
        return romFiles;
    }

    private static List<string> ChangeFilesIn(string folder)
    {
        List<string> changeFiles = Directory.GetFiles(folder, "*" + ChangeFileEnding, SearchOption.AllDirectories).ToList();
        changeFiles.Sort(StringComparer.OrdinalIgnoreCase);
        return changeFiles;
    }

    /// <summary>
    /// An original ROM: it opens, and saved unchanged it's the same file, byte for byte.
    /// </summary>
    private async Task CheckOriginalAsync(string romFile)
    {
        RomLookup lookup = LookUp(romFile);
        if (lookup.Rom is null)
        {
            _report.Skipped.Add($"{NameOf(romFile)}: {lookup.WhySkipped}");
            return;
        }

        await OpenAsync(romFile, lookup.Rom);
        byte[] saved = await SaveAsync();

        string? problem = HowSavedUnchangedDiffers(lookup.Bytes, saved);
        if (problem is not null)
        {
            throw new RealRomCheckFailure(problem);
        }
        _report.Checked.Add($"{NameOf(romFile)}: it opened ({KindAndChecksums(lookup.Rom)}), and saved unchanged it's the same byte for byte."
            + LimitsSentence(lookup.Rom));
    }

    /// <summary>
    /// A sentence naming the tables whose min is the same as their max, and the tables with a
    /// value outside their min and max, in the cells or an axis; or "" if there are none. It
    /// starts with a space, to go after another sentence.
    /// </summary>
    /// <remarks>
    /// Some definitions may write min="0" max="0" meaning "no limits", or limits the ROM's own
    /// values are already past. Read as limits, each value of such a table would be pulled back
    /// inside them when changed. This counts how many real tables are like that, so it can be
    /// decided how such limits are read.
    /// </remarks>
    internal static string LimitsSentence(RomImage rom)
    {
        var equalLimits = new List<string>();
        var valuesOutside = new List<string>();
        foreach (TableDefinition table in rom.Tables)
        {
            List<StoredValues> parts = StoredParts(table);
            string name = $"\"{table.Name}\"";
            if (parts.Exists(HasEqualLimits))
            {
                equalLimits.Add(name);
            }
            if (parts.Exists(values => HasValueOutsideLimits(rom, values)))
            {
                valuesOutside.Add(name);
            }
        }

        var clauses = new List<string>();
        if (equalLimits.Count > 0)
        {
            string count = equalLimits.Count == 1 ? "1 table has" : $"{equalLimits.Count} tables have";
            clauses.Add($"{count} a min the same as its max: {RomDefinitionFinder.NameSome(equalLimits)}");
        }
        if (valuesOutside.Count > 0)
        {
            string count = valuesOutside.Count == 1 ? "1 table has" : $"{valuesOutside.Count} tables have";
            clauses.Add($"{count} a value outside its min and max: {RomDefinitionFinder.NameSome(valuesOutside)}");
        }

        if (clauses.Count == 0)
        {
            return "";
        }
        return " " + string.Join("; ", clauses) + ".";
    }

    // The table's cells and its axes' values, those it has.
    private static List<StoredValues> StoredParts(TableDefinition table)
    {
        var parts = new List<StoredValues>();
        if (table.Cells is not null)
        {
            parts.Add(table.Cells);
        }
        if (table.XAxis?.Values is not null)
        {
            parts.Add(table.XAxis.Values);
        }
        if (table.YAxis?.Values is not null)
        {
            parts.Add(table.YAxis.Values);
        }
        return parts;
    }

    private static bool HasEqualLimits(StoredValues values) =>
        values.Scaling.Min is double min && values.Scaling.Max is double max && min == max;

    // A value read through a formula can be a hair off the number it stands for, so a value
    // only that far past a limit isn't counted as outside it.
    private const double LimitTolerance = 1e-6;

    private static bool HasValueOutsideLimits(RomImage rom, StoredValues values)
    {
        double? min = values.Scaling.Min;
        double? max = values.Scaling.Max;
        if (min is null && max is null)
        {
            return false;
        }

        for (int i = 0; i < values.Count; i++)
        {
            double value = rom.ReadValue(values, i);
            if (min is double lowest && value < lowest - LimitTolerance)
            {
                return true;
            }
            if (max is double highest && value > highest + LimitTolerance)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// What's wrong if a ROM saved with no change isn't the original byte for byte, or null if
    /// it is.
    /// </summary>
    internal static string? HowSavedUnchangedDiffers(byte[] original, byte[] saved)
    {
        if (SameBytes(original, saved))
        {
            return null;
        }
        return "saved unchanged, RomTrace's file isn't the same as the original. " + HowTheyDiffer(original, saved, "original", "RomTrace");
    }

    /// <summary>
    /// A file RomRaider saved with one change: the same change made here to its original, and
    /// saved, changes only that value (and the checksums), and gives the same file byte for byte.
    /// </summary>
    private async Task CheckChangeAsync(string changeFile)
    {
        string romRaiderFile = changeFile.Substring(0, changeFile.Length - ChangeFileEnding.Length);
        if (!File.Exists(romRaiderFile))
        {
            throw new RealRomCheckFailure($"there's no file called {Path.GetFileName(romRaiderFile)} beside it.");
        }

        RomChange change = ReadChange(changeFile);
        string originalFile = OriginalOf(changeFile, romRaiderFile, change);
        RomLookup lookup = LookUp(originalFile);
        if (lookup.Rom is null)
        {
            // A failure, not a skip: whoever wrote the change file meant it to be compared, and a
            // run that quietly compared nothing would look like one that passed.
            _report.Failures.Add($"{NameOf(romRaiderFile)}: its original, {Path.GetFileName(originalFile)}, was skipped, "
                + $"so this change wasn't compared with RomRaider's. Why it was skipped: {lookup.WhySkipped}");
            return;
        }

        string tableName = Required(change.Table, "table");
        TableDefinition table = lookup.Rom.FindTable(tableName)
            ?? throw new RealRomCheckFailure($"{Path.GetFileName(originalFile)} has no table called \"{tableName}\" (capitals count).");
        ChangedValue changed = ValueToChange(table, change);
        double value = change.Value ?? throw new RealRomCheckFailure("it has no value.");

        await OpenAsync(originalFile, lookup.Rom);
        await RunAsync(new RomCommand("rom.set", Table: table.Name, Part: changed.Part, Indexes: [changed.Index],
            Value: value.ToString(CultureInfo.InvariantCulture), RomNumber: _romNumber));
        byte[] ours = await SaveAsync();
        byte[] theirs = File.ReadAllBytes(romRaiderFile);

        List<ByteRange> tableBytes = BytesOfTable(table);
        List<ByteRange> valueBytes = [BytesOfChangedValue(table, changed)];
        List<ByteRange> checksumBytes = ChecksumBytesOf(lookup.Rom);
        List<string> problems = [];
        AddIfNotNull(problems, WhatChangedThatShouldNot(lookup.Bytes, ours, table.Name, valueBytes, checksumBytes));
        AddIfNotNull(problems, HowItDiffersFromRomRaider(theirs, ours, table.Name, tableBytes, checksumBytes));
        if (problems.Count == 0 && SameBytes(lookup.Bytes, ours))
        {
            // Both files are just the original, so nothing about saving a change was checked.
            problems.Add("the change changed nothing, in RomRaider or in RomTrace, so it checks nothing. Pick a value the cell hasn't got.");
        }

        foreach (string problem in problems)
        {
            _report.Failures.Add($"{NameOf(romRaiderFile)}: {problem}");
        }
        if (problems.Count == 0)
        {
            _report.Checked.Add($"{NameOf(romRaiderFile)}: the same change to {Path.GetFileName(originalFile)} in RomTrace changed only that value in \"{table.Name}\""
                + (checksumBytes.Count > 0 ? " and the checksums" : "") + ", and gave the same file byte for byte.");
        }
    }

    private static void AddIfNotNull(List<string> problems, string? problem)
    {
        if (problem is not null)
        {
            problems.Add(problem);
        }
    }

    /// <summary>
    /// Reads a ROM and finds its definition, once for each file. The ROM it gives is only to
    /// look things up in (where a table is, what kind of ECU it's for): it's never changed.
    /// </summary>
    private RomLookup LookUp(string romFile)
    {
        if (_lookups.TryGetValue(romFile, out RomLookup? known))
        {
            return known;
        }

        RomLookup lookup = ReadAndFindDefinition(romFile);
        _lookups[romFile] = lookup;
        return lookup;
    }

    private RomLookup ReadAndFindDefinition(string romFile)
    {
        if (new FileInfo(romFile).Length > RomFiles.MaxRomFileLength)
        {
            return new RomLookup([], null, "it's too big to be a ROM.");
        }

        byte[] bytes = File.ReadAllBytes(romFile);
        RomImage rom;
        try
        {
            FoundDefinition found = _finder.Find(_definitionFolder, bytes);
            ResolvedTables resolved = TableResolver.Resolve(found.Chain, bytes.Length);
            // Looked for in the ROM just as opening it does, so the two say the same about its checksums.
            IReadOnlyList<TableDefinition>? foundChecksumTables = RomSession.FindChecksumTablesIfNeeded(bytes, found, resolved.Tables);
            rom = new RomImage(Path.GetFileName(romFile), bytes, resolved.Tables, found.EcuKind, found.ChecksumModule, foundChecksumTables);
        }
        catch (RomDefinitionException)
        {
            // A sentence of its own, as the error's message can name the definitions folder or
            // a definition file's full path, and the report may be shown to others.
            return new RomLookup(bytes, null,
                "it has no definition that can be used: none has its ID, or the one that has couldn't be read. Open it in RomTrace to see which.");
        }

        string? whySkipped = WhyItsChecksumsStopTheCheck(rom);
        return new RomLookup(bytes, whySkipped is null ? rom : null, whySkipped);
    }

    /// <summary>
    /// Why a ROM can't be checked because of its checksums, or null if it can. One whose
    /// checksums are wrong to start with was changed by something else already, and saving it
    /// fixes them, so it couldn't come out the same. Checksums turned off, or no checksum table,
    /// are left as they are by saving, so those ROMs are checked like any other.
    /// </summary>
    private static string? WhyItsChecksumsStopTheCheck(RomImage rom)
    {
        ChecksumReport checksums = rom.CheckChecksums();
        if (checksums.Status != ChecksumStatus.Wrong)
        {
            return null;
        }

        string why = $"its checksums were wrong when it was opened. {checksums.Text}";
        if (rom.EcuKind == EcuKind.Unknown)
        {
            why += " Its definition doesn't say whether the ECU is 16-bit or 32-bit (it has no memModel), so they were checked as a 32-bit one's.";
        }
        return why;
    }

    // The words for the report. Never the car: the report may be shown to others.
    private static string KindAndChecksums(RomImage rom)
    {
        if (rom.EcuKind == EcuKind.SixteenBit)
        {
            return "16-bit, so its checksums aren't checked";
        }

        string kind = rom.EcuKind == EcuKind.ThirtyTwoBit ? "32-bit" : "its definition doesn't say 16-bit or 32-bit, so taken as 32-bit";
        ChecksumStatus status = rom.CheckChecksums().Status;
        switch (status)
        {
            case ChecksumStatus.Good:
                return kind + (rom.FoundChecksumTableInUse is null ? ", checksums good" : ", checksums good, with the table found in the ROM");
            case ChecksumStatus.Off:
                return kind + ", checksums turned off";
            case ChecksumStatus.NoTable:
                return kind + ", no checksum table in its definition";
            default:
                return kind + ", checksums " + status;
        }
    }

    /// <summary>
    /// Opens a ROM in the session, and checks the session says the same about its checksums as
    /// was worked out when the file was looked up.
    /// </summary>
    private async Task OpenAsync(string romFile, RomImage lookedUp)
    {
        await RunAsync(new RomCommand("rom.open", File: romFile));

        RomStateMessage state = _sent.OfType<RomStateMessage>().Last();
        OpenRomInfo opened = state.Rom ?? throw new RealRomCheckFailure("RomTrace didn't open it.");
        _romNumber = state.RomNumber;

        string expected = lookedUp.CheckChecksums().Text;
        if (opened.Checksums != expected)
        {
            throw new RealRomCheckFailure($"when it was opened, RomTrace said \"{opened.Checksums}\" where \"{expected}\" was expected.");
        }
    }

    /// <summary>
    /// Saves the open ROM as a new file in the temporary folder, and gives back its bytes.
    /// </summary>
    private async Task<byte[]> SaveAsync()
    {
        _savedFiles++;
        string path = Path.Combine(_saveFolder, $"saved-{_savedFiles}.bin");
        await RunAsync(new RomCommand("rom.saveAs", File: path, RomNumber: _romNumber));
        return File.ReadAllBytes(path);
    }

    /// <summary>
    /// Does one command in the session. An error it would show on the page fails the check of
    /// this file.
    /// </summary>
    private async Task RunAsync(RomCommand command)
    {
        _sent.Clear();
        await _session.RunAsync(command);

        RomErrorMessage? error = _sent.OfType<RomErrorMessage>().FirstOrDefault();
        if (error is not null)
        {
            // The title only: the rest can name a file by its full path, and the report may be
            // shown to others.
            throw new RealRomCheckFailure($"RomTrace said \"{error.Title}\". Do the same in RomTrace to see why.");
        }
    }

    private static RomChange ReadChange(string changeFile)
    {
        try
        {
            return JsonSerializer.Deserialize<RomChange>(File.ReadAllText(changeFile), JsonOptions)
                ?? throw new RealRomCheckFailure("it has no change in it.");
        }
        catch (JsonException ex)
        {
            throw new RealRomCheckFailure($"it couldn't be read as JSON. {ex.Message}");
        }
    }

    /// <summary>
    /// The full path of the ROM a change was made to: the file it names, in its own folder.
    /// </summary>
    private static string OriginalOf(string changeFile, string romRaiderFile, RomChange change)
    {
        string name = Required(change.Original, "original");
        // A name only, so a change file can't make the check read a file from somewhere else.
        if (Path.GetFileName(name) != name)
        {
            throw new RealRomCheckFailure($"its original, \"{name}\", must be a file name only: the file is looked for in the same folder.");
        }

        string path = Path.Combine(Path.GetDirectoryName(changeFile) ?? "", name);
        if (!File.Exists(path))
        {
            throw new RealRomCheckFailure($"its original, {name}, isn't in the same folder.");
        }
        if (string.Equals(path, romRaiderFile, StringComparison.OrdinalIgnoreCase))
        {
            throw new RealRomCheckFailure($"its original, {name}, is the file RomRaider saved. It must be the ROM RomRaider started from.");
        }
        return path;
    }

    private static string Required(string? text, string name)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new RealRomCheckFailure($"it has no {name}.");
        }
        return text;
    }

    /// <summary>
    /// Which value a change file means, as a command says it: the part, and the place along it
    /// counted from 0, row by row.
    /// </summary>
    private static ChangedValue ValueToChange(TableDefinition table, RomChange change)
    {
        switch (Required(change.Part, "part"))
        {
            case "cells":
                if (table.Cells is null)
                {
                    throw new RealRomCheckFailure($"\"{table.Name}\" is a switch, so it has no cells.");
                }
                // A table of one value needs no x, and a table of one row needs no y.
                int x = table.SizeX == 1 && change.X is null ? 1 : Place(change.X, table.SizeX, "x");
                int y = table.SizeY == 1 && change.Y is null ? 1 : Place(change.Y, table.SizeY, "y");
                return new ChangedValue("cells", (y - 1) * table.SizeX + (x - 1));

            case "xAxis":
                return new ChangedValue("x", Place(change.X, AxisLength(table.XAxis, "across the top"), "x") - 1);

            case "yAxis":
                return new ChangedValue("y", Place(change.Y, AxisLength(table.YAxis, "down the side"), "y") - 1);

            default:
                throw new RealRomCheckFailure($"its part is \"{change.Part}\". It must be \"cells\", \"xAxis\" or \"yAxis\".");
        }
    }

    private static int AxisLength(Axis? axis, string where)
    {
        if (axis is null)
        {
            throw new RealRomCheckFailure($"the table has no axis {where}.");
        }
        if (axis.Values is null)
        {
            throw new RealRomCheckFailure($"the axis {where} has fixed labels, so it can't be changed.");
        }
        return axis.Values.Count;
    }

    // A place counted from 1, checked against how many there are.
    private static int Place(int? place, int count, string name)
    {
        if (place is null)
        {
            throw new RealRomCheckFailure($"it has no {name}.");
        }
        if (place < 1 || place > count)
        {
            throw new RealRomCheckFailure($"its {name} is {place}, but it must be from 1 to {count} there.");
        }
        return place.Value;
    }

    // Where a table's cells and axes are in the file.
    private static List<ByteRange> BytesOfTable(TableDefinition table)
    {
        var ranges = new List<ByteRange>();
        foreach (StoredValues? values in new[] { table.Cells, table.XAxis?.Values, table.YAxis?.Values })
        {
            if (values is not null)
            {
                ranges.Add(new ByteRange(values.Address, values.End));
            }
        }
        return ranges;
    }

    // Where the one value a change is to is in the file: the only bytes the change may change.
    private static ByteRange BytesOfChangedValue(TableDefinition table, ChangedValue changed)
    {
        StoredValues values = changed.Part switch
        {
            "x" => table.XAxis!.Values!,
            "y" => table.YAxis!.Values!,
            _ => table.Cells!,
        };
        // The part was checked to be there when the change was read, so none of these is null.
        int address = values.AddressOf(changed.Index);
        return new ByteRange(address, address + values.Storage.Size);
    }

    // Where the checksum tables are, which saving is allowed to change. None on a 16-bit ECU,
    // or where the checksums are turned off or there's no table: saving must leave them as
    // they were.
    private static List<ByteRange> ChecksumBytesOf(RomImage rom)
    {
        var ranges = new List<ByteRange>();
        if (rom.EcuKind == EcuKind.SixteenBit || rom.CheckChecksums().Status != ChecksumStatus.Good)
        {
            return ranges;
        }
        foreach (TableDefinition table in rom.Tables)
        {
            if (table.IsChecksum && table.Kind == TableKind.Switch)
            {
                ranges.Add(new ByteRange(table.SwitchAddress, table.SwitchAddress + table.SwitchSize));
            }
        }
        // A table found in the ROM, when its definition has none, is fixed on saving too.
        TableDefinition? found = rom.FoundChecksumTableInUse;
        if (found is not null)
        {
            ranges.Add(new ByteRange(found.SwitchAddress, found.SwitchAddress + found.SwitchSize));
        }
        return ranges;
    }

    /// <summary>
    /// What's wrong if saving a change changed any byte outside the changed value and the
    /// checksums, or null if it didn't. Even another cell of the same table is wrong.
    /// </summary>
    internal static string? WhatChangedThatShouldNot(byte[] original, byte[] ours, string tableName,
        List<ByteRange> valueBytes, List<ByteRange> checksumBytes)
    {
        if (original.Length != ours.Length)
        {
            return $"the original is {original.Length} bytes long, but the file RomTrace saved with the change is {ours.Length}.";
        }

        var elsewhere = new List<int>();
        foreach (int offset in DifferingOffsets(original, ours))
        {
            if (!IsInside(offset, valueBytes) && !IsInside(offset, checksumBytes))
            {
                elsewhere.Add(offset);
            }
        }
        if (elsewhere.Count == 0)
        {
            return null;
        }
        return $"saving the change in RomTrace changed {Bytes(elsewhere.Count)} outside the changed value in \"{tableName}\" and the checksums. "
            + FirstDifferences(original, ours, "original", "RomTrace", elsewhere);
    }

    /// <summary>
    /// What's wrong if the file RomTrace saved isn't the one RomRaider saved, or null if it is.
    /// It says where the differences are, as that tells a value stored differently (all inside
    /// the table) from bytes that should never have changed.
    /// </summary>
    internal static string? HowItDiffersFromRomRaider(byte[] theirs, byte[] ours, string tableName,
        List<ByteRange> tableBytes, List<ByteRange> checksumBytes)
    {
        if (theirs.Length != ours.Length)
        {
            return $"the file RomRaider saved is {theirs.Length} bytes long, but RomTrace's is {ours.Length}.";
        }

        List<int> differences = DifferingOffsets(theirs, ours);
        if (differences.Count == 0)
        {
            return null;
        }

        int inTable = 0;
        int inChecksums = 0;
        foreach (int offset in differences)
        {
            if (IsInside(offset, tableBytes))
            {
                inTable++;
            }
            else if (IsInside(offset, checksumBytes))
            {
                inChecksums++;
            }
        }
        int elsewhere = differences.Count - inTable - inChecksums;

        return $"with the same change, RomTrace's file isn't the same as RomRaider's. "
            + HowTheyDiffer(theirs, ours, "RomRaider", "RomTrace")
            + $" Of those, {inTable} inside \"{tableName}\", {inChecksums} in the checksums, {elsewhere} anywhere else."
            + " Before blaming RomTrace: check the change file says just what was done in RomRaider (the table, the cell counted from 1 as RomTrace shows the table, the value),"
            + " and that RomRaider didn't round the typed value to another stored value. Differences only inside the table and the checksums point to one of those.";
    }

    // "They differ in 3 bytes." and the first few of them.
    private static string HowTheyDiffer(byte[] first, byte[] second, string firstName, string secondName)
    {
        if (first.Length != second.Length)
        {
            return $"The {firstName} file is {first.Length} bytes long, and {secondName}'s is {second.Length}.";
        }
        List<int> differences = DifferingOffsets(first, second);
        return $"They differ in {Bytes(differences.Count)}. " + FirstDifferences(first, second, firstName, secondName, differences);
    }

    // The first few of the offsets, each with the byte each file has there.
    private static string FirstDifferences(byte[] first, byte[] second, string firstName, string secondName, List<int> offsets)
    {
        var shown = new List<string>();
        foreach (int offset in offsets.Take(DifferencesShown))
        {
            shown.Add($"0x{offset:X}: {first[offset]:X2}, {second[offset]:X2}");
        }
        string which = offsets.Count > DifferencesShown ? $"The first {DifferencesShown}" : "They are";
        return $"{which} (offset: {firstName}, {secondName}): {string.Join("; ", shown)}.";
    }

    private static string Bytes(int count) => count == 1 ? "1 byte" : $"{count} bytes";

    private static bool SameBytes(byte[] first, byte[] second) => first.AsSpan().SequenceEqual(second);

    // Where two files of the same length differ. Every caller says the lengths instead when
    // they aren't the same.
    private static List<int> DifferingOffsets(byte[] first, byte[] second)
    {
        var offsets = new List<int>();
        for (int i = 0; i < first.Length && i < second.Length; i++)
        {
            if (first[i] != second[i])
            {
                offsets.Add(i);
            }
        }
        return offsets;
    }

    private static bool IsInside(int offset, List<ByteRange> ranges)
    {
        foreach (ByteRange range in ranges)
        {
            if (offset >= range.Start && offset < range.End)
            {
                return true;
            }
        }
        return false;
    }

    // A file's path from the ROM folder, so two files of the same name in different subfolders
    // can be told apart, and the folder itself isn't printed.
    private string NameOf(string file) => Path.GetRelativePath(_romFolder, file);

    /// <summary>
    /// A run of bytes in the file. End is just past the last one.
    /// </summary>
    internal sealed record ByteRange(int Start, long End);

    /// <summary>
    /// A ROM file as read, with what its definition says. Rom is null, and WhySkipped says why,
    /// when it can't be checked.
    /// </summary>
    private sealed record RomLookup(byte[] Bytes, RomImage? Rom, string? WhySkipped);

    /// <summary>
    /// The one value a change is to: the part as a command names it ("cells", "x" or "y"), and
    /// the place along it, counted from 0.
    /// </summary>
    private sealed record ChangedValue(string Part, int Index);

    /// <summary>
    /// Something wrong with one file. Its message goes in the report after the file's name, and
    /// the check carries on with the next file.
    /// </summary>
    private sealed class RealRomCheckFailure(string message) : Exception(message);
}
