using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SsmLogger.Trace;

namespace SsmLogger.RomEditor;

/// <summary>
/// The ROM editor, without the UI: open a ROM, show and change its tables, and save it.
/// </summary>
/// <remarks>
/// The UI sends a <see cref="RomCommand"/> for each thing the user does, and the editor answers
/// through <see cref="Send"/>: a <see cref="RomStateMessage"/> after each command, a
/// <see cref="RomTableMessage"/> for the table being shown, and a <see cref="RomErrorMessage"/>
/// when something goes wrong.
///
/// Commands run one at a time (_gate), so the fields need no other lock, apart from the trace's.
/// Rows of live values come in through <see cref="ShowLiveValues"/>, and each one is answered
/// with a <see cref="RomTraceMessage"/>.
/// </remarks>
public sealed class RomSession
{
    // The biggest file Open reads, in bytes.
    internal const long MaxRomFileLength = 8 * 1024 * 1024;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<string> _definitionFolder;
    private readonly IFileDialogs? _dialogs;
    private readonly string? _tableStacksFile;
    private readonly ILogger _logger;
    private readonly RomDefinitionFinder _finder = new();

    private RomImage? _rom;                 // null until a ROM is opened
    private int _romNumber;                 // goes up by one each time a ROM is opened; 0 before the first
    private string? _romPath;               // the open ROM's full path
    private OpenedRom? _opened;             // what was found out about it when it was opened
    private string _checksums = "";         // what its checksums were like when opened or last saved
    private string? _openTable;
    private List<CombinedTable> _combined = []; // the open ROM's combined tables
    private double _iam = 1.0;              // what the combined tables' advance is multiplied by
    private ComparedRom? _compare;          // the ROM being compared with, or null
    private int _compareNumber;             // goes up by one each time a ROM is opened to compare with
    private bool _busy;
    private string _status = "Pick a ROM to open.";

    // The last state and table sent, for a page that has just connected. Guarded by _sentLock,
    // not _gate, so that page needn't wait for a command that's running.
    private readonly object _sentLock = new();
    private RomStateMessage _lastState;
    private RomTableMessage? _lastTable;    // null when no table is open

    // Following the car across the table being shown. Live rows come on the reader's thread,
    // not through _gate, so this has a lock of its own.
    private readonly object _traceLock = new();
    private TracedTable? _traced;           // null when no table is shown, or it's a switch
    private IReadOnlyList<IReadOnlyList<LiveValue>> _replayedRows = []; // the rows of the logs being replayed

    /// <param name="definitionFolder">
    /// Where the definition JSON files are. Asked again each time a ROM is opened, so a change
    /// in the settings counts straight away.
    /// </param>
    /// <param name="dialogs">
    /// The computer's windows for picking files, or null where there are none. Without them,
    /// the page sends the full path of the file to open or save as.
    /// </param>
    /// <param name="tableStacksFile">
    /// The JSON file with the user's own recipes for combined tables, or null for only the
    /// built-in ones. Read each time a ROM is opened. It needn't be there.
    /// </param>
    public RomSession(Func<string> definitionFolder, IFileDialogs? dialogs = null, ILoggerFactory? loggerFactory = null,
        string? tableStacksFile = null)
    {
        _definitionFolder = definitionFolder;
        _dialogs = dialogs;
        _tableStacksFile = tableStacksFile;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<RomSession>();
        _lastState = BuildState();
    }

    /// <summary>
    /// Every message for the UI goes through here.
    /// </summary>
    public event Action<RomMessage>? Send;

    /// <summary>
    /// Sends what the ROM tab showed last to one UI that has just connected, through
    /// <paramref name="sendToNewUi"/>. The UIs that were already there don't get it again.
    /// </summary>
    /// <remarks>
    /// It doesn't wait for a command that's running. An Open or Save As window keeps its command
    /// running until the user closes it, which can be minutes, and a page that connects
    /// meanwhile must still get going (its logger side too).
    ///
    /// It's sent under the same lock as every new state, so the new UI can't get these after
    /// a newer state.
    /// </remarks>
    public void SendLastState(Action<RomMessage> sendToNewUi)
    {
        lock (_sentLock)
        {
            sendToNewUi(_lastState);
            if (_lastTable is not null)
            {
                sendToNewUi(_lastTable);
            }
        }
    }

