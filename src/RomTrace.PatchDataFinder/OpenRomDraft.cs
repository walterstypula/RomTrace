using RomTrace.PatchMaker;
using RomTrace.PatchRecord;
using RomTrace.Profiles;
using RomTrace.RomEditor;

namespace RomTrace.PatchDataFinder;

/// <summary>
/// Drafts the patch data file of the open ROM, and takes the hand checks out of it once the user
/// has done them.
/// </summary>
/// <remarks>
/// Looking through a ROM can take seconds, so it's done on a copy, and the user can go on editing.
/// </remarks>
public sealed class OpenRomDraft
{
    // A file written long after it was asked for would surprise the user.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    private readonly RomSession _romSession;
    private readonly string _dataFolder;

    // Only one draft or change of a file at a time.
    private readonly SemaphoreSlim _working = new(1, 1);

    /// <param name="dataFolder">where the patch data files are. It's made if it isn't there</param>
    public OpenRomDraft(RomSession romSession, string dataFolder)
    {
        _romSession = romSession;
        _dataFolder = dataFolder;
    }

    /// <summary>
    /// Does a patchDraft.look command.
    /// </summary>
    /// <param name="carRomId">the ROM ID of the connected car, or null</param>
    /// <exception cref="PatchRefusedException">the command doesn't say which ROM it's for</exception>
    /// <exception cref="RomEditRefusedException">that ROM isn't open any more, or the editor is busy</exception>
    public async Task<PatchDraftOfferMessage> LookAsync(PatchDraftCommand command, string? carRomId)
    {
        RomCopy rom = await CopyOpenRomAsync(NumberIn(command));
        SuggestedRomId suggested = SuggestedRomId.Choose(carRomId, rom.Definition.RomId.EcuId);

        // Without a free name there's nothing to say: the window already shows what's wrong with
        // the file or the ID.
        bool nameIsFree = IsNameFree(rom.InternalId);
        string whyNot = nameIsFree ? WhyNotDraft(rom) : "";
        return new PatchDraftOfferMessage(rom.Number, nameIsFree && whyNot == "", whyNot, suggested.RomId, suggested.Text);
    }

    /// <summary>
    /// Does a patchDraft.make command. It can take seconds. It never throws: what goes wrong is in
    /// the answer, as the page waits for one.
    /// </summary>
    public async Task<PatchDraftResultMessage> MakeAsync(PatchDraftCommand command)
    {
        await _working.WaitAsync();
        try
        {
            return await DraftAsync(NumberIn(command), command.RomId);
        }
        catch (RomEditRefusedException ex)
        {
            return NotMade(command, $"{ex.Message} No draft was made. Try again.");
        }
        catch (Exception ex)
        {
            return NotMade(command, ex.Message);
        }
        finally
        {
            _working.Release();
        }
    }

    /// <summary>
    /// Does a patchDraft.checked command: from then on, the file has nothing left to check.
    /// </summary>
    /// <exception cref="PatchRefusedException">nothing was changed; the message is for the user</exception>
    /// <exception cref="RomEditRefusedException">the same</exception>
    public async Task SayCheckedAsync(PatchDraftCommand command)
    {
        await _working.WaitAsync();
        try
        {
            RomCopy rom = await CopyOpenRomAsync(NumberIn(command));
            IReadOnlyList<string> toCheck = PatchDataReader.Read(_dataFolder, rom.InternalId).ToCheck;
            if (toCheck.Count == 0)
            {
                return; // already done, on another page or by hand
            }
            if (command.ToCheck is null || !command.ToCheck.SequenceEqual(toCheck))
            {
                throw new PatchRefusedException("The patch data file now has other things to check than the ones you were shown, so it wasn't changed. Go through the new list.");
            }

            string path = PatchDataReader.FilePath(_dataFolder, rom.InternalId);
            SafeFile.WriteAllText(path, DraftText.WithoutToCheck(File.ReadAllText(path)));
        }
        finally
        {
            _working.Release();
        }
    }

