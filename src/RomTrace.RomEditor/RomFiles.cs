namespace RomTrace.RomEditor;

/// <summary>
/// The rules for ROM files: reading one, the paths the user types, where to save, and what a
/// ROM is called. None of it changes what the ROM tab shows; the caller does that.
/// </summary>
public static class RomFiles
{
    /// <summary>
    /// The biggest file that's read, in bytes. ROMs are 1 MB or so: a much bigger file is the
    /// wrong one, and reading it all could run RomTrace out of memory.
    /// </summary>
    public const long MaxRomFileLength = 8 * 1024 * 1024;

    /// <summary>
    /// Whether this is the name or path of a ROM file, by its ending.
    /// </summary>
    public static bool IsRomName(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension is ".bin" or ".hex";
    }

    /// <summary>
    /// The bytes of a ROM file, after checking it's there and not too big to be a ROM.
    /// </summary>
    public static byte[] Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"There's no file {path}.");
        }

        long length = new FileInfo(path).Length;
        if (length > MaxRomFileLength)
        {
            throw new IOException($"{Path.GetFileName(path)} is {length / (1024 * 1024)} MB, which is too big to be a ROM.");
        }
        return File.ReadAllBytes(path);
    }

    /// <summary>
    /// A path the user typed, ready to use: without the quotes Windows' "Copy as path" puts
    /// round it. Throws if it isn't a whole path.
    /// </summary>
    public static string CleanTypedPath(string typed)
    {
        string path = typed.Trim().Trim('"');

        // A path that doesn't start at a drive or / would depend on the folder RomTrace
        // happens to run in.
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException($"\"{path}\" isn't a whole path. Type it from the start, like {ExamplePath()}.");
        }
        return path;
    }

    private static string ExamplePath() =>
        OperatingSystem.IsWindows() ? @"C:\ROMs\my rom.bin" : "/home/me/roms/my rom.bin";

    /// <summary>
    /// The path to save a ROM as: given ".bin" if it has neither ".bin" nor ".hex". Throws if it
    /// has no file name, or there's a file there already: saving never overwrites one.
    /// </summary>
    public static string SavePathFor(string path)
    {
        if (Path.GetFileName(path).Length == 0)
        {
            throw new ArgumentException("Type a name for the new file.");
        }

        if (!IsRomName(path))
        {
            path += ".bin";
        }

        if (File.Exists(path))
        {
            throw new IOException($"There's already a file called {Path.GetFileName(path)} there. Pick another name: saving never overwrites a file.");
        }
        return path;
    }

    /// <summary>
    /// The name Save As suggests for a ROM: "&lt;its name&gt;-changed.bin", next to it.
    /// </summary>
    public static string SuggestedSavePath(string romPath)
    {
        string folder = Path.GetDirectoryName(romPath) ?? "";
        return Path.Combine(folder, Path.GetFileNameWithoutExtension(romPath) + "-changed.bin");
    }

    /// <summary>
    /// The car a ROM is for, e.g. "2005 USDM Subaru Forester XT MT".
    /// </summary>
    public static string Car(DefinitionRomId romId)
    {
        string?[] parts = [romId.Year, romId.Market, romId.Make, romId.Model, romId.SubModel, romId.Transmission];
        var words = new List<string>();
        foreach (string? part in parts)
        {
            if (!string.IsNullOrWhiteSpace(part))
            {
                words.Add(part);
            }
        }
        return words.Count > 0 ? string.Join(" ", words) : romId.XmlId ?? "an unknown car";
    }

    /// <summary>
    /// A sentence to add to the status if the file isn't the size its definition says (like
    /// "512kb"), or "" if it is.
    /// </summary>
    public static string SizeWarning(int length, string? fileSize)
    {
        string text = (fileSize ?? "").Trim().ToLowerInvariant();
        string digits = new(text.TakeWhile(char.IsDigit).ToArray());
        if (!long.TryParse(digits, out long number))
        {
            return "";
        }

        long expected;
        switch (text[digits.Length..].Trim())
        {
            case "kb":
                expected = number * 1024;
                break;
            case "mb":
                expected = number * 1024 * 1024;
                break;
            default:
                return ""; // a size RomTrace can't read, so nothing to compare with
        }

        if (expected == length)
        {
            return "";
        }
        return $" This file is {SizeText(length)}, but the definition says {fileSize}, so it may not be the ROM the definition is for.";
    }

    // e.g. "512 KB", or "900 bytes" for a file too small to be a whole KB.
    private static string SizeText(int length) =>
        length % 1024 == 0 ? $"{length / 1024} KB" : $"{length} bytes";
}
