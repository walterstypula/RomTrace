using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// Something the user did on the ROM tab, for the ROM editor to do. <see cref="Type"/> says
/// what; the other fields are filled in only for the commands that use them.
/// </summary>
/// <remarks>
/// The commands:
/// <list type="bullet">
/// <item>rom.open (File): open a ROM file. Unsaved changes to the ROM that
/// was open are lost, so the page asks the user first.</item>
/// <item>rom.openTable (Table): open a table in a tab of its own, in front. One that's open already
/// is only brought to the front.</item>
/// <item>rom.closeTable (Table): close a table's tab. If it was in front, the one in front before it
/// is again. It does nothing if the table isn't open.</item>
/// <item>rom.set (Table, Part, Indexes, Value): set the cells to a value.</item>
/// <item>rom.add (Table, Part, Indexes, Amount): add to the cells.</item>
/// <item>rom.multiply (Table, Part, Indexes, Amount): multiply the cells by a factor (1.1 is 10% more, 0.9 is 10% less).</item>
/// <item>rom.step (Table, Part, Indexes, Amount, Coarse): move the cells up or down Amount steps.</item>
/// <item>rom.paste (Table, Part, Indexes, Rows): paste rows of text with their top left at the first index.</item>
/// <item>rom.setSwitch (Table, State): put a switch in one of its states.</item>
/// <item>rom.undo, rom.redo: undo or redo the last change.</item>
/// <item>rom.saveAs (File): save the ROM as a new file, with its checksums fixed. It never overwrites a file.</item>
/// <item>rom.saveDefinitionAsJson: save the open ROM's definition, with its bases folded in, as
/// "&lt;ROM ID&gt;.json" in the definitions folder. It never overwrites a file.</item>
/// <item>rom.resetHeatMap: start counting every open table's heat map again, and forget the knocks heard live.</item>
/// <item>rom.openCompare (File): open a second ROM to compare with, and copy from. It's never changed.</item>
/// <item>rom.closeCompare: stop comparing.</item>
/// <item>rom.copyFromCompare (Table, Part, Indexes, Interpolate): copy these values from the
/// same table in the ROM being compared with.</item>
/// <item>rom.copyTableFromCompare (Table, Interpolate): copy the whole table from it, axes and all.</item>
/// <item>rom.setTypedValue (Key, Amount): a value typed in above a combined table's grid, by the
/// key in <see cref="RomTableMessage.TypedValues"/>, on the open ROM's own scale. The IAM goes
/// from 0 to 16 on a 16-bit ECU, and from 0 to 1 otherwise; any other value takes any number. It's
/// kept for every ROM opened after, until RomTrace stops.</item>
/// <item>rom.checkCombined (Recipe, OldName, CheckId): check a recipe being made in the builder
/// against the open ROM, and answer with a <see cref="RomCombinedCheckMessage"/> carrying the same
/// CheckId. It changes nothing. OldName is the name of the combined table being changed, or null
/// for a new one.</item>
/// <item>rom.saveCombined (Recipe, OldName, RequestId): check the recipe again, save it, and show it. With no
/// OldName it's a new one. The user's own one under a new name is renamed. A built-in one under its
/// own name is saved as the user's copy, used instead of it; under a new name, as a new one of the
/// user's own, and the built-in one stays as it is.</item>
/// <item>rom.removeCombined (Table, RequestId): remove the user's own combined table, or their copy of a
/// built-in one (which brings the built-in one back). A built-in one can't be removed. The ROM
/// isn't changed.</item>
/// <item>Both are answered with a <see cref="RomCombinedDoneMessage"/> carrying the same RequestId,
/// whether they worked or not, before the state.</item>
/// <item>rom.pickFolder (PickId, Folder): show the computer's own window for picking a folder, starting at
/// Folder, and answer with a <see cref="FolderPickedMessage"/> carrying the same PickId. It's here because this is what shows
/// those windows, one at a time and without holding up the rest of RomTrace.</item>
/// </list>
/// A combined table (see <see cref="RomTableMessage.Combined"/>) can be shown and its cells changed
/// like any other; the change goes to its base table. Each change to its cells sends the
/// table's CombinedNumber (<see cref="RomTableMessage.CombinedNumber"/>), and is refused if a
/// recipe or typed value has changed since, as the totals it was typed against are then different.
/// Interpolate copies cells onto the open table's own axes, rather than each value to the same
/// place, so they still line up when the axes differ. The axes themselves are left as they are.
/// File is a full path. With no File, RomTrace shows the computer's own Open or Save As window
/// (only where <see cref="RomStateMessage.CanPickFiles"/> says it can).
/// RomNumber is the <see cref="RomStateMessage.RomNumber"/> of the ROM a change is meant for.
/// If another ROM has been opened since, the change is refused rather than made to that one.
/// The page sends it with every change, undo, redo and save, and when opening or closing a table.
/// CompareNumber does the same for the ROM being compared with (<see cref="CompareRomInfo.Number"/>),
/// sent with every copy from it.
/// Part is "cells", "x" (the axis across the top) or "y" (the axis down the side). Indexes
/// count along the part row by row: cell (x, y) of a table is y * width + x.
/// </remarks>
public sealed record RomCommand(
    string Type,
    string? File = null,
    string? Table = null,
    string? Part = null,
    List<int>? Indexes = null,
    string? Value = null,
    double? Amount = null,
    bool Coarse = false,
    List<List<string>>? Rows = null,
    string? State = null,
    int? RomNumber = null,
    bool Interpolate = false,
    int? CompareNumber = null,
    string? Folder = null,
    string? PickId = null,
    string? Key = null,
    int? CombinedNumber = null,
    RecipeInfo? Recipe = null,
    string? OldName = null,
    string? CheckId = null,
    string? RequestId = null);

