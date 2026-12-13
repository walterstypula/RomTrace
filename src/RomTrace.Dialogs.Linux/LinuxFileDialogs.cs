using Microsoft.Extensions.Logging;
using RomTrace.RomEditor;
using RomTrace.Settings;
using Tmds.DBus.Protocol;

namespace RomTrace.Dialogs.Linux;

/// <summary>
/// The Linux desktop's own Open, Save and folder windows. Only works on Linux, and only where
/// the desktop has a "portal" for picking files, as GNOME and KDE do.
/// </summary>
/// <remarks>
/// RomTrace has no windows of its own (it's a web server), so it asks the desktop to show them.
/// It does that over D-Bus, the messaging system Linux desktops are built on: it asks the file
/// chooser portal for a window, and the portal answers later, with a "Response" signal, once
/// the user has picked. That way the window is the desktop's own, whichever desktop it is, and
/// nothing has to be installed.
/// </remarks>
public sealed class LinuxFileDialogs : IFileDialogs
{
    private const string PortalName = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";
    private const string FileChooser = "org.freedesktop.portal.FileChooser";
    private const string RequestInterface = "org.freedesktop.portal.Request";

    // Picking a folder came in version 3 of the portal (2020). Without it, the Browse buttons
    // couldn't work, so an older portal counts as none.
    private const uint FolderPickingVersion = 3;

    // How long to wait at start-up for the desktop to say whether it has a portal.
    private static readonly TimeSpan HowLongToAsk = TimeSpan.FromSeconds(5);

    private LinuxFileDialogs()
    {
    }

    /// <summary>
    /// The windows, if this desktop can show them. Null if it can't, with the reason logged:
    /// RomTrace was started over SSH, there's no desktop, or the desktop has no file chooser portal.
    /// </summary>
    public static LinuxFileDialogs? IfAvailable(ILogger logger)
    {
        string? whyNot = WhyThereAreNoWindows();
        if (whyNot is not null)
        {
            logger.LogInformation("No file windows, so paths are typed instead: {Reason}", whyNot);
            return null;
        }
        return new LinuxFileDialogs();
    }

    // Null if the windows can be shown, or why not.
    private static string? WhyThereAreNoWindows()
    {
        // Over SSH, a window would open on the computer's own screen, where nobody may be, and
        // the user would wait for it for ever.
        if (Environment.GetEnvironmentVariable("SSH_CONNECTION") is not null)
        {
            return "RomTrace was started over SSH.";
        }
        if (Environment.GetEnvironmentVariable("DISPLAY") is null && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is null)
        {
            return "there's no desktop to show them on.";
        }

        DBusConnection? connection = null;
        try
        {
            connection = new DBusConnection(SessionBusAddress());
            uint version = FileChooserVersionAsync(connection).WaitAsync(HowLongToAsk).GetAwaiter().GetResult();
            if (version < FolderPickingVersion)
            {
                return $"the desktop's file chooser portal is version {version}, and picking a folder needs {FolderPickingVersion}.";
            }
            return null;
        }
        catch (Exception ex)
        {
            return $"the desktop has no file chooser portal ({ex.Message}).";
        }
        finally
        {
            // Also ends the question, if it was still waiting for an answer.
            connection?.Dispose();
        }
    }

    public string? PickRomToOpen(string? startFolder) =>
        Show("OpenFile", "Open a ROM", PortalRequest.Options(StartFolderOrNull(startFolder), suggestedName: null, pickFolder: false));

    public string? PickWhereToSave(string startFolder, string suggestedName) =>
        Show("SaveFile", "Save the ROM as", PortalRequest.Options(StartFolderOrNull(startFolder), suggestedName, pickFolder: false));

    public string? PickFolder(string? startFolder) =>
        Show("OpenFile", "Pick a folder", PortalRequest.Options(StartFolderOrNull(startFolder), suggestedName: null, pickFolder: true));

    // The windows are asked for in the way they must be, asynchronously, but the caller waits
    // for the user anyway, so this waits too. Nothing here needs a particular thread to carry
    // on, so waiting can't lock anything up; it just holds one thread until the user picks.
    private static string? Show(string method, string title, Dictionary<string, VariantValue> options) =>
        ShowAsync(method, title, options).GetAwaiter().GetResult();

