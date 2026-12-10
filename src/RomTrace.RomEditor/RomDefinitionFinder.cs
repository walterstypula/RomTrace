using System.Text;

namespace RomTrace.RomEditor;

/// <summary>
/// The definition found for a ROM.
/// </summary>
/// <param name="File">the definition file, relative to the definition folder, e.g. "metric\ecu_defs.json"</param>
/// <param name="Chain">the ROM's definition first, then the base it builds on, and so on</param>
/// <param name="AlsoMatching">other definition files that have this ROM too, which weren't used</param>
public sealed record FoundDefinition(string File, IReadOnlyList<DefinitionRom> Chain, IReadOnlyList<string> AlsoMatching)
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
}

/// <summary>
/// The definitions folder has nothing for this ROM, or something about it is wrong.
/// </summary>
public sealed class RomDefinitionException(string message) : Exception(message);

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
/// Reading every file each time would be slow (there can be over a hundred megabytes of
/// them), so it remembers each file's format and ROM IDs, and reads a file again only when it
/// changes.
/// </remarks>
public sealed class RomDefinitionFinder
{
    // The kinds of file that can hold definitions. Each format then says which are its own.
    private static readonly string[] DefinitionFilePatterns = ["*.json", "*.xml"];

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
                $"There's no definition folder {folder}. Convert your ECU definitions into it with the RomDefsXmlToJson tool, or pick another folder in Settings.");
        }

        ForgetFilesThatCouldntBeRead();
        List<string> files = FilesWithAFormat(folder);
        if (files.Count == 0)
        {
            throw new RomDefinitionException(
                $"There are no definition (.json) files in {folder}. Convert your ECU definitions into it with the RomDefsXmlToJson tool.");
        }

        List<MatchingRom> matching = MatchingRoms(files, image);
        if (matching.Count == 0)
        {
            ThrowIfOnlyAnUnusableFileHasIt(files, image);
            throw new RomDefinitionException($"None of the definitions in {folder} has this ROM's ID.");
        }

        MatchingRom chosen = matching[0];
        IReadOnlyList<DefinitionRom> chain = chosen.Format.LoadChain(
            chosen.File, chosen.XmlId, baseId => FileWithRom(files, chosen.Format, baseId));

        var alsoMatching = new List<string>();
        for (int i = 1; i < matching.Count; i++)
        {
            alsoMatching.Add(Path.GetRelativePath(folder, matching[i].File));
        }
        return new FoundDefinition(Path.GetRelativePath(folder, chosen.File), chain, alsoMatching);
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
    /// When no file that can be used has the ROM, but one that can't be used has it, the
    /// user is told what's wrong with that one, not just that there's nothing for the ROM.
    /// </summary>
    private void ThrowIfOnlyAnUnusableFileHasIt(List<string> files, byte[] image)
    {
        foreach (string file in files)
        {
            FileRoms roms = Indexed(file).Roms;
            if (roms.Problem is not null && ThisRomIn(roms, image) is not null)
            {
                throw new RomDefinitionException($"{file}: {roms.Problem}");
            }
        }
    }

    /// <summary>
    /// The first file of this format that has a ROM with this ID: for a base that isn't in the
    /// file being read.
    /// </summary>
    private string? FileWithRom(List<string> files, IRomDefinitionFormat format, string xmlId)
    {
        foreach (string file in files)
        {
            IndexedFile indexed = Indexed(file);
            // A file with a problem (like one in a newer layout) is passed over, so a base in a
            // file that can be used is found instead.
            if (indexed.Format != format || indexed.Roms.Problem is not null)
            {
                continue;
            }
            foreach (DefinitionRomId romId in indexed.Roms.RomIds)
            {
                if (DefinitionChain.SameId(romId.XmlId, xmlId))
                {
                    return file;
                }
            }
        }
        return null;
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
    private List<string> FilesWithAFormat(string folder)
    {
        var files = new List<string>();
        foreach (string pattern in DefinitionFilePatterns)
        {
            files.AddRange(Directory.GetFiles(folder, pattern, SearchOption.AllDirectories));
        }

        List<string> ordered = files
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
