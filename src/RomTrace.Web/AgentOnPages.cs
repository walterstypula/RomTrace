using RomTrace.AgentRom;
using RomTrace.RomEditor;

namespace RomTrace.Web;

/// <summary>
/// Joins the switch that lets an AI agent work on the open ROM to the pages: they turn it on and
/// off, and show whether it's on. With no page to show it, it goes off.
/// </summary>
internal sealed class AgentOnPages
{
    private readonly AgentAccess _access;
    private readonly ClientHub _hub;

    // Held while the switch is read and sent, so an older state can't be sent after a newer one.
    private readonly Lock _sending = new();

    public AgentOnPages(AgentAccess access, ClientHub hub)
    {
        _access = access;
        _hub = hub;
        hub.AddCommands<AgentCommand>("agent.", Run);
        hub.PageJoined += SendState;
        // Any page, as there's no telling which one the user was watching.
        hub.PageClosed += () => access.TurnOff("RomTrace's page was closed or reloaded, or RomTrace itself closed.");
        access.Changed += () => SendState(hub.SendToEveryPage);
    }

    private void SendState(Action<object> send)
    {
        lock (_sending)
        {
            send(_access.State);
        }
    }

    private void Run(AgentCommand command)
    {
        try
        {
            _access.Run(command);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _hub.SendToEveryPage(new RomErrorMessage("Couldn't change the AI agent switch", ex.Message));
            SendState(_hub.SendToEveryPage); // the page may show it as the user wanted it
        }
    }
}
