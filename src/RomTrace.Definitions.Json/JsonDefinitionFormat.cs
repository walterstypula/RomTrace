using System.Text.Json;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.Json;

/// <summary>
/// Reads RomTrace's own definition files: JSON, a list of ROMs, each with its ID, the base it
/// builds on and its tables.
/// </summary>
/// <remarks>
/// The file looks like this:
/// <code>
/// { "formatVersion": 1, "roms": [ { "base": "...", "romId": { "xmlId": "...", ... }, "tables": [ ... ] } ] }
/// </code>
/// </remarks>
public sealed class JsonDefinitionFormat : IRomDefinitionFormat
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // The layout of definition files this code understands.
    private const int SupportedFormatVersion = 1;

    public string Name => "RomTrace JSON";

    public bool IsThisFormat(string file) => string.Equals(Path.GetExtension(file), ".json", StringComparison.OrdinalIgnoreCase);

    public FileRoms ReadRomIds(string file)
    {
        IndexFile? read;
        try
        {
            using FileStream stream = File.OpenRead(file);
            read = JsonSerializer.Deserialize<IndexFile>(stream, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A broken file is skipped, the same as a file without the ROM wanted.
            return new FileRoms([], DefinitionFileProblem.Describe(ex));
        }

        var romIds = new List<DefinitionRomId>();
        foreach (IndexedRom? rom in read?.Roms ?? [])
        {
            if (rom?.RomId is not null)
            {
                romIds.Add(rom.RomId);
            }
        }

        // A file in a newer layout still has its IDs listed, so that if it's the only file with
        // the ROM wanted, the user is told why it can't be used.
        int formatVersion = read?.FormatVersion ?? 0;
        string? problem = formatVersion > SupportedFormatVersion ? NewerFormatProblem(formatVersion) : null;
        return new FileRoms(romIds, problem);
    }

    public IReadOnlyList<DefinitionRom> LoadChain(string file, string xmlId, Func<string, string?> fileWithRom)
    {
        List<DefinitionRom?> currentFileRoms = LoadRoms(file);
        DefinitionRom rom = RomIn(currentFileRoms, xmlId)
            ?? throw new RomDefinitionException($"{Path.GetFileName(file)} has no ROM {xmlId}.");

        // A base is looked for first in the file of the ROM that builds on it, then in the file
        // fileWithRom gives. currentFileRoms moves along with the chain, so each base is first
        // looked for beside the ROM before it.
        return DefinitionChain.Walk(rom, baseId =>
        {
            DefinitionRom? baseRom = RomIn(currentFileRoms, baseId);
            if (baseRom is not null)
            {
                return baseRom;
            }

            string? otherFile = fileWithRom(baseId);
            if (otherFile is null)
            {
                return null;
            }
            currentFileRoms = LoadRoms(otherFile);
            return RomIn(currentFileRoms, baseId);
        });
    }

    // The ROM with this ID, or null. A null in the list (written by hand, say) is passed over.
    private static DefinitionRom? RomIn(List<DefinitionRom?> roms, string xmlId)
    {
        foreach (DefinitionRom? rom in roms)
        {
            if (rom is not null && DefinitionChain.SameId(rom.RomId?.XmlId, xmlId))
            {
                return rom;
            }
        }
        return null;
    }

    /// <summary>
    /// Every ROM in the file, with its tables.
    /// </summary>
    /// <exception cref="RomDefinitionException">the file can't be read, or is in a newer layout</exception>
    private static List<DefinitionRom?> LoadRoms(string file)
    {
        DefinitionFile? definitions;
        try
        {
            using FileStream stream = File.OpenRead(file);
            definitions = JsonSerializer.Deserialize<DefinitionFile>(stream, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new RomDefinitionException($"Couldn't read {Path.GetFileName(file)}: {DefinitionFileProblem.Describe(ex)}");
        }

        if (definitions is null)
        {
            throw new RomDefinitionException($"{Path.GetFileName(file)} is empty.");
        }
        if (definitions.Roms is null)
        {
            throw new RomDefinitionException($"Couldn't read {Path.GetFileName(file)}: it has no list of ROMs.");
        }

        // A newer layout could mean something different by the same names (where a table
        // is, how it's stored), and edits would land in the wrong place in a ROM that gets
        // flashed. So it's refused. A file with no version (0) is from before versions
        // were written.
        if (definitions.FormatVersion > SupportedFormatVersion)
        {
            throw new RomDefinitionException($"{Path.GetFileName(file)}: {NewerFormatProblem(definitions.FormatVersion)}");
        }
        return definitions.Roms;
    }

    private static string NewerFormatProblem(int formatVersion) =>
        $"it uses format version {formatVersion}, but this RomTrace reads version {SupportedFormatVersion}. Update RomTrace, or convert the definitions with the matching tool.";

    // One definition file: a list of ROMs.
    private sealed record DefinitionFile
    {
        public int FormatVersion { get; init; }
        public List<DefinitionRom?>? Roms { get; init; } = [];
    }

    // Just enough of a definition file to recognise its ROMs. Reading only this skips the tables.
    private sealed record IndexFile(List<IndexedRom?>? Roms, int FormatVersion);

    private sealed record IndexedRom(DefinitionRomId? RomId);
}