/// <summary>
/// Something the ROM editor tells the UI. <see cref="Type"/> says which kind it is.
/// </summary>
public abstract record RomMessage(string Type);

/// <summary>
/// Everything the ROM tab shows, apart from the table in front. Sent whenever any of it changes.
/// </summary>
public sealed record RomStateMessage(
    bool CanPickFiles,                      // RomTrace shows the computer's Open, Save As and folder windows itself
    int RomNumber,                          // goes up by one each time a ROM is opened (0 before the first)
    OpenRomInfo? Rom,                      // null until a ROM is opened
    CompareRomInfo? Compare,                // the ROM being compared with, or null
    IReadOnlyList<RomTableInfo> Tables,     // the open ROM's tables
    IReadOnlyList<string> OpenTables,       // the names of the open tables, in the order of their tabs
    string? OpenTable,                      // the one of them in front, which is shown, or null when none is open
    bool CanUndo,
    bool CanRedo,
    bool Busy,                              // opening a ROM, or waiting in one of those windows; wait before sending more
    string Status,                          // a line of text about what's going on
    // The recipes whose base table the open ROM hasn't got, each with why, for the builder's
    // list. They aren't in Tables. Empty with no ROM open.
    IReadOnlyList<OtherRecipeInfo> OtherRecipes,
    int ChangesByOthers)                    // goes up by one with each edit or save that isn't a user's command, and never down, also when another ROM is opened
    : RomMessage("romState");