    /// <summary>
    /// Does what the user asked for, then sends the new state.
    /// </summary>
    public async Task RunAsync(RomCommand command)
    {
        await _gate.WaitAsync();
        try
        {
            RunCommand(command);
        }
        catch (Exception ex)
        {
            // One command going wrong mustn't take SsmLogger down. Tell the user, and carry on.
            // (The status could still say "Opening...", so it says what happened instead.)
            _status = ErrorTitle(command.Type) + ".";
            SendError(ErrorTitle(command.Type), ex.Message, ex);
        }
        finally
        {
            // Released in its own finally: if the gate were never released, every command
            // after this one would wait for ever.
            try
            {
                _busy = false;
                SendState();
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    /// <summary>
    /// Does one command. Only RunAsync calls this, while it holds _gate.
    /// </summary>
    private void RunCommand(RomCommand command)
    {
        // A change can be sent just before another ROM is opened (in another tab, or while
        // the Open window was showing), and arrive after. The other ROM may have a table of
        // the same name, so it would be changed by mistake.
        if (command.RomNumber is not null && command.RomNumber != _romNumber)
        {
            throw new InvalidOperationException("Another ROM was opened after this was sent, so it wasn't done.");
        }

        switch (command.Type)
        {
            case "rom.open":
                Open(command.File);
                break;

            case "rom.openTable":
                _openTable = FindCombined(command.Table)?.Name ?? Table(command).Name;
                break;

            case "rom.set":
                double value = ParseNumber(Required(command.Value, "value"));
                Edit(command, (values, indexes, added) => ValueEditor.Set(OpenRom(), values, indexes, value, added));
                break;

            case "rom.add":
                Edit(command, (values, indexes, added) => ValueEditor.Add(OpenRom(), values, indexes, Required(command.Amount, "amount"), added));
                break;

            case "rom.multiply":
                Edit(command, (values, indexes, added) => ValueEditor.MultiplyPercent(OpenRom(), values, indexes, Required(command.Amount, "amount"), added));
                break;

            case "rom.step":
                int steps = (int)Required(command.Amount, "amount");
                Edit(command, (values, indexes, added) => ValueEditor.Step(OpenRom(), values, indexes, steps, command.Coarse, added));
                break;

            case "rom.paste":
                List<List<string>> rows = Required(command.Rows, "rows");
                Edit(command, (values, indexes, added) => ValueEditor.Paste(OpenRom(), values, WidthOf(command), indexes[0], rows, added));
                break;

            case "rom.setSwitch":
                EditResult result = ValueEditor.SetSwitch(OpenRom(), Table(command), Required(command.State, "state"));
                _status = result.Changed > 0 ? $"Set \"{command.Table}\" to {command.State}." : $"\"{command.Table}\" was already {command.State}.";
                break;

            case "rom.undo":
                OpenRom().Undo();
                _status = "Undone.";
                break;

            case "rom.redo":
                OpenRom().Redo();
                _status = "Redone.";
                break;

            case "rom.saveAs":
                SaveAs(command.File);
                break;

            case "rom.resetHeatMap":
                ResetHeatMap();
                break;

            case "rom.openCompare":
                OpenCompare(command.File);
                break;

            case "rom.closeCompare":
                _compare = null;
                _status = "Stopped comparing.";
                break;

            case "rom.copyFromCompare":
                CopyFromCompare(command, wholeTable: false);
                break;

            case "rom.copyTableFromCompare":
                CopyFromCompare(command, wholeTable: true);
                break;

            case "rom.setIam":
                SetIam(Required(command.Amount, "amount"));
                break;

            default:
                throw new ArgumentException($"There's no command called \"{command.Type}\".");
        }
    }

    /// <param name="sentPath">The full path the page sent, or null to ask the user in the Open window.</param>
    private void Open(string? sentPath)
    {
        string? path = PathFromUser(sentPath, "Pick a ROM in the Open window.",
            dialogs => dialogs.PickRomToOpen(OpenRomFolder()));
        if (path is null)
        {
            return; // cancelled
        }

        LoadedRom loaded = LoadRom(path);
        string file = loaded.Rom.FileName;
        FoundDefinition found = loaded.Found;
        ResolvedTables resolved = loaded.Resolved;
        // Worked out before anything is changed, so the old ROM's combined tables can never
        // be left with the new ROM.
        List<CombinedTable> combined = FindCombinedTables(loaded.Rom, out string stacksProblem);

        _rom = loaded.Rom;
        _romNumber++;
        _romPath = path;
        _opened = new OpenedRom(found.RomId.XmlId ?? "", Car(found.RomId), found.File);
        _checksums = _rom.CheckChecksums().Text;
        _openTable = null;
        _combined = combined;

        _logger.LogInformation("Opened {File}: {XmlId} from {Definition}, {Count} tables", file, _opened.XmlId, found.File, resolved.Tables.Count);
        foreach (string problem in resolved.LeftOut)
        {
            _logger.LogInformation("Left out of {File}: {Problem}", file, problem);
        }

        _status = $"Opened {file}: {_opened.Car}, {resolved.Tables.Count} tables.";
        if (resolved.LeftOut.Count > 0)
        {
            _status += $" {resolved.LeftOut.Count} tables in the definition couldn't be used (SsmLogger's own log says which, and why).";
        }
        if (found.AlsoMatching.Count > 0)
        {
            _status += $" Other definitions have this ROM too, but {found.File} was used.";
        }
        _status += SizeWarning(loaded.Length, found.RomId.FileSize);
        _status += stacksProblem;
    }

    /// <summary>
    /// The combined tables a ROM being opened has.
    /// </summary>
    /// <param name="problem">a sentence for the status if the user's recipes couldn't be read, or ""</param>
    private List<CombinedTable> FindCombinedTables(RomImage rom, out string problem)
    {
        // A mistake in the user's own recipes, of whatever kind, mustn't stop the ROM opening:
        // the built-in ones are still shown, and the status says what's wrong.
        List<TableStack> stacks;
        problem = "";
        try
        {
            stacks = TableStacks.Load(_tableStacksFile);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't read {File}", _tableStacksFile);
            stacks = TableStacks.Load(null);
            problem = $" Your own combined tables couldn't be read: {ex.Message}";
        }

        List<CombinedTable> combined = CombinedTable.FindAll(rom, stacks, out List<string> leftOut);
        foreach (string reason in leftOut)
        {
            _logger.LogInformation("Combined table left out of {File}: {Reason}", rom.FileName, reason);
        }
        return combined;
    }

    private void SetIam(double iam)
    {
        // The IAM is a share of the advance: 1 is all of it, 0 none. NaN isn't a number at
        // all, and would slip past the other two checks.
        if (double.IsNaN(iam) || iam < 0 || iam > 1)
        {
            throw new ArgumentException("The IAM goes from 0 to 1.");
        }
        _iam = iam;
        _status = $"Combined tables are worked out with an IAM of {iam.ToString(CultureInfo.InvariantCulture)}.";
    }

    /// <summary>
    /// Reads a ROM file and finds its definition and tables.
    /// </summary>
    private LoadedRom LoadRom(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"There's no file {path}.");
        }
        string file = Path.GetFileName(path);

        // ROMs are 1 MB or so. A much bigger file is the wrong one, and reading it all could
        // run SsmLogger out of memory.
        long length = new FileInfo(path).Length;
        if (length > MaxRomFileLength)
        {
            throw new IOException($"{file} is {length / (1024 * 1024)} MB, which is too big to be a ROM.");
        }

        // Finding the definition can take a second or two the first time, so show that it's busy.
        _busy = true;
        _status = $"Opening {file}...";
        SendState();

        byte[] bytes = File.ReadAllBytes(path);
        FoundDefinition found = _finder.Find(_definitionFolder(), bytes);
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, bytes.Length);
        return new LoadedRom(new RomImage(file, bytes, resolved.Tables), bytes.Length, found, resolved);
    }

