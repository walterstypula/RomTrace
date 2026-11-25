using System.Text.Json;

namespace RomTrace.RomEditor;

/// <summary>
/// How a part of a combined table is put together with what comes before it.
/// </summary>
public enum PartWay
{
    /// <summary>Its value is added, like a timing compensation in degrees.</summary>
    Add,

    /// <summary>Its value times a typed-in value is added, like the knock advance × IAM.</summary>
    AddTimes,

    /// <summary>Multiplies by 1 + its value / 100, like most fuel compensations.</summary>
    Percent,

    /// <summary>Multiplies by its value, for a table that is already a factor, like 1.05.</summary>
    Multiply,
}

/// <summary>
/// One table put together with a combined table's base.
/// </summary>
/// <param name="Tables">names to try, in order: the first one the ROM has is used</param>
/// <param name="Times">for <see cref="PartWay.AddTimes"/>, the name of the typed-in value, like "IAM"; null for the other ways</param>
public sealed record TablePart(List<string> Tables, PartWay Way, string? Times = null);

/// <summary>
/// A recipe for a combined table: what the ECU really uses, made from tables that are stored
/// apart. Its values are the base's, with each part put together with them in the order listed.
/// </summary>
/// <remarks>
/// Base lists table names to try, in order: the first one the ROM has is used. Different
/// definitions call the same table by different names.
/// </remarks>
/// <param name="Name">what the combined table is called in the list, e.g. "Total Timing Cruise"</param>
/// <param name="Kind">whether it's built in, the user's own, or the user's copy of a built-in one</param>
public sealed record TableStack(string Name, List<string> Base, List<TablePart> Parts, RecipeKind Kind = RecipeKind.Own);

/// <summary>
/// Where a recipe for a combined table comes from.
/// </summary>
public enum RecipeKind
{
    /// <summary>Built into RomTrace.</summary>
    BuiltIn,

    /// <summary>The user's own copy of a built-in one, under the same name, used instead of it.</summary>
    ChangedBuiltIn,

    /// <summary>The user's own.</summary>
    Own,
}

/// <summary>
/// The combined tables there can be: the built-in ones, and the user's own from
/// table-stacks.json.
/// </summary>
/// <remarks>
/// The file looks like this (format version 2):
/// <code>
/// {
///   "formatVersion": 2,
///   "stacks": [
///     { "name": "My Total Timing", "base": ["My Base Timing"],
///       "parts": [ { "tables": ["My Advance"], "way": "addTimes", "times": "IAM" }, { "tables": ["My Comp"], "way": "add" } ] }
///   ]
/// }
/// </code>
/// A file with no formatVersion is version 1, from before there were parts: each of its stacks
/// has "advance" (names to try) instead, which is read as one addTimes part by the IAM. Version 2
/// reads that too, so a file edited by hand can have both kinds of stack, but not both in one.
///
/// A recipe in the file with the same name as a built-in one (ignoring capitals) is used
/// instead of it.
/// </remarks>
public static class TableStacks
{
    public const string FileName = "table-stacks.json";

    /// <summary>
    /// The newest file format this version of RomTrace reads.
    /// </summary>
    public const int NewestFormatVersion = 2;

    /// <summary>
    /// The name of the typed-in value the knock advance is multiplied by.
    /// </summary>
    public const string Iam = "IAM";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Subaru's timing: the base timing, plus the most the ECU adds when there's no knock,
    /// which it scales by the IAM.
    /// </summary>
    public static readonly IReadOnlyList<TableStack> BuiltIn =
    [
        new("Total Timing Cruise",
            ["Base Timing Primary Cruise"],
            [new TablePart(["Knock Correction Advance Max Cruise", "Knock Correction Advance Max Primary Cruise (IAM)"], PartWay.AddTimes, Iam)],
            RecipeKind.BuiltIn),
        new("Total Timing Non-Cruise",
            ["Base Timing Primary Non-Cruise"],
            [new TablePart(["Knock Correction Advance Max Non-Cruise", "Knock Correction Advance Max Primary Non-Cruise (IAM)"], PartWay.AddTimes, Iam)],
            RecipeKind.BuiltIn),
    ];

    /// <summary>
    /// The built-in recipes, and the ones in <paramref name="path"/> if it's given and there.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The file isn't as it should be, or was written by a newer RomTrace.
    /// </exception>
    public static List<TableStack> Load(string? path)
    {
        var stacks = new List<TableStack>(BuiltIn);
        if (path is null || !File.Exists(path))
        {
            return stacks;
        }

        StacksFile? file;
        try
        {
            file = JsonSerializer.Deserialize<StacksFile>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path} isn't written right: {ex.Message}");
        }

        CheckFormatVersion(file?.FormatVersion, path);

