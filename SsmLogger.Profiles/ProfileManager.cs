namespace SsmLogger.Profiles;

/// <summary>
/// Which parameters are ticked, and the profiles (templates) they can be saved to and loaded from.
/// </summary>
/// <remarks>
/// Ticking only changes what's ticked now: nothing is saved until the user saves to a profile.
/// What's ticked lasts while SsmLogger runs, through disconnects and reconnects. SsmLogger
/// starts with the ticks of the profile used last. Methods that read or write files throw if
/// that fails; LoggerSession tells the user.
/// </remarks>
public sealed class ProfileManager(string folder)
{
    private readonly ProfileStore _store = new(folder);
    private readonly HashSet<string> _ticked = [];

    /// <summary>
    /// The keys of the ticked parameters. Can include ones nothing connected has, like a
    /// device's values before it's connected: they show once it is.
    /// </summary>
    public IReadOnlySet<string> Ticked => _ticked;

    /// <summary>
    /// The profile loaded or saved last, to show in the list. Null if none.
    /// </summary>
    public string? CurrentProfile { get; private set; }

    /// <summary>
    /// The profiles, in alphabetical order.
    /// </summary>
    public List<string> Names() => _store.Names();

    /// <summary>
    /// Ticks what the profile used last has, when SsmLogger starts. Nothing is connected yet, so
    /// all of it is ticked; connecting unticks what the car doesn't have (see LoggerSession).
    /// </summary>
    public void LoadLastUsed()
    {
        string? name = _store.LastUsed();
        if (name is null)
        {
            return; // never saved one, or it has been deleted: start with nothing ticked
        }

        LogProfile? profile = _store.Load(name);
        if (profile is not null)
        {
            _ticked.UnionWith(profile.Parameters);
            CurrentProfile = name;
        }
    }

    public void Tick(string key, bool on)
    {
        if (on)
        {
            _ticked.Add(key);
        }
        else
        {
            _ticked.Remove(key);
        }
    }

    /// <summary>
    /// Ticks what a profile has, instead of what's ticked now. Returns the profile, or null if
    /// there isn't one with that name. The profile itself doesn't change.
    /// </summary>
    /// <param name="canTickNow">
    /// Which of the profile's parameters to tick. LoggerSession leaves out ones the connected
    /// ECU doesn't have. The profile keeps them, for a car that has them.
    /// </param>
    public LogProfile? Load(string name, Func<string, bool> canTickNow)
    {
        // Only names that are saved: a made-up name never reaches the file system.
        string? savedName = _store.FindName(name);
        if (savedName is null)
        {
            return null;
        }

        LogProfile? profile = _store.Load(savedName);
        if (profile is null)
        {
            return null;
        }

        _ticked.Clear();
        foreach (string key in profile.Parameters)
        {
            if (canTickNow(key))
            {
                _ticked.Add(key);
            }
        }

        CurrentProfile = savedName;
        return profile;
    }

    /// <summary>
    /// Saves what's ticked as a profile. A profile with that name (with any mix of capitals) is
    /// replaced, and keeps its name as it was. Check the name with
    /// <see cref="ProfileStore.CheckName"/> first: a bad one throws.
    /// </summary>
    public void Save(string name)
    {
        string savedName = _store.FindName(name) ?? name;
        var profile = new LogProfile { Parameters = _ticked.Order(StringComparer.Ordinal).ToList() };
        _store.Save(savedName, profile);
        CurrentProfile = savedName;
    }

    /// <summary>
    /// Deletes a profile. Returns false if there isn't one with that name. What's ticked doesn't
    /// change.
    /// </summary>
    public bool Delete(string name)
    {
        string? savedName = _store.FindName(name);
        if (savedName is null)
        {
            // Maybe it was deleted by hand. If it's the one shown in the list, stop showing it,
            // so the list matches the files.
            if (string.Equals(CurrentProfile, name, StringComparison.OrdinalIgnoreCase))
            {
                CurrentProfile = null;
            }

            return false;
        }

        _store.Delete(savedName);
        if (CurrentProfile == savedName)
        {
            CurrentProfile = null;
        }

        return true;
    }

    /// <summary>
    /// Remembers <see cref="CurrentProfile"/>, so SsmLogger starts with it next time (or with
    /// nothing ticked, if it's null). Call it after Load, Save and Delete. It's a step of its own
    /// so that if it fails, the caller can say just that: the load, save or delete still worked.
    /// </summary>
    public void RememberCurrentProfile()
    {
        _store.SetLastUsed(CurrentProfile);
    }
}
