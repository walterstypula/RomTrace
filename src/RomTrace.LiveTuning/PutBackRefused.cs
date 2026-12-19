using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// Puts the old values back in the open ROM for the cells whose new ones the car refused, so the
/// ROM has what the engine runs on. It's one step to undo for each table.
/// </summary>
public sealed class PutBackRefused
{
    private readonly LiveTuner _tuner;
    private readonly RomSession _romSession;
    private readonly TimeSpan _longestWait; // the ROM can be busy for longer, like with an Open window showing
    private int _isRunning; // 1 while it's at work, so it never runs twice at once

    /// <param name="longestWait">how long to wait for a ROM that's busy before leaving it for later; 5 seconds unless a test gives less</param>
    public PutBackRefused(LiveTuner tuner, RomSession romSession, TimeSpan? longestWait = null)
    {
        _longestWait = longestWait ?? TimeSpan.FromSeconds(5);
        _tuner = tuner;
        _romSession = romSession;
        tuner.Changed += StartIfNeeded;
    }

    // What raised the event may be reading the car or have the ROM busy, and neither may wait for
    // this. So it runs on its own.
    private void StartIfNeeded()
    {
        if (_tuner.TablesToPutBack().Names.Count > 0 && Interlocked.Exchange(ref _isRunning, 1) == 0)
        {
            _ = Task.Run(RunAsync);
        }
    }

    private async Task RunAsync()
    {
        bool isDone;
        try
        {
            isDone = await PutAllBackAsync();
        }
        finally
        {
            Volatile.Write(ref _isRunning, 0);
        }
        if (isDone)
        {
            StartIfNeeded(); // for one refused just before this ended, as nothing else may come to start it
        }
    }

    // Returns false if it couldn't be done now. The values stay refused, and the next time
    // anything changes, like the window closing, it's tried again.
    private async Task<bool> PutAllBackAsync()
    {
        RefusedTables refused = _tuner.TablesToPutBack();
        try
        {
            foreach (string table in refused.Names)
            {
                await _romSession.EditOpenRomAsync(refused.RomNumber, changedBy: null, _longestWait, open => PutBack(open.Rom, table));
            }
            return true;
        }
        catch (Exception)
        {
            // Nobody waits for this, so there's nobody to throw to. The table's text goes on
            // saying that the car didn't take its values.
            return false;
        }
    }

    private RomEdit<int> PutBack(RomImage rom, string table)
    {
        // Only now is it certain which cells still have the refused value: the user may have
        // changed them while this waited.
        List<ByteEdit> edits = _tuner.EditsToPutBack(table, rom);
        if (edits.Count == 0)
        {
            return new RomEdit<int>(0);
        }
        rom.Apply(edits, table);
        // What the car had then, not what it has: it may have been restarted or unplugged since.
        string text = edits.Count == 1
            ? $"The car didn't take 1 cell of \"{table}\", so it was put back to what the car had when it refused it."
            : $"The car didn't take {edits.Count} cells of \"{table}\", so they were put back to what the car had when it refused them.";
        return new RomEdit<int>(edits.Count, table, text);
    }
}