        foreach (StackInFile? stackInFile in file?.Stacks ?? [])
        {
            TableStack stack = ReadStack(stackInFile, path);
            if (ReplacesABuiltInOne(stacks, stack.Name))
            {
                // Removing it brings the built-in one back, so it must be told apart.
                stack = stack with { Kind = RecipeKind.ChangedBuiltIn };
            }
            // Names that differ only in capitals would look like the same table in the list.
            stacks.RemoveAll(s => string.Equals(s.Name, stack.Name, StringComparison.OrdinalIgnoreCase));
            stacks.Add(stack);
        }
        return stacks;
    }

    // Whether a recipe of this name, ignoring capitals, is a built-in one or already replaces one.
    private static bool ReplacesABuiltInOne(List<TableStack> stacks, string name)
    {
        foreach (TableStack stack in stacks)
        {
            bool sameName = string.Equals(stack.Name, name, StringComparison.OrdinalIgnoreCase);
            if (sameName && stack.Kind != RecipeKind.Own)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// How a part's way is written in the file: "add", "addTimes", "percent" or "multiply".
    /// </summary>
    public static string WayName(PartWay way) => way switch
    {
        PartWay.Add => "add",
        PartWay.AddTimes => "addTimes",
        PartWay.Percent => "percent",
        PartWay.Multiply => "multiply",
        _ => throw new InvalidOperationException($"There's no way of putting a part together called {way}."),
    };

    /// <summary>
    /// "builtIn", "changedBuiltIn" or "own", as the page knows them.
    /// </summary>
    public static string KindName(RecipeKind kind) => kind switch
    {
        RecipeKind.BuiltIn => "builtIn",
        RecipeKind.ChangedBuiltIn => "changedBuiltIn",
        _ => "own",
    };

    // No version at all is a file from before versions were written, which is version 1.
    private static void CheckFormatVersion(int? formatVersion, string path)
    {
        int version = formatVersion ?? 1;
        if (version > NewestFormatVersion)
        {
            throw new InvalidDataException($"{path} was written by a newer RomTrace (format version {version}), so only the built-in combined tables are shown.");
        }
        if (version < 1)
        {
            throw new InvalidDataException($"{path} isn't written right: there's no format version {version}.");
        }
    }

    /// <summary>
    /// One stack as it's written in the file, checked, in the shape the rest of RomTrace uses.
    /// </summary>
    private static TableStack ReadStack(StackInFile? stack, string path)
    {
        // Read from JSON, so anything can be missing, whatever the types say.
        if (stack is null || string.IsNullOrWhiteSpace(stack.Name) || IsEmpty(stack.Base))
        {
            throw new InvalidDataException($"Each combined table in {path} needs a name, and the names of its base table.");
        }

        string name = stack.Name;
        bool hasAdvance = stack.Advance is not null;
        bool hasParts = stack.Parts is not null;
        if (hasAdvance && hasParts)
        {
            throw new InvalidDataException($"\"{name}\" in {path} has both \"advance\" and \"parts\". Give it one or the other.");
        }

        if (hasAdvance)
        {
            if (IsEmpty(stack.Advance))
            {
                throw new InvalidDataException($"\"{name}\" in {path} needs the names of its advance tables.");
            }
            // How it was written before there were parts: base + advance × IAM.
            return new TableStack(name, stack.Base!, [new TablePart(stack.Advance!, PartWay.AddTimes, Iam)]);
        }

        if (stack.Parts is null || stack.Parts.Count == 0)
        {
            throw new InvalidDataException($"\"{name}\" in {path} needs the tables to combine with its base, in \"parts\".");
        }
        var parts = new List<TablePart>();
        foreach (PartInFile? part in stack.Parts)
        {
            parts.Add(ReadPart(part, name, path));
        }
        return new TableStack(name, stack.Base!, parts);
    }

    private static TablePart ReadPart(PartInFile? part, string stackName, string path)
    {
        if (part is null || IsEmpty(part.Tables))
        {
            throw new InvalidDataException($"Each part of \"{stackName}\" in {path} needs the names of its tables.");
        }

        PartWay way = WayCalled(part.Way)
            ?? throw new InvalidDataException($"Each part of \"{stackName}\" in {path} needs a way: add, addTimes, percent or multiply.");

        if (way != PartWay.AddTimes)
        {
            return new TablePart(part.Tables!, way);
        }
        if (string.IsNullOrWhiteSpace(part.Times))
        {
            throw new InvalidDataException($"A part of \"{stackName}\" in {path} is added times a value (addTimes), so it needs the value's name in \"times\".");
        }
        return new TablePart(part.Tables!, way, part.Times.Trim());
    }

    // The way a part is written in the file, or null if it's missing or not one of the four.
    // Capitals are ignored, as a file edited by hand may have them either way.
    private static PartWay? WayCalled(string? way)
    {
        if (string.Equals(way, "add", StringComparison.OrdinalIgnoreCase))
        {
            return PartWay.Add;
        }
        if (string.Equals(way, "addTimes", StringComparison.OrdinalIgnoreCase))
        {
            return PartWay.AddTimes;
        }
        if (string.Equals(way, "percent", StringComparison.OrdinalIgnoreCase))
        {
            return PartWay.Percent;
        }
        if (string.Equals(way, "multiply", StringComparison.OrdinalIgnoreCase))
        {
            return PartWay.Multiply;
        }
        return null;
    }

    private static bool IsEmpty(List<string>? names) => names is null || names.Count == 0;

    // The file as it's written, with everything that can be left out able to be null.
    private sealed record StacksFile(int? FormatVersion, List<StackInFile?>? Stacks);

    private sealed record StackInFile(string? Name, List<string>? Base, List<string>? Advance, List<PartInFile?>? Parts);

    private sealed record PartInFile(List<string>? Tables, string? Way, string? Times);
}
