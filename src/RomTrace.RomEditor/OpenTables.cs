namespace RomTrace.RomEditor;

/// <summary>
/// The tables open on the ROM tab, one tab each: which ones, in what order, and which is in front.
/// </summary>
/// <remarks>
/// It holds only names, exactly as the ROM or recipe writes them. It isn't safe to use from two
/// threads at once.
/// </remarks>
internal sealed class OpenTables
{
    /// <summary>
    /// The most tables that can be open at once, so the page stays quick and the row of tabs readable.
    /// </summary>
    public const int Most = 12;

    // The same names twice: in the order of their tabs, and in the order they were last in front,
    // with the one in front now at the end. So when that one closes, the next is always known.
    private readonly List<string> _inTabOrder = [];
    private readonly List<string> _lastInFront = [];

    /// <summary>
    /// The names in the order of their tabs: a copy, so it stays as it is when the tabs change.
    /// </summary>
    public List<string> Names => _inTabOrder.ToList();

    /// <summary>
    /// The table in front, or null when none is open.
    /// </summary>
    public string? Front => _lastInFront.LastOrDefault();

    public bool IsFull => _inTabOrder.Count >= Most;

    public bool Contains(string name) => _inTabOrder.Contains(name);

    /// <summary>
    /// Opens a table in a new tab at the end, and brings it to the front. One that's already
    /// open keeps its place, and is only brought to the front.
    /// </summary>
    public void Open(string name)
    {
        if (!Contains(name))
        {
            if (IsFull)
            {
                throw new InvalidOperationException($"{Most} tables are open, and that's the most there can be. Close one first.");
            }
            _inTabOrder.Add(name);
        }
        _lastInFront.Remove(name);
        _lastInFront.Add(name);
    }

    /// <summary>
    /// Closes a table. If it was in front, the one that was in front before it is again. Does
    /// nothing when the table isn't open.
    /// </summary>
    public void Close(string name)
    {
        _inTabOrder.Remove(name);
        _lastInFront.Remove(name);
    }

    /// <summary>
    /// Gives an open table its new name, where it is. If the new name is open in another tab
    /// already, the old name's tab closes instead, so a table never has two. Does nothing when
    /// the old name isn't open.
    /// </summary>
    public void Rename(string oldName, string newName)
    {
        if (oldName == newName)
        {
            return;
        }
        if (Contains(newName))
        {
            Close(oldName);
            return;
        }
        ReplaceIn(_inTabOrder, oldName, newName);
        ReplaceIn(_lastInFront, oldName, newName);
    }

    public void Clear()
    {
        _inTabOrder.Clear();
        _lastInFront.Clear();
    }

    private static void ReplaceIn(List<string> names, string oldName, string newName)
    {
        int place = names.IndexOf(oldName);
        if (place >= 0)
        {
            names[place] = newName;
        }
    }
}
