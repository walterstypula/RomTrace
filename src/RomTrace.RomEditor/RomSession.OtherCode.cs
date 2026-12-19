using Microsoft.Extensions.Logging;

namespace RomTrace.RomEditor;

// The general way for other code, not the user's commands, to edit and save the open ROM.
public sealed partial class RomSession
{
    private int _changesByOthers; // goes up by one with each edit or save made through here, whatever the ROM

    /// <summary>
    /// The open ROM's number, as in <see cref="RomStateMessage.RomNumber"/>; 0 before the first. It
    /// doesn't wait for a command that's running, so another ROM may be about to take its place.
    /// </summary>
    public int OpenRomNumber => _romNumber;

    /// <summary>
    /// Raised with the new ROM's number after a ROM has been opened, in place of the one that was
    /// open. An open ROM is never closed in any other way. Saving it as a new file doesn't raise
    /// this: it's still the same ROM.
    /// </summary>
    /// <remarks>
    /// It's raised once the session is free again, so a handler may wait for work on the ROM. So
    /// work meant for the old ROM can come first, and is refused by its number.
    /// </remarks>
    public event Action<int>? RomOpened;

    /// <summary>
    /// Raised with the open ROM and its number at the end of every command, and of every edit or
    /// save by other code, whether or not it changed anything: after opening, changing, undoing,
    /// redoing and saving, and after a change that failed and was put back. It isn't raised while
    /// no ROM is open.
    /// </summary>
    /// <remarks>
    /// It's raised while the session is still busy, so nothing can change the ROM until every
    /// handler is done. A handler may only read the ROM, must be quick, and mustn't keep it or
    /// wait for this session: that would wait for ever. If one throws, it's written to the log,
    /// and the handlers after it aren't told that time.
    /// </remarks>
    public event Action<int, RomImage>? RomMayHaveChanged;

    /// <summary>
    /// Asked before the open ROM is changed, and before an undo or a redo, whichever ROM is open
    /// and whoever makes the change. It gets the edits as they'd be made (for an undo, from what's
    /// there now to what was there before) and who makes them, null for the user. It returns null
    /// if they may be made. Otherwise it returns why not, in a sentence for the user, and nothing
    /// is changed. Null, the default, allows everything.
    /// </summary>
    /// <remarks>
    /// It's called while the session is busy, on the thread making the change, so it must be quick
    /// and mustn't wait for this session: that would wait for ever. It isn't asked when a change
    /// that failed is put back, nor about the ROM being compared with.
    /// </remarks>
    public Func<IReadOnlyList<ByteEdit>, string?, string?>? CheckChange { get; set; }

    /// <summary>
    /// Runs other code's work on the open ROM, whole, between the user's commands. A change is
    /// then shown as any other: its table comes to the front, and the new state is sent. Work that
    /// changes nothing sends nothing.
    /// </summary>
    /// <param name="romNumber">the ROM the work is for; it's refused if another is open</param>
    /// <param name="changedBy">who makes the changes, to mark the changed values with; null for no mark</param>
    /// <param name="longestWait">how long to wait for a command that's running before it's refused: an Open or Save As window can keep one running for minutes</param>
    /// <param name="work">
    /// Reads or changes the ROM. If it throws, whatever it had changed is taken back. It mustn't
    /// save the ROM: <see cref="SaveOpenRomAsync"/> does that.
    /// </param>
    /// <exception cref="RomEditRefusedException">
    /// the work wasn't run, and won't be, or <see cref="CheckChange"/> refused one of its changes,
    /// so all of them were taken back
    /// </exception>
    public async Task<T> EditOpenRomAsync<T>(int romNumber, string? changedBy, TimeSpan longestWait, Func<RomToEdit, RomEdit<T>> work)
    {
        await WaitForOpenRomAsync(romNumber, longestWait);
        try
        {
            return Edit(OpenRom(), changedBy, work);
        }
        finally
        {
            SayRomMayHaveChangedAndRelease();
        }
    }

