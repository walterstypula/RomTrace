using System.Text.Json.Nodes;
using RomTrace.RomEditor;

namespace RomTrace.AgentRom;

/// <summary>
/// Lets an AI agent work on the ROM open in RomTrace, while the user has that switched on: the
/// switch itself, and the agent's only way to that ROM.
/// </summary>
/// <remarks>
/// The switch is used from several threads: the user's, the agent's, and the one a ROM is opened
/// on. Its lock is only held to read or set it, never while working on the ROM or raising
/// <see cref="Changed"/>, so turning it off never has to wait.
/// </remarks>
public sealed class AgentAccess
{
    /// <summary>
    /// What the values the agent changed are marked with.
    /// </summary>
    public const string AgentName = "the AI agent";

    private const string SwitchIsOff = "\"Let an AI agent work on this ROM\" is off in RomTrace.";
    private const string AnotherRomOpened = "Another ROM has been opened in RomTrace, in place of the one an AI agent could work on.";
    private const string TurnedOffMeanwhile = "\"Let an AI agent work on this ROM\" has been turned off and on again in RomTrace since you opened this ROM, and another ROM may be open there now. Open RomTrace's ROM again, and check which one it is.";

    // Each answer says which ROM it's about, by its id. Copies are numbered, so this can't be one.
    private const string RomId = "rom-in-romtrace";

    private readonly RomSession _session;
    private readonly TimeSpan _longestWait;

    private readonly object _lock = new();
    private bool _allowed;
    private int _switchNumber;              // goes up by one each time the switch is turned on
    private int _romNumber;                 // the ROM it was last turned on for
    private string _whyOff = SwitchIsOff;

    /// <param name="longestWait">
    /// How long the agent waits while RomTrace is busy; 5 seconds unless a test gives its own. A
    /// change made long after it was asked for would surprise the user.
    /// </param>
    public AgentAccess(RomSession session, TimeSpan? longestWait = null)
    {
        _session = session;
        _longestWait = longestWait ?? TimeSpan.FromSeconds(5);
        _session.RomOpened += TurnOffForOlderRom;
    }

    /// <summary>
    /// Raised after the switch has gone on or off. Two can come at once from different threads, so
    /// a handler must read <see cref="State"/> for how it is now, and not count on the order.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// How the switch is now, for the page.
    /// </summary>
    public AgentStateMessage State
    {
        get
        {
            lock (_lock)
            {
                // The user doesn't need telling why when they turned it off themself.
                bool wentOffByItself = !_allowed && _whyOff != SwitchIsOff;
                return new AgentStateMessage(_allowed, _romNumber, wentOffByItself ? _whyOff : null);
            }
        }
    }

    /// <summary>
    /// The number the agent's work must come with, or null while the switch is off. It's different
    /// each time the switch is turned on.
    /// </summary>
    public int? SwitchNumber
    {
        get
        {
            lock (_lock)
            {
                return _allowed ? _switchNumber : null;
            }
        }
    }

    /// <summary>
    /// Does what the user asked for. Throws, with a sentence for the user, if it can't be done.
    /// </summary>
    public void Run(AgentCommand command)
    {
        if (command.Type != "agent.allow")
        {
            throw new ArgumentException($"There's no command called \"{command.Type}\".");
        }
        if (command.On is null)
        {
            throw new ArgumentException("The command has no on.");
        }

        if (command.On.Value)
        {
            TurnOn(command.RomNumber ?? throw new ArgumentException("The command has no romNumber."));
        }
        else
        {
            TurnOff(SwitchIsOff); // whichever ROM it was sent for: off is always safe
        }
    }

    /// <summary>
    /// Turns the switch off. Work that's running finishes; the next is refused.
    /// </summary>
    /// <param name="why">a sentence for the user and the agent</param>
    public void TurnOff(string why)
    {
        lock (_lock)
        {
            // Off already: it keeps the reason it went off for.
            if (!_allowed)
            {
                return;
            }
            _allowed = false;
            _whyOff = why;
        }
        Changed?.Invoke();
    }

    private void TurnOn(int romNumber)
    {
        lock (_lock)
        {
            // If another ROM is opened straight after this is checked, it turns the switch off.
            if (romNumber == 0 || romNumber != _session.OpenRomNumber)
            {
                throw new InvalidOperationException(romNumber == 0
                    ? "Open a ROM first."
                    : "Another ROM was opened after this was sent, so it wasn't done.");
            }
            if (_allowed && _romNumber == romNumber)
            {
                return;
            }
            _allowed = true;
            _romNumber = romNumber;
            _switchNumber++;
        }
        Changed?.Invoke();
    }

