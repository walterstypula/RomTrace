using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// Something the user asked for about a table's copy in the car.
/// </summary>
/// <remarks>
/// The commands, for one table unless it says otherwise, with the numbers of the ROM and patch the user was looking at:
/// <list type="bullet">
/// <item>live.readAgain: forget what was read of the table from the car, and read it again.</item>
/// <item>live.startFrom (From): make the table the same in both. From "car" copies the car's
/// values into the open ROM. From "table" sends this ROM's values to the car, but for those past the
/// table's limits: Cells is how many the user was told would change in the car. If it's more by now,
/// nothing is sent.</item>
/// <item>live.allowWriting (On): whether changes go to the car from now on. It's about every table the
/// patch covers, so it needs no Table, and turning it off needs no numbers.</item>
/// </list>
/// </remarks>
public sealed record LiveCommand(
    string Type,
    int? RomNumber = null,
    uint? PatchNumber = null,
    string? Table = null,
    string? From = null,
    bool? On = null,
    int? Cells = null);

/// <summary>
/// How the open ROM's patched tables compare with the car's copies, for the page.
/// </summary>
/// <param name="RomNumber">the ROM this is about; 0 before the first is opened</param>
/// <param name="RomId">the ROM ID in the patch, to ask the user whether to write to it, or null when it has no patch that can be used</param>
/// <param name="PatchNumber">the number of the ROM's patch, or null when it has none that can be used</param>
/// <param name="Patch">"none", "ok" or "damaged" (which is any patch that can't be used)</param>
/// <param name="Problem">why nothing is read from the car, in sentences, or "" when nothing is wrong</param>
/// <param name="Writing">whether changes go to the car: "on", "turningOn" while waiting for the car, "ask" when the user can turn it on, or "off" when it can't be turned on now</param>
/// <param name="WritingText">why writing was turned off or couldn't be turned on, or that it's being turned on; "" when there's nothing to say</param>
/// <param name="Tables">the tables the patch covers; any other table is only in the ROM</param>
public sealed record LiveStateMessage(
    int RomNumber,
    string? RomId,
    uint? PatchNumber,
    string Patch,
    string Problem,
    string Writing,
    string WritingText,
    IReadOnlyList<LiveTableInfo> Tables) : RomMessage("liveState");

/// <summary>
/// How one table compares with the car's copy.
/// </summary>
/// <param name="State">one of <see cref="LiveTableStates"/></param>
/// <param name="Text">the state in plain words, to show as it is</param>
/// <param name="CellsDiffering">how many cells differ; 0 unless the state is "differs"</param>
/// <param name="CellsPastLimits">how many of the differing cells can't be sent to the car, as their values in the ROM are past the table's limits; 0 unless the state is "differs". Starting from the table changes CellsDiffering less these</param>
/// <param name="WaitingCells">how many changed cells haven't reached the car yet. Those not sent as they're past the limits count too, and so do those the car refused, until they're put back in the ROM</param>
/// <param name="CanStartFromTable">true when there are values of the ROM that can be sent to the car with live.startFrom</param>
public sealed record LiveTableInfo(string Name, string State, string Text, int CellsDiffering, int CellsPastLimits, int WaitingCells, bool CanStartFromTable);

/// <summary>
/// What a table's state can be, as the page is sent it.
/// </summary>
public static class LiveTableStates
{
    /// <summary>The car gave a good answer for all of it, the same as the ROM.</summary>
    public const string InStep = "inStep";

    /// <summary>The car gave the same answer twice, and it isn't what the ROM has. Also while the car won't take what was changed.</summary>
    public const string Differs = "differs";

    /// <summary>There's no good answer for all of it yet, or it has changes that haven't reached the car.</summary>
    public const string NotChecked = "notChecked";
}