    private static async Task<string?> ShowAsync(string method, string title, Dictionary<string, VariantValue> options)
    {
        using var connection = new DBusConnection(SessionBusAddress());
        await connection.ConnectAsync();
        // Asking anything starts the portal, if it had stopped. It has to be running before the
        // listening below starts, or the portal starting would look like the portal stopping.
        await FileChooserVersionAsync(connection);

        // The portal answers on a path made from RomTrace's name on D-Bus and a name for this
        // request. RomTrace picks that name, so it knows the path in advance and can start
        // listening before it asks: an answer that came quickly can't be missed.
        string requestName = "romtrace" + Guid.NewGuid().ToString("N");
        options["handle_token"] = VariantValue.String(requestName);
        string requestPath = PortalRequest.RequestPath(connection.UniqueName!, requestName);

        var answer = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
        // EmitAll: if the connection closes, the answer can't be read, or the portal stops (it
        // crashed, say), that's passed on too, so the wait below always ends. The portal is
        // named as the sender for that last one: it's how a stopped portal is noticed.
        using IDisposable listening = await connection.WatchSignalAsync(
            PortalName, requestPath, RequestInterface, "Response",
            (Message message, object? state) => ReadResponse(message),
            notification =>
            {
                if (notification.HasValue)
                {
                    answer.TrySetResult(notification.Value);
                }
                else if (notification.IsCompletion)
                {
                    answer.TrySetException(notification.CompletionReason);
                }
            },
            ObserverFlags.EmitAll, false, null);

        await connection.CallMethodAsync(WindowRequest(connection, method, title, options));
        Response response = await answer.Task;
        return PortalRequest.PathFromResponse(response.HowItEnded, response.Results);
    }

    // The Response signal: a number saying how the window ended, then what was picked.
    private sealed record Response(uint HowItEnded, Dictionary<string, VariantValue> Results);

    private static Response ReadResponse(Message message)
    {
        Reader reader = message.GetBodyReader();
        uint howItEnded = reader.ReadUInt32();
        return new Response(howItEnded, reader.ReadDictionaryOfStringToVariantValue());
    }

    private static MessageBuffer WindowRequest(DBusConnection connection, string method, string title, Dictionary<string, VariantValue> options)
    {
        using MessageWriter writer = connection.GetMessageWriter();
        // "ssa{sv}": the parent window (none, as RomTrace has no window), the title, and the options.
        writer.WriteMethodCallHeader(PortalName, PortalPath, FileChooser, method, "ssa{sv}", MessageFlags.None);
        writer.WriteString("");
        writer.WriteString(title);
        writer.WriteDictionary(options);
        return writer.CreateMessage();
    }

    // Connects first, if the connection isn't yet.
    private static async Task<uint> FileChooserVersionAsync(DBusConnection connection)
    {
        if (connection.UniqueName is null)
        {
            await connection.ConnectAsync();
        }
        return await connection.CallMethodAsync(
            VersionRequest(connection),
            (Message message, object? state) => PortalRequest.Unwrap(message.GetBodyReader().ReadVariantValue()).GetUInt32(),
            null);
    }

    private static MessageBuffer VersionRequest(DBusConnection connection)
    {
        using MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(PortalName, PortalPath, "org.freedesktop.DBus.Properties", "Get", "ss", MessageFlags.None);
        writer.WriteString(FileChooser);
        writer.WriteString("version");
        return writer.CreateMessage();
    }

    // The desktop session's D-Bus. A program started outside a desktop, over SSH say, has none.
    private static string SessionBusAddress() =>
        DBusAddress.Session ?? throw new InvalidOperationException("There's no desktop session to show a window in.");

    // A folder that has gone, or was typed wrongly, gives null: the window starts in the usual place.
    private static string? StartFolderOrNull(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }
        string path = AppSettings.ExpandPath(folder);
        return Directory.Exists(path) ? path : null;
    }
}