    private async Task<PatchDraftResultMessage> DraftAsync(int number, string? typedRomId)
    {
        string romId = SuggestedRomId.Read(typedRomId)
            ?? throw new PatchRefusedException("The ROM ID has to be 10 hex digits, so no draft was made.");
        RomCopy rom = await CopyOpenRomAsync(number);
        string whyNot = WhyNotDraft(rom);
        if (whyNot != "")
        {
            throw new PatchRefusedException(whyNot);
        }
        string path = PatchDataReader.FilePath(_dataFolder, rom.InternalId);
        if (File.Exists(path))
        {
            throw AlreadyThere(path);
        }

        Draft draft = Draft.Make(new Rom(rom.Bytes), rom.Tables);
        List<string> missing = draft.Missing();
        if (missing.Count > 0)
        {
            return Describe(number, draft, "No draft was made, as not everything was found for certain.", missing, file: "");
        }

        string text = DraftText.Make(draft, rom.InternalId, romId, HandChecks.For(draft, rom.Bytes, romId));
        await _romSession.EditOpenRomAsync(number, changedBy: null, LongestWait, open =>
        {
            // The draft is of the ROM as it was at the copy, so it may not fit what's there now.
            if (!open.Rom.ReadBytes(0, open.Rom.Length).AsSpan().SequenceEqual(rom.Bytes))
            {
                throw new PatchRefusedException("The ROM was changed while RomTrace was looking through it, so no draft was made. Try again.");
            }
            WriteNewFile(path, rom.InternalId, text);
            return new RomEdit<bool>(true);
        });
        return Describe(number, draft, problem: "", missing, path);
    }

    private void WriteNewFile(string path, string internalId, string text)
    {
        bool written;
        try
        {
            Directory.CreateDirectory(_dataFolder);
            written = SafeFile.WriteNewText(path, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PatchRefusedException($"The draft couldn't be saved. {ex.Message}");
        }
        if (!written)
        {
            throw AlreadyThere(path);
        }

        // A draft that can't be used is no use, so it isn't left behind.
        try
        {
            PatchDataReader.Read(_dataFolder, internalId);
        }
        catch (PatchRefusedException)
        {
            File.Delete(path);
            throw;
        }
    }

    private static PatchRefusedException AlreadyThere(string path) =>
        new($"There's already a file {path}, and RomTrace never writes over one, so no draft was made. To draft it again, move or delete that file first.");

    /// <summary>
    /// Why a file can't be drafted from this ROM, or "" if nothing is against it.
    /// </summary>
    private static string WhyNotDraft(RomCopy rom)
    {
        if (rom.Definition.EcuKind != EcuKind.ThirtyTwoBit)
        {
            return "The definition doesn't say this is a ROM of a 32-bit ECU, and a patch can only be made for those.";
        }
        if (PatchRecordFinder.Find(rom.Bytes).Status != PatchRecordStatus.None)
        {
            return "A draft can't be made from a ROM that has a live tuning patch in it. Use the ROM from before the patch, or take the patch out first.";
        }
        if (rom.Checksums.Status == ChecksumStatus.Wrong)
        {
            return $"This ROM's checksums were wrong when it was opened, so it may be a bad read, and a draft can't be made from it. {rom.Checksums.Text}";
        }
        return "";
    }

    private bool IsNameFree(string internalId)
    {
        try
        {
            return !File.Exists(PatchDataReader.FilePath(_dataFolder, internalId));
        }
        catch (PatchRefusedException)
        {
            return false; // no file can have this name
        }
    }

    private static int NumberIn(PatchDraftCommand command) =>
        command.RomNumber ?? throw new PatchRefusedException("The command doesn't say which ROM it's for, so nothing was done.");

    private Task<RomCopy> CopyOpenRomAsync(int number) =>
        _romSession.EditOpenRomAsync(number, changedBy: null, LongestWait, open => new RomEdit<RomCopy>(
            new RomCopy(number, open.Found, open.Rom.ReadBytes(0, open.Rom.Length), open.Rom.Tables, open.Checksums)));

    private static PatchDraftResultMessage NotMade(PatchDraftCommand command, string problem) =>
        new(command.RomNumber ?? 0, problem, Missing: [], File: "", Tables: [], LeftOut: [], FreeRam: "", FreeRom: "");

    private static PatchDraftResultMessage Describe(int number, Draft draft, string problem, List<string> missing, string file) => new(
        number,
        problem,
        missing,
        file,
        draft.Tables.Tables.Select(table => $"{table.Group}: {table.Name}").ToList(),
        draft.Tables.LeftOut,
        SpaceText(draft.FreeRam),
        SpaceText(draft.FreeRom));

    private static string SpaceText(MemoryRange? range) =>
        range is null ? "" : $"{HandChecks.RangeText(range)} ({range.Length} bytes)";

    /// <summary>
    /// A copy of what's needed of the open ROM, to work on while the user goes on editing it.
    /// </summary>
    private sealed record RomCopy(int Number, FoundDefinition Definition, byte[] Bytes, IReadOnlyList<TableDefinition> Tables, ChecksumReport Checksums)
    {
        // The ROM was recognised by finding this text in it, so it's there.
        public string InternalId => Definition.RomId.InternalIdString!;
    }
}