    /// <param name="sentPath">The full path the page sent, or null to ask the user in the Open window.</param>
    private void OpenCompare(string? sentPath)
    {
        string? path = PathFromUser(sentPath, "Pick the ROM to compare with, in the Open window.",
            dialogs => dialogs.PickRomToOpen(OpenRomFolder()));
        if (path is null)
        {
            return; // cancelled
        }

        LoadedRom loaded = LoadRom(path);
        DefinitionRomId romId = loaded.Found.RomId;
        _compare = new ComparedRom(loaded.Rom, path, romId.XmlId ?? "", Car(romId));
        _compareNumber++;
        _status = $"Comparing with {loaded.Rom.FileName}: {Car(romId)}.";
        _logger.LogInformation("Comparing with {File}: {XmlId} from {Definition}", loaded.Rom.FileName, romId.XmlId, loaded.Found.File);
    }

    private void CopyFromCompare(RomCommand command, bool wholeTable)
    {
        RomImage rom = OpenRom();
        TableDefinition table = Table(command);
        if (table.IsChecksum)
        {
            throw new InvalidOperationException("The checksums are fixed when the ROM is saved. They aren't copied.");
        }

        ComparedRom compare = _compare ?? throw new InvalidOperationException("Open a ROM to compare with first.");
        // The page decided how to copy by the ROM it was comparing with. If another ROM has
        // been opened to compare with since (in another tab), that decision may not fit it.
        if (command.CompareNumber is not null && command.CompareNumber != _compareNumber)
        {
            throw new InvalidOperationException("Another ROM was opened to compare with after this was sent, so nothing was copied.");
        }

        string otherFile = compare.Rom.FileName;
        TableDefinition theirs = compare.FindTable(table.Name)
            ?? throw new ArgumentException($"{otherFile} has no table called \"{table.Name}\".");

        EditResult result;
        if (wholeTable)
        {
            result = TableCopier.CopyTable(rom, table, compare, theirs, command.Interpolate);
        }
        else
        {
            List<int> indexes = Required(command.Indexes, "indexes");
            if (indexes.Count == 0)
            {
                throw new ArgumentException("Pick the cells to copy first.");
            }
            result = TableCopier.CopySelection(rom, table, Required(command.Part, "part"), indexes, compare, theirs, command.Interpolate);
        }
        _status = $"From {otherFile}: {Describe(result)}";
    }

