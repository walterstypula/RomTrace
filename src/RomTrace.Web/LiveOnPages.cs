using RomTrace.LiveTuning;
using RomTrace.RomEditor;
using RomTrace.Session;

namespace RomTrace.Web;

/// <summary>
/// Joins live tuning to the rest: it's told about the open ROM, the log file and the simulator,
/// and the pages show how the car's tables compare and send what the user asks for.
/// </summary>
internal sealed class LiveOnPages
{
    private readonly LiveTuner _tuner;
    private readonly StartFromCar _startFromCar;
    private readonly ClientHub _hub;

    // Held while the state is read and sent, so an older one can't be sent after a newer one.
    private readonly Lock _sending = new();

    public LiveOnPages(LiveTuner tuner, LoggerSession session, RomSession romSession, ClientHub hub)
    {
        _tuner = tuner;
        _startFromCar = new StartFromCar(tuner, romSession);
        _hub = hub;

        session.SimulatorConnected += tuner.FillSimulator;
        session.Send += FollowLogFile;
        romSession.Send += FollowTableOnScreen;
        romSession.RomMayHaveChanged += tuner.LookAtRom;

        hub.AddCommands<LiveCommand>("live.", Run);
        hub.PageJoined += SendState;
        tuner.Changed += () => SendState(hub.SendToEveryPage);
    }

    private void FollowLogFile(UiMessage message)
    {
        if (message is StateMessage state)
        {
            // With logging ticked, there's a file for as long as values are being read.
            _tuner.SayIfLogFileIsOpen(state.Logging && state.Reading);
        }
    }

    private void FollowTableOnScreen(RomMessage message)
    {
        if (message is RomStateMessage state)
        {
            _tuner.ShowTable(RomTableOnScreen(state));
        }
    }

    /// <summary>
    /// The ROM's own table that's on screen, or null. For a combined table that's its base table,
    /// as that's the one its changes go to.
    /// </summary>
    private static string? RomTableOnScreen(RomStateMessage state)
    {
        // A combined table that's unavailable is never on screen, and can have the same name as one of
        // the ROM's own tables that is.
        RomTableInfo? combined = state.Tables.FirstOrDefault(table => table.Combined && table.Unavailable is null && table.Name == state.OpenTable);
        if (combined?.Recipe is null)
        {
            return state.OpenTable;
        }
        // A recipe lists names to try, and uses the first the ROM has.
        return combined.Recipe.Base.FirstOrDefault(name => state.Tables.Any(table => !table.Combined && table.Name == name));
    }

    private void SendState(Action<object> send)
    {
        lock (_sending)
        {
            send(_tuner.State);
        }
    }

    private void Run(LiveCommand command)
    {
        switch (command.Type)
        {
            case "live.readAgain":
                ReadAgain(command);
                break;

            case "live.startFrom":
                // Not waited for: it queues behind any ROM command that's running, and this page's
                // next command mustn't wait for that. It shows its own errors.
                _ = StartFromAsync(command);
                break;

            default:
                SayItFailed("Couldn't do that", $"There's no command called \"{command.Type}\".");
                break;
        }
    }

    private void ReadAgain(LiveCommand command)
    {
        try
        {
            _tuner.ReadAgain(command);
        }
        catch (InvalidOperationException ex)
        {
            SayItFailed("Couldn't read the table again", ex.Message);
        }
    }

    private async Task StartFromAsync(LiveCommand command)
    {
        try
        {
            await _startFromCar.RunAsync(command);
        }
        catch (Exception ex)
        {
            // Nobody waits for this, so any error would be lost if it weren't shown here.
            SayItFailed("Couldn't start from the car", ex.Message);
        }
    }

    private void SayItFailed(string title, string text)
    {
        _hub.SendToEveryPage(new RomErrorMessage(title, text));
        SendState(_hub.SendToEveryPage); // the page that asked may be showing an older one
    }
}
