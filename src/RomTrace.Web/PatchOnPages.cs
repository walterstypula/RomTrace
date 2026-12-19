using RomTrace.PatchMaker;
using RomTrace.RomEditor;

namespace RomTrace.Web;

/// <summary>
/// Joins the patch maker to the pages: they show what patch the open ROM has and what can be
/// made, and send what the user asks for.
/// </summary>
internal sealed class PatchOnPages
{
    private readonly OpenRomPatch _patch;
    private readonly ClientHub _hub;

    // Held while the state is read and sent, so an older one can't be sent after a newer one.
    private readonly Lock _sending = new();

    public PatchOnPages(OpenRomPatch patch, ClientHub hub)
    {
        _patch = patch;
        _hub = hub;

        hub.AddCommands<PatchCommand>("patch.", Run);
        hub.PageJoined += SendState;
        patch.Changed += () => SendState(hub.SendToEveryPage);
    }

    private void SendState(Action<object> send)
    {
        lock (_sending)
        {
            send(_patch.State);
        }
    }

    // Nothing here is waited for: it queues behind any ROM command that's running, and this
    // page's next command mustn't wait for that. Each shows its own errors.
    private void Run(PatchCommand command)
    {
        switch (command.Type)
        {
            case "patch.look":
                _ = DoAsync(_patch.LookAsync, command, "Couldn't look at the patch");
                break;

            case "patch.make":
                _ = DoAsync(_patch.MakeAsync, command, "Couldn't make the patch");
                break;

            case "patch.takeOut":
                _ = DoAsync(_patch.TakeOutAsync, command, "Couldn't take the patch out");
                break;

            default:
                SayItFailed("Couldn't do that", $"There's no command called \"{command.Type}\".");
                break;
        }
    }

    private async Task DoAsync(Func<PatchCommand, Task> work, PatchCommand command, string titleIfItFails)
    {
        // On another thread: a file is read and a whole ROM compared before the first wait.
        try
        {
            await Task.Run(() => work(command));
        }
        catch (Exception ex)
        {
            // Nobody waits for this, so any error would be lost if it weren't shown here.
            SayItFailed(titleIfItFails, ex.Message);
        }
    }

    private void SayItFailed(string title, string text)
    {
        _hub.SendToEveryPage(new RomErrorMessage(title, text));
        SendState(_hub.SendToEveryPage); // the page that asked may be showing an older one
    }
}
