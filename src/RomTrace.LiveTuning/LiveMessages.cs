using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// Something the user asked for about a table's copy in the car.
/// </summary>
/// <remarks>
/// The commands, each for one table, with the numbers of the ROM and patch the user was looking at:
/// <list type="bullet">
/// <item>live.readAgain: forget what was read of the table from the car, and read it again.</item>
/// <item>live.startFrom (From): make the table the same in both. From "car" copies the car's
/// values into the open ROM.</item>
/// </list>
/// </remarks>
public sealed record LiveCommand(
    string Type,
    int? RomNumber = null,
    uint? PatchNumber = null,
    string? Table = null,
    string? From = null);

/// <summary>
/// How the open ROM's patched tables compare with the car's copies, for the page.
/// </summary>
/// <param name="RomNumber">the ROM this is about; 0 before the first is opened</param>
/// <param name="PatchNumber">the number of the ROM's patch, or null when it has none that can be used</param>
/// <param name="Patch">"none", "ok" or "damaged" (which is any patch that can't be used)</param>
/// <param name="Problem">why nothing is read from the car, in sentences, or "" when nothing is wrong</param>
/// <param name="Writing">whether changes go to the car: always "off", as nothing is written to it yet</param>
/// <param name="Tables">the tables the patch covers; any other table is only in the ROM</param>
public sealed record LiveStateMessage(
    int RomNumber,
    uint? PatchNumber,
    string Patch,
    string Problem,
    string Writing,
    IReadOnlyList<LiveTableInfo> Tables) : RomMessage("liveState");

/// <summary>
/// How one table compares with the car's copy.
/// </summary>
/// <param name="State">one of <see cref="LiveTableStates"/></param>
/// <param name="Text">the state in plain words, to show as it is</param>
/// <param name="CellsDiffering">how many cells differ; 0 unless the state is "differs"</param>
/// <param name="WaitingCells">how many changed cells are waiting to go to the car: always 0, as nothing is written to it yet</param>
public sealed record LiveTableInfo(string Name, string State, string Text, int CellsDiffering, int WaitingCells);

/// <summary>
/// What a table's state can be, as the page is sent it.
/// </summary>
public static class LiveTableStates
{
    /// <summary>The car gave a good answer for all of it, the same as the ROM.</summary>
    public const string InStep = "inStep";

    /// <summary>The car gave the same answer twice, and it isn't what the ROM has.</summary>
    public const string Differs = "differs";

    /// <summary>There's no good answer for all of it yet, so nothing can be said.</summary>
    public const string NotChecked = "notChecked";
}
