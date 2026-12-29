using System.Text.Json;
using System.Text.Json.Serialization;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker;

/// <summary>
/// Reads the file with what has to be known about a ROM to patch it. Each ROM has its own, named
/// after the ID text in the ROM.
/// </summary>
/// <remarks>
/// The user gets these files from somewhere, so nothing in them is trusted. What goes into the
/// ECU depends on them, so a property that isn't known, like a misspelt one, isn't skipped either.
/// </remarks>
public static class PatchDataReader
{
    private const int Version = 1;

    // Far more than a real file needs. It keeps a wrong file from being read into memory.
    private const long LargestFile = 1024 * 1024;

    // Windows keeps these names for devices, so a file can't be called one, whatever comes after it.
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly JsonSerializerOptions VersionOptions = new(JsonSerializerDefaults.Web);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>
    /// Reads the file for a ROM, and checks all that can be checked without the ROM.
    /// </summary>
    /// <param name="folder">where the data files are</param>
    /// <param name="internalId">the ID text in the ROM</param>
    /// <exception cref="PatchRefusedException">there's no file for this ROM, or it can't be used</exception>
    public static PatchData Read(string folder, string internalId)
    {
        string path = FilePath(folder, internalId);
        string fileName = Path.GetFileName(path);
        PatchDataFile file;
        try
        {
            file = ReadFile(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new PatchRefusedException($"RomTrace doesn't know this ROM's ECU, so it can't make the patch: there's no patch data file \"{fileName}\" in the \"{Path.GetFileName(folder)}\" folder.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
        {
            throw new PatchRefusedException($"The patch data file \"{fileName}\" can't be used: {DefinitionFileProblem.Describe(ex)}");
        }

        try
        {
            return PatchDataChecks.Check(file, internalId);
        }
        catch (FormatException ex)
        {
            throw new PatchRefusedException($"The patch data file \"{fileName}\" can't be used: {ex.Message}");
        }
    }

    /// <summary>
    /// Where a ROM's data file is, or would be if it had one.
    /// </summary>
    /// <param name="folder">where the data files are</param>
    /// <param name="internalId">the ID text in the ROM</param>
    /// <exception cref="PatchRefusedException">the ID can't be a file's name</exception>
    public static string FilePath(string folder, string internalId)
    {
        // The ID comes from the ROM and becomes part of a path, so it may not hold "..\" and
        // the like.
        if (!IsLettersAndDigits(internalId))
        {
            throw new PatchRefusedException("The ID in this ROM isn't only letters and digits, so RomTrace can't look for its patch data file.");
        }
        if (DeviceNames.Contains(internalId))
        {
            throw new PatchRefusedException($"The ID in this ROM is \"{internalId}\", a name Windows keeps for itself, so it can't have a patch data file.");
        }
        return Path.Combine(folder, internalId + ".json");
    }

    private static bool IsLettersAndDigits(string text) => text.Length > 0 && text.All(char.IsAsciiLetterOrDigit);

    private static PatchDataFile ReadFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        if (stream.Length > LargestFile)
        {
            throw new FormatException("it's too big to be one.");
        }

        int? version = JsonSerializer.Deserialize<PatchDataVersion>(stream, VersionOptions)?.FormatVersion;
        if (version is null)
        {
            throw new FormatException("it doesn't say which version of the format it has.");
        }
        if (version > Version)
        {
            throw new FormatException("it was made for a newer version of RomTrace.");
        }
        if (version != Version)
        {
            throw new FormatException($"it has version {version} of the format, which there never was.");
        }

        stream.Position = 0;
        return JsonSerializer.Deserialize<PatchDataFile>(stream, Options)
            ?? throw new FormatException("there's nothing in it.");
    }
}
