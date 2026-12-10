using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// The ROM editor, without the UI: open a ROM, show and change its tables, and save it.
/// </summary>
/// <remarks>
/// The UI sends a <see cref="RomCommand"/> for each thing the user does, and the editor answers
/// through <see cref="Send"/>: a <see cref="RomStateMessage"/> after each command, a
/// <see cref="RomTableMessage"/> for the table being shown, and a <see cref="RomErrorMessage"/>
/// when something goes wrong.
///
/// Commands run one at a time (_gate), so the fields need no other lock. Rows of live and
/// replayed values come in on other threads (<see cref="ShowLiveValues"/>,
/// <see cref="ShowReplayedValues"/> and <see cref="UseReplayedLogs"/>), and go straight to
/// <see cref="OpenTableTrace"/>, which has a lock of its own; each row is answered with a
/// <see cref="RomTraceMessage"/>.
/// </remarks>
public sealed class RomSession
{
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
    // The recipes whose base table the open ROM has, but which it can't work out, with why.
    // Worked out with _combined, not for every state sent.
    private List<UnavailableCombinedTable> _unavailable = [];
    // The recipes whose base table the open ROM hasn't got, with why, for the builder's list.
    private List<OtherRecipeInfo> _otherRecipes = [];
    // Every recipe, built-in and the user's own, as read with the open ROM's combined tables.
    private List<TableStack> _recipes = [];
    // Goes up whenever a recipe or a typed value changes. A change to a combined table's cells
    // carries the number it was typed against, so one typed while another tab changed what the
    // totals are made of is refused rather than worked back through the wrong parts.
    private int _combinedNumber;
    // The values typed in that the combined tables are worked out with, by key, kept for every
    // ROM opened. One not typed yet is at its box's start. The IAM is kept as a share of the
    // advance, 1 for all of it, not as typed, so an IAM typed on a 16-bit ROM means the same on
    // a 32-bit one opened next, though the two ECUs count it differently.
    private readonly Dictionary<string, double> _typedValues = new(StringComparer.OrdinalIgnoreCase);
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
    // not through _gate, so it has a lock of its own, inside it.
    private readonly OpenTableTrace _trace;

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
    /// <param name="knockSettings">
    /// Which logged values say the ECU heard knock, and which to show with each knock. Asked
    /// again for every row, so a change in the settings counts from the next row; call
    /// <see cref="KnockSettingsChanged"/> too, so the marks already shown follow it. Without it,
    /// the Subaru ones.
    /// </param>
    /// <param name="clock">the time now, for when each knock was heard; the computer's clock unless a test gives its own</param>
    public RomSession(Func<string> definitionFolder, IFileDialogs? dialogs = null, ILoggerFactory? loggerFactory = null,
        string? tableStacksFile = null, Func<KnockSettings>? knockSettings = null, TimeProvider? clock = null)
    {
        _definitionFolder = definitionFolder;
        _dialogs = dialogs;
        _tableStacksFile = tableStacksFile;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<RomSession>();
        if (knockSettings is null)
        {
            var subaru = new KnockSettings();
            knockSettings = () => subaru;
        }
        _trace = new OpenTableTrace(Post, knockSettings, clock ?? TimeProvider.System);
        _lastState = BuildState();
    }

    /// <summary>
    /// Shows where a row of live values puts the car in the table being shown, with the row's
    /// values in the order to show them by it, and watches it for knock. Called for every row,
    /// on the reader's thread.
    /// </summary>
    public void ShowLiveValues(IReadOnlyList<LiveValue> row) => _trace.ShowLiveRow(row);

    /// <summary>
    /// Watches a row of live values for knock, without showing it: for while logs are being
    /// replayed on the table instead. Called for every row, on the reader's thread.
    /// </summary>
    public void WatchLiveValues(IReadOnlyList<LiveValue> row) => _trace.WatchLiveRow(row);

    /// <summary>
    /// Shows where a row of a log being replayed puts the car in the table being shown. It isn't
    /// counted in the heat map or the knocks, which already have every row of the logs opened
    /// (see <see cref="UseReplayedLogs"/>).
    /// </summary>
    public void ShowReplayedValues(IReadOnlyList<LiveValue> row) => _trace.ShowReplayedRow(row);

    /// <summary>
    /// The logs opened for replaying, all their rows counted in the heat map and the knock marks
    /// of each table shown from now on. An empty list (the replay closed) starts the heat map
    /// again, for live values, and brings back the knocks heard live.
    /// </summary>
    public void UseReplayedLogs(IReadOnlyList<LogRows> logs) => _trace.UseReplayedLogs(logs);

