using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp;

/// <summary>
/// The folders the user lets the agent open ROMs from. Every path the agent gives is checked
/// here before anything else is done with it.
/// </summary>
public sealed class AllowedFolders
{
    // On Windows "Roms" and "roms" are one folder. On Linux, and some Macs, they're two.
    public static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // A folder like a whole drive could keep the agent waiting for minutes, so the search stops
    // after looking at this many files and folders.
    public const int MostLookedAt = 200_000;

    private readonly IReadOnlyList<string> _folders;
    private readonly int _mostLookedAt;

    /// <param name="folders">full paths, with no separator at the end</param>
    /// <param name="mostLookedAt">how many files and folders to look at when finding ROMs; a test gives a small number</param>
    public AllowedFolders(IReadOnlyList<string> folders, int mostLookedAt = MostLookedAt)
    {
        _mostLookedAt = mostLookedAt;
        _folders = folders;
    }

    public IReadOnlyList<string> Folders => _folders;

    /// <summary>
    /// Throws if the agent may not open this path. Gives it back ready to use, with this system's
    /// separators; a path that would need more tidying up than that is refused.
    /// </summary>
    public string Check(string path)
    {
        ThrowIfNoFolders();

        // Nothing up to the links may touch the disk. Only looking at \\server\share makes
        // Windows sign in to that server, and that could be a stranger's.
        path = WithThisSystemsSeparators(path);
        if (!Path.IsPathFullyQualified(path) || IsDevicePath(path) || path.Any(char.IsControl))
        {
            throw new ToolException("That isn't a full path. Give a ROM's path just as list_roms gives it.");
        }

        string? folder = FolderHolding(path);
        if (folder is null)
        {
            throw new ToolException($"That path is outside the folders the user allows, which are: {string.Join(", ", _folders)}.");
        }

        string insideFolder = path[WithSeparator(folder).Length..];
        ThrowIfNotPlain(insideFolder);
        if (!IsRomName(path))
        {
            throw new ToolException("Only .bin and .hex files can be opened.");
        }
        ThrowIfThroughALink(folder, insideFolder);
        ThrowIfSystemWouldChange(path);
        return path;
    }

    /// <summary>
    /// Every ROM file in the folders and their subfolders, in order of path. Links aren't
    /// followed, as they can lead out of the folders.
    /// </summary>
    /// <param name="stoppedEarly">true if there was too much in the folders to look at all of it</param>
    public List<FileInfo> FindRoms(out bool stoppedEarly)
    {
        ThrowIfNoFolders();

        // By path, as one allowed folder can be inside another.
        var found = new SortedDictionary<string, FileInfo>(StringComparer.FromComparison(PathComparison));
        var foldersToLookIn = new Stack<string>(_folders.Where(Directory.Exists));
        int lookedAt = 0;
        while (foldersToLookIn.TryPop(out string? folder))
        {
            foreach (FileSystemInfo item in ItemsIn(folder))
            {
                lookedAt++;
                if (lookedAt > _mostLookedAt)
                {
                    stoppedEarly = true;
                    return found.Values.ToList();
                }

                if (IsLink(item))
                {
                    continue;
                }
                if (item is DirectoryInfo)
                {
                    foldersToLookIn.Push(item.FullName);
                }
                else if (item is FileInfo file && IsRomName(file.Name))
                {
                    found[file.FullName] = file;
                }
            }
        }
        stoppedEarly = false;
        return found.Values.ToList();
    }

    /// <summary>
    /// Whether this is one of Windows' ways round the usual rules for paths, like \\?\C:\roms:
    /// "..", and the dots at the end of a name, mean something else in those.
    /// </summary>
    public static bool IsDevicePath(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }
        string start = WithThisSystemsSeparators(path);
        return start.StartsWith(@"\\?\", StringComparison.Ordinal) || start.StartsWith(@"\\.\", StringComparison.Ordinal) || start.StartsWith(@"\??\", StringComparison.Ordinal);
    }