/// <summary>
/// The open ROM.
/// </summary>
/// <param name="Car">e.g. "2005 USDM Subaru Forester XT MT"</param>
/// <param name="DefinitionFile">the definition file used, e.g. "metric\ecu_defs.json"</param>
/// <param name="Checksums">what its checksums were like when it was opened or last saved</param>
/// <param name="Unsaved">it has changes that aren't saved yet</param>
/// <param name="SuggestedSavePath">the full path Save As suggests: "&lt;name&gt;-changed.bin", next to it</param>
/// <param name="EcuKind">"16-bit" or "32-bit", from its definition, or null when the definition doesn't say</param>
/// <param name="DefinitionFormat">the definition file's format: "RomTrace JSON", "RomRaider" or "EcuFlash"</param>
/// <param name="LimitsIgnored">the user has chosen to let edits go past the definition's min and max</param>
public sealed record OpenRomInfo(string File, string Path, string SuggestedSavePath, string XmlId, string Car, string DefinitionFile, string Checksums, bool Unsaved,
    string? EcuKind = null, string? DefinitionFormat = null, bool LimitsIgnored = false);

/// <summary>
/// The ROM opened to compare with.
/// </summary>
/// <param name="Number">goes up by one each time a ROM is opened to compare with</param>
/// <param name="EcuKind">"16-bit" or "32-bit", from its definition, or null when the definition doesn't say</param>
public sealed record CompareRomInfo(string File, string Path, string XmlId, string Car, int Number, string? EcuKind = null);

/// <summary>
/// One table in the list. Kind is "3D", "2D" or "Switch". Combined tables are in the category
/// "Combined", and listed after the ROM's own tables: first the ones that can be shown, then the
/// ones this ROM has the base table of but can't work out (<see cref="Unavailable"/>).
/// </summary>
/// <param name="Compare">
/// how it compares with the same table in the ROM being compared with: "same", "differs", or
/// "missing" (that ROM hasn't got it, or for a combined table, can't work it out). Null when
/// nothing is being compared, for the checksums, and for a combined table this ROM can't work out.
/// </param>
/// <param name="Combined">a combined table, not one stored in the ROM. One can have the same name as a ROM's own table when it's unavailable.</param>
/// <param name="Unavailable">for a combined table this ROM can't work out, why, in one sentence; null for one it can, and for every other table</param>
/// <param name="Recipe">for a combined table, its recipe as written</param>
/// <param name="RecipeKind">for a combined table, "builtIn", "changedBuiltIn" (the user's copy of a built-in one) or "own"</param>
/// <param name="CompareProblem">
/// for a combined table the ROM being compared with can't work out, why, like "other.bin can't
/// work this out. It hasn't got Fuel Base."; null for every other table
/// </param>
public sealed record RomTableInfo(string Name, string Category, string Kind, bool Modified, string? Compare = null,
    bool Combined = false, string? Unavailable = null, RecipeInfo? Recipe = null, string? RecipeKind = null,
    string? CompareProblem = null);

/// <summary>
/// A combined table's recipe, in the shape it's saved in.
/// </summary>
/// <param name="Base">table names to try, in order: the first one the ROM has is used</param>
/// <param name="Parts">the tables put together with the base, in the order they're applied</param>
public sealed record RecipeInfo(string Name, IReadOnlyList<string> Base, IReadOnlyList<RecipePartInfo> Parts);

/// <summary>
/// One part of a recipe.
/// </summary>
/// <param name="Tables">table names to try, in order</param>
/// <param name="Way">"add", "addTimes", "percent" or "multiply"</param>
/// <param name="Times">for addTimes, the name of the value typed in, like "IAM"; null for the other ways</param>
public sealed record RecipePartInfo(IReadOnlyList<string> Tables, string Way, string? Times);

/// <summary>
/// A recipe whose base table the open ROM hasn't got, so it isn't in the table list.
/// </summary>
/// <param name="RecipeKind">"builtIn", "changedBuiltIn" (the user's copy of a built-in one) or "own"</param>
/// <param name="Reason">why it can't be worked out here, like "This ROM hasn't got Fuel Base."</param>
public sealed record OtherRecipeInfo(string Name, RecipeInfo Recipe, string RecipeKind, string Reason);