    /// <summary>
    /// For when the knock settings have been changed: the knock marks are worked out again
    /// with them.
    /// </summary>
    public void KnockSettingsChanged() => _trace.KnockSettingsChanged();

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
            RomKnocksMessage? knocks = _trace.CurrentKnocks();
            if (knocks is not null)
            {
                sendToNewUi(knocks);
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
            SayIfCombinedTableChangeIsDone(command, problem: null);
        }
        catch (Exception ex)
        {
            // One command going wrong mustn't take RomTrace down. Tell the user, and carry on.
            // (The status could still say "Opening...", so it says what happened instead.)
            _status = ErrorTitle(command.Type) + ".";
            SendError(ErrorTitle(command.Type), ex.Message, ex);
            SayIfCombinedTableChangeIsDone(command, ex.Message);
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
    /// After saving or removing a combined table, says whether it worked, with the RequestId the
    /// page sent, so the page that asked needn't guess from the state and errors that follow.
    /// Sent before the state.
    /// </summary>
    /// <param name="problem">the sentence the user sees when it was refused or went wrong; null when it worked</param>
    private void SayIfCombinedTableChangeIsDone(RomCommand command, string? problem)
    {
        if (command.Type is "rom.saveCombined" or "rom.removeCombined")
        {
            Post(new RomCombinedDoneMessage(command.RequestId, problem));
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
                _openTable = FindCombined(command.Table)?.Name ?? TableToOpen(command).Name;
                break;

            case "rom.set":
            case "rom.add":
            case "rom.multiply":
            case "rom.step":
            case "rom.paste":
                _status = DescribeEdit(command, EditValues(command));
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
                _trace.ResetHeatMap();
                _status = "The heat map is starting again.";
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

            case "rom.pickFolder":
                PickFolder(command.PickId, command.Folder);
                break;

            case "rom.setTypedValue":
                SetTypedValue(Required(command.Key, "key"), Required(command.Amount, "amount"));
                break;

            case "rom.checkCombined":
                CheckCombined(command.Recipe, TrimmedName(command.OldName), command.CheckId);
                break;

            case "rom.saveCombined":
                SaveCombined(Required(command.Recipe, "recipe"), TrimmedName(command.OldName));
                break;

            case "rom.removeCombined":
                RemoveCombined(Required(TrimmedName(command.Table), "table"));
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

        byte[] bytes = RomFiles.Read(path);
        string file = Path.GetFileName(path);
        // Finding the definition can take a second or two the first time, so show that it's busy.
        ShowBusy($"Opening {file}...");
        LoadedRom loaded = MakeLoadedRom(file, bytes);
        FoundDefinition found = loaded.Found;
        ResolvedTables resolved = loaded.Resolved;
        // Worked out before anything is changed, so the old ROM's combined tables can never
        // be left with the new ROM.
        WorkedOutRecipes recipes = WorkOutRecipes(loaded.Rom);

        _rom = loaded.Rom;
        _romNumber++;
        _romPath = path;
        _opened = new OpenedRom(found.RomId.XmlId ?? "", RomFiles.Car(found.RomId), found.File,
            RomFiles.SizeWarning(bytes.Length, found.RomId.FileSize));
        ChecksumReport checksums = _rom.CheckChecksums();
        _checksums = checksums.Text;
        _openTable = null;
        UseRecipes(recipes);

        _logger.LogInformation("Opened {File}: {XmlId} from {Definition}, {Count} tables, ECU kind {Kind}", file, _opened.XmlId, found.File, resolved.Tables.Count, _rom.EcuKind);
        foreach (string problem in resolved.LeftOut)
        {
            _logger.LogInformation("Left out of {File}: {Problem}", file, problem);
        }

        _status = $"Opened {file}: {_opened.Car}, {resolved.Tables.Count} tables.";
        if (resolved.LeftOut.Count > 0)
        {
            _status += $" {resolved.LeftOut.Count} tables in the definition couldn't be used (RomTrace's own log says which, and why).";
        }
        if (found.AlsoMatching.Count > 0)
        {
            _status += $" Other definitions have this ROM too, but {found.File} was used.";
        }
        _status += UnusedChecksumTable(_rom);
        _status += CheckedAs32Bit(_rom, checksums);
        _status += _opened.SizeWarning;
        _status += recipes.Problem;
    }

    /// <summary>
    /// A sentence for the status when the checksums are wrong on a ROM whose definition doesn't
    /// say what kind of ECU it is, or "". They were checked as a 32-bit ECU's, and if it's
    /// really a 16-bit one, that's why they look wrong.
    /// </summary>
    private static string CheckedAs32Bit(RomImage rom, ChecksumReport checksums)
    {
        if (rom.EcuKind != EcuKind.Unknown || checksums.Status != ChecksumStatus.Wrong)
        {
            return "";
        }
        return " RomTrace couldn't tell from the definition whether this is a 16-bit or 32-bit ECU, so it checked the checksums as a 32-bit one's.";
    }

    /// <summary>
    /// A sentence for the status when a 16-bit ROM's definition has a checksum table, or "".
    /// The table is still listed, so the user should know it's never fixed.
    /// </summary>
    private static string UnusedChecksumTable(RomImage rom)
    {
        if (rom.EcuKind != EcuKind.SixteenBit)
        {
            return "";
        }
        foreach (TableDefinition table in rom.Tables)
        {
            if (table.IsChecksum)
            {
                // The ROM's details already say the flashing tool must fix the checksum.
                return $" Its definition has \"{table.Name}\", but it isn't used on a 16-bit ECU.";
            }
        }
        return "";
    }

    /// <summary>
    /// The recipes as they are now, and what a ROM makes of each of them.
    /// </summary>
    private WorkedOutRecipes WorkOutRecipes(RomImage rom)
    {
        // A mistake in the user's own recipes, of whatever kind, mustn't stop the ROM opening:
        // the built-in ones are still shown, and the status says what's wrong.
        List<TableStack> stacks;
        string problem = "";
        try
        {
            stacks = TableStacks.Load(_tableStacksFile);
        }
        catch (InvalidDataException ex)
        {
            // Its message names only the file, and says what's wrong in it.
            _logger.LogWarning("Couldn't read {File}: {Problem}", TableStacks.FileName, ex.Message);
            stacks = TableStacks.Load(null);
            problem = $" Your own combined tables couldn't be read: {ex.Message}";
        }
        catch (Exception ex)
        {
            // Any other failure's own message, and the exception itself, would name the folder,
            // which holds the user's name, so only what kind of failure it was is kept.
            _logger.LogWarning("Couldn't read {File}: {Failure}", TableStacks.FileName, ex.GetType().Name);
            stacks = TableStacks.Load(null);
            problem = $" Your own combined tables couldn't be read from {TableStacks.FileName}.";
        }

        List<CombinedTable> combined = CombinedTable.FindAll(rom, stacks, out List<UnavailableCombinedTable> unavailable);
        foreach (UnavailableCombinedTable recipe in unavailable)
        {
            _logger.LogInformation("Combined table {Name} can't be worked out on {File}: {Reason}", recipe.Recipe.Name, rom.FileName, recipe.Reason);
        }
        return new WorkedOutRecipes(stacks, combined, unavailable, OtherRecipes(rom, stacks), problem);
    }

    /// <summary>
    /// The recipes whose base table the ROM hasn't got, each with why. They're not in the table
    /// list, only in the builder's.
    /// </summary>
    private static List<OtherRecipeInfo> OtherRecipes(RomImage rom, List<TableStack> stacks)
    {
        var others = new List<OtherRecipeInfo>();
        foreach (TableStack stack in stacks)
        {
            string? reason = CombinedTable.WhyTheBaseIsMissing(rom, stack);
            if (reason is not null)
            {
                others.Add(new OtherRecipeInfo(stack.Name, CombinedTableText.Recipe(stack), TableStacks.KindName(stack.Kind), reason));
            }
        }
        return others;
    }

    /// <summary>
    /// Keeps the recipes worked out for the open ROM. A change typed against the ones before
    /// is refused from now on.
    /// </summary>
    private void UseRecipes(WorkedOutRecipes recipes)
    {
        // The ROM being compared with works its combined tables out from the same recipes, so
        // they're matched by name. First, and it only swaps in its new lists at the end, so if it
        // fails, both ROMs keep the lists they had.
        _compare?.WorkOutCombinedTables(recipes.Recipes);
        _recipes = recipes.Recipes;
        _combined = recipes.Combined;
        _unavailable = recipes.Unavailable;
        _otherRecipes = recipes.Others;
        _combinedNumber++;
    }

    /// <summary>
    /// Reads the recipes again and works out the open ROM's combined tables with them, as it's
    /// done when the recipes change. If the combined table being shown can't be worked out any
    /// more, it's closed, and the status says why.
    /// </summary>
    internal async Task ReadRecipesAgainAsync()
    {
        await _gate.WaitAsync();
        try
        {
            ReadRecipesAgain();
        }
        finally
        {
            try
            {
                SendState();
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    // Only while holding _gate.
    private void ReadRecipesAgain()
    {
        RomImage rom = OpenRom();
        // Worked out before anything is changed, so if it fails, the old lists stay together.
        WorkedOutRecipes recipes = WorkOutRecipes(rom);
        UseRecipes(recipes);
        FollowTheOpenTablesName();
        _status = "The combined tables were worked out again." + recipes.Problem;
        string? closed = CloseOpenTableIfItCantBeShown(rom);
        if (closed is not null)
        {
            _status = closed;
        }
    }

    /// <summary>
    /// Checks a recipe being made in the builder against the open ROM, and answers with what it
    /// would be. Changes nothing.
    /// </summary>
    /// <param name="oldName">the combined table being changed, or null for a new one</param>
    /// <param name="checkId">sent back, so the page that asked knows the answer is its own</param>
    private void CheckCombined(RecipeInfo? recipe, string? oldName, string? checkId)
    {
        RomCombinedCheckMessage answer;
        try
        {
            answer = WorkOutCheck(Required(recipe, "recipe"), oldName, checkId);
        }
        catch (Exception ex)
        {
            // Only the page that asked is waiting for this, so it's told in its answer, not with
            // a message and a status that every page would show.
            _logger.LogWarning(ex, "Couldn't check a combined table");
            answer = new RomCombinedCheckMessage(checkId, [ex.Message], [], [], null);
        }
        Post(answer);
    }

    private RomCombinedCheckMessage WorkOutCheck(RecipeInfo recipe, string? oldName, string? checkId)
    {
        RomImage rom = OpenRom();
        List<string> problems = CombinedTableBuilder.Problems(rom, recipe, oldName, _recipes, out CombinedTable? combined);

        List<CheckedPartInfo> parts = [];
        List<TypedValueInfo> typed = [];
        RomTableMessage? preview = null;
        if (combined is not null)
        {
            parts = CombinedTableBuilder.PartsInWords(combined);
            typed = CombinedTableText.TypedValues(combined, _typedValues, rom.EcuKind);
            if (problems.Count == 0)
            {
                preview = ReadOnly(TableMessages.ForCombinedTable(rom, combined, _romNumber, _typedValues, _combinedNumber));
            }
        }
        return new RomCombinedCheckMessage(checkId, problems, parts, typed, preview);
    }

    // The preview is only to look at: a recipe not saved yet has nothing to change. With no
    // combinedNumber, a change sent from it is refused.
    private static RomTableMessage ReadOnly(RomTableMessage table) => table with
    {
        Editable = false,
        CombinedNumber = null,
        X = table.X is null ? null : table.X with { Editable = false },
        Y = table.Y is null ? null : table.Y with { Editable = false },
    };

    /// <summary>
    /// Saves a recipe made or changed in the builder to the user's file, then works the combined
    /// tables out again and shows it.
    /// </summary>
    /// <param name="oldName">the combined table that was changed, or null for a new one</param>
    private void SaveCombined(RecipeInfo recipe, string? oldName)
    {
        RomImage rom = OpenRom();
        string path = _tableStacksFile ?? throw new InvalidOperationException(CombinedTableBuilder.NoFolder);
        RecipesFile file = ReadRecipesFileToChange(path);

        // Checked again against the file as it is now: another tab, or a hand edit, may have
        // taken the name since the builder last checked.
        List<string> problems = CombinedTableBuilder.Problems(rom, recipe, oldName, TableStacks.WithBuiltIn(file.Stacks), out _);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(problems[0]);
        }

        TableStack saved = CombinedTableBuilder.ToStack(recipe);
        TableStacks.Save(path, file, CombinedTableBuilder.WithSaved(file.Stacks, saved, oldName));
        _logger.LogInformation("Saved the combined table {Name} in {File}", saved.Name, TableStacks.FileName);

        WorkedOutRecipes recipes = WorkOutRecipes(rom);
        UseRecipes(recipes);
        _openTable = saved.Name;
        _status = SavedText(saved.Name, oldName) + recipes.Problem;
    }

    // What the status says once a combined table is saved.
    private string SavedText(string name, string? oldName)
    {
        if (FindCombined(name)?.Recipe.Kind == RecipeKind.ChangedBuiltIn)
        {
            return $"Saved your own copy of {name}. It's used instead of the built-in one.";
        }
        if (oldName is not null && !string.Equals(oldName, name, StringComparison.OrdinalIgnoreCase)
            && CombinedTableBuilder.IsBuiltInName(oldName))
        {
            return $"Saved {name}. {oldName} is still there as it was.";
        }
        return $"Saved {name}.";
    }

    /// <summary>
    /// Removes the user's own combined table, or their copy of a built-in one, from their file,
    /// then works the combined tables out again. The ROM isn't changed.
    /// </summary>
    private void RemoveCombined(string name)
    {
        string path = _tableStacksFile ?? throw new InvalidOperationException(CombinedTableBuilder.NoFolder);
        RecipesFile file = ReadRecipesFileToChange(path);

        TableStack recipe = CombinedTableBuilder.Find(TableStacks.WithBuiltIn(file.Stacks), name)
            ?? throw new ArgumentException($"There's no combined table called \"{name}\".");
        if (recipe.Kind == RecipeKind.BuiltIn)
        {
            throw new InvalidOperationException($"{recipe.Name} is built into RomTrace, so it can't be removed.");
        }

        TableStacks.Save(path, file, CombinedTableBuilder.WithRemoved(file.Stacks, recipe.Name));
        _logger.LogInformation("Removed the combined table {Name} from {File}", recipe.Name, TableStacks.FileName);

        _status = recipe.Kind == RecipeKind.ChangedBuiltIn
            ? $"Removed your copy of {recipe.Name}, so the built-in one is back. The ROM wasn't changed."
            : $"Removed {recipe.Name}. The ROM wasn't changed.";

        // With no ROM open, the recipes are read again when one is.
        if (_rom is not null)
        {
            WorkedOutRecipes recipes = WorkOutRecipes(_rom);
            UseRecipes(recipes);
            FollowTheOpenTablesName();
            _status += recipes.Problem;
            // The status says why the open table closed after what was removed: the built-in one
            // that came back may not work out on this ROM, and is listed faded. Only the one just
            // removed, simply gone, needs no more said.
            string? openBefore = _openTable;
            bool isTheOneRemoved = string.Equals(openBefore, recipe.Name, StringComparison.OrdinalIgnoreCase);
            bool listedFadedNow = FindUnavailable(openBefore) is not null;
            bool removedAndGone = isTheOneRemoved && !listedFadedNow;
            string? closed = CloseOpenTableIfItCantBeShown(_rom);
            if (closed is not null && !removedAndGone)
            {
                _status += " " + closed;
            }
        }
    }

    /// <summary>
    /// Takes the open combined table's name as it's written now. Recipes are found ignoring
    /// capitals, so the one open can come back in other capitals (the built-in one, once the
    /// user's copy is removed), and the page goes by the name exactly.
    /// </summary>
    private void FollowTheOpenTablesName()
    {
        _openTable = FindCombined(_openTable)?.Name ?? _openTable;
    }

    /// <summary>
    /// Trimmed, or null when there's no name at all: spaces around a name don't count.
    /// </summary>
    private static string? TrimmedName(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    /// <summary>
    /// The user's recipes, read again just before changing them, so a change made by hand since
    /// the ROM was opened isn't lost. A file that can't be read is never saved over.
    /// </summary>
    private RecipesFile ReadRecipesFileToChange(string path)
    {
        // The new messages don't carry the exceptions they come from, as those would put the
        // folder, which holds the user's name, into the log.
        try
        {
            return TableStacks.ReadFile(path);
        }
        catch (InvalidDataException ex)
        {
            // Its message names only the file.
            throw new InvalidOperationException($"Your combined tables couldn't be read, so the file was left as it is: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Couldn't read {File}: {Failure}", TableStacks.FileName, ex.GetType().Name);
            throw new InvalidOperationException($"Your combined tables couldn't be read from {TableStacks.FileName}, so the file was left as it is.");
        }
    }

    /// <summary>
    /// Closes the open table if it was a combined table that can't be worked out any more, or
    /// whose recipe has gone. Returns a sentence saying why, for the status, or null when it
    /// stays open.
    /// </summary>
    private string? CloseOpenTableIfItCantBeShown(RomImage rom)
    {
        if (_openTable is null || FindCombined(_openTable) is not null || rom.FindTable(_openTable) is not null)
        {
            return null;
        }

        UnavailableCombinedTable? unavailable = FindUnavailable(_openTable);
        string why = unavailable is null
            ? $"{_openTable} was closed: there's no combined table called that any more."
            : $"{_openTable} was closed, as it can't be worked out on this ROM any more. {unavailable.Reason}";
        _openTable = null;
        return why;
    }

    /// <summary>
    /// Sets a value typed in above a combined table's grid.
    /// </summary>
    /// <param name="key">the box's key, as the table message gave it</param>
    /// <param name="amount">on the open ROM's own scale: the IAM the way its ECU counts it</param>
    private void SetTypedValue(string key, double amount)
    {
        RomImage rom = OpenRom();
        TypedBox box = FindBox(key)
            ?? throw new ArgumentException($"None of this ROM's combined tables has a value called \"{key}\".");

        if (TypedValueKeys.IsIam(box.Key))
        {
            _typedValues[box.Key] = IamShare(rom.EcuKind, amount);
            _status = $"Combined tables are worked out with an IAM of {TypedValueText.Number(amount)}.";
        }
        else
        {
            // NaN and infinity can't be worked out at, and would give a grid of nothing.
            if (!double.IsFinite(amount))
            {
                throw new ArgumentException($"{box.Name} needs a number.");
            }
            _typedValues[box.Key] = amount;
            _status = $"Combined tables are worked out with {TypedValueText.NameAndValue(box.Name, amount, box.Units)}.";
            _status += PastTheEnds(rom, box, amount);
        }
        _combinedNumber++;
    }

    /// <summary>
    /// The IAM as a share of the advance, from an amount on this kind of ECU's own scale.
    /// </summary>
    private static double IamShare(EcuKind kind, double amount)
    {
        double top = EcuKinds.IamTop(kind);
        // NaN isn't a number at all, and would slip past the other two checks; infinity isn't
        // an amount of advance either.
        if (!double.IsFinite(amount) || amount < 0 || amount > top)
        {
            throw new ArgumentException(IamRange(kind));
        }
        return amount / top;
    }

    // What the IAM can be set to, for the message when a number outside it is typed.
    private static string IamRange(EcuKind kind) => kind switch
    {
        EcuKind.SixteenBit => "The IAM goes from 0 to 16 on this ECU.",
        EcuKind.ThirtyTwoBit => "The IAM goes from 0 to 1 on this ECU.",
        _ => "The IAM goes from 0 to 1, as a share of the advance: 1 is all of it.",
    };

    /// <summary>
    /// A sentence for the status when a typed value is past the end of an axis read at it, or
    /// "". The value at the axis's end is used there, so the grid doesn't change past it.
    /// </summary>
    private string PastTheEnds(RomImage rom, TypedBox box, double amount)
    {
        var axes = new List<string>();
        AddAxesPastTheirEnds(_combined, rom, box.Key, amount, axes);

        // While comparing, the other ROM's combined tables are worked out at the same value, and
        // its axes can end somewhere else, even for a box this ROM's tables need too.
        if (_compare is not null)
        {
            AddAxesPastTheirEnds(_compare.CombinedTables, _compare.Rom, box.Key, amount, axes);
        }

        if (axes.Count == 0)
        {
            return "";
        }
        if (axes.Count == 1)
        {
            return $" That's past the end of {axes[0]}, so the value at its end is used.";
        }
        return $" That's past the end of {TypedValueText.List(axes)}, so the values at their ends are used.";
    }

    // Adds each axis of these combined tables, read on the ROM given, that the value is past the
    // end of, unless it's listed already.
    private static void AddAxesPastTheirEnds(IEnumerable<CombinedTable> tables, RomImage romWithAxes, string key, double amount, List<string> axes)
    {
        foreach (CombinedTable combined in tables)
        {
            foreach (string axis in combined.AxesPastTheirEnds(romWithAxes, key, amount))
            {
                // A part can be in several combined tables.
                if (!axes.Contains(axis))
                {
                    axes.Add(axis);
                }
            }
        }
    }

    // The box with this key, ignoring capitals: the open ROM's, or while comparing, one only the
    // other ROM's combined tables need, as that's shown above the grid too.
    private TypedBox? FindBox(string key)
    {
        TypedBox? box = FindOwnBox(key);
        if (box is not null || _compare is null)
        {
            return box;
        }
        return FindBoxIn(_compare.CombinedTables, key);
    }

    // The open ROM's box with this key, ignoring capitals, from whichever combined table has it.
    private TypedBox? FindOwnBox(string key) => FindBoxIn(_combined, key);

    private static TypedBox? FindBoxIn(IEnumerable<CombinedTable> tables, string key)
    {
        foreach (CombinedTable combined in tables)
        {
            TypedBox? box = TypedBoxes.Find(combined.Boxes, key);
            if (box is not null)
            {
                return box;
            }
        }
        return null;
    }

    /// <summary>
    /// Finds a ROM's definition and tables, and makes the ROM from its bytes with them.
    /// </summary>
    /// <param name="file">the ROM's file name</param>
    private LoadedRom MakeLoadedRom(string file, byte[] bytes)
    {
        FoundDefinition found = _finder.Find(_definitionFolder(), bytes);
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, bytes.Length);
        // The kind is worked out once, here, and goes with the ROM: it decides the IAM's scale
        // and whether the checksums are checked and fixed.
        return new LoadedRom(new RomImage(file, bytes, resolved.Tables, found.EcuKind), found, resolved);
    }

    /// <summary>
    /// Shows the page that a command is waiting, on something slow or on the user. The state
    /// sent after the command says it's finished.
    /// </summary>
    private void ShowBusy(string status)
    {
        _busy = true;
        _status = status;
        SendState();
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

        byte[] bytes = RomFiles.Read(path);
        string file = Path.GetFileName(path);
        // Finding the definition can take a second or two the first time, so show that it's busy.
        ShowBusy($"Opening {file}...");
        LoadedRom loaded = MakeLoadedRom(file, bytes);
        DefinitionRomId romId = loaded.Found.RomId;
        string car = RomFiles.Car(romId);
        var compare = new ComparedRom(loaded.Rom, path, romId.XmlId ?? "", car);
        compare.WorkOutCombinedTables(_recipes);
        _compare = compare;
        _compareNumber++;
        _status = $"Comparing with {file}: {car}.";
        _logger.LogInformation("Comparing with {File}: {XmlId} from {Definition}", loaded.Rom.FileName, romId.XmlId, loaded.Found.File);
    }

    private void CopyFromCompare(RomCommand command, bool wholeTable)
    {
        RomImage rom = OpenRom();
        // A combined table isn't one of the ROM's own, so it's looked for first.
        CombinedTable? combined = FindCombined(command.Table);
        if (combined is not null)
        {
            CopyCombinedFromCompare(command, rom, combined, wholeTable);
            return;
        }

        TableDefinition table = Table(command);
        if (table.IsChecksum)
        {
            throw new InvalidOperationException(rom.WhyChecksumsArentEdited("They aren't copied."));
        }

        ComparedRom compare = CompareToCopyFrom(command);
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
    /// The ROM being compared with, for a copy from it.
    /// </summary>
    private ComparedRom CompareToCopyFrom(RomCommand command)
    {
        ComparedRom compare = _compare ?? throw new InvalidOperationException("Open a ROM to compare with first.");
        // The page decided how to copy by the ROM it was comparing with. If another ROM has
        // been opened to compare with since (in another tab), that decision may not fit it.
        if (command.CompareNumber is not null && command.CompareNumber != _compareNumber)
        {
            throw new InvalidOperationException("Another ROM was opened to compare with after this was sent, so nothing was copied.");
        }
        return compare;
    }

    /// <summary>
    /// Copies a combined table's totals from the other ROM's, by changing only this ROM's base
    /// table, so each total copied is theirs at the values typed in.
    /// </summary>
    private void CopyCombinedFromCompare(RomCommand command, RomImage rom, CombinedTable combined, bool wholeTable)
    {
        ComparedRom compare = CompareToCopyFrom(command);
        // Its axes are the base table's, and copying them there is clearer than doing it here.
        if (!wholeTable && command.Part != "cells")
        {
            throw new InvalidOperationException($"These axes are {combined.Base.Name}'s. Copy them there.");
        }
        // The totals are worked back through the parts and typed values as they are now. If
        // they changed after it was sent, the user chose to copy other totals.
        int combinedNumber = command.CombinedNumber ?? throw new ArgumentException("The command has no combinedNumber.");
        if (combinedNumber != _combinedNumber)
        {
            throw new InvalidOperationException("A combined table's recipe or typed values changed after this was sent, so nothing was copied.");
        }
        CombinedTable theirs = compare.FindCombined(combined.Name)
            ?? throw new InvalidOperationException(compare.WhyItCantWorkOut(combined.Name));

        EditResult result;
        if (wholeTable)
        {
            result = TableCopier.CopyCombinedTable(rom, combined, compare, theirs, _typedValues, command.Interpolate);
        }
        else
        {
            List<int> indexes = Required(command.Indexes, "indexes");
            if (indexes.Count == 0)
            {
                throw new ArgumentException("Pick the cells to copy first.");
            }
            result = TableCopier.CopyCombinedSelection(rom, combined, indexes, compare, theirs, _typedValues, command.Interpolate);
        }

        // The other parts weren't copied, so the totals only match at the values shown. The
        // sentence says so every time, with the values, as they include any box only theirs has.
        List<TypedValueInfo> typed = CombinedTableText.TypedValues(combined, _typedValues, rom.EcuKind);
        typed.AddRange(CombinedTableText.TheirOwnBoxes(combined, theirs, _typedValues, rom.EcuKind));
        string totalsMatch = typed.Count == 0 ? "the totals match theirs" : $"the totals match at {CombinedTableText.ValuesInWords(typed)}";
        string onlyTheBase = $"Only {combined.Base.Name} was changed; {totalsMatch}.";
        _status = $"From {compare.Rom.FileName}: {Describe(result, afterChanged: onlyTheBase)}";
    }

    /// <summary>
    /// Does one of the commands that change values: rom.set, rom.add, rom.multiply, rom.step
    /// or rom.paste.
    /// </summary>
    private EditResult EditValues(RomCommand command)
    {
        RomImage rom = OpenRom();
        EditTarget target = TargetOf(command, rom);
        switch (command.Type)
        {
            case "rom.set":
                double value = ParseNumber(Required(command.Value, "value"));
                return ValueEditor.Set(rom, target.Values, target.Indexes, value, target.ShownAs);

            case "rom.add":
                return ValueEditor.Add(rom, target.Values, target.Indexes, Required(command.Amount, "amount"), target.ShownAs);

            case "rom.multiply":
                return ValueEditor.MultiplyBy(rom, target.Values, target.Indexes, Required(command.Amount, "amount"), target.ShownAs);

            case "rom.step":
                int steps = (int)Required(command.Amount, "amount");
                return ValueEditor.Step(rom, target.Values, target.Indexes, steps, command.Coarse, target.ShownAs);

            case "rom.paste":
                // The pasted rows go with their top left at the first index.
                List<List<string>> rows = Required(command.Rows, "rows");
                return ValueEditor.Paste(rom, target.Values, WidthOf(command), target.Indexes[0], rows, target.ShownAs);

            default:
                throw new ArgumentException($"\"{command.Type}\" doesn't change values.");
        }
    }

    /// <summary>
    /// What a command that changes values changes: which stored values, which of them, and
    /// for a combined table, what's added to each before it's shown.
    /// </summary>
    private EditTarget TargetOf(RomCommand command, RomImage rom)
    {
        List<int> indexes = Required(command.Indexes, "indexes");
        if (indexes.Count == 0)
        {
            throw new ArgumentException("Pick the cells to change first.");
        }

        CombinedTable? combined = FindCombined(command.Table);
        if (combined is not null)
        {
            // Its cells are its base table's, shown with the other parts put together with them.
            if (command.Part != "cells")
            {
                throw new InvalidOperationException($"These axes are {combined.Base.Name}'s. Change them there.");
            }
            // The total typed is worked back through the parts and typed values as they are
            // now. If they changed after it was sent, it was typed against other totals.
            int combinedNumber = command.CombinedNumber ?? throw new ArgumentException("The command has no combinedNumber.");
            if (combinedNumber != _combinedNumber)
            {
                throw new InvalidOperationException("A combined table's recipe or typed values changed after this was sent, so nothing was changed.");
            }
            return new EditTarget(combined.Base.Cells!, indexes, combined.ShownAs(rom, _typedValues));
        }

        TableDefinition table = Table(command);
        if (table.IsChecksum)
        {
            throw new InvalidOperationException(rom.WhyChecksumsArentEdited("They aren't changed by hand."));
        }
        StoredValues values = PartOf(table, command.Part)
            ?? throw new InvalidOperationException("That axis has fixed labels, so it can't be changed.");
        return new EditTarget(values, indexes, ShownAs: null);
    }

    /// <summary>
    /// What a command that changes values did, for the status.
    /// </summary>
    private string DescribeEdit(RomCommand command, EditResult result)
    {
        CombinedTable? combined = FindCombined(command.Table);
        if (combined is null)
        {
            return Describe(result);
        }

        // Typing into a combined table changes its base table, so the status names it. The
        // base value written depends on the typed values too, so they're named as well.
        string changedTable = combined.Base.Name;
        List<TypedValueInfo> typed = CombinedTableText.TypedValues(combined, _typedValues, OpenRom().EcuKind);
        if (typed.Count > 0)
        {
            changedTable += $", at {CombinedTableText.ValuesInWords(typed)}";
        }
        return Describe(result, changedTable);
    }

    /// <summary>
    /// What an edit did, for the status.
    /// </summary>
    /// <param name="changedTable">
    /// the table whose values changed, to name it when that isn't the one being typed into (a
    /// combined table changes its base table), with what it was worked out at; null to name none
    /// </param>
    /// <param name="afterChanged">a sentence to go straight after the number changed, when any were; null for none</param>
    private static string Describe(EditResult result, string? changedTable = null, string? afterChanged = null)
    {
        string inTable = changedTable is null ? "" : $" in {changedTable}";
        string text;
        if (result.Changed == 0 && result.Unreachable > 0)
        {
            // The sentence about the values that couldn't be changed says why.
            text = "Nothing changed.";
        }
        else if (result.Changed == 0)
        {
            text = "Nothing changed: the values are already that, or as near to it as the ROM can store.";
        }
        else if (result.Changed == 1)
        {
            text = $"Changed 1 value{inTable}.";
        }
        else
        {
            text = $"Changed {result.Changed} values{inTable}.";
        }
        if (result.Changed > 0 && afterChanged is not null)
        {
            text += " " + afterChanged;
        }
        if (result.Unreachable == 1)
        {
            text += " 1 value couldn't be changed: the parts multiply it by less than 0.1 there.";
        }
        else if (result.Unreachable > 1)
        {
            text += $" {result.Unreachable} values couldn't be changed: the parts multiply them by less than 0.1 there.";
        }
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
        string suggestedPath = RomFiles.SuggestedSavePath(OpenRomPath());
        string folder = Path.GetDirectoryName(suggestedPath) ?? "";
        string suggestedName = Path.GetFileName(suggestedPath);
        string? path = PathFromUser(sentPath, "Pick where to save the ROM, in the Save As window.",
            dialogs => dialogs.PickWhereToSave(folder, suggestedName));
        if (path is null)
        {
            return; // cancelled
        }

        path = RomFiles.SavePathFor(path);
        string name = Path.GetFileName(path);
        ChecksumReport report = rom.SaveAs(path);
        _romPath = path;
        _checksums = report.Text;
        _status = report.Status == ChecksumStatus.NoTable
            ? $"Saved {name}, but its checksums couldn't be fixed: {report.Text}"
            : $"Saved {name}. {report.Text}";
        // Said again on saving: the file's checksums were just fixed, but it may still be the
        // wrong ROM for this definition, and this is the file that would be flashed.
        _status += _opened?.SizeWarning;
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
            return RomFiles.CleanTypedPath(sentPath);
        }

        if (_dialogs is null)
        {
            throw new ArgumentException("The command has no file.");
        }

        // The window stays open until the user picks, so say what RomTrace is waiting for.
        string statusBefore = _status;
        ShowBusy(waitingStatus);

        string? picked = pick(_dialogs);
        if (picked is null)
        {
            _status = statusBefore;
        }
        return picked;
    }

    private void PickFolder(string? pickId, string? startFolder)
    {
        // The page waits for an answer before it will open another window, so it always gets one,
        // even when something goes wrong here.
        string? picked = null;
        string statusBefore = _status;
        try
        {
            if (_dialogs is null)
            {
                throw new ArgumentException("This computer can't show a window for picking a folder.");
            }
            ShowBusy("Waiting for a folder to be picked in the window RomTrace opened.");
            picked = _dialogs.PickFolder(string.IsNullOrWhiteSpace(startFolder) ? null : startFolder);
        }
        finally
        {
            _status = statusBefore;
            Post(new FolderPickedMessage(pickId, picked));
        }
    }

    // The folder the open ROM is in, or null with no ROM open.
    private string? OpenRomFolder() => _romPath is null ? null : Path.GetDirectoryName(_romPath);

    // _romPath is set whenever a ROM is opened or saved, so it's there whenever _rom is.
    private string OpenRomPath() => _romPath ?? throw new InvalidOperationException("Open a ROM first.");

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

    /// <summary>
    /// The ROM's own table a rom.openTable is for, once it's known not to be a combined table
    /// that can be shown. A combined table that can't be worked out can't be opened, and the
    /// message says why.
    /// </summary>
    private TableDefinition TableToOpen(RomCommand command)
    {
        string name = Required(command.Table, "table");
        TableDefinition? table = OpenRom().FindTable(name);
        if (table is not null)
        {
            return table;
        }
        UnavailableCombinedTable? unavailable = FindUnavailable(name);
        if (unavailable is not null)
        {
            throw new InvalidOperationException($"{unavailable.Recipe.Name} can't be worked out on this ROM. {unavailable.Reason}");
        }
        throw new ArgumentException($"This ROM has no table called \"{name}\".");
    }

    // The open ROM's combined table of this name, or null.
    private CombinedTable? FindCombined(string? name) =>
        _combined.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    // The recipe of this name the open ROM can't work out, or null.
    private UnavailableCombinedTable? FindUnavailable(string? name) =>
        _unavailable.FirstOrDefault(u => string.Equals(u.Recipe.Name, name, StringComparison.OrdinalIgnoreCase));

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

    private static string ErrorTitle(string type) => type switch
    {
        "rom.open" => "Couldn't open the ROM",
        "rom.openTable" => "Couldn't show the table",
        "rom.saveAs" => "Couldn't save the ROM",
        "rom.undo" => "Couldn't undo",
        "rom.redo" => "Couldn't redo",
        "rom.openCompare" => "Couldn't open the ROM to compare with",
        "rom.copyFromCompare" or "rom.copyTableFromCompare" => "Couldn't copy from the other ROM",
        "rom.setTypedValue" => "Couldn't change the value",
        "rom.checkCombined" => "Couldn't check the combined table",
        "rom.saveCombined" => "Couldn't save the combined table",
        "rom.removeCombined" => "Couldn't remove the combined table",
        "rom.pickFolder" => "Couldn't show the window for picking a folder",
        _ => "Couldn't change the table",
    };

    private RomStateMessage BuildState()
    {
        List<RomTableInfo> tables = [];
        OpenRomInfo? info = null;
        if (_rom is not null && _opened is not null)
        {
            info = new OpenRomInfo(_rom.FileName, OpenRomPath(), RomFiles.SuggestedSavePath(OpenRomPath()), _opened.XmlId, _opened.Car,
                _opened.DefinitionFile, _checksums, _rom.HasUnsavedChanges, EcuKinds.Name(_rom.EcuKind));
            foreach (TableDefinition table in _rom.Tables)
            {
                tables.Add(new RomTableInfo(table.Name, table.Category, TableMessages.KindName(table.Kind), _rom.IsModified(table), _compare?.StatusOf(_rom, table)));
            }
            AddCombinedTables(_rom, tables);
        }

        return new RomStateMessage(
            CanPickFiles: _dialogs is not null,
            RomNumber: _romNumber,
            Rom: info,
            Compare: _compare is null ? null : new CompareRomInfo(_compare.Rom.FileName, _compare.Path, _compare.XmlId, _compare.Car, _compareNumber,
                EcuKinds.Name(_compare.Rom.EcuKind)),
            Tables: tables,
            OpenTable: _openTable,
            CanUndo: _rom?.CanUndo ?? false,
            CanRedo: _rom?.CanRedo ?? false,
            Busy: _busy,
            Status: _status,
            OtherRecipes: _rom is null ? [] : _otherRecipes);
    }

    /// <summary>
    /// Adds the combined tables to the list: the ones that can be shown, then the ones whose
    /// base table the ROM has but which it can't work out, with why. While comparing, each one
    /// shown is compared with the other ROM's of the same name; the ones that can't be worked
    /// out here aren't, as they're faded already.
    /// </summary>
    private void AddCombinedTables(RomImage rom, List<RomTableInfo> tables)
    {
        foreach (CombinedTable combined in _combined)
        {
            string? compare = null;
            string? compareProblem = null;
            if (_compare is not null)
            {
                compare = _compare.StatusOfCombined(rom, combined, _typedValues);
                if (compare == "missing")
                {
                    compareProblem = _compare.WhyItCantWorkOut(combined.Name);
                }
            }
            tables.Add(new RomTableInfo(combined.Name, "Combined", TableMessages.KindName(combined.Base.Kind), combined.IsModified(rom),
                Compare: compare, Combined: true, Recipe: CombinedTableText.Recipe(combined.Recipe),
                RecipeKind: TableStacks.KindName(combined.Recipe.Kind), CompareProblem: compareProblem));
        }
        foreach (UnavailableCombinedTable unavailable in _unavailable)
        {
            tables.Add(new RomTableInfo(unavailable.Recipe.Name, "Combined", TableMessages.KindName(unavailable.Base.Kind), Modified: false,
                Combined: true, Unavailable: unavailable.Reason, Recipe: CombinedTableText.Recipe(unavailable.Recipe),
                RecipeKind: TableStacks.KindName(unavailable.Recipe.Kind)));
        }
    }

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
            _trace.Stop();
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
            _trace.Follow(_romNumber, combined.Name, rom, combined.Base);
            return TableMessages.ForCombinedTable(rom, combined, _romNumber, _typedValues, _combinedNumber, _compare);
        }

        TableDefinition? table = rom.FindTable(name);
        if (table is null)
        {
            return null;
        }
        _trace.Follow(_romNumber, table.Name, rom, table);
        return TableMessages.ForTable(rom, table, _romNumber, _compare);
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
    // SizeWarning: a sentence saying the file isn't the size its definition says, or "".
    private sealed record OpenedRom(string XmlId, string Car, string DefinitionFile, string SizeWarning);

    /// <summary>
    /// A ROM file just read, with what its definition says about it.
    /// </summary>
    private sealed record LoadedRom(RomImage Rom, FoundDefinition Found, ResolvedTables Resolved);

    /// <summary>
    /// The recipes as read, and what a ROM makes of them: the combined tables it can show, the
    /// ones whose base it has but can't work out, and the ones whose base it hasn't got.
    /// Problem is a sentence for the status if the user's recipes couldn't be read, or "".
    /// </summary>
    private sealed record WorkedOutRecipes(List<TableStack> Recipes, List<CombinedTable> Combined,
        List<UnavailableCombinedTable> Unavailable, List<OtherRecipeInfo> Others, string Problem);

    /// <summary>
    /// The values a command changes. ShownAs is null, except for a combined table.
    /// </summary>
    private sealed record EditTarget(StoredValues Values, List<int> Indexes, IReadOnlyList<FactorAndAdded>? ShownAs);
}
