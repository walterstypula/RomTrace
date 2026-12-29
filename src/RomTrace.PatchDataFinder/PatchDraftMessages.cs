using RomTrace.RomEditor;

namespace RomTrace.PatchDataFinder;

/// <summary>
/// Something the user asked for about drafting the open ROM's patch data file.
/// </summary>
/// <remarks>
/// The commands, each with the number of the ROM the user was looking at. If another is open by
/// now, nothing is done:
/// <list type="bullet">
/// <item>patchDraft.look: say whether a file can be drafted, and which ROM ID to fill in.</item>
/// <item>patchDraft.make (RomId): look through the ROM and write the file. It can take seconds. The
/// ROM can be edited meanwhile, but then nothing is written.</item>
/// <item>patchDraft.checked (ToCheck): the user has done these checks, so take them out of the file.</item>
/// </list>
/// </remarks>
/// <param name="RomId">the ROM ID the ECU gives on connecting: 10 hex digits</param>
/// <param name="ToCheck">the checks the user was shown</param>
public sealed record PatchDraftCommand(string Type, int? RomNumber = null, string? RomId = null, IReadOnlyList<string>? ToCheck = null);

/// <summary>
/// Whether a patch data file can be drafted from the open ROM.
/// </summary>
/// <param name="RomNumber">the ROM this is about</param>
/// <param name="CanDraft">true to offer it</param>
/// <param name="WhyNot">why it isn't offered, in sentences. "" if it is, and also when the ROM has a data file, or an ID that can't be a file's name</param>
/// <param name="RomId">the ROM ID to fill in, or "" for the user to type it</param>
/// <param name="RomIdText">where that ROM ID is from, or why there's none, in sentences</param>
public sealed record PatchDraftOfferMessage(int RomNumber, bool CanDraft, string WhyNot, string RomId, string RomIdText)
    : RomMessage("patchDraftOffer");

/// <summary>
/// The answer to patchDraft.make. There always is one, whatever goes wrong.
/// </summary>
/// <param name="RomNumber">the ROM this is about; 0 if the command didn't say</param>
/// <param name="Problem">why no file was written, in sentences, or "" if it was</param>
/// <param name="Missing">each thing that wasn't found, if that's the problem</param>
/// <param name="File">the full path of the file that was written, or ""</param>
/// <param name="Tables">the tables found, each as "Group: Name"</param>
/// <param name="LeftOut">the tables that can't be tuned live, each as "Name: why"</param>
/// <param name="FreeRam">the free RAM that was chosen, or "" if there's none</param>
/// <param name="FreeRom">the free ROM that was chosen, or "" if there's none</param>
public sealed record PatchDraftResultMessage(
    int RomNumber,
    string Problem,
    IReadOnlyList<string> Missing,
    string File,
    IReadOnlyList<string> Tables,
    IReadOnlyList<string> LeftOut,
    string FreeRam,
    string FreeRom) : RomMessage("patchDraftResult");