    // The user let the agent work on the old ROM, not on the new one. But by the time this is
    // called, they may have turned it on for the new one already.
    private void TurnOffForOlderRom(int openedRomNumber)
    {
        lock (_lock)
        {
            if (!_allowed || _romNumber >= openedRomNumber)
            {
                return;
            }
            _allowed = false;
            _whyOff = AnotherRomOpened;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Runs one of the agent's tools on the open ROM, whole, between the user's own changes. What
    /// it changes is marked as the agent's, and shown to the user straight away.
    /// </summary>
    /// <param name="switchNumber">the <see cref="SwitchNumber"/> from when the agent began with this ROM</param>
    /// <param name="work">Reads or changes the ROM, and gives its answer. If it throws, nothing it changed stays.</param>
    /// <exception cref="ToolException">the agent may not work on the ROM now, or the work refused</exception>
    public async Task<T> RunAsync<T>(int switchNumber, Func<RomDraft, T> work)
    {
        int romNumber = RomNumberFor(switchNumber);
        try
        {
            return await _session.EditOpenRomAsync(romNumber, AgentName, _longestWait, rom =>
            {
                RomNumberFor(switchNumber); // again, as the user may have turned it off during the wait
                return DoWork(DraftOf(rom), work);
            });
        }
        catch (RomEditRefusedException ex)
        {
            throw new ToolException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Saves the open ROM as a new file in its own folder, with the list of changes beside it. It
    /// stays open, as that new file. Whether the user allows saving is for the caller to check first.
    /// </summary>
    /// <param name="switchNumber">the <see cref="SwitchNumber"/> from when the agent began with this ROM</param>
    /// <param name="arguments">fileName, or none for the original's name with "-changed" after it</param>
    /// <exception cref="ToolException">the ROM wasn't saved</exception>
    public async Task<JsonObject> SaveAsync(int switchNumber, ToolArguments arguments)
    {
        int romNumber = RomNumberFor(switchNumber);
        PlannedSave? plan = null;
        SavedRom saved;
        try
        {
            saved = await _session.SaveOpenRomAsync(romNumber, _longestWait, rom =>
            {
                RomNumberFor(switchNumber); // again, as the user may have turned it off during the wait
                plan = PlanSave(DraftOf(rom), arguments);
                return new RomSave(plan.RomPath, $"The AI agent saved this ROM as {Path.GetFileName(plan.RomPath)}");
            });
        }
        catch (RomEditRefusedException ex)
        {
            throw new ToolException(ex.Message, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new ToolException($"The ROM wasn't saved. It's still open, with its changes. {ex.Message}", ex);
        }
        return RomSaver.Finish(plan!, saved.Checksums);
    }

    private static PlannedSave PlanSave(RomDraft draft, ToolArguments arguments)
    {
        // It always goes in the ROM's own folder, which the user chose by opening it and letting
        // the agent work on it, so there's no list of folders to check it against.
        PlannedSave plan = RomSaver.Plan(draft, arguments, checkPath: path => path);
        // The agent can only change tables' values, so anything else that changed is the user's doing.
        if (plan.OtherChanges.Count > 0 || plan.Changes.Any(change => change.ChangedBy is null))
        {
            plan.Warnings.Add("Some of the changes are the user's own, not the agent's.");
        }
        return plan;
    }

    /// <summary>
    /// Why the agent can no longer work with this number, in a sentence or two for it. Null while it can.
    /// </summary>
    /// <param name="switchNumber">the <see cref="SwitchNumber"/> from when the agent began with this ROM</param>
    public string? WhyEnded(int switchNumber)
    {
        lock (_lock)
        {
            return FindWhyEnded(switchNumber);
        }
    }

    // Only while holding _lock.
    private string? FindWhyEnded(int switchNumber)
    {
        if (!_allowed)
        {
            return $"{_whyOff} To go on, ask the user to turn on \"Let an AI agent work on this ROM\" in RomTrace's ROM tab.";
        }
        return switchNumber == _switchNumber ? null : TurnedOffMeanwhile;
    }

    /// <summary>
    /// The ROM the agent may work on. Throws if the switch is off, or has been since the agent
    /// was given this number.
    /// </summary>
    private int RomNumberFor(int switchNumber)
    {
        lock (_lock)
        {
            string? whyEnded = FindWhyEnded(switchNumber);
            if (whyEnded is not null)
            {
                throw new ToolException($"{whyEnded} Nothing was changed.");
            }
            return _romNumber;
        }
    }

    private static RomEdit<T> DoWork<T>(RomDraft draft, Func<RomDraft, T> work)
    {
        int stepsBefore = draft.Rom.UndoSteps;
        T answer = work(draft);
        string? changed = draft.Rom.LastChange;
        if (draft.Rom.UndoSteps == stepsBefore || changed is null)
        {
            return new RomEdit<T>(answer);
        }
        return new RomEdit<T>(answer, changed, $"The AI agent changed {changed}.");
    }

    private static RomDraft DraftOf(RomToEdit rom) =>
        new(RomId, rom.Path, rom.LastWrittenUtc, rom.FileSize, rom.Rom, rom.Checksums, rom.Found, rom.TablesLeftOut)
        {
            IsOpenInRomTrace = true,
        };
}
