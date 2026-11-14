using System.Text;
using Tmds.DBus.Protocol;

namespace RomTrace.Dialogs.Linux;

/// <summary>
/// What goes into a request to the file chooser portal, and what its answer means. None of it
/// needs Linux, so the tests can check it anywhere.
/// </summary>
internal static class PortalRequest
{
    // How a window ended, in the portal's Response signal.
    private const uint Picked = 0;
    private const uint Cancelled = 1;

    private const string FileScheme = "file://";

    /// <param name="startFolder">the folder to start in, or null for the usual one</param>
    /// <param name="suggestedName">the file name to start with, for saving; or null</param>
    /// <param name="pickFolder">true to pick a folder, not a file</param>
    public static Dictionary<string, VariantValue> Options(string? startFolder, string? suggestedName, bool pickFolder)
    {
        var options = new Dictionary<string, VariantValue>();
        if (startFolder is not null)
        {
            // The portal takes a folder as bytes, ending with a 0, not as text.
            byte[] path = Encoding.UTF8.GetBytes(startFolder + '\0');
            options["current_folder"] = VariantValue.Array(path);
        }
        if (suggestedName is not null)
        {
            options["current_name"] = VariantValue.String(suggestedName);
        }
        if (pickFolder)
        {
            options["directory"] = VariantValue.Bool(true);
        }
        else
        {
            options["filters"] = RomFileFilters();
        }
        return options;
    }

    // The choices in the window's list of file types: ROM files first, then everything. Each is
    // a name and its patterns, and the 0 before a pattern says it's a pattern like "*.bin".
    private static VariantValue RomFileFilters()
    {
        var romFiles = new Array<Struct<uint, string>> { Struct.Create(0u, "*.bin"), Struct.Create(0u, "*.hex") };
        var allFiles = new Array<Struct<uint, string>> { Struct.Create(0u, "*") };
        var filters = new Array<Struct<string, Array<Struct<uint, string>>>>
        {
            Struct.Create("ROM files", romFiles),
            Struct.Create("All files", allFiles),
        };
        return filters.AsVariantValue();
    }

    /// <summary>
    /// Where the portal sends its answer: a path made from RomTrace's unique name on D-Bus (like
    /// ":1.42", without the colon and with _ for each dot) and the name RomTrace gave the request.
    /// </summary>
    public static string RequestPath(string uniqueName, string requestName)
    {
        string sender = uniqueName.TrimStart(':').Replace('.', '_');
        return $"/org/freedesktop/portal/desktop/request/{sender}/{requestName}";
    }

    /// <summary>
    /// The path picked, from the portal's answer, or null if the user cancelled.
    /// </summary>
    public static string? PathFromResponse(uint response, Dictionary<string, VariantValue> results)
    {
        if (response == Cancelled)
        {
            return null;
        }
        if (response != Picked)
        {
            throw new InvalidOperationException("The desktop closed the window before anything was picked.");
        }

        // What was picked comes as a list of addresses, like "file:///home/me/my%20rom.bin".
        if (!results.TryGetValue("uris", out VariantValue uris))
        {
            return null;
        }
        string[] picked = Unwrap(uris).GetArray<string>();
        return picked.Length == 0 ? null : PathFromUri(picked[0]);
    }

    /// <summary>
    /// The path in a file address: "file:///home/me/my%20rom.bin" is "/home/me/my rom.bin".
    /// </summary>
    public static string PathFromUri(string uri)
    {
        if (!uri.StartsWith(FileScheme, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The desktop picked \"{uri}\", which isn't a file on this computer.");
        }
        return Uri.UnescapeDataString(uri.Substring(FileScheme.Length));
    }

    /// <summary>
    /// A D-Bus value can come wrapped in another, a "variant". This gives what's inside.
    /// </summary>
    public static VariantValue Unwrap(VariantValue value)
    {
        while (value.Type == VariantValueType.Variant)
        {
            value = value.GetVariantValue();
        }
        return value;
    }
}