/// <summary>
/// The answer to rom.checkCombined: what the recipe being made in the builder would be on the open
/// ROM. Every open page hears this, so CheckId says which request it answers.
/// </summary>
/// <param name="Problems">what's wrong with it, each in one sentence; empty when it can be saved</param>
/// <param name="Parts">for each part, in order, the table used and what it follows; empty when the tables can't be lined up</param>
/// <param name="TypedValues">the boxes it would have above its grid; empty when the tables can't be lined up</param>
/// <param name="Preview">the table as it would be shown, or null when there are problems</param>
public sealed record RomCombinedCheckMessage(string? CheckId, IReadOnlyList<string> Problems, IReadOnlyList<CheckedPartInfo> Parts,
    IReadOnlyList<TypedValueInfo> TypedValues, RomTableMessage? Preview)
    : RomMessage("romCombinedCheck");

/// <summary>
/// The answer to rom.saveCombined and rom.removeCombined: whether it worked. Every open page hears
/// this, so RequestId says which request it answers. A refusal is also shown as an error, as before.
/// </summary>
/// <param name="RequestId">as the page sent it; null if it sent none</param>
/// <param name="Problem">null when it worked; otherwise why not, in the words the user sees</param>
public sealed record RomCombinedDoneMessage(string? RequestId, string? Problem) : RomMessage("romCombinedDone");

/// <summary>
/// One part of a recipe being checked, as it lines up on the open ROM.
/// </summary>
/// <param name="Table">the ROM's table used for it: the first of its names the ROM has</param>
/// <param name="Units">its values' units</param>
/// <param name="Follows">what it's read at, in plain words, like "Engine Speed and Engine Load, like the base" or "Coolant Temp, typed in"</param>
public sealed record CheckedPartInfo(string Table, string Units, string Follows);

/// <summary>
/// A value typed in above a combined table's grid, that it's worked out at.
/// </summary>
/// <param name="Key">what to send back in rom.setTypedValue</param>
/// <param name="Name">the value's name, like "IAM", or the axis's, like "Coolant Temp"</param>
/// <param name="Units">the axis's units, or "" for a value</param>
/// <param name="Label">what to label the box with: the name, but for the IAM on an ECU whose kind isn't known, "IAM, as a share of the advance: 1 is all of it"</param>
/// <param name="Value">what it's at now, on the open ROM's own scale</param>
/// <param name="Min">the lowest it can be, or null when it can be any number</param>
/// <param name="Max">the highest it can be, or null when it can be any number</param>
public sealed record TypedValueInfo(string Key, string Name, string Units, string Label, double Value, double? Min, double? Max);

/// <summary>
/// The table being shown, with its values as text to show. Sent when it's opened, and after
/// every change.
/// </summary>
/// <remarks>
/// <see cref="Cells"/> go row by row, <see cref="SizeX"/> to a row. A switch has no cells; it
/// has <see cref="States"/>, and the one it's in is <see cref="State"/> (null if its bytes
/// match none of them).
/// </remarks>
public sealed record RomTableMessage(
    int RomNumber,                          // the ROM this table is in, as in RomStateMessage
    string Name,
    string Kind,
    string Category,
    string Description,
    string Units,
    bool Editable,
    int SizeX,
    int SizeY,
    RomAxisInfo? X,
    RomAxisInfo? Y,
    IReadOnlyList<string> Cells,
    IReadOnlyList<double?> CellValues,      // the cells as numbers, at full precision, for the graphs (null for one that isn't a number)
    IReadOnlyList<string> CellColours,      // a colour for each cell, like "#60a5fa", from the lowest value (blue) to the highest (red)
    IReadOnlyList<ChangedValue> Changed,    // values that differ from the file, and what they were
    // Values that something other than the user changed last, with its name. They stay here after
    // saving, so a value can be in Changed, in this, or in both. For a combined table, its base
    // table's.
    IReadOnlyList<NamedChange> ChangedBy,
    IReadOnlyList<string> States,
    string? State,
    double FineIncrement,
    double CoarseIncrement,
    CompareTableInfo? Compare,              // the same table in the ROM being compared with; null if there's none, or it can't work out this combined table
    // What to say about following the car along each axis, as far as is known before any values
    // are read, or null for nothing. They aren't in X and Y, as an axis the definition doesn't
    // give is null there, and that has a note too.
    FollowNote? XFollowNote = null,
    FollowNote? YFollowNote = null,
    bool Combined = false,                  // worked out from other tables (a base, with other tables put together with it), not stored in the ROM
    // The rest are only for a combined table, and null for any other.
    // The boxes above its grid, in order; empty when it needs none. While comparing, the boxes
    // only the other ROM's combined table needs come last.
    IReadOnlyList<TypedValueInfo>? TypedValues = null,
    string? ShownAt = null,                 // which typed values it's shown at, like "Shown at IAM 16 and Coolant 90 C.", then any part that typing one makes no difference to; null with no typed values
    IReadOnlyList<string>? Breakdown = null, // for each cell, how its total is made, lines joined by "\n", like "Base 12.1\n+ Advance 4.2 × IAM 16\n= 16.3"
    RecipeInfo? Recipe = null,              // its recipe as written
    string? RecipeKind = null,              // "builtIn", "changedBuiltIn" or "own"
    int? CombinedNumber = null,             // goes up whenever a recipe or a typed value changes; sent back with each change to its cells
    string? CompareProblem = null)          // when the ROM being compared with can't work it out, why, like "other.bin can't work this out. It hasn't got Fuel Base."
    : RomMessage("romTable");

