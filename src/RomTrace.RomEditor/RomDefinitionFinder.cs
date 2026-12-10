using System.Text;

namespace RomTrace.RomEditor;

/// <summary>
/// The definition found for a ROM.
/// </summary>
/// <param name="File">the definition file, relative to the definition folder, e.g. "metric\ecu_defs.json"</param>
/// <param name="Chain">the ROM's definition first, then the base it builds on, and so on</param>
/// <param name="AlsoMatching">other definition files that have this ROM too, which weren't used</param>
/// <param name="Format">the name of the format the definition file is in, like "RomTrace JSON"</param>
/// <param name="Unreadable">definition files in the folder that couldn't be read or used, and why</param>
public sealed record FoundDefinition(
    string File,
    IReadOnlyList<DefinitionRom> Chain,
    IReadOnlyList<string> AlsoMatching,
    string Format,
    IReadOnlyList<UnreadableFile> Unreadable)
{
    public DefinitionRomId RomId => Chain[0].RomId!;

    /// <summary>
    /// The kind of ECU, from the ROM's own memModel, or failing that, the first base's that has
    /// one. It's never guessed from the ROM's size or bytes.
    /// </summary>
    public EcuKind EcuKind
    {
        get
        {
            foreach (DefinitionRom rom in Chain)
            {
                string? memModel = rom.RomId?.MemModel;
                if (!string.IsNullOrWhiteSpace(memModel))
                {
                    return EcuKinds.FromMemModel(memModel);
                }
            }
            return EcuKind.Unknown;
        }
    }

    /// <summary>
    /// The flashing tool's checksum code the definition names, like "subarudbw", from the ROM's
    /// own ID, or failing that, the first base's that has one. Null if none does.
    /// </summary>
    public string? ChecksumModule
    {
        get
        {
            foreach (DefinitionRom rom in Chain)
            {
                string? checksumModule = rom.RomId?.ChecksumModule;
                if (!string.IsNullOrWhiteSpace(checksumModule))
                {
                    return checksumModule.Trim();
                }
            }
            return null;
        }
    }
}

/// <summary>
/// A definition file that couldn't be read, or was read but can't be used.
/// </summary>
/// <param name="File">the file, relative to the definitions folder</param>
/// <param name="Problem">what's wrong with it</param>
public sealed record UnreadableFile(string File, string Problem);

/// <summary>
/// The definitions folder has nothing for this ROM, or something about it is wrong.
/// </summary>
public sealed class RomDefinitionException : Exception
{
    public RomDefinitionException(string message)
        : base(message)
    {
    }

    /// <param name="message">what went wrong</param>
    /// <param name="unreadable">the definition files that couldn't be read, which the message names only some of</param>
    public RomDefinitionException(string message, IReadOnlyList<UnreadableFile> unreadable)
        : base(message)
    {
        Unreadable = unreadable;
    }

    /// <param name="message">what went wrong</param>
    /// <param name="unreadable">the definition files that couldn't be read, which the message names only some of</param>
    /// <param name="innerException">the error this one adds to, kept so the log shows where it came from</param>
    public RomDefinitionException(string message, IReadOnlyList<UnreadableFile> unreadable, Exception innerException)
        : base(message, innerException)
    {
        Unreadable = unreadable;
    }

    /// <summary>
    /// Every definition file that couldn't be read or used in the search, so all of them can be
    /// written to the log. Empty if there were none, or the search didn't get that far.
    /// </summary>
    public IReadOnlyList<UnreadableFile> Unreadable { get; } = [];
}

/// <summary>
/// Finds the definition for a ROM in a folder of definition files, in any of the formats it's
/// given.
/// </summary>
/// <remarks>
/// A ROM is recognised by its ID: each definition says where in the .bin file to look, and
/// what text should be there. When several files have the ROM, the format that comes first in
/// the list wins, and within a format the first file: files in the folder itself come before
/// files in subfolders, and otherwise they go in name order.
///
/// A base the ROM builds on is looked for only in files of the ROM's own format, nearest
/// first: the ROM's file, then its folder and that folder's subfolders, then the folder above
/// and its subfolders, and so on up to the definitions folder. Two sets of definitions (one in
/// metric units, one in US units, say) can each have a base with the same name, and each ROM
/// must get its own set's.
///
/// Reading every file each time would be slow (there can be over a hundred megabytes of
/// them), so it remembers each file's format and ROM IDs, and reads a file again only when it
/// changes.
/// </remarks>
public sealed class RomDefinitionFinder
{
    /// <summary>
    /// The most definition files a folder may hold. Real sets are about a thousand files; a
    /// folder with many more is most likely the wrong one (the user's home folder, say), and
    /// looking through it all could take minutes.
    /// </summary>
    public const int MostFiles = 5000;

