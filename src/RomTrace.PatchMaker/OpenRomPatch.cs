using System.Text;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker;

/// <summary>
/// The live tuning patch of the open ROM: says what there is and what can be made, makes it, and
/// takes it out.
/// </summary>
/// <remarks>
/// Reading the data file, and making and trying the patch, can take long. So none of that is done
/// while the open ROM is held, and the user can go on editing.
/// </remarks>
public sealed class OpenRomPatch
{
    // What a change of the patch is called, to undo it.
    private const string ChangeName = "the live tuning patch";

    // A change made long after it was asked for would surprise the user.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    private readonly RomSession _romSession;
    private readonly RomPatcher _patcher;

    // Only one look at a time, so an older one can't replace what a newer one found.
    private readonly SemaphoreSlim _looking = new(1, 1);

    // Guards everything below.
    private readonly Lock _lock = new();
    private PatchStateMessage _state = PatchStateMaker.NoRom;
    private int _seenNumber;
    private byte[] _seenBytes = [];

    public OpenRomPatch(RomSession romSession, RomPatcher patcher)
    {
        _romSession = romSession;
        _patcher = patcher;
        romSession.RomMayHaveChanged += FollowRom;
    }

    /// <summary>
    /// Raised when <see cref="State"/> was looked at again.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// What was found the last time.
    /// </summary>
    public PatchStateMessage State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    /// <summary>
    /// Does a patch.look command.
    /// </summary>
    /// <exception cref="PatchRefusedException">the command doesn't say which ROM it's for</exception>
    /// <exception cref="RomEditRefusedException">that ROM isn't open any more, or the editor is busy</exception>
    public Task LookAsync(PatchCommand command) => LookAsync(NumberIn(command), LongestWait);

    /// <summary>
    /// Does a patch.make command. It can take seconds.
    /// </summary>
    /// <exception cref="PatchRefusedException">nothing was changed; the message is for the user</exception>
    /// <exception cref="RomEditRefusedException">the same</exception>
    public async Task MakeAsync(PatchCommand command)
    {
        int number = NumberIn(command);
        if (command.Tables is null)
        {
            throw new PatchRefusedException("The command doesn't say which tables to patch, so nothing was changed.");
        }

        RomSnapshot rom = await CopyOpenRomAsync(number, LongestWait);
        PatchData data = _patcher.ReadData(rom.InternalId);
        byte[] patched = _patcher.Make(rom.Bytes, data, rom.ChecksumsAsOpened, rom.Tables, command.Tables);

        await _romSession.EditOpenRomAsync(number, changedBy: null, LongestWait, open =>
        {
            // What was tried is the ROM as it was at the copy. With anything changed since then,
            // it would be another ROM.
            byte[] now = open.Rom.ReadBytes(0, open.Rom.Length);
            if (!now.AsSpan().SequenceEqual(rom.Bytes))
            {
                throw new PatchRefusedException("The ROM was changed while the patch was being checked. Try again.");
            }
            open.Rom.Apply(Differences(now, patched), ChangeName);
            return new RomEdit<bool>(true, Status: "Put the live tuning patch in the ROM. Save it and flash it to the ECU for it to take effect.");
        });
    }

    /// <summary>
    /// Does a patch.takeOut command.
    /// </summary>
    /// <exception cref="PatchRefusedException">nothing was changed; the message is for the user</exception>
    /// <exception cref="RomEditRefusedException">the same</exception>
    public async Task TakeOutAsync(PatchCommand command)
    {
        await _romSession.EditOpenRomAsync(NumberIn(command), changedBy: null, LongestWait, open =>
        {
            byte[] before = open.Rom.ReadBytes(0, open.Rom.Length);
            open.Rom.Apply(Differences(before, RomPatcher.TakeOut(before)), ChangeName);
            return new RomEdit<bool>(true, Status: "Took the live tuning patch out of the ROM. Save it and flash it to the ECU for it to take effect.");
        });
    }

    private static int NumberIn(PatchCommand command) =>
        command.RomNumber ?? throw new PatchRefusedException("The command doesn't say which ROM it's for, so nothing was done.");

    /// <summary>
    /// Looks again when the ROM is another than the one seen last. Looking asks for the ROM too,
    /// which ends up here again: without comparing, it would go on for ever.
    /// </summary>
    private void FollowRom(int number, RomImage rom)
    {
        byte[] bytes = rom.ReadBytes(0, rom.Length);
        lock (_lock)
        {
            if (number == _seenNumber && bytes.AsSpan().SequenceEqual(_seenBytes))
            {
                return;
            }
            _seenNumber = number;
            _seenBytes = bytes;
        }
        // Not waited for: the ROM is held until this method is done, and looking needs it.
        _ = LookAfterChangeAsync(number);
    }

    private async Task LookAfterChangeAsync(int number)
    {
        try
        {
            // However long an Open or Save As window is up, as nobody else will look.
            await LookAsync(number, Timeout.InfiniteTimeSpan);
        }
        catch (RomEditRefusedException)
        {
            // Another ROM was opened meanwhile, and that one is looked at by itself.
        }
        catch (Exception ex)
        {
            // Nobody waits for this, so the error would be lost if it weren't shown.
            Show(PatchStateMaker.NoRom with { RomNumber = number, Problem = $"RomTrace couldn't look for a patch in this ROM: {ex.Message}" });
        }
    }

    private async Task LookAsync(int number, TimeSpan longestWait)
    {
        if (!await _looking.WaitAsync(longestWait))
        {
            throw new RomEditRefusedException("RomTrace is still busy with this ROM. Try again in a moment.");
        }
        try
        {
            RomSnapshot rom = await CopyOpenRomAsync(number, longestWait);
            Show(PatchStateMaker.Describe(rom, _patcher));
        }
        finally
        {
            _looking.Release();
        }
    }

    private void Show(PatchStateMessage state)
    {
        lock (_lock)
        {
            _state = state;
        }
        Changed?.Invoke();
    }

    private Task<RomSnapshot> CopyOpenRomAsync(int number, TimeSpan longestWait) =>
        _romSession.EditOpenRomAsync(number, changedBy: null, longestWait, open => new RomEdit<RomSnapshot>(
            new RomSnapshot(number, InternalIdOf(open), open.Rom.ReadBytes(0, open.Rom.Length), open.Rom.Tables, open.Checksums, open.Rom.CheckChecksums())));

    /// <summary>
    /// The ID text in the ROM itself, where its definition says it is. "" if it can't be found.
    /// </summary>
    private static string InternalIdOf(RomToEdit open)
    {
        string addressText = (open.Found.RomId.InternalIdAddress ?? "").Trim();
        if (addressText.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            addressText = addressText[2..];
        }
        uint? address = HexText.Read(addressText);
        int length = (open.Found.RomId.InternalIdString ?? "").Length;
        if (address is null || (long)address.Value + length > open.Rom.Length)
        {
            return "";
        }
        return Encoding.ASCII.GetString(open.Rom.ReadBytes((int)address.Value, length));
    }

    /// <summary>
    /// Each run of bytes that's different.
    /// </summary>
    private static List<ByteEdit> Differences(byte[] before, byte[] after)
    {
        var edits = new List<ByteEdit>();
        int at = 0;
        while (at < before.Length)
        {
            if (before[at] == after[at])
            {
                at++;
                continue;
            }

            int start = at;
            while (at < before.Length && before[at] != after[at])
            {
                at++;
            }
            edits.Add(new ByteEdit(start, before[start..at], after[start..at]));
        }
        return edits;
    }
}