/// <summary>
/// The same table in the ROM being compared with, to show beside the open one or below it.
/// For a combined table, that ROM's own combined table of the same name: its totals on its
/// base table's axes, worked out at the same typed values, and shown as the open table shows
/// its own.
/// </summary>
/// <param name="XLabels">its axis labels across the top, or null if it has no axis there</param>
/// <param name="CellValues">its values as numbers, for the graphs: null for one that isn't a number</param>
/// <param name="CellColours">a colour for each value, as for the open table</param>
/// <param name="XColours">a colour for each label across the top (none for fixed labels), or null with no axis there</param>
/// <param name="YColours">the same for the labels down the side</param>
/// <param name="State">for a switch, the state it's in there</param>
/// <param name="SameShape">it has as many columns and rows as the open table, so values can be copied one for one</param>
/// <param name="SameAxes">its axes read the same as the open table's</param>
/// <param name="Different">the open table's values that differ from it (only when it's the same shape)</param>
/// <param name="CombinedFrom">
/// for a combined table worked out there from other tables than here (a recipe can list several
/// names for each), the tables it used, like "Base Timing B and Advance B"; null otherwise
/// </param>
public sealed record CompareTableInfo(
    string File,
    int SizeX,
    int SizeY,
    IReadOnlyList<string>? XLabels,
    IReadOnlyList<string>? YLabels,
    IReadOnlyList<string> Cells,
    IReadOnlyList<double?> CellValues,
    IReadOnlyList<string> CellColours,
    IReadOnlyList<string>? XColours,
    IReadOnlyList<string>? YColours,
    string? State,
    bool SameShape,
    bool SameAxes,
    IReadOnlyList<DifferentValue> Different,
    string? CombinedFrom = null);

/// <summary>
/// A value in the open table that differs from the ROM being compared with, and what that ROM
/// has there, shown as the open table shows it. Part is "cells", "x" or "y".
/// </summary>
public sealed record DifferentValue(string Part, int Index, string Theirs);

/// <summary>
/// An axis: its labels as text, one per row or column.
/// </summary>
/// <param name="Colours">a colour for each label, as for the cells; none for an axis with fixed labels</param>
/// <param name="LogParam">the logger parameter the axis follows, e.g. "P8" for engine speed, or null</param>
/// <param name="Editable">false for an axis with fixed labels, or one whose definition can't turn values back into stored numbers</param>
public sealed record RomAxisInfo(string Name, string Units, IReadOnlyList<string> Labels, IReadOnlyList<string> Colours, bool Editable, string? LogParam);