    // How many unreadable files, or other files with the ROM, a message names. The rest are
    // only counted, so the message stays short.
    private const int FilesNamed = 3;

    // The kinds of file that can hold definitions. Each format then says which are its own.
    private static readonly string[] DefinitionFileExtensions = [".json", ".xml"];

    private readonly IReadOnlyList<IRomDefinitionFormat> _formats;

    // For each file: when it last changed, its size, its format and its ROMs' IDs.
    private readonly Dictionary<string, IndexedFile> _index = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="formats">the formats to read, the preferred one first</param>
    public RomDefinitionFinder(IReadOnlyList<IRomDefinitionFormat> formats)
    {
        _formats = formats;
    }

    public FoundDefinition Find(string folder, byte[] image)
    {
        if (!Directory.Exists(folder))
        {
            throw new RomDefinitionException(
                $"There's no ECU definitions folder {folder}. Pick the folder that holds your ECU definitions in Settings.");
        }

        // A full path, so the folders above a ROM's file can be walked up to this one.
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        ForgetFilesThatCouldntBeRead();
        List<string> files = FilesWithAFormat(folder);
        if (files.Count == 0)
        {
            throw new RomDefinitionException(
                $"There are no definition files in {folder} that RomTrace can read. It reads {FormatNames()} definitions.");
        }

        List<UnreadableFile> unreadable = UnreadableFiles(folder, files);
        List<MatchingRom> matching = MatchingRoms(files, image);
        if (matching.Count == 0)
        {
            ThrowIfOnlyAnUnusableFileHasIt(folder, files, image, unreadable);
            throw new RomDefinitionException(
                $"None of the definitions in {folder} has this ROM's ID.{UnreadableSentence(unreadable)}", unreadable);
        }

        MatchingRom chosen = matching[0];
        IReadOnlyList<DefinitionRom> chain;
        try
        {
            chain = chosen.Format.LoadChain(
                chosen.File, chosen.XmlId, baseId => NearestFileWithRom(folder, files, chosen, baseId));
        }
        catch (RomDefinitionException ex) when (unreadable.Count > 0)
        {
            // A missing base may be in a file that couldn't be read, so the user is told about those.
            throw new RomDefinitionException(ex.Message + UnreadableSentence(unreadable), unreadable, ex);
        }

        var alsoMatching = new List<string>();
        for (int i = 1; i < matching.Count; i++)
        {
            alsoMatching.Add(Path.GetRelativePath(folder, matching[i].File));
        }
        return new FoundDefinition(Path.GetRelativePath(folder, chosen.File), chain, alsoMatching, chosen.Format.Name, unreadable);
    }

    /// <summary>
    /// A sentence naming the first few files that couldn't be read, and how many more there
    /// are, or "" if there are none. It starts with a space, to go after another sentence.
    /// </summary>
    public static string UnreadableSentence(IReadOnlyList<UnreadableFile> unreadable)
    {
        if (unreadable.Count == 0)
        {
            return "";
        }

        var names = new List<string>();
        foreach (UnreadableFile file in unreadable)
        {
            names.Add(file.File);
        }
        string files = unreadable.Count == 1 ? "1 definition file" : $"{unreadable.Count} definition files";
        return $" Passed over {files} that couldn't be read or used: {NameSome(names)} (RomTrace's own log says why).";
    }

    /// <summary>
    /// The first few names, then how many more there are: "a.xml, b.xml, c.xml and 2 more".
    /// </summary>
    public static string NameSome(IReadOnlyList<string> names)
    {
        var named = new List<string>();
        for (int i = 0; i < names.Count && i < FilesNamed; i++)
        {
            named.Add(names[i]);
        }

        int more = names.Count - named.Count;
        if (more > 0)
        {
            return $"{string.Join(", ", named)} and {more} more";
        }
        if (named.Count <= 1)
        {
            return string.Join("", named);
        }
        string last = named[^1];
        named.RemoveAt(named.Count - 1);
        return $"{string.Join(", ", named)} and {last}";
    }

    // The names of the formats, for a message: "RomTrace JSON, RomRaider and EcuFlash".
    private string FormatNames()
    {
        var names = new List<string>();
        foreach (IRomDefinitionFormat format in _formats)
        {
            names.Add(format.Name);
        }
        return NameSome(names);
    }

    /// <summary>
    /// Every file that has this ROM and can be used, the preferred one first: by the order of
    /// the formats, then by the order of the files.
    /// </summary>
    private List<MatchingRom> MatchingRoms(List<string> files, byte[] image)
    {
        var matching = new List<MatchingRom>();
        foreach (IRomDefinitionFormat format in _formats)
        {
            foreach (string file in files)
            {
                IndexedFile indexed = Indexed(file);
                // A file with a problem is passed over, so another file that has this ROM too
                // can still be used.
                if (indexed.Format != format || indexed.Roms.Problem is not null)
                {
                    continue;
                }

                DefinitionRomId? romId = ThisRomIn(indexed.Roms, image);
                if (romId is not null)
                {
                    matching.Add(new MatchingRom(file, format, romId.XmlId!));
                }
            }
        }
        return matching;
    }

