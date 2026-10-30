using System.Text;
using System.Text.Json;

namespace SsmLogger.RomEditor;

/// <summary>
/// The definition found for a ROM.
/// </summary>
/// <param name="File">the definition file, relative to the definition folder, e.g. "metric\ecu_defs.json"</param>
/// <param name="Chain">the ROM's definition first, then the base it builds on, and so on</param>
/// <param name="AlsoMatching">other definition files that have this ROM too, which weren't used</param>
public sealed record FoundDefinition(string File, IReadOnlyList<DefinitionRom> Chain, IReadOnlyList<string> AlsoMatching)
{
    public DefinitionRomId RomId => Chain[0].RomId!;
}

/// <summary>
/// The definitions folder has nothing for this ROM, or something about it is wrong.
/// </summary>
public sealed class RomDefinitionException(string message) : Exception(message);

/// <summary>
/// Finds the definition for a ROM in a folder of definition JSON files.
/// </summary>
/// <remarks>
/// A ROM is recognised by its ID: each definition says where in the .bin file to look, and
/// what text should be there. When several files have the ROM, the first one wins: files in
/// the folder itself come before files in subfolders, and otherwise they go in name order.
///
/// Reading every file each time would be slow (there can be over a hundred megabytes of
/// them), so it remembers each file's ROM IDs, and reads a file again only when it changes.
/// </remarks>
public sealed class RomDefinitionFinder
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // For each file: when it last changed, its size, and its ROMs' IDs and bases.
    private readonly Dictionary<string, IndexedFile> _index = new(StringComparer.OrdinalIgnoreCase);

    public FoundDefinition Find(string folder, byte[] image)
    {
        if (!Directory.Exists(folder))
        {
            throw new RomDefinitionException(
                $"There's no definition folder {folder}. Convert your ECU definitions into it with the RomDefsXmlToJson tool, or pick another folder in Settings.");
        }

        List<string> files = DefinitionFiles(folder);
        if (files.Count == 0)
        {
            throw new RomDefinitionException(
                $"There are no definition (.json) files in {folder}. Convert your ECU definitions into it with the RomDefsXmlToJson tool.");
        }

        var matching = new List<(string File, string XmlId)>();
        foreach (string file in files)
        {
            foreach (IndexedRom rom in RomsIn(file))
            {
                if (IsThisRom(rom.RomId, image))
                {
                    matching.Add((file, rom.RomId!.XmlId!));
                    break;
                }
            }
        }

        if (matching.Count == 0)
        {
            throw new RomDefinitionException($"None of the definitions in {folder} has this ROM's ID.");
        }

        (string chosenFile, string xmlId) = matching[0];
        DefinitionFile definition = Load(chosenFile);
        DefinitionRom rom0 = definition.Roms.First(r => SameId(r.RomId?.XmlId, xmlId));
        List<DefinitionRom> chain = Chain(rom0, definition, files, folder);

        return new FoundDefinition(
            Path.GetRelativePath(folder, chosenFile),
            chain,
            matching.Skip(1).Select(m => Path.GetRelativePath(folder, m.File)).ToList());
    }

    /// <summary>
    /// The ROM, then its base, then that one's base... A base is looked for in the same file
    /// first, then in the other files.
    /// </summary>
    private List<DefinitionRom> Chain(DefinitionRom rom, DefinitionFile file, List<string> files, string folder)
    {
        var chain = new List<DefinitionRom> { rom };
        DefinitionRom current = rom;
        DefinitionFile currentFile = file;
        while (!string.IsNullOrWhiteSpace(current.Base))
        {
            // Real chains are two or three long. Ten means a loop, like A builds on B builds on A.
            if (chain.Count >= 10)
            {
                throw new RomDefinitionException($"{rom.RomId?.XmlId}'s bases go round in a loop.");
            }

            string baseId = current.Base;
            DefinitionRom? baseRom = currentFile.Roms.FirstOrDefault(r => SameId(r.RomId?.XmlId, baseId));
            if (baseRom is null)
            {
                string? otherFile = files.FirstOrDefault(f => RomsIn(f).Any(r => SameId(r.RomId?.XmlId, baseId)));
                if (otherFile is null)
                {
                    throw new RomDefinitionException(
                        $"{current.RomId?.XmlId} builds on {baseId}, which isn't in any definition file in {folder}.");
                }
                currentFile = Load(otherFile);
                baseRom = currentFile.Roms.First(r => SameId(r.RomId?.XmlId, baseId));
            }

            chain.Add(baseRom);
            current = baseRom;
        }
        return chain;
    }

    /// <summary>
    /// Every .json file in the folder: the folder's own files first, then subfolders', each
    /// in name order.
    /// </summary>
    private static List<string> DefinitionFiles(string folder)
    {
        List<string> files = Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories).ToList();
        return files
            .OrderBy(file => Path.GetRelativePath(folder, file).Count(c => c == Path.DirectorySeparatorChar))
            .ThenBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ToList();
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

    private List<IndexedRom> RomsIn(string file)
    {
        var info = new FileInfo(file);
        if (_index.TryGetValue(file, out IndexedFile? indexed) && indexed.LastWrite == info.LastWriteTimeUtc && indexed.Length == info.Length)
        {
            return indexed.Roms;
        }

        List<IndexedRom> roms;
        try
        {
            using FileStream stream = File.OpenRead(file);
            roms = JsonSerializer.Deserialize<IndexFile>(stream, JsonOptions)?.Roms ?? [];
        }
        catch (JsonException)
        {
            // A broken file is skipped, the same as a file without this ROM. If it's the one
            // that was wanted, "no definition has this ROM's ID" says where to look.
            roms = [];
        }

        _index[file] = new IndexedFile(info.LastWriteTimeUtc, info.Length, roms);
        return roms;
    }

    private static DefinitionFile Load(string file)
    {
        try
        {
            using FileStream stream = File.OpenRead(file);
            return JsonSerializer.Deserialize<DefinitionFile>(stream, JsonOptions)
                ?? throw new RomDefinitionException($"{file} is empty.");
        }
        catch (JsonException ex)
        {
            throw new RomDefinitionException($"Couldn't read {file}: {ex.Message}");
        }
    }

    private static bool SameId(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // Just enough of a definition file to recognise its ROMs. Reading only this skips the tables.
    private sealed record IndexFile(List<IndexedRom>? Roms);

    private sealed record IndexedRom(DefinitionRomId? RomId);

    private sealed record IndexedFile(DateTime LastWrite, long Length, List<IndexedRom> Roms);
}
