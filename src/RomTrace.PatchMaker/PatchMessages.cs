using RomTrace.RomEditor;

namespace RomTrace.PatchMaker;

/// <summary>
/// Something the user asked for about the live tuning patch of the open ROM.
/// </summary>
/// <remarks>
/// The commands, each with the number of the ROM the user was looking at. If another is open by
/// now, nothing is done:
/// <list type="bullet">
/// <item>patch.look: read the ROM's data file again, and say what can be done.</item>
/// <item>patch.make (Tables): put a patch for exactly these tables in the open ROM, in place of one
/// that's there. It's tried on a pretend processor first, which can take seconds. The ROM can be
/// edited meanwhile, but then the patch is refused.</item>
/// <item>patch.takeOut: take the patch out of the open ROM.</item>
/// </list>
/// Making and taking out are one step to undo, and only change the open ROM: nothing is saved or
/// sent to the car.
/// </remarks>
/// <param name="Tables">the names of the tables to read from RAM, as they're called in the state</param>
public sealed record PatchCommand(string Type, int? RomNumber = null, IReadOnlyList<string>? Tables = null);

/// <summary>
/// What patch the open ROM has, and what patch can be made for it, for the page.
/// </summary>
/// <param name="RomNumber">the ROM this is about; 0 before the first is opened. Just after another is opened, it's still about the one before</param>
/// <param name="Problem">why no patch can be made for this ROM, in sentences, or "" if one can. Taking out can be possible all the same</param>
/// <param name="HasPatch">true if the ROM has a patch that can be taken out</param>
/// <param name="RamFree">how many bytes of RAM there are for tables. What's picked has to fit in it</param>
/// <param name="Tables">the tables of the ROM's data file, in its order. Empty if that can't be read</param>
/// <param name="Changes">what the patch in the ROM changed, a sentence for each thing; empty without a patch</param>
/// <param name="Checksums">what happens to the checksums when the ROM is saved, in sentences; "" before a ROM is opened</param>
/// <param name="ToCheck">what still has to be checked by hand, as the ROM's data file says; empty if nothing is, or if the file can't be read</param>
public sealed record PatchStateMessage(
    int RomNumber,
    string Problem,
    bool HasPatch,
    long RamFree,
    IReadOnlyList<PatchTableInfo> Tables,
    IReadOnlyList<string> Changes,
    string Checksums,
    IReadOnlyList<string> ToCheck) : RomMessage("patchState");

/// <summary>
/// A table that can be read from RAM, or why it can't.
/// </summary>
/// <param name="Name">its name in the data file, to send back with patch.make</param>
/// <param name="Group">the heading to list it under; may be ""</param>
/// <param name="Picked">true if the patch in the ROM covers it. Without a patch, true if it's suggested</param>
/// <param name="Bytes">how much of RamFree it takes</param>
/// <param name="GoesWith">every other table that has to be picked when this one is, and left out when it isn't</param>
/// <param name="Problem">why it can't be picked, in sentences, or "" if it can</param>
public sealed record PatchTableInfo(string Name, string Group, bool Picked, long Bytes, IReadOnlyList<string> GoesWith, string Problem);