    /// <summary>
    /// The files that couldn't be read, or were read but can't be used, in file order.
    /// </summary>
    /// <remarks>
    /// Worked out afresh in every search, from that search's files, so a file that's been
    /// fixed or deleted since isn't named, and one from another folder never is.
    /// </remarks>
    private List<UnreadableFile> UnreadableFiles(string folder, List<string> files)
    {
        var unreadable = new List<UnreadableFile>();
        foreach (string file in files)
        {
            string? problem = Indexed(file).Roms.Problem;
            if (problem is not null)
            {
                unreadable.Add(new UnreadableFile(Path.GetRelativePath(folder, file), problem));
            }
        }
        return unreadable;
    }

    /// <summary>
    /// When no file that can be used has the ROM, but one that can't be used has it, the
    /// user is told what's wrong with that one, not just that there's nothing for the ROM.
    /// </summary>
    /// <param name="unreadable">every file that couldn't be read or used, so they can all be logged</param>
    private void ThrowIfOnlyAnUnusableFileHasIt(string folder, List<string> files, byte[] image, List<UnreadableFile> unreadable)
    {
        foreach (string file in files)
        {
            FileRoms roms = Indexed(file).Roms;
            if (roms.Problem is not null && ThisRomIn(roms, image) is not null)
            {
                throw new RomDefinitionException($"{Path.GetRelativePath(folder, file)}: {roms.Problem}", unreadable);
            }
        }
    }

    /// <summary>
    /// The nearest file of the ROM's format that has a base with this ID, or null if none has:
    /// the ROM's own file, then its folder (with its subfolders), then each folder above it in
    /// turn, up to the definitions folder.
    /// </summary>
    private string? NearestFileWithRom(string folder, List<string> files, MatchingRom rom, string baseId)
    {
        if (HasUsableRom(rom.File, rom.Format, baseId))
        {
            return rom.File;
        }

        string searchFolder = Path.GetDirectoryName(rom.File)!;
        while (true)
        {
            string? file = FirstFileWithRomInside(searchFolder, files, rom.Format, baseId);
            if (file is not null)
            {
                return file;
            }

            string? folderAbove = Path.GetDirectoryName(searchFolder);
            if (string.Equals(searchFolder, folder, StringComparison.OrdinalIgnoreCase) || folderAbove is null)
            {
                return null;
            }
            searchFolder = folderAbove;
        }
    }

    /// <summary>
    /// The first file of this format, anywhere inside the folder, that has a ROM with this ID.
    /// The files are in order already: a folder's own files come before its subfolders'.
    /// </summary>
    private string? FirstFileWithRomInside(string searchFolder, List<string> files, IRomDefinitionFormat format, string xmlId)
    {
        string start = Path.EndsInDirectorySeparator(searchFolder) ? searchFolder : searchFolder + Path.DirectorySeparatorChar;
        foreach (string file in files)
        {
            if (file.StartsWith(start, StringComparison.OrdinalIgnoreCase) && HasUsableRom(file, format, xmlId))
            {
                return file;
            }
        }
        return null;
    }

    /// <summary>
    /// True if the file is in this format, can be used, and has a ROM with this ID.
    /// </summary>
    private bool HasUsableRom(string file, IRomDefinitionFormat format, string xmlId)
    {
        IndexedFile indexed = Indexed(file);
        // A file with a problem (like one in a newer layout) is passed over, so a base in a
        // file that can be used is found instead.
        if (indexed.Format != format || indexed.Roms.Problem is not null)
        {
            return false;
        }
        foreach (DefinitionRomId romId in indexed.Roms.RomIds)
        {
            if (DefinitionChain.SameId(romId.XmlId, xmlId))
            {
                return true;
            }
        }
        return false;
    }

    // The ID in the list that's this ROM's, or null if none is.
    private static DefinitionRomId? ThisRomIn(FileRoms roms, byte[] image)
    {
        foreach (DefinitionRomId romId in roms.RomIds)
        {
            if (IsThisRom(romId, image))
            {
                return romId;
            }
        }
        return null;
    }

    /// <summary>
    /// Every definition file in the folder that one of the formats can read: the folder's own
    /// files first, then subfolders', each in name order. Files no format reads, like a logger
    /// XML file, are left out.
    /// </summary>
    /// <exception cref="RomDefinitionException">there are more files than <see cref="MostFiles"/></exception>
    private List<string> FilesWithAFormat(string folder)
    {
        List<string> ordered = AllDefinitionFiles(folder)
            .OrderBy(file => Path.GetRelativePath(folder, file).Count(c => c == Path.DirectorySeparatorChar))
            .ThenBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var withAFormat = new List<string>();
        foreach (string file in ordered)
        {
            if (Indexed(file).Format is not null)
            {
                withAFormat.Add(file);
            }
        }
        return withAFormat;
    }