    private void ThrowIfNoFolders()
    {
        if (_folders.Count == 0)
        {
            throw new ToolException("The user hasn't allowed any ROM folder. They can add --rom-folder and the folder's full path to the options RomTrace.Mcp is started with, in the agent app's MCP settings.");
        }
    }

    private static string WithThisSystemsSeparators(string path) =>
        OperatingSystem.IsWindows() ? path.Replace('/', '\\') : path;

    // The separator is part of it, so that C:\roms2 doesn't count as being in C:\roms. The
    // folder can be a whole drive, which ends in one already.
    private static string WithSeparator(string folder) =>
        Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;

    private string? FolderHolding(string path)
    {
        foreach (string folder in _folders)
        {
            if (path.StartsWith(WithSeparator(folder), PathComparison))
            {
                return folder;
            }
        }
        return null;
    }

    /// <summary>
    /// Throws if the text of the path shows it could lead to something other than it says. Only
    /// the text is looked at, never the disk.
    /// </summary>
    private static void ThrowIfNotPlain(string insideFolder)
    {
        foreach (string part in insideFolder.Split(Path.DirectorySeparatorChar))
        {
            bool isPlain = part is not ("" or "." or "..");
            if (OperatingSystem.IsWindows())
            {
                // After a colon comes a stream hidden in the file, which no folder list shows.
                // Windows takes off a dot or space at the end, and opens a device for its name.
                isPlain = isPlain && !part.Contains(':') && !part.EndsWith('.') && !part.EndsWith(' ') && !IsDeviceName(part);
            }
            if (!isPlain)
            {
                throw NotWrittenPlainly();
            }
        }
    }

    /// <summary>
    /// Throws if the system would change the path before using it, so that what was checked isn't
    /// what would be opened: Windows writes out a short name like LONGNA~1.BIN. It looks on the
    /// disk for that, so this comes after the links. Going through a link to a network place
    /// would make Windows sign in to that server.
    /// </summary>
    private static void ThrowIfSystemWouldChange(string path)
    {
        if (!string.Equals(Path.GetFullPath(path), path, PathComparison))
        {
            throw NotWrittenPlainly();
        }
    }

    private static ToolException NotWrittenPlainly() =>
        new("That path isn't written plainly: it has \"..\", a short name, a device's name, or something else that would have to be worked out. Give a ROM's path just as list_roms gives it.");

    /// <summary>
    /// Whether Windows takes this name for a device rather than a file: CON, or COM1, which can
    /// be a cable. It does whatever comes after a dot, so CON.bin is one too.
    /// </summary>
    private static bool IsDeviceName(string name)
    {
        string start = name.Split('.', ':')[0].TrimEnd(' ').ToUpperInvariant();
        if (start is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")
        {
            return true;
        }
        // Windows counts the small raised 1, 2 and 3 as digits here.
        return start.Length == 4 && (start.StartsWith("COM") || start.StartsWith("LPT")) && "0123456789\u00B9\u00B2\u00B3".Contains(start[3]);
    }

    /// <summary>
    /// Throws if the file, or a folder on the way to it, is a link, as it can lead out of the
    /// allowed folder. The allowed folder may be one itself: the user picked that.
    /// </summary>
    private static void ThrowIfThroughALink(string folder, string insideFolder)
    {
        string path = folder;
        foreach (string part in insideFolder.Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, part);
            if (IsLink(new FileInfo(path)))
            {
                throw new ToolException($"{path} is a link, and links aren't followed, as they can lead out of the folders the user allows.");
            }
        }
    }

    private static bool IsLink(FileSystemInfo item) =>
        item.Attributes.HasFlag(FileAttributes.ReparsePoint) && item.LinkTarget is not null;

    private static bool IsRomName(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension is ".bin" or ".hex";
    }

    private static IEnumerable<FileSystemInfo> ItemsIn(string folder)
    {
        var options = new EnumerationOptions
        {
            // A folder the user isn't allowed to read is passed over.
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
        };
        return new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options);
    }
}