    /// <summary>
    /// A sentence to add to the status if the file isn't the size its definition says (like
    /// "512kb"), or "" if it is.
    /// </summary>
    internal static string SizeWarning(int length, string? fileSize)
    {
        string text = (fileSize ?? "").Trim().ToLowerInvariant();
        string digits = new(text.TakeWhile(char.IsDigit).ToArray());
        if (!long.TryParse(digits, out long number))
        {
            return "";
        }

        long expected;
        switch (text[digits.Length..].Trim())
        {
            case "kb":
                expected = number * 1024;
                break;
            case "mb":
                expected = number * 1024 * 1024;
                break;
            default:
                return ""; // a size SsmLogger can't read, so nothing to compare with
        }

        if (expected == length)
        {
            return "";
        }
        return $" This file is {SizeText(length)}, but the definition says {fileSize}, so it may not be the ROM the definition is for.";
    }

    // e.g. "512 KB", or "900 bytes" for a file too small to be a whole KB.
    private static string SizeText(int length) =>
        length % 1024 == 0 ? $"{length / 1024} KB" : $"{length} bytes";

    /// <param name="edit">
    /// Makes the change, given the values to change, which of them, and what's added to each
    /// before it's shown (null except for a combined table).
    /// </param>
    private void Edit(RomCommand command, Func<StoredValues, List<int>, IReadOnlyList<double>?, EditResult> edit)
    {
        StoredValues values;
        IReadOnlyList<double>? added = null;
        CombinedTable? combined = FindCombined(command.Table);
        if (combined is not null)
        {
            // Its cells are its base table's, with the advance added.
            if (command.Part != "cells")
            {
                throw new InvalidOperationException($"These axes are {combined.Base.Name}'s. Change them there.");
            }
            values = combined.Base.Cells!;
            added = combined.AddedValues(OpenRom(), _iam);
        }
        else
        {
            TableDefinition table = Table(command);
            if (table.IsChecksum)
            {
                throw new InvalidOperationException("The checksums are fixed when the ROM is saved. They aren't changed by hand.");
            }
            values = PartOf(table, command.Part)
                ?? throw new InvalidOperationException("That axis has fixed labels, so it can't be changed.");
        }

        List<int> indexes = Required(command.Indexes, "indexes");
        if (indexes.Count == 0)
        {
            throw new ArgumentException("Pick the cells to change first.");
        }

        EditResult result = edit(values, indexes, added);
        _status = Describe(result);
    }

    private static string Describe(EditResult result)
    {
        string text = result.Changed switch
        {
            0 => "Nothing changed: the values are already that, or as near to it as the ROM can store.",
            1 => "Changed 1 value.",
            _ => $"Changed {result.Changed} values.",
        };
        if (result.Clamped > 0)
        {
            text += $" {result.Clamped} went as far as the ROM can store, and no further.";
        }
        if (result.LeftOut > 0)
        {
            text += $" {result.LeftOut} pasted values were past the edge of the table, so they were left out.";
        }
        return text;
    }