    /// <summary>
    /// Every .json and .xml file in the folder and its subfolders, in no particular order. It
    /// stops as soon as there are too many, before any is read.
    /// </summary>
    /// <exception cref="RomDefinitionException">there are more files than <see cref="MostFiles"/></exception>
    private static List<string> AllDefinitionFiles(string folder)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            // A subfolder the user isn't allowed to read (common on macOS and Linux) is
            // passed over, rather than stopping the whole search.
            IgnoreInaccessible = true,
            // A hidden file can hold definitions as well as any other.
            AttributesToSkip = 0,
        };

        // Every file is listed and the definition files picked out here, so the folders are
        // walked once, not once for each kind of file.
        var files = new List<string>();
        foreach (string file in Directory.EnumerateFiles(folder, "*", options))
        {
            if (!IsDefinitionFileName(file))
            {
                continue;
            }

            files.Add(file);
            if (files.Count > MostFiles)
            {
                throw new RomDefinitionException(
                    $"There are more than {MostFiles} .json and .xml files in {folder} and its subfolders. In Settings, pick the folder that holds only your ECU definitions.");
            }
        }
        return files;
    }

    /// <summary>
    /// True if the file's name is one a definition file can have: .json or .xml, in capitals
    /// or not, on every system.
    /// </summary>
    private static bool IsDefinitionFileName(string file)
    {
        // A Mac copying files to a USB stick or network drive leaves a "._" file beside each
        // one, holding only the Mac's extra details about it. "._ecu_defs.xml" isn't XML, and
        // would only be named as a file that can't be read.
        if (Path.GetFileName(file).StartsWith("._", StringComparison.Ordinal))
        {
            return false;
        }

        string extension = Path.GetExtension(file);
        foreach (string definitionExtension in DefinitionFileExtensions)
        {
            if (string.Equals(extension, definitionExtension, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// True if the ROM's ID text is where its definition says it is in the image.
    /// </summary>
    internal static bool IsThisRom(DefinitionRomId? romId, byte[] image)
    {
        if (string.IsNullOrEmpty(romId?.XmlId) || string.IsNullOrEmpty(romId.InternalIdString) || romId.InternalIdAddress is null)
        {
            return false;
        }

        int address;
        try
        {
            address = TableResolver.ParseHex(romId.InternalIdAddress);
        }
        catch (FormatException)
        {
            return false;
        }

        byte[] id = Encoding.ASCII.GetBytes(romId.InternalIdString);
        return address + id.Length <= image.Length && image.AsSpan(address, id.Length).SequenceEqual(id);
    }

    // What the file's format says about it, read once and kept until the file changes.
    private IndexedFile Indexed(string file)
    {
        var info = new FileInfo(file);
        if (_index.TryGetValue(file, out IndexedFile? indexed) && indexed.LastWrite == info.LastWriteTimeUtc && indexed.Length == info.Length)
        {
            return indexed;
        }

        IRomDefinitionFormat? format = FormatOf(file);
        FileRoms roms = format is null ? new FileRoms([], null) : format.ReadRomIds(file);
        indexed = new IndexedFile(info.LastWriteTimeUtc, info.Length, format, roms);
        _index[file] = indexed;
        return indexed;
    }

    /// <summary>
    /// Forgets the files that couldn't be read at all (no IDs, and a problem), so they're read
    /// again. Such a file may only have been locked for a moment, by a backup or an editor
    /// saving it, and its time and size needn't change when that's over. They're kept during
    /// one search, so a file isn't read several times over in it.
    /// </summary>
    private void ForgetFilesThatCouldntBeRead()
    {
        var unreadable = new List<string>();
        foreach (KeyValuePair<string, IndexedFile> entry in _index)
        {
            FileRoms roms = entry.Value.Roms;
            if (roms.RomIds.Count == 0 && roms.Problem is not null)
            {
                unreadable.Add(entry.Key);
            }
        }
        foreach (string file in unreadable)
        {
            _index.Remove(file);
        }
    }

    // The first format in the list that says the file is its own, or null if none does.
    private IRomDefinitionFormat? FormatOf(string file)
    {
        foreach (IRomDefinitionFormat format in _formats)
        {
            if (format.IsThisFormat(file))
            {
                return format;
            }
        }
        return null;
    }

    private sealed record MatchingRom(string File, IRomDefinitionFormat Format, string XmlId);

    // Format is null for a file no format reads.
    private sealed record IndexedFile(DateTime LastWrite, long Length, IRomDefinitionFormat? Format, FileRoms Roms);
}