    /// <summary>
    /// Saves the open ROM as a new file, as the user's Save As does once a file is picked: with
    /// its checksums fixed, and never over a file that's there. From then on that's the file
    /// being edited, and there's nothing to undo.
    /// </summary>
    /// <param name="romNumber">the ROM to save; it's refused if another is open</param>
    /// <param name="longestWait">how long to wait for a command that's running before it's refused</param>
    /// <param name="chooseSave">
    /// Gives the new file's full path, and what the status says. It's called just before saving, and nothing can change the
    /// ROM in between, so it can look at exactly what will be saved. It mustn't change the ROM.
    /// If it throws, nothing is saved.
    /// </param>
    /// <exception cref="RomEditRefusedException">nothing was saved, and nothing will be</exception>
    public async Task<SavedRom> SaveOpenRomAsync(int romNumber, TimeSpan longestWait, Func<RomToEdit, RomSave> chooseSave)
    {
        await WaitForOpenRomAsync(romNumber, longestWait);
        try
        {
            RomSave save = chooseSave(DescribeOpenRom());
            SavedRom saved = SaveAsNewFile(save.Path, save.Status);
            _changesByOthers++;
            SendState();
            return saved;
        }
        finally
        {
            SayRomMayHaveChangedAndRelease();
        }
    }

    /// <summary>
    /// Waits for the session to be free, and takes it, if this ROM is open then. Throws without
    /// taking it otherwise.
    /// </summary>
    private async Task WaitForOpenRomAsync(int romNumber, TimeSpan longestWait)
    {
        if (!await _gate.WaitAsync(longestWait))
        {
            throw new RomEditRefusedException("RomTrace is busy, nothing was changed. It may be waiting for the user in an Open or Save As window.");
        }
        if (_rom is null || romNumber != _romNumber)
        {
            _gate.Release();
            throw new RomEditRefusedException("That ROM isn't open in RomTrace any more, so nothing was changed.");
        }
    }

    private T Edit<T>(RomImage rom, string? changedBy, Func<RomToEdit, RomEdit<T>> work)
    {
        int stepsBefore = rom.UndoSteps;
        IReadOnlyList<RomImage.UndoStep> redoStepsBefore = rom.RedoSteps;
        rom.WhoIsChanging = changedBy;
        RomEdit<T> edit;
        try
        {
            edit = work(DescribeOpenRom());
        }
        catch (Exception)
        {
            // Whoever asked is told it failed, so nothing it did may stay. The ROM is then just as
            // it was, with the same to undo and redo, so there's nothing new to send.
            if (rom.UndoSteps > stepsBefore)
            {
                rom.TakeBackTo(stepsBefore, redoStepsBefore);
            }
            throw;
        }
        finally
        {
            rom.WhoIsChanging = null;
        }

        if (rom.UndoSteps > stepsBefore)
        {
            ShowEdit(rom, edit.ChangedTable, edit.Status);
        }
        return edit.Answer;
    }

    private RomToEdit DescribeOpenRom()
    {
        OpenedRom opened = _opened ?? throw new InvalidOperationException("Open a ROM first.");
        ChecksumReport checksums = _checksums ?? throw new InvalidOperationException("Open a ROM first.");
        return new RomToEdit(OpenRom(), OpenRomPath(), _lastWrittenUtc, opened.FileSize, checksums, opened.Found, opened.TablesLeftOut);
    }

    private void ShowEdit(RomImage rom, string? changedTable, string? status)
    {
        _changesByOthers++;
        if (changedTable is not null && rom.FindTable(changedTable) is not null)
        {
            _openTables.Open(changedTable);
        }
        _status = status ?? _status;
        SendState();
    }

    private void SayRomMayHaveChangedAndRelease()
    {
        // Released in its own finally: if the gate were never released, every command after this
        // one would wait for ever.
        try
        {
            SayRomMayHaveChanged();
        }
        finally
        {
            _gate.Release();
        }
    }

    // Only while holding _gate: see the event.
    private void SayRomMayHaveChanged()
    {
        if (_rom is null)
        {
            return;
        }

        try
        {
            RomMayHaveChanged?.Invoke(_romNumber, _rom);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't tell the rest of RomTrace that the ROM may have changed");
        }
    }

    // Not while holding _gate: see the event.
    private void SayRomOpened(int romNumber)
    {
        try
        {
            RomOpened?.Invoke(romNumber);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't tell the rest of RomTrace that a ROM was opened");
        }
    }
}