    /// <param name="sentPath">The full path the page sent, or null to ask the user in the Save As window.</param>
    private void SaveAs(string? sentPath)
    {
        RomImage rom = OpenRom();
        string suggestedPath = SuggestedSavePath(rom);
        string folder = Path.GetDirectoryName(suggestedPath) ?? "";
        string suggestedName = Path.GetFileName(suggestedPath);
        string? path = PathFromUser(sentPath, "Pick where to save the ROM, in the Save As window.",
            dialogs => dialogs.PickWhereToSave(folder, suggestedName));
        if (path is null)
        {
            return; // cancelled
        }

        if (Path.GetFileName(path).Length == 0)
        {
            throw new ArgumentException("Type a name for the new file.");
        }

        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".bin" or ".hex"))
        {
            path += ".bin";
        }

        string name = Path.GetFileName(path);
        if (File.Exists(path))
        {
            throw new IOException($"There's already a file called {name} there. Pick another name: saving never overwrites a file.");
        }

        ChecksumReport report = rom.SaveAs(path);
        _romPath = path;
        _checksums = report.Text;
        _status = report.Status == ChecksumStatus.NoTable
            ? $"Saved {name}, but its checksums couldn't be fixed: {report.Text}"
            : $"Saved {name}. {report.Text}";
        _logger.LogInformation("Saved {Path}. {Checksums}", path, report.Text);
    }

    /// <summary>
    /// The file the user wants: the full path the page sent, or if it sent none, the one the
    /// user picks in the computer's own window. Null if they cancelled that window.
    /// </summary>
    /// <param name="waitingStatus">What the status says while the window is open.</param>
    private string? PathFromUser(string? sentPath, string waitingStatus, Func<IFileDialogs, string?> pick)
    {
        if (!string.IsNullOrWhiteSpace(sentPath))
        {
            // Windows' "Copy as path" puts quotes round the path, so they're taken off.
            string path = sentPath.Trim().Trim('"');

            // A path that doesn't start at a drive or / would depend on the folder SsmLogger
            // happens to run in.
            if (!Path.IsPathFullyQualified(path))
            {
                throw new ArgumentException($"\"{path}\" isn't a whole path. Type it from the start, like {ExamplePath()}.");
            }
            return path;
        }

        if (_dialogs is null)
        {
            throw new ArgumentException("The command has no file.");
        }

        // The window stays open until the user picks, so say what SsmLogger is waiting for.
        string statusBefore = _status;
        _busy = true;
        _status = waitingStatus;
        SendState();

        string? picked = pick(_dialogs);
        if (picked is null)
        {
            _status = statusBefore;
        }
        return picked;
    }

    private static string ExamplePath() =>
        OperatingSystem.IsWindows() ? @"C:\ROMs\my rom.bin" : "/home/me/roms/my rom.bin";

    // The folder the open ROM is in, or null with no ROM open.
    private string? OpenRomFolder() => _romPath is null ? null : Path.GetDirectoryName(_romPath);

    /// <summary>
    /// The name Save As suggests for the open ROM: "&lt;its name&gt;-changed.bin", next to it.
    /// </summary>
    private string SuggestedSavePath(RomImage rom)
    {
        // _romPath is set whenever a ROM is opened or saved, so it's there whenever rom is.
        string folder = OpenRomFolder() ?? throw new InvalidOperationException("The open ROM has no path.");
        return Path.Combine(folder, Path.GetFileNameWithoutExtension(rom.FileName) + "-changed.bin");
    }

    private RomImage OpenRom() => _rom ?? throw new InvalidOperationException("Open a ROM first.");

    /// <summary>
    /// The table a command is for. Not a combined table: the commands that work on those
    /// look for them first, with <see cref="FindCombined"/>.
    /// </summary>
    private TableDefinition Table(RomCommand command)
    {
        string name = Required(command.Table, "table");
        if (FindCombined(name) is not null)
        {
            throw new InvalidOperationException($"\"{name}\" is worked out from other tables, so that can't be done to it.");
        }
        return OpenRom().FindTable(name) ?? throw new ArgumentException($"This ROM has no table called \"{name}\".");
    }

    // The open ROM's combined table of this name, or null.
    private CombinedTable? FindCombined(string? name) => _combined.FirstOrDefault(c => c.Name == name);

    /// <summary>
    /// The numbers a command changes: the table's cells, or one of its axes. Null for an axis
    /// with fixed labels. Throws if the table has no axis there.
    /// </summary>
    private static StoredValues? PartOf(TableDefinition table, string? part) => part switch
    {
        "cells" => table.Cells ?? throw new InvalidOperationException("A switch has no cells. Pick one of its states instead."),
        "x" => (table.XAxis ?? throw new ArgumentException("This table has no axis there.")).Values,
        "y" => (table.YAxis ?? throw new ArgumentException("This table has no axis there.")).Values,
        _ => throw new ArgumentException($"There's no part called \"{part}\"."),
    };

    // How many values are in a row of the part: the table's width for its cells, the whole
    // axis for the one across the top, and one for the axis down the side.
    private int WidthOf(RomCommand command)
    {
        // A combined table is as wide as its base table.
        TableDefinition table = FindCombined(command.Table)?.Base ?? Table(command);
        return command.Part switch
        {
            "cells" => table.SizeX,
            "x" => table.SizeX,
            _ => 1,
        };
    }

    private static T Required<T>(T? value, string name) where T : class =>
        value ?? throw new ArgumentException($"The command has no {name}.");

    private static double Required(double? value, string name) =>
        value ?? throw new ArgumentException($"The command has no {name}.");

    private static double ParseNumber(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            ? number
            : throw new FormatException($"\"{text}\" isn't a number.");

    // e.g. "2005 USDM Subaru Forester XT MT"
    private static string Car(DefinitionRomId romId)
    {
        string?[] parts = [romId.Year, romId.Market, romId.Make, romId.Model, romId.SubModel, romId.Transmission];
        string car = string.Join(" ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
        return car.Length > 0 ? car : romId.XmlId ?? "an unknown car";
    }

    private static string ErrorTitle(string type) => type switch
    {
        "rom.open" => "Couldn't open the ROM",
        "rom.openTable" => "Couldn't show the table",
        "rom.saveAs" => "Couldn't save the ROM",
        "rom.undo" => "Couldn't undo",
        "rom.redo" => "Couldn't redo",
        "rom.openCompare" => "Couldn't open the ROM to compare with",
        "rom.copyFromCompare" or "rom.copyTableFromCompare" => "Couldn't copy from the other ROM",
        "rom.setIam" => "Couldn't change the IAM",
        _ => "Couldn't change the table",
    };

    private RomStateMessage BuildState()
    {
        List<RomTableInfo> tables = [];
        OpenRomInfo? info = null;
        if (_rom is not null && _opened is not null)
        {
            info = new OpenRomInfo(_rom.FileName, _romPath ?? "", SuggestedSavePath(_rom), _opened.XmlId, _opened.Car,
                _opened.DefinitionFile, _checksums, _rom.HasUnsavedChanges);
            foreach (TableDefinition table in _rom.Tables)
            {
                tables.Add(new RomTableInfo(table.Name, table.Category, KindName(table.Kind), _rom.IsModified(table), _compare?.StatusOf(_rom, table)));
            }
            // Not compared: the other ROM's combined tables aren't worked out.
            foreach (CombinedTable combined in _combined)
            {
                bool modified = _rom.IsModified(combined.Base) || _rom.IsModified(combined.Advance);
                tables.Add(new RomTableInfo(combined.Name, "Combined", KindName(combined.Base.Kind), modified));
            }
        }

        return new RomStateMessage(
            CanPickFiles: _dialogs is not null,
            RomNumber: _romNumber,
            Rom: info,
            Compare: _compare is null ? null : new CompareRomInfo(_compare.Rom.FileName, _compare.Path, _compare.XmlId, _compare.Car, _compareNumber),
            Tables: tables,
            OpenTable: _openTable,
            CanUndo: _rom?.CanUndo ?? false,
            CanRedo: _rom?.CanRedo ?? false,
            Busy: _busy,
            Status: _status);
    }

    private RomTableMessage BuildTable(RomImage rom, TableDefinition table)
    {
        var changed = new List<ChangedValue>();
        List<string> cells = ShowAll(rom, table.Cells, "cells", changed);
        List<double> numbers = ReadAll(rom, table.Cells);
        Scaling scaling = table.Cells?.Scaling ?? Scaling.Raw;
        bool editable = !table.IsChecksum && (table.Kind == TableKind.Switch || scaling.CanConvertBack);

        return new RomTableMessage(
            RomNumber: _romNumber,
            Name: table.Name,
            Kind: KindName(table.Kind),
            Category: table.Category,
            Description: table.Description,
            Units: scaling.Units,
            Editable: editable,
            SizeX: table.SizeX,
            SizeY: table.SizeY,
            X: AxisInfo(rom, table.XAxis, table.SizeX, "x", changed),
            Y: AxisInfo(rom, table.YAxis, table.SizeY, "y", changed),
            Cells: cells,
            CellValues: GraphValues(numbers),
            CellColours: ValueColours.ColoursFor(numbers),
            Changed: changed,
            States: table.States.Select(state => state.Name).ToList(),
            State: table.Kind == TableKind.Switch ? rom.SwitchState(table) : null,
            FineIncrement: scaling.FineIncrement,
            CoarseIncrement: scaling.CoarseIncrement,
            Compare: _compare?.Describe(rom, table));
    }

    /// <summary>
    /// A combined table: its base table, with what's added to each cell. Its axes are the base
    /// table's, and are changed there, not here.
    /// </summary>
    private RomTableMessage BuildCombinedTable(RomImage rom, CombinedTable combined)
    {
        RomTableMessage baseMessage = BuildTable(rom, combined.Base);
        StoredValues baseCells = combined.Base.Cells!;
        Scaling scaling = baseCells.Scaling;
        List<double> added = combined.AddedValues(rom, _iam);

        var totals = new List<double>();
        var cells = new List<string>();
        for (int i = 0; i < baseCells.Count; i++)
        {
            double total = rom.ReadValue(baseCells, i) + added[i];
            totals.Add(total);
            cells.Add(scaling.Show(total));
        }

        // A changed cell shows what it was: the base table's value in the file, with what's
        // added to it now. (A change to the advance table isn't marked here.)
        var changed = new List<ChangedValue>();
        foreach (ChangedValue value in baseMessage.Changed)
        {
            if (value.Part == "cells")
            {
                double original = rom.ReadOriginalValue(baseCells, value.Index) + added[value.Index];
                changed.Add(value with { Original = scaling.Show(original) });
            }
            else
            {
                changed.Add(value);
            }
        }

        return baseMessage with
        {
            Name = combined.Name,
            Category = "Combined",
            Description = combined.Description,
            X = baseMessage.X is null ? null : baseMessage.X with { Editable = false },
            Y = baseMessage.Y is null ? null : baseMessage.Y with { Editable = false },
            Cells = cells,
            CellValues = GraphValues(totals),
            CellColours = ValueColours.ColoursFor(totals),
            Changed = changed,
            Compare = null,
            Iam = _iam,
        };
    }

    // The values for the graphs. One that isn't a number (a formula dividing by zero, say)
    // can't be sent as JSON, so it goes as null.
    private static List<double?> GraphValues(List<double> numbers)
    {
        var values = new List<double?>();
        foreach (double number in numbers)
        {
            values.Add(double.IsFinite(number) ? number : null);
        }
        return values;
    }

    private static RomAxisInfo? AxisInfo(RomImage rom, Axis? axis, int size, string part, List<ChangedValue> changed)
    {
        if (axis is null)
        {
            return null;
        }

        List<string> labels = axis.Values is not null
            ? ShowAll(rom, axis.Values, part, changed)
            : axis.Labels!.ToList();

        // A static axis can have fewer labels than the table has rows. Leave the rest blank.
        while (labels.Count < size)
        {
            labels.Add("");
        }

        bool editable = axis.Values is not null && axis.Values.Scaling.CanConvertBack;
        // No colours for an axis with fixed labels: it has no values to read.
        List<string> colours = ValueColours.ColoursFor(ReadAll(rom, axis.Values));
        return new RomAxisInfo(axis.Name, axis.Units, labels, colours, editable, axis.LogParam);
    }

    // Every value, as a number (none for a part with no values, like a switch's cells).
    private static List<double> ReadAll(RomImage rom, StoredValues? values)
    {
        if (values is null)
        {
            return [];
        }
        return rom.ReadAllValues(values);
    }

    // Every value as text, and each one that's changed added to changed.
    private static List<string> ShowAll(RomImage rom, StoredValues? values, string part, List<ChangedValue> changed)
    {
        var shown = new List<string>();
        if (values is null)
        {
            return shown;
        }

        for (int i = 0; i < values.Count; i++)
        {
            shown.Add(values.Scaling.Show(rom.ReadValue(values, i)));
            if (rom.IsChanged(values, i))
            {
                changed.Add(new ChangedValue(part, i, values.Scaling.Show(rom.ReadOriginalValue(values, i))));
            }
        }
        return shown;
    }

    private static string KindName(TableKind kind) => kind switch
    {
        TableKind.Table3D => "3D",
        TableKind.Table2D => "2D",
        _ => "Switch",
    };

    /// <summary>
    /// Sends the state, and the table being shown, if there is one. Never throws: it runs after
    /// every command, and the page must always hear back.
    /// </summary>
    private void SendState()
    {
        // The table is built first, so if it can't be shown, the state sent says no table is open.
        RomTableMessage? tableMessage = null;
        if (_rom is not null && _openTable is not null)
        {
            try
            {
                tableMessage = ShowOpenTable(_rom, _openTable);
            }
            catch (Exception ex)
            {
                _openTable = null;
                _status = "Couldn't show the table.";
                SendError("Couldn't show the table", ex.Message, ex);
            }
        }

        if (tableMessage is null)
        {
            StopTrace();
        }

        RomStateMessage state;
        try
        {
            state = BuildState();
        }
        catch (Exception ex)
        {
            SendError("Couldn't show the ROM tab", ex.Message, ex);
            return;
        }

        // Kept and sent together, under the lock, so a page that connects now gets either the
        // old messages or these, never the old ones after these.
        lock (_sentLock)
        {
            _lastState = state;
            _lastTable = tableMessage;
            Post(state);
            if (tableMessage is not null)
            {
                Post(tableMessage);
            }
        }
    }

    /// <summary>
    /// Follows the car across the table being shown, and builds its message. Null if the ROM
    /// has no table of that name.
    /// </summary>
    private RomTableMessage? ShowOpenTable(RomImage rom, string name)
    {
        // The trace first in each case: if either fails, no table message goes out.
        CombinedTable? combined = FindCombined(name);
        if (combined is not null)
        {
            UpdateTrace(rom, combined.Base, combined.Name);
            return BuildCombinedTable(rom, combined);
        }

        TableDefinition? table = rom.FindTable(name);
        if (table is null)
        {
            return null;
        }
        UpdateTrace(rom, table, table.Name);
        return BuildTable(rom, table);
    }

    /// <summary>
    /// Shows where a row of live values puts the car in the table being shown, with the row's
    /// values in the order to show them by it. Called for every row, on the reader's thread.
    /// </summary>
    public void ShowLiveValues(IReadOnlyList<LiveValue> row)
    {
        ShowRow(row, countInHeatMap: true);
    }

    /// <summary>
    /// The same for a row of a log being replayed. It isn't counted in the heat map, which
    /// already has every row of the logs opened (see <see cref="UseReplayedRows"/>).
    /// </summary>
    public void ShowReplayedValues(IReadOnlyList<LiveValue> row)
    {
        ShowRow(row, countInHeatMap: false);
    }

    /// <summary>
    /// The rows of the logs opened for replaying, all counted in the heat map of each table
    /// shown from now on. An empty list (the replay closed) starts the heat map again, for
    /// live values.
    /// </summary>
    public void UseReplayedRows(IReadOnlyList<IReadOnlyList<LiveValue>> rows)
    {
        RomTraceMessage message;
        lock (_traceLock)
        {
            _replayedRows = rows;
            if (_traced is null)
            {
                return;
            }
            _traced.Trace.ResetHits();
            CountReplayedRows(_traced.Trace);
            // Sent with no place and no values, so the page shows the new heat map straight away.
            message = new RomTraceMessage(_traced.RomNumber, _traced.Name, null, _traced.Trace.Hits.ToList(), []);
        }
        Post(message);
    }

    private void ShowRow(IReadOnlyList<LiveValue> row, bool countInHeatMap)
    {
        RomTraceMessage message;
        lock (_traceLock)
        {
            if (_traced is null)
            {
                return;
            }
            TableTrace trace = _traced.Trace;
            TracePoint? point;
            if (countInHeatMap)
            {
                point = trace.Add(row);
            }
            else
            {
                point = trace.Locate(row);
            }
            // The hits are copied: the next row changes them while this message waits to be sent.
            message = new RomTraceMessage(_traced.RomNumber, _traced.Name, point, trace.Hits.ToList(), trace.InTableOrder(row));
        }
        Post(message);
    }

    // Only called while holding _traceLock.
    private void CountReplayedRows(TableTrace trace)
    {
        foreach (IReadOnlyList<LiveValue> row in _replayedRows)
        {
            trace.Add(row);
        }
    }

    /// <summary>
    /// Starts following the car across the table being shown. After a change to the same
    /// table, it carries on with the new axis values, keeping its heat map.
    /// </summary>
    /// <param name="table">the table whose axes the car is followed across</param>
    /// <param name="name">the name of the table being shown: this one's, or a combined table's</param>
    private void UpdateTrace(RomImage rom, TableDefinition table, string name)
    {
        if (table.Kind == TableKind.Switch)
        {
            StopTrace();
            return;
        }

        TracedAxis? x = TracedAxisFor(rom, table.XAxis);
        TracedAxis? y = TracedAxisFor(rom, table.YAxis);
        lock (_traceLock)
        {
            if (_traced is not null && _traced.RomNumber == _romNumber && _traced.Name == name)
            {
                _traced.Trace.ChangeAxes(x, y);
                return;
            }

            string units = table.Cells?.Scaling.Units ?? "";
            var trace = new TableTrace(table.SizeX, table.SizeY, x, y, table.LogParam, units);
            CountReplayedRows(trace);
            _traced = new TracedTable(_romNumber, name, trace);
        }
    }

    private void StopTrace()
    {
        lock (_traceLock)
        {
            _traced = null;
        }
    }

    private void ResetHeatMap()
    {
        lock (_traceLock)
        {
            if (_traced is not null)
            {
                _traced.Trace.ResetHits();
                // While replaying, the heat map is just the logs, as it is for any table opened.
                CountReplayedRows(_traced.Trace);
            }
        }
        _status = "The heat map is starting again.";
    }

    // What the trace needs to know about an axis. One with fixed labels has no values to follow.
    private static TracedAxis? TracedAxisFor(RomImage rom, Axis? axis)
    {
        if (axis is null)
        {
            return null;
        }
        return new TracedAxis(axis.LogParam, axis.Units, ReadAll(rom, axis.Values));
    }

    /// <summary>
    /// Shows an error on the page, and writes it to the application log.
    /// </summary>
    private void SendError(string title, string text, Exception exception)
    {
        _logger.LogWarning(exception, "{Title}: {Text}", title, text);
        Post(new RomErrorMessage(title, text));
    }

    /// <summary>
    /// Hands a message to the UI. A UI that fails to take it mustn't leave a command half done,
    /// so a failure here is ignored.
    /// </summary>
    private void Post(RomMessage message)
    {
        try
        {
            Send?.Invoke(message);
        }
        catch (Exception)
        {
            // See above.
        }
    }

    /// <summary>
    /// What was found out about the open ROM when it was opened.
    /// </summary>
    private sealed record OpenedRom(string XmlId, string Car, string DefinitionFile);

    /// <summary>
    /// A ROM file just read, with what its definition says about it.
    /// </summary>
    /// <param name="Length">the file's length in bytes</param>
    private sealed record LoadedRom(RomImage Rom, int Length, FoundDefinition Found, ResolvedTables Resolved);

    /// <summary>
    /// The table the car is being followed across, and which ROM it's in.
    /// </summary>
    private sealed record TracedTable(int RomNumber, string Name, TableTrace Trace);
}
