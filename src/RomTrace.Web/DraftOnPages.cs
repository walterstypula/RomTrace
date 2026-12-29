using RomTrace.PatchDataFinder;
using RomTrace.PatchMaker;
using RomTrace.RomEditor;
using RomTrace.Session;

namespace RomTrace.Web;

/// <summary>
/// Joins drafting a patch data file to the pages: they send what the user asks for, and show the
/// answers. It also hands over the connected car's ROM ID.
/// </summary>
internal sealed class DraftOnPages
{
    private readonly OpenRomDraft _draft;
    private readonly OpenRomPatch _patch;
    private readonly ClientHub _hub;

    private volatile string? _carRomId; // set and read on different threads

    public DraftOnPages(OpenRomDraft draft, OpenRomPatch patch, LoggerSession session, ClientHub hub)
    {
        _draft = draft;
        _patch = patch;
        _hub = hub;

        session.Send += FollowCar;
        hub.AddCommands<PatchDraftCommand>("patchDraft.", Run);
    }

    private void FollowCar(UiMessage message)
    {
        if (message is StateMessage state)
        {
            _carRomId = state.CarRomId;
        }
    }

    // Nothing here is waited for: it can take seconds, and this page's next command mustn't wait
    // for that. Each shows its own errors.
    private void Run(PatchDraftCommand command)
    {
        switch (command.Type)
        {
            case "patchDraft.look":
                _ = DoAsync(() => LookAsync(command), "Couldn't see if a draft can be made");
                break;

            case "patchDraft.make":
                _ = DoAsync(() => MakeAsync(command), "Couldn't look at the new draft");
                break;

            case "patchDraft.checked":
                _ = SayCheckedAsync(command);
                break;

            default:
                _hub.SendToEveryPage(new RomErrorMessage("Couldn't do that", $"There's no command called \"{command.Type}\"."));
                break;
        }
    }

    private async Task LookAsync(PatchDraftCommand command)
    {
        _hub.SendToEveryPage(await _draft.LookAsync(command, _carRomId));
    }

    private async Task MakeAsync(PatchDraftCommand command)
    {
        PatchDraftResultMessage result = await _draft.MakeAsync(command);
        _hub.SendToEveryPage(result);
        if (result.File != "")
        {
            await LookAtFileAsync(command); // so the patch can be made straight away
        }
    }

    private async Task SayCheckedAsync(PatchDraftCommand command)
    {
        await DoAsync(() => _draft.SayCheckedAsync(command), "Couldn't take the checks out of the patch data file");
        // Also after an error: the page may be showing an older list.
        await DoAsync(() => LookAtFileAsync(command), "Couldn't look at the patch data file");
    }

    // The pages are then sent what's in the file now.
    private Task LookAtFileAsync(PatchDraftCommand command) => _patch.LookAsync(new PatchCommand("patch.look", command.RomNumber));

    private async Task DoAsync(Func<Task> work, string titleIfItFails)
    {
        // On another thread: a whole ROM is looked through, and files are read and written.
        try
        {
            await Task.Run(work);
        }
        catch (Exception ex)
        {
            // Nobody waits for this, so any error would be lost if it weren't shown here.
            _hub.SendToEveryPage(new RomErrorMessage(titleIfItFails, ex.Message));
        }
    }
}
