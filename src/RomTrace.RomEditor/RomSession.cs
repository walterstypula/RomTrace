using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RomTrace.Core;
using RomTrace.Profiles;
using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// The ROM editor, without the UI: open a ROM, show and change its tables, and save it.
/// </summary>
/// <remarks>
/// The UI sends a <see cref="RomCommand"/> for each thing the user does, and the editor answers
/// through <see cref="Send"/>: a <see cref="RomStateMessage"/> after each command, a
/// <see cref="RomTableMessage"/> for the table in front, and a <see cref="RomErrorMessage"/>
/// when something goes wrong.
///
/// Several tables can be open, with one in front. A command that changes a table always names it,
/// and is done to that one, never to whichever is in front: the front one may have changed since
/// the command was sent, and the change would go into the wrong table of the ROM.
///
/// Commands run one at a time (_gate), so the fields need no other lock. Rows of live and
/// replayed values come in on other threads (<see cref="ShowLiveValues"/>,
/// <see cref="ShowReplayedValues"/> and <see cref="UseReplayedLogs"/>), and go straight to
/// <see cref="OpenTableTrace"/>, which has a lock of its own; each row is answered with a
/// <see cref="RomTraceMessage"/>.
///
/// The locks are always taken in the order _gate, _sentLock, then the trace's own, so two threads
/// can never wait for each other. Messages are never sent while holding the trace's.
///
/// The class is in three files: this one has the state, the commands, opening, saving and
/// changing values; the others have the combined tables, and comparing with another ROM.
/// </remarks>
public sealed partial class RomSession
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<string> _definitionFolder;
    private readonly IFileDialogs? _dialogs;
    private readonly string? _recipesPath;
    private readonly ILogger _logger;
    private readonly RomDefinitionFinder _finder;
    private readonly Func<DefinitionRom, string>? _writeDefinitionAsJson;
    private readonly Func<bool>? _ignoreDefinitionLimits;
    // What can be logged, for saying why a table can't follow the car. Only used inside _gate.
    private readonly KnownLoggedValues _knownLoggedValues;
    // Whether limits were being ignored when that was last written to the log, so a change is
    // written once, not on every state sent.
    private bool _limitsIgnoredAsLogged;

    private RomImage? _rom;                 // null until a ROM is opened
    private int _romNumber;                 // goes up by one each time a ROM is opened; 0 before the first
    private string? _romPath;               // the open ROM's full path
    private OpenedRom? _opened;             // what was found out about it when it was opened
    private string _checksums = "";         // what its checksums were like when opened or last saved
    private readonly OpenTables _openTables = new();
    private List<CombinedTable> _combined = []; // the open ROM's combined tables
    // The recipes whose base table the open ROM has, but which it can't work out, with why.
    // Worked out with _combined, not for every state sent.
    private List<UnavailableCombinedTable> _unavailable = [];
    // The recipes whose base table the open ROM hasn't got, with why, for the builder's list.
    private List<OtherRecipeInfo> _otherRecipes = [];
    // Every recipe, built-in and the user's own, as read with the open ROM's combined tables.
    private List<Recipe> _recipes = [];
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

    // Following the car across the open tables. Live rows come on the reader's thread,
    // not through _gate, so it has a lock of its own, inside it.
    private readonly OpenTableTrace _trace;

    /// <param name="definitionFolder">
    /// Where the definition files are. Asked again each time a ROM is opened, so a change
    /// in the settings counts straight away.
    /// </param>
    /// <param name="definitionFormats">
    /// The formats of definition file that are read, the preferred one first: when a ROM is in
    /// files of more than one format, the first format's file is used.
    /// </param>
    /// <param name="dialogs">
    /// The computer's windows for picking files, or null where there are none. Without them,
    /// the page sends the full path of the file to open or save as.
    /// </param>
    /// <param name="recipesPath">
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
    /// <param name="writeDefinitionAsJson">
    /// Turns a definition into the text of a RomTrace JSON definition file, for saving the open
    /// ROM's definition as JSON. Without it, that can't be done.
    /// </param>
    /// <param name="ignoreDefinitionLimits">
    /// True when the user has chosen to let edits go past a definition's min and max, for
    /// definitions whose limits are wrong. Asked again for every edit, so a change in the settings
    /// counts from the next one; call <see cref="SettingsChangedAsync"/> too, so the ROM's details
    /// follow it. Without it, the limits are always kept to.
    /// </param>
    /// <param name="loggerDefinitionsPath">
    /// The full path of logger.json, or null when there is none. It lists the values that can be
    /// logged, so a table can say when none of them is its axis. Asked again each time a table is
    /// shown. Without it, a table only says what its definition alone tells.
    /// </param>
    public RomSession(Func<string> definitionFolder, IReadOnlyList<IRomDefinitionFormat> definitionFormats,
        IFileDialogs? dialogs = null, ILoggerFactory? loggerFactory = null,
        string? recipesPath = null, Func<KnockSettings>? knockSettings = null, TimeProvider? clock = null,
        Func<DefinitionRom, string>? writeDefinitionAsJson = null, Func<bool>? ignoreDefinitionLimits = null,
        Func<string?>? loggerDefinitionsPath = null)
    {
        _definitionFolder = definitionFolder;
        _finder = new RomDefinitionFinder(definitionFormats);
        _writeDefinitionAsJson = writeDefinitionAsJson;
        _ignoreDefinitionLimits = ignoreDefinitionLimits;
        _limitsIgnoredAsLogged = LimitsIgnored();
        _dialogs = dialogs;
        _recipesPath = recipesPath;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<RomSession>();
        _knownLoggedValues = new KnownLoggedValues(loggerDefinitionsPath ?? (() => null), _logger);
        if (knockSettings is null)
        {
            var subaru = new KnockSettings();
            knockSettings = () => subaru;
        }
        _trace = new OpenTableTrace(Post, knockSettings, clock ?? TimeProvider.System);
        _lastState = BuildState();
    }

    /// <summary>
    /// Counts a row of live values in every open table, shows where it puts the car in the one in
    /// front, with the row's values in the order to show them by it, and watches it for knock.
    /// Called for every row, on the reader's thread.
    /// </summary>
    public void ShowLiveValues(IReadOnlyList<LiveValue> row) => _trace.ShowLiveRow(row);

    /// <summary>
    /// Watches a row of live values for knock, without showing it: for while logs are being
    /// replayed on the table instead. Called for every row, on the reader's thread.
    /// </summary>
    public void WatchLiveValues(IReadOnlyList<LiveValue> row) => _trace.WatchLiveRow(row);

    /// <summary>
    /// Shows where a row of a log being replayed puts the car in the table in front. It isn't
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
    /// For when the settings have been saved: sends the state again, so the ROM's details say
    /// straight away whether the definition's limits are being ignored. Never throws: nobody
    /// waits for it, so an error is written to the log instead.
    /// </summary>
    /// <remarks>
    /// It waits its turn behind any command that's running, so the caller shouldn't wait for it:
    /// an Open or Save As window can keep a command running for minutes, and then the state is
    /// sent once that's done.
    /// </remarks>
    public async Task SettingsChangedAsync()
    {
        try
        {
            await _gate.WaitAsync();
            try
            {
                FollowTheLimitsSetting();
                SendState();
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't follow the changed settings on the ROM tab");
        }
    }

    /// <summary>
    /// True when edits are to go past the definition's min and max, as the user has chosen.
    /// </summary>
    private bool LimitsIgnored() => _ignoreDefinitionLimits?.Invoke() ?? false;

    /// <summary>
    /// When the setting to ignore the definition's limits has changed, writes that to the log
    /// and, with a ROM open, says so in the status: otherwise the status could still say the
    /// limits are ignored after the setting has been turned off.
    /// </summary>
    private void FollowTheLimitsSetting()
    {
        if (!LogIfLimitsIgnoredChanged() || _rom is null)
        {
            return;
        }
        if (_limitsIgnoredAsLogged)
        {
            _status = "The definition's min and max are now ignored (Settings).";
        }
        else
        {
            _status = "The definition's min and max are kept to again.";
        }
    }

    /// <summary>
    /// Writes to the log when the setting to ignore the definition's limits has changed since
    /// it was last written. Returns whether it had changed.
    /// </summary>
    private bool LogIfLimitsIgnoredChanged()
    {
        bool ignored = LimitsIgnored();
        if (ignored == _limitsIgnoredAsLogged)
        {
            return false;
        }
        _limitsIgnoredAsLogged = ignored;
        if (ignored)
        {
            _logger.LogInformation("The definition's min and max are now ignored when values are changed");
        }
        else
        {
            _logger.LogInformation("The definition's min and max are kept to again when values are changed");
        }
        return true;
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
            // After the table: the page ignores a heat map for a table it isn't showing.
            RomTraceMessage? heatMap = _trace.CurrentHeatMap();
            if (heatMap is not null)
            {
                sendToNewUi(heatMap);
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
                _openTables.Open(FindCombined(command.Table)?.Name ?? TableToOpen(command).Name);
                break;

            case "rom.closeTable":
                // One that isn't open may have been closed on another page already.
                _openTables.Close(Required(command.Table, "table"));
                break;

            case "rom.set":
            case "rom.add":
            case "rom.multiply":
            case "rom.step":
            case "rom.paste":
                // Read once, so the edit and what the status says about it go by the same
                // setting, even if it's saved meanwhile.
                bool ignoreLimits = LimitsIgnored();
                _status = DescribeEdit(command, EditValues(command, ignoreLimits), ignoreLimits);
                break;

            case "rom.setSwitch":
                EditResult result = ValueEditor.SetSwitch(OpenRom(), Table(command), Required(command.State, "state"));
                _status = result.Changed > 0 ? $"Set \"{command.Table}\" to {command.State}." : $"\"{command.Table}\" was already {command.State}.";
                break;

            case "rom.undo":
                string? undone = OpenRom().Undo();
                _status = undone is null ? "Undone." : $"Undid the change to {undone}.";
                break;

            case "rom.redo":
                string? redone = OpenRom().Redo();
                _status = redone is null ? "Redone." : $"Redid the change to {redone}.";
                break;

            case "rom.saveAs":
                SaveAs(command.File);
                break;

            case "rom.saveDefinitionAsJson":
                SaveDefinitionAsJson();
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
        LoadedRom? loaded = ReadRomFromUser(sentPath, "Pick a ROM in the Open window.");
        if (loaded is null)
        {
            return; // cancelled
        }

        string path = loaded.Path;
        string file = loaded.Rom.FileName;
        FoundDefinition found = loaded.Found;
        ResolvedTables resolved = loaded.Resolved;
        // Worked out before anything is changed, so the old ROM's combined tables can never
        // be left with the new ROM.
        WorkedOutRecipes recipes = WorkOutRecipes(loaded.Rom);

        _rom = loaded.Rom;
        _romNumber++;
        _romPath = path;
        _opened = new OpenedRom(found.RomId.XmlId ?? "", RomFiles.Car(found.RomId), found.File, found.Format, found.Chain,
            RomFiles.SizeWarning(loaded.FileSize, found.RomId.FileSize));
        ChecksumReport checksums = _rom.CheckChecksums();
        _checksums = checksums.Text;
        _openTables.Clear();
        UseRecipes(recipes);

        _logger.LogInformation("Opened {File}: {XmlId} from {Definition} ({Format}), {Count} tables, ECU kind {Kind}", file, _opened.XmlId, found.File, found.Format, resolved.Tables.Count, _rom.EcuKind);
        foreach (string problem in resolved.LeftOut)
        {
            _logger.LogInformation("Left out of {File}: {Problem}", file, problem);
        }
        bool limitsIgnored = LimitsIgnored();
        _limitsIgnoredAsLogged = limitsIgnored;
        if (limitsIgnored)
        {
            _logger.LogInformation("The definition's min and max are ignored for this ROM, as the settings say");
        }

        _status = $"Opened {file}: {_opened.Car}, {resolved.Tables.Count} tables.";
        // Straight after the opening sentence, so it's read before anything else.
        _status += ChecksumsNotChecked(_rom, checksums);
        _status += ChecksumTableFoundInRom(_rom);
        if (resolved.LeftOut.Count > 0)
        {
            _status += $" {resolved.LeftOut.Count} tables in the definition couldn't be used (RomTrace's own log says which, and why).";
        }
        _status += DefinitionUsed(found);
        if (limitsIgnored)
        {
            _status += " " + LimitsIgnoredSentence;
        }
        _status += RomDefinitionFinder.UnreadableSentence(found.Unreadable);
        _status += CheckedAs32Bit(_rom, checksums);
        _status += _opened.SizeWarning;
        _status += recipes.Problem;
    }

    // Said on opening a ROM while the user has chosen to ignore the definition's limits. One
    // setting covers every ROM, so a tuner moving on to the next car is reminded it's still on.
    private const string LimitsIgnoredSentence = "The definition's min and max are being ignored (Settings).";

    /// <summary>
    /// The checksum sentence, for the status, when RomTrace won't fix this ROM's checksums on
    /// saving, or "". A saved ROM with wrong checksums can stop the car starting, so this is
    /// said in the status on opening, not only in the ROM's details.
    /// </summary>
    private static string ChecksumsNotChecked(RomImage rom, ChecksumReport checksums)
    {
        if (checksums.Status == ChecksumStatus.NoTable || checksums.Status == ChecksumStatus.Off)
        {
            return " " + checksums.Text;
        }

        // On a 16-bit ECU whose definition lists a checksum table, the user is told first that
        // the table isn't used, then that the flashing tool must fix the checksums.
        if (checksums.Status == ChecksumStatus.NotForThisEcu)
        {
            return UnusedChecksumTable(rom) + " " + checksums.Text;
        }
        return "";
    }

    /// <summary>
    /// A sentence for the status when the checksum table being fixed was found in the ROM, not
    /// given by its definition, or "". A tuner about to flash the ROM should know that.
    /// </summary>
    private static string ChecksumTableFoundInRom(RomImage rom)
    {
        return rom.FoundChecksumTableInUse is null ? "" : " RomTrace found its checksum table in the ROM itself.";
    }

    /// <summary>
    /// A sentence for the status saying which definition file was used, in which format, and
    /// which other files have the ROM too: the user must never wonder which one was picked.
    /// </summary>
    private static string DefinitionUsed(FoundDefinition found)
    {
        string used = $" Its definition is {found.File} ({found.Format}).";
        if (found.AlsoMatching.Count == 0)
        {
            return used;
        }
        return used + $" This ROM is also in {RomDefinitionFinder.NameSome(found.AlsoMatching)}, but {found.File} was used.";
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
                return $" Its definition has \"{table.Name}\", but it isn't used on a 16-bit ECU.";
            }
        }
        return "";
    }

    /// <summary>
    /// Gets the ROM file the user wants, reads it and finds its definition: how opening a ROM
    /// and opening one to compare with both start. Null if they cancelled the Open window.
    /// </summary>
    /// <param name="sentPath">The full path the page sent, or null to ask the user in the Open window.</param>
    /// <param name="waitingStatus">What the status says while the Open window is open.</param>
    private LoadedRom? ReadRomFromUser(string? sentPath, string waitingStatus)
    {
        string? path = PathFromUser(sentPath, waitingStatus,
            dialogs => dialogs.PickRomToOpen(OpenRomFolder()));
        if (path is null)
        {
            return null; // cancelled
        }

        byte[] bytes = RomFiles.Read(path);
        string file = Path.GetFileName(path);
        // Finding the definition can take a second or two the first time, so show that it's busy.
        ShowBusy($"Opening {file}...");
        return MakeLoadedRom(path, file, bytes);
    }

    /// <summary>
    /// Finds a ROM's definition and tables, and makes the ROM from its bytes with them.
    /// </summary>
    /// <param name="path">the ROM's full path</param>
    /// <param name="file">the ROM's file name</param>
    private LoadedRom MakeLoadedRom(string path, string file, byte[] bytes)
    {
        FoundDefinition found;
        try
        {
            found = _finder.Find(_definitionFolder(), bytes);
        }
        catch (RomDefinitionException ex)
        {
            LogUnreadable(ex.Unreadable);
            throw;
        }
        LogUnreadable(found.Unreadable);

        ResolvedTables resolved = TableResolver.Resolve(found.Chain, bytes.Length);
        IReadOnlyList<TableDefinition>? foundChecksumTables = FindChecksumTablesIfNeeded(bytes, found, resolved.Tables);
        LogChecksumSearch(file, foundChecksumTables);
        // The kind is worked out once, here, and goes with the ROM: it decides the IAM's scale
        // and whether the checksums are checked and fixed.
        var rom = new RomImage(file, bytes, resolved.Tables, found.EcuKind, found.ChecksumModule, foundChecksumTables);
        return new LoadedRom(path, bytes.Length, rom, found, resolved);
    }

    // The checksum module some definitions name for Subaru's 32-bit checksums, where the
    // flashing tool finds the checksum table itself.
    private const string SubaruChecksumModule = "subarudbw";

    /// <summary>
    /// Looks in the ROM's own bytes for its checksum table, when its definition has none but
    /// says the ROM uses Subaru's 32-bit checksums. Null when it isn't looked for.
    /// </summary>
    /// <remarks>
    /// It goes by the checksum module, not by the definition's format: a definition saved as
    /// JSON from one that names the module is searched too, and one that names nothing gives no
    /// reason to think its ROM has this kind of table. It's searched on every opening and
    /// never kept, so two ROMs with the same ID each get their own table.
    /// </remarks>
    internal static IReadOnlyList<TableDefinition>? FindChecksumTablesIfNeeded(byte[] bytes, FoundDefinition found, IReadOnlyList<TableDefinition> tables)
    {
        if (found.EcuKind == EcuKind.SixteenBit)
        {
            return null; // a 16-bit ECU's checksums are never checked or fixed
        }
        if (!string.Equals(found.ChecksumModule, SubaruChecksumModule, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        foreach (TableDefinition table in tables)
        {
            if (table.IsChecksum && table.Kind == TableKind.Switch)
            {
                return null; // the definition says where it is
            }
        }
        return SubaruChecksumFinder.Find(bytes);
    }

    /// <summary>
    /// Writes what looking for the checksum table in the ROM came to, with every address, as
    /// the message the user sees names only the first few.
    /// </summary>
    private void LogChecksumSearch(string file, IReadOnlyList<TableDefinition>? foundChecksumTables)
    {
        if (foundChecksumTables is null)
        {
            return;
        }

        var tables = new List<string>();
        foreach (TableDefinition table in foundChecksumTables)
        {
            tables.Add($"0x{table.SwitchAddress:X} ({table.SwitchSize / SubaruChecksum.EntrySize} checksums)");
        }
        string which = foundChecksumTables.Count switch
        {
            0 => "none",
            1 => "one, which is used",
            _ => $"{foundChecksumTables.Count}, so none is used",
        };
        _logger.LogInformation("Looked in {File} for its checksum table, as its definition has none: found {Which}. {Tables}",
            file, which, string.Join(", ", tables));
    }

    /// <summary>
    /// Writes every definition file that couldn't be read to the log, with why. The message the
    /// user sees names only the first few. Such a file is tried again on every open (it may
    /// only have been locked for a moment), so it's logged again on every open too.
    /// </summary>
    private void LogUnreadable(IReadOnlyList<UnreadableFile> unreadable)
    {
        foreach (UnreadableFile definition in unreadable)
        {
            _logger.LogInformation("Couldn't read or use the definition file {Definition}: {Problem}", definition.File, definition.Problem);
        }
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

    /// <summary>
    /// Does one of the commands that change values: rom.set, rom.add, rom.multiply, rom.step
    /// or rom.paste.
    /// </summary>
    /// <param name="ignoreLimits">true to let values go past the definition's min and max</param>
    private EditResult EditValues(RomCommand command, bool ignoreLimits)
    {
        RomImage rom = OpenRom();
        EditTarget target = TargetOf(command, rom);
        switch (command.Type)
        {
            case "rom.set":
                double value = ParseNumber(Required(command.Value, "value"));
                return ValueEditor.Set(rom, target.Values, target.Indexes, value, target.ShownAs, ignoreLimits, target.TableName);

            case "rom.add":
                return ValueEditor.Add(rom, target.Values, target.Indexes, Required(command.Amount, "amount"), target.ShownAs, ignoreLimits, target.TableName);

            case "rom.multiply":
                return ValueEditor.MultiplyBy(rom, target.Values, target.Indexes, Required(command.Amount, "amount"), target.ShownAs, ignoreLimits, target.TableName);

            case "rom.step":
                int steps = (int)Required(command.Amount, "amount");
                return ValueEditor.Step(rom, target.Values, target.Indexes, steps, command.Coarse, target.ShownAs, ignoreLimits, target.TableName);

            case "rom.paste":
                // The pasted rows go with their top left at the first index.
                List<List<string>> rows = Required(command.Rows, "rows");
                return ValueEditor.Paste(rom, target.Values, WidthOf(command), target.Indexes[0], rows, target.ShownAs, ignoreLimits, target.TableName);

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
        List<int> indexes = PickedIndexes(command, "change");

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
            CheckCombinedNumber(command, "nothing was changed");
            return new EditTarget(combined.Base.Name, combined.Base.Cells!, indexes, combined.ShownAs(rom, _typedValues));
        }

        TableDefinition table = Table(command);
        if (table.IsChecksum)
        {
            throw new InvalidOperationException(rom.WhyChecksumsArentEdited("They aren't changed by hand."));
        }
        StoredValues values = PartOf(table, command.Part)
            ?? throw new InvalidOperationException("That axis has fixed labels, so it can't be changed.");
        return new EditTarget(table.Name, values, indexes, ShownAs: null);
    }

    /// <summary>
    /// What a command that changes values did, for the status.
    /// </summary>
    /// <param name="limitsIgnored">true when the edit let values go past the definition's min and max</param>
    private string DescribeEdit(RomCommand command, EditResult result, bool limitsIgnored)
    {
        CombinedTable? combined = FindCombined(command.Table);
        if (combined is null)
        {
            return Describe(result, limitsIgnored: limitsIgnored);
        }

        // Typing into a combined table changes its base table, so the status names it. The
        // base value written depends on the typed values too, so they're named as well.
        string changedTable = combined.Base.Name;
        List<TypedValueInfo> typed = CombinedTableText.TypedValues(combined, _typedValues, OpenRom().EcuKind);
        if (typed.Count > 0)
        {
            changedTable += $", at {CombinedTableText.ValuesInWords(typed)}";
        }
        return Describe(result, changedTable, limitsIgnored: limitsIgnored);
    }

    /// <summary>
    /// What an edit did, for the status.
    /// </summary>
    /// <param name="changedTable">
    /// the table whose values changed, to name it when that isn't the one being typed into (a
    /// combined table changes its base table), with what it was worked out at; null to name none
    /// </param>
    /// <param name="afterChanged">a sentence to go straight after the number changed, when any were; null for none</param>
    /// <param name="limitsIgnored">
    /// true when the definition's min and max weren't kept to, so only what the ROM can store
    /// stopped a value
    /// </param>
    private static string Describe(EditResult result, string? changedTable = null, string? afterChanged = null,
        bool limitsIgnored = false)
    {
        string inTable = changedTable is null ? "" : $" in {changedTable}";
        string text;
        if (result.Changed == 0 && (result.Unreachable > 0 || result.NotKeptInsideLimits > 0))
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
        if (result.NotKeptInsideLimits == 1)
        {
            text += " 1 value couldn't be kept inside the definition's min and max, so it was left as it was.";
        }
        else if (result.NotKeptInsideLimits > 1)
        {
            text += $" {result.NotKeptInsideLimits} values couldn't be kept inside the definition's min and max, so they were left as they were.";
        }
        if (result.Clamped > 0 && limitsIgnored)
        {
            text += $" {result.Clamped} went as far as the ROM can store, and no further.";
        }
        else if (result.Clamped > 0)
        {
            text += $" {result.Clamped} went as far as the ROM can store or the definition allows, and no further.";
        }
        if (result.PastLimits == 1)
        {
            text += " 1 value is past the definition's min or max.";
        }
        else if (result.PastLimits > 1)
        {
            text += $" {result.PastLimits} values are past the definition's min or max.";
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
        // A ROM flashed with wrong checksums can stop the car starting, so when they weren't
        // fixed, the status leads with that, where it can't be missed.
        if (report.Status == ChecksumStatus.Good)
        {
            _status = $"Saved {name}. {report.Text}";
        }
        else
        {
            _status = $"Saved {name}, but its checksums were NOT fixed. {report.Text}";
        }
        // Said again on saving: it may be the wrong ROM for this definition, and this is the
        // file that would be flashed.
        _status += _opened?.SizeWarning;
        _logger.LogInformation("Saved {Path}. {Checksums}", path, report.Text);
    }

    /// <summary>
    /// Writes the open ROM's definition, with the bases it builds on folded in, as a new
    /// RomTrace JSON file named after the ROM's ID, in the ECU definitions folder. A file that's
    /// there already is never replaced: it may be one the user made or changed by hand.
    /// </summary>
    private void SaveDefinitionAsJson()
    {
        OpenedRom opened = _opened ?? throw new InvalidOperationException("Open a ROM first.");
        Func<DefinitionRom, string> write = _writeDefinitionAsJson
            ?? throw new InvalidOperationException("This RomTrace can't save definitions as JSON.");

        // Saved again, it would only be a second copy of a file that's there already.
        if (opened.DefinitionFormat == JsonFormatName)
        {
            throw new InvalidOperationException("This ROM's definition is already RomTrace JSON.");
        }

        string xmlId = opened.XmlId.Trim();
        if (!IsSafeFileName(xmlId))
        {
            throw new InvalidOperationException(
                $"The ROM's ID \"{xmlId}\" can't be used as a file name, so its definition wasn't saved. Only an ID of letters, digits, - and _ can.");
        }

        // The folder is asked for now, not when the ROM was opened, as it may have been changed
        // in the settings since.
        string folder = _definitionFolder();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            SayTheDefinitionsFolderIsntThere(folder);
            return;
        }

        FoldedDefinition folded = TableResolver.Fold(opened.Chain);
        string fileName = xmlId + ".json";
        string path = Path.Combine(folder, fileName);
        if (!SafeFile.WriteNewText(path, write(folded.Rom)))
        {
            _status = $"There's already a {fileName} in the ECU definitions folder, so nothing was saved. Move or rename it first to save this one.";
            return;
        }

        // Only file names go in the log: a full path holds the user's name.
        _logger.LogInformation("Saved the definition of {XmlId} from {Definition} ({Format}) as {File}",
            xmlId, Path.GetFileName(opened.DefinitionFile), opened.DefinitionFormat, fileName);
        foreach (string problem in folded.LeftOut)
        {
            _logger.LogInformation("Left out of {File}: {Problem}", fileName, problem);
        }

        _status = $"Saved the definition as {path}. RomTrace uses it for this ROM from the next time it's opened. To go back to the original definition, delete {fileName}.";
        if (folded.LeftOut.Count == 1)
        {
            _status += " 1 table couldn't be used, so it was left out (RomTrace's own log says which, and why).";
        }
        else if (folded.LeftOut.Count > 1)
        {
            _status += $" {folded.LeftOut.Count} tables couldn't be used, so they were left out (RomTrace's own log says which, and why).";
        }
    }

    /// <summary>
    /// Shows the user that the ECU definitions folder isn't there, naming it so they can see
    /// which one is meant.
    /// </summary>
    /// <remarks>
    /// Not thrown as an error, as an error's text goes into the log too, and the log never holds
    /// a full path: it has the user's name in it.
    /// </remarks>
    private void SayTheDefinitionsFolderIsntThere(string folder)
    {
        string title = ErrorTitle("rom.saveDefinitionAsJson");
        _logger.LogWarning("{Title}: the ECU definitions folder isn't there.", title);
        _status = title + ".";
        Post(new RomErrorMessage(title, $"The ECU definitions folder \"{folder}\" isn't there. Pick it in Settings."));
    }

    // The name the JSON format's reader gives itself, so a ROM opened from one is known.
    private const string JsonFormatName = "RomTrace JSON";

    // Longer IDs than this are refused: no real ROM has one, and a very long file name fails
    // on some systems in a way that's hard to explain.
    private const int LongestId = 100;

    // Names Windows keeps for devices, even with ".json" after them. Writing to one would write
    // nowhere, but look as if it had worked. Only these need listing: the character check
    // already refuses the others, which use characters other than plain letters and digits.
    private static readonly string[] DeviceNames =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    /// <summary>
    /// Whether a ROM's ID can be a file name as it is, on every system: only letters, digits, -
    /// and _, so it can't name another folder or a file the system treats specially, and not
    /// too long.
    /// </summary>
    private static bool IsSafeFileName(string id)
    {
        if (id.Length == 0 || id.Length > LongestId)
        {
            return false;
        }
        foreach (char c in id)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')
            {
                return false;
            }
        }
        foreach (string device in DeviceNames)
        {
            if (string.Equals(id, device, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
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

    /// <summary>
    /// The cells a command picked. Throws if it picked none, as there's nothing to do then.
    /// </summary>
    /// <param name="whatToDo">what would be done to them, for the message: "change" or "copy"</param>
    private static List<int> PickedIndexes(RomCommand command, string whatToDo)
    {
        List<int> indexes = Required(command.Indexes, "indexes");
        if (indexes.Count == 0)
        {
            throw new ArgumentException($"Pick the cells to {whatToDo} first.");
        }
        return indexes;
    }

    private static double ParseNumber(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            ? number
            : throw new FormatException($"\"{text}\" isn't a number.");

    private static string ErrorTitle(string type) => type switch
    {
        "rom.open" => "Couldn't open the ROM",
        "rom.openTable" => "Couldn't show the table",
        "rom.closeTable" => "Couldn't close the table",
        "rom.saveAs" => "Couldn't save the ROM",
        "rom.saveDefinitionAsJson" => "Couldn't save the definition as JSON",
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
                _opened.DefinitionFile, _checksums, _rom.HasUnsavedChanges, EcuKinds.Name(_rom.EcuKind), _opened.DefinitionFormat,
                LimitsIgnored());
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
            OpenTables: _openTables.Names,
            OpenTable: _openTables.Front,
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
                RecipeKind: Recipes.KindName(combined.Recipe.Kind), CompareProblem: compareProblem));
        }
        foreach (UnavailableCombinedTable unavailable in _unavailable)
        {
            tables.Add(new RomTableInfo(unavailable.Recipe.Name, "Combined", TableMessages.KindName(unavailable.Base.Kind), Modified: false,
                Combined: true, Unavailable: unavailable.Reason, Recipe: CombinedTableText.Recipe(unavailable.Recipe),
                RecipeKind: Recipes.KindName(unavailable.Recipe.Kind)));
        }
    }

    /// <summary>
    /// Sends the state, and the table in front, if there is one. Never throws: it runs after
    /// every command, and the page must always hear back.
    /// </summary>
    private void SendState()
    {
        // The table is built first: one that can't be shown is closed, and the state sent then
        // says which are still open.
        RomTableMessage? tableMessage = null;
        var tablesToFollow = new List<FollowedTable>();
        if (_rom is not null && _openTables.Front is not null)
        {
            IReadOnlyList<LoggableValue>? known = _knownLoggedValues.Read();
            tablesToFollow = ReadTablesToFollow(_rom, known);
            tableMessage = BuildFrontTable(_rom, known);
            // Without any that BuildFrontTable closed.
            tablesToFollow.RemoveAll(table => !_openTables.Contains(table.Name));
        }
        try
        {
            _trace.Follow(tablesToFollow, _openTables.Front);
        }
        catch (Exception ex)
        {
            SendError("Couldn't follow the car across the tables", ex.Message, ex);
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
            // After the table: the page ignores a heat map for a table it isn't showing.
            RomTraceMessage? heatMap = _trace.NewHeatMap();
            if (heatMap is not null)
            {
                Post(heatMap);
            }
        }
    }

    /// <summary>
    /// Builds the message for the table in front. One that can't be shown is closed, saying why,
    /// and the next in front is tried. Null when none is left open.
    /// </summary>
    private RomTableMessage? BuildFrontTable(RomImage rom, IReadOnlyList<LoggableValue>? known)
    {
        while (_openTables.Front is not null)
        {
            string name = _openTables.Front;
            try
            {
                return BuildTable(rom, name, known);
            }
            catch (Exception ex)
            {
                CloseOneThatFailed(name, ex);
            }
        }
        return null;
    }

    private RomTableMessage BuildTable(RomImage rom, string name, IReadOnlyList<LoggableValue>? known)
    {
        TableDefinition table = TableWithAxesOf(rom, name);
        FollowNotes notes = AxisFollowing.Notes(table, known);
        CombinedTable? combined = FindCombined(name);
        if (combined is not null)
        {
            return TableMessages.ForCombinedTable(rom, combined, _romNumber, _typedValues, _combinedNumber, _compare, notes);
        }
        return TableMessages.ForTable(rom, table, _romNumber, _compare, notes);
    }

    /// <summary>
    /// Reads every open table's axes, in front or behind, to follow the car across them: a command
    /// may have changed any of them. One that can't be read is closed, saying why.
    /// </summary>
    private List<FollowedTable> ReadTablesToFollow(RomImage rom, IReadOnlyList<LoggableValue>? known)
    {
        var tables = new List<FollowedTable>();
        foreach (string name in _openTables.Names)
        {
            try
            {
                TableDefinition table = TableWithAxesOf(rom, name);
                // A switch has no cells for the car to be in.
                if (table.Kind != TableKind.Switch)
                {
                    tables.Add(FollowedTable.Read(_romNumber, name, rom, table, AxisFollowing.Notes(table, known)));
                }
            }
            catch (Exception ex)
            {
                CloseOneThatFailed(name, ex);
            }
        }
        return tables;
    }

    /// <summary>
    /// The table whose axes an open table has: its own, or a combined table's base table, whose
    /// axes it's shown with.
    /// </summary>
    private TableDefinition TableWithAxesOf(RomImage rom, string name)
    {
        return FindCombined(name)?.Base ?? rom.FindTable(name)
            ?? throw new ArgumentException($"This ROM has no table called \"{name}\".");
    }

    private void CloseOneThatFailed(string name, Exception exception)
    {
        _openTables.Close(name);
        _status = $"{name} was closed, as it couldn't be shown.";
        SendError("Couldn't show the table", $"{name}: {exception.Message}", exception);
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
    private sealed record OpenedRom(string XmlId, string Car, string DefinitionFile, string DefinitionFormat,
        IReadOnlyList<DefinitionRom> Chain, string SizeWarning);

    /// <summary>
    /// A ROM file just read, with what its definition says about it.
    /// </summary>
    // Path: the file's full path. FileSize: how many bytes the file has.
    private sealed record LoadedRom(string Path, int FileSize, RomImage Rom, FoundDefinition Found, ResolvedTables Resolved);

    /// <summary>
    /// The recipes as read, and what a ROM makes of them: the combined tables it can show, the
    /// ones whose base it has but can't work out, and the ones whose base it hasn't got.
    /// Problem is a sentence for the status if the user's recipes couldn't be read, or "".
    /// </summary>
    private sealed record WorkedOutRecipes(List<Recipe> Recipes, List<CombinedTable> Combined,
        List<UnavailableCombinedTable> Unavailable, List<OtherRecipeInfo> Others, string Problem);

    /// <summary>
    /// The values a command changes, and the table they're in: for a combined table, its base
    /// table. ShownAs is null, except for a combined table.
    /// </summary>
    private sealed record EditTarget(string TableName, StoredValues Values, List<int> Indexes, IReadOnlyList<FactorAndAdded>? ShownAs);
}