/// <summary>
/// Something to tell the user about following the car along an axis.
/// </summary>
/// <param name="Text">one sentence, e.g. "Engine Load (g/rev) isn't being read."</param>
/// <param name="CanFollow">false when it says why the car can't be followed; true when it can be, and this is only something to know</param>
public sealed record FollowNote(string Text, bool CanFollow);

/// <summary>
/// Where the latest row of live values puts the car in the table being shown. Sent for every row.
/// Also sent with no Position and no Values after another table's <see cref="RomTableMessage"/>, to
/// a page that has just connected, and when a replay opens or closes, so the page has the heat
/// map before the next row.
/// </summary>
/// <param name="Table">the table's name; with RomNumber, it says which table this is for</param>
/// <param name="Position">null when the row doesn't say (an axis's value isn't being read)</param>
/// <param name="Hits">how many rows have fallen in each cell since the table's tab was opened (or the heat map was reset), row by row like the cells</param>
/// <param name="Values">the row's values: what the axes follow first, then the table's own value, then the rest</param>
/// <param name="XFollowNote">
/// why the row can't place the car across the table, or something to know when it can; null for
/// nothing to say. In a message sent without a row, it's what was said about the axis when the
/// table was shown.
/// </param>
/// <param name="YFollowNote">the same for the axis down the side</param>
public sealed record RomTraceMessage(int RomNumber, string Table, TracePoint? Position, IReadOnlyList<int> Hits, IReadOnlyList<LiveValue> Values,
    FollowNote? XFollowNote = null, FollowNote? YFollowNote = null)
    : RomMessage("romTrace");

/// <summary>
/// Where the ECU heard knock in the table being shown: live since RomTrace started (or the last
/// reset), or in the logs being replayed. Sent when a table is shown, and again whenever that
/// changes.
/// </summary>
/// <param name="Table">the table's name; with RomNumber, it says which table this is for</param>
/// <param name="Version">
/// goes up by one with each of these messages. Two can be sent at once from different threads,
/// so they can arrive the wrong way round; the page keeps the one with the higher version.
/// </param>
/// <param name="Marks">one for each cell where knock was heard</param>
public sealed record RomKnocksMessage(int RomNumber, string Table, long Version, IReadOnlyList<KnockMark> Marks)
    : RomMessage("romKnocks");

/// <summary>
/// A cell where the ECU heard knock.
/// </summary>
/// <param name="Count">how many times</param>
/// <param name="Latest">the latest few of them, newest first</param>
public sealed record KnockMark(int Column, int Row, int Count, IReadOnlyList<KnockDetail> Latest);

/// <summary>
/// One knock, to show when the mouse is over its cell.
/// </summary>
/// <param name="When">when it happened, e.g. "14:32:05", or "drive.csv at 1:42"</param>
/// <param name="Values">the values to show with it: the table's own first, then the knock values and the others picked in the settings</param>
public sealed record KnockDetail(string When, IReadOnlyList<LiveValue> Values);

/// <summary>
/// A cell or axis value that differs from the file, and what it was. Part is "cells", "x" or "y".
/// </summary>
public sealed record ChangedValue(string Part, int Index, string Original);

/// <summary>
/// A cell or axis value last changed by something other than the user. Part is "cells", "x" or
/// "y", and Name is who changed it.
/// </summary>
public sealed record NamedChange(string Part, int Index, string Name);

/// <summary>
/// Something went wrong that the user should see straight away.
/// </summary>
public sealed record RomErrorMessage(string Title, string Text) : RomMessage("error");

/// <summary>
/// The answer to rom.pickFolder: the folder picked, or null if the user cancelled the window or it
/// could not be shown. Every open page hears this, so PickId says which request it answers.
/// </summary>
public sealed record FolderPickedMessage(string? PickId, string? Folder) : RomMessage("folderPicked");
