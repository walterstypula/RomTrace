using System.Text.Json;

namespace SsmLogger.Profiles;

/// <summary>
/// A template: a list of ticked parameters, saved so they don't have to be ticked again. Each
/// entry is a parameter's key, as SsmLogger.Core makes them. Keys don't have addresses in them,
/// so one template works on any car: each car's own addresses are looked up when it connects.
/// </summary>
public sealed class LogProfile
{
    public List<string> Parameters { get; set; } = [];
}

/// <summary>
/// Where profiles are kept: a folder with a JSON file per profile, like "Track day.json", and
/// "last-used.txt", which says which profile was loaded or saved last. Profiles only change when
/// the user saves to one or deletes one.
/// </summary>
public sealed class ProfileStore(string folder)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, // easy to read and edit by hand
    };

    // Windows reserves these as device names, so they can't be file names there (whatever the
    // extension). Refused everywhere, so a profile can be copied to any computer. Windows also
    // counts COM and LPT followed by a superscript ¹, ² or ³.
    private static readonly string[] ReservedNames =
    [
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        "LPT¹", "LPT²", "LPT³",
    ];

    private string LastUsedPath => Path.Combine(folder, "last-used.txt");

    /// <summary>
    /// The profiles, in alphabetical order. Empty if the folder can't be read: this is asked for
    /// every time the page is updated, so it mustn't fail.
    /// </summary>
    public List<string> Names()
    {
        try
        {
            return ReadNames();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// The name a profile is saved under, if there's one called <paramref name="name"/> with any
    /// mix of capitals: file names on Windows and macOS ignore case, so "track day" and
    /// "Track day" are the same file. Null if there isn't one. Throws if the folder can't be
    /// read, so that isn't mistaken for "no such profile".
    /// </summary>
    public string? FindName(string name)
    {
        foreach (string saved in ReadNames())
        {
            if (string.Equals(saved, name, StringComparison.OrdinalIgnoreCase))
            {
                return saved;
            }
        }

        return null;
    }

    private List<string> ReadNames()
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        string[] files = Directory.GetFiles(folder, "*.json");
        var names = new List<string>();
        foreach (string file in files)
        {
            // Only names SsmLogger can load are listed. A file someone named by hand, like
            // "v1.2 track.json", would show up but fail when picked.
            string name = Path.GetFileNameWithoutExtension(file);
            if (CheckName(name) is null)
            {
                names.Add(name);
            }
        }

        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    /// <summary>
    /// A profile, or null if there isn't one with that name.
    /// </summary>
    public LogProfile? Load(string name)
    {
        string path = PathOf(name);
        if (!File.Exists(path))
        {
            return null;
        }

        string json = File.ReadAllText(path);
        LogProfile profile = JsonSerializer.Deserialize<LogProfile>(json, JsonOptions)
            ?? throw new JsonException($"{path} has no profile in it.");

        // A hand edit can leave "parameters": null, which the JSON reader allows. Treat it as a
        // broken file, which the user is told about, rather than failing later.
        if (profile.Parameters is null)
        {
            throw new JsonException($"{path} has no parameters list.");
        }

        // The same goes for an empty or null entry in the list: it isn't a parameter, and code
        // that checks what a key starts with would fail on it.
        foreach (string key in profile.Parameters)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new JsonException($"{path} has an empty entry in its parameters list.");
            }
        }

        return profile;
    }

    public void Save(string name, LogProfile profile)
    {
        Directory.CreateDirectory(folder);
        WriteSafely(PathOf(name), JsonSerializer.Serialize(profile, JsonOptions));
    }

    public void Delete(string name) => File.Delete(PathOf(name));

    /// <summary>
    /// The profile loaded or saved last, which SsmLogger starts with. Null if there isn't one,
    /// or it has been deleted since.
    /// </summary>
    public string? LastUsed()
    {
        if (!File.Exists(LastUsedPath))
        {
            return null;
        }

        string name = File.ReadAllText(LastUsedPath).Trim();
        return FindName(name);
    }

    /// <summary>
    /// Remembers which profile was loaded or saved last. Null forgets it.
    /// </summary>
    public void SetLastUsed(string? name)
    {
        if (name is null)
        {
            File.Delete(LastUsedPath); // does nothing if it isn't there
            return;
        }

        Directory.CreateDirectory(folder);
        WriteSafely(LastUsedPath, name);
    }

    /// <summary>
    /// What's wrong with a name for a new profile, or null if it's fine. The name becomes a file
    /// name, so it can't have anything a file name can't have on Windows, macOS or Linux.
    /// </summary>
    public static string? CheckName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Type a name for the profile.";
        }

        // The same list on every computer (Path.GetInvalidFileNameChars has fewer on macOS and
        // Linux), so a profile made on one can be copied to another.
        const string notAllowed = "\\/:*?\"<>|.";
        bool hasBadCharacter = false;
        foreach (char c in name)
        {
            if (notAllowed.Contains(c) || char.IsControl(c))
            {
                hasBadCharacter = true;
            }
        }

        if (name != name.Trim() || hasBadCharacter)
        {
            return "A profile name can't start or end with a space, or have any of these in it: . \\ / : * ? \" < > |";
        }

        foreach (string reserved in ReservedNames)
        {
            if (string.Equals(name, reserved, StringComparison.OrdinalIgnoreCase))
            {
                return $"\"{name}\" can't be used as a name: Windows keeps it for itself.";
            }
        }

        return null;
    }

    // The file for a profile. The name comes from the page, so check it: a name like
    // "..\..\something" mustn't reach a file outside the profiles folder.
    private string PathOf(string name)
    {
        string? problem = CheckName(name);
        if (problem is not null)
        {
            throw new ArgumentException(problem, nameof(name));
        }

        return Path.Combine(folder, name + ".json");
    }

    /// <summary>
    /// Writes a file so that it's never left half-written: the text goes to a temporary file
    /// first, which then replaces the real one in one step. A laptop in a car can lose power at
    /// any moment; then the old file is still there, whole.
    /// </summary>
    private static void WriteSafely(string path, string text)
    {
        string temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(text);
            writer.Flush();
            // Windows and Linux can keep written data in memory for a while, and do the rename
            // below first. Losing power then would leave an empty file. So make sure the text
            // is on the disk before the temporary file replaces the real one.
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
