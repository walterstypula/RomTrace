using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using RomTrace.Profiles;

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
public sealed record RecipePart(List<string> Tables, PartWay Way, string? Times = null);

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
public sealed record Recipe(string Name, List<string> Base, List<RecipePart> Parts, RecipeKind Kind = RecipeKind.Own);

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
/// A file with no formatVersion is version 1, from before there were parts: each of its recipes
/// has "advance" (names to try) instead, which is read as one addTimes part by the IAM. Version 2
/// reads that too, so a file edited by hand can have both kinds of recipe, but not both in one.
///
/// A recipe in the file with the same name as a built-in one (ignoring capitals) is used
/// instead of it.
///
/// RomTrace always saves the file as version 2, every recipe with parts, and keeps only the
/// fields above: anything else in the file is dropped. So a new field needs a new
/// formatVersion. An older RomTrace then won't read the file, and so never saves over it and
/// loses that field.
/// </remarks>
public static class Recipes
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

    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, // easy to read and edit by hand
        // Names are written as typed, so °C stays °C rather than becoming \u00B0C. Escaping is
        // only needed for JSON put into a web page as HTML; this file stays on this computer
        // and is only ever read as JSON.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Subaru's timing: the base timing, plus the most the ECU adds when there's no knock,
    /// which it scales by the IAM.
    /// </summary>
    public static readonly IReadOnlyList<Recipe> BuiltIn =
    [
        new("Total Timing Cruise",
            ["Base Timing Primary Cruise"],
            [new RecipePart(["Knock Correction Advance Max Cruise", "Knock Correction Advance Max Primary Cruise (IAM)"], PartWay.AddTimes, Iam)],
            RecipeKind.BuiltIn),
        new("Total Timing Non-Cruise",
            ["Base Timing Primary Non-Cruise"],
            [new RecipePart(["Knock Correction Advance Max Non-Cruise", "Knock Correction Advance Max Primary Non-Cruise (IAM)"], PartWay.AddTimes, Iam)],
            RecipeKind.BuiltIn),
    ];

    /// <summary>
    /// The built-in recipes, and the ones in <paramref name="path"/> if it's given and there.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The file isn't as it should be, or was written by a newer RomTrace.
    /// </exception>
    public static List<Recipe> Load(string? path)
    {
        if (path is null)
        {
            return new List<Recipe>(BuiltIn);
        }
        return WithBuiltIn(ReadFile(path).Recipes);
    }

    /// <summary>
    /// The user's own recipes, as they are in the file, in its order, without the built-in
    /// ones. A file that isn't there has none.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The file isn't as it should be, or was written by a newer RomTrace.
    /// </exception>
    public static RecipesFile ReadFile(string path)
    {
        // Messages name only the file, not the folder it's in, which holds the user's name.
        string fileName = Path.GetFileName(path);
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Read straight away rather than asking first whether it's there: only "not there"
            // means no recipes. Any other failure stops a save, so the file isn't written over.
            return new RecipesFile(Exists: false, FormatVersion: NewestFormatVersion, Recipes: []);
        }

        StacksFile? file;
        try
        {
            file = JsonSerializer.Deserialize<StacksFile>(text, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{fileName} isn't written right: {ex.Message}");
        }

        int version = CheckFormatVersion(file?.FormatVersion, fileName);

        var recipes = new List<Recipe>();
        foreach (StackInFile? recipeInFile in file?.Stacks ?? [])
        {
            recipes.Add(ReadRecipe(recipeInFile, fileName));
        }
        return new RecipesFile(Exists: true, version, recipes);
    }

    /// <summary>
    /// The built-in recipes with the user's own put in: one with a built-in one's name
    /// (ignoring capitals) is used instead of it, and marked as the user's copy.
    /// </summary>
    public static List<Recipe> WithBuiltIn(IReadOnlyList<Recipe> fromFile)
    {
        var recipes = new List<Recipe>(BuiltIn);
        foreach (Recipe recipeInFile in fromFile)
        {
            Recipe recipe = recipeInFile;
            if (ReplacesABuiltInOne(recipes, recipe.Name))
            {
                // Removing it brings the built-in one back, so it must be told apart.
                recipe = recipe with { Kind = RecipeKind.ChangedBuiltIn };
            }
            // Names that differ only in capitals would look like the same table in the list.
            recipes.RemoveAll(other => string.Equals(other.Name, recipe.Name, StringComparison.OrdinalIgnoreCase));
            recipes.Add(recipe);
        }
        return recipes;
    }

    // Whether a recipe of this name, ignoring capitals, is a built-in one or already replaces one.
    private static bool ReplacesABuiltInOne(List<Recipe> recipes, string name)
    {
        foreach (Recipe recipe in recipes)
        {
            bool sameName = string.Equals(recipe.Name, name, StringComparison.OrdinalIgnoreCase);
            if (sameName && recipe.Kind != RecipeKind.Own)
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

    // The file's version, once it's known to be one this RomTrace reads. No version at all is a
    // file from before versions were written, which is version 1.
    private static int CheckFormatVersion(int? formatVersion, string fileName)
    {
        int version = formatVersion ?? 1;
        if (version > NewestFormatVersion)
        {
            throw new InvalidDataException($"{fileName} was written by a newer RomTrace (format version {version}), so only the built-in combined tables are shown.");
        }
        if (version < 1)
        {
            throw new InvalidDataException($"{fileName} isn't written right: there's no format version {version}.");
        }
        return version;
    }

    /// <summary>
    /// Writes the user's own recipes to the file, as format version 2, every one with parts.
    /// It's written whole, through a temporary file, so a power cut can't leave it half-written.
    /// </summary>
    /// <param name="wasRead">the file as it was read just before, from <see cref="ReadFile"/>; never one that couldn't be read</param>
    /// <param name="recipes">the user's own recipes, without the built-in ones that aren't changed</param>
    public static void Save(string path, RecipesFile wasRead, IReadOnlyList<Recipe> recipes)
    {
        KeepACopyOfAVersion1File(path, wasRead);

        try
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }
            SafeFile.WriteAllText(path, ToJson(recipes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The reason isn't given, as it would name the folder, which holds the user's name.
            throw new IOException($"Couldn't write {Path.GetFileName(path)}, so the combined tables weren't saved.");
        }
    }

    /// <summary>
    /// Copies a version 1 file to "table-stacks.json.bak" before it's written as version 2, as
    /// the user wrote it by hand, and an older RomTrace can't read version 2. A copy that's
    /// there already is never written over: the next one goes to "table-stacks.json.2.bak",
    /// then ".3.bak", and so on.
    /// </summary>
    private static void KeepACopyOfAVersion1File(string path, RecipesFile wasRead)
    {
        if (!wasRead.Exists || wasRead.FormatVersion != 1)
        {
            return;
        }

        string copy = FreeCopyName(path);
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            // CreateNew fails rather than write over a file that's there. The copy is flushed to
            // the disk before the new file replaces the old one, so losing power just then
            // can't leave the user with neither.
            using var stream = new FileStream(copy, FileMode.CreateNew, FileAccess.Write);
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The user's own file mustn't be written over without its copy. The reason isn't
            // given, as it would name the folder.
            throw new IOException($"Couldn't keep a copy of {Path.GetFileName(path)} as {Path.GetFileName(copy)}, so nothing was saved.");
        }
    }

    // "table-stacks.json.bak", or the first of ".2.bak", ".3.bak" and so on that isn't there.
    private static string FreeCopyName(string path)
    {
        string copy = path + ".bak";
        int number = 2;
        while (File.Exists(copy))
        {
            copy = $"{path}.{number}.bak";
            number++;
        }
        return copy;
    }

    /// <summary>
    /// The recipes as the file's JSON, set out to be easy to read and change by hand.
    /// </summary>
    internal static string ToJson(IReadOnlyList<Recipe> recipes)
    {
        var recipesToWrite = new List<StackToWrite>();
        foreach (Recipe recipe in recipes)
        {
            var parts = new List<PartToWrite>();
            foreach (RecipePart part in recipe.Parts)
            {
                parts.Add(new PartToWrite(part.Tables, WayName(part.Way), part.Times));
            }
            recipesToWrite.Add(new StackToWrite(recipe.Name, recipe.Base, parts));
        }
        return JsonSerializer.Serialize(new StacksFileToWrite(NewestFormatVersion, recipesToWrite), WriteOptions);
    }

    /// <summary>
    /// One recipe as it's written in the file, checked, in the shape the rest of RomTrace uses.
    /// </summary>
    private static Recipe ReadRecipe(StackInFile? recipe, string fileName)
    {
        // Read from JSON, so anything can be missing, whatever the types say.
        if (recipe is null || string.IsNullOrWhiteSpace(recipe.Name) || IsEmpty(recipe.Base))
        {
            throw new InvalidDataException($"Each combined table in {fileName} needs a name, and the names of its base table.");
        }

        // Spaces at either end are easy to type by hand and can't be seen, so they don't count.
        string name = recipe.Name.Trim();
        bool hasAdvance = recipe.Advance is not null;
        bool hasParts = recipe.Parts is not null;
        if (hasAdvance && hasParts)
        {
            throw new InvalidDataException($"\"{name}\" in {fileName} has both \"advance\" and \"parts\". Give it one or the other.");
        }

        if (hasAdvance)
        {
            if (IsEmpty(recipe.Advance))
            {
                throw new InvalidDataException($"\"{name}\" in {fileName} needs the names of its advance tables.");
            }
            // How it was written before there were parts: base + advance × IAM.
            return new Recipe(name, recipe.Base!, [new RecipePart(recipe.Advance!, PartWay.AddTimes, Iam)]);
        }

        if (recipe.Parts is null || recipe.Parts.Count == 0)
        {
            throw new InvalidDataException($"\"{name}\" in {fileName} needs the tables to combine with its base, in \"parts\".");
        }
        var parts = new List<RecipePart>();
        foreach (PartInFile? part in recipe.Parts)
        {
            parts.Add(ReadPart(part, name, fileName));
        }
        return new Recipe(name, recipe.Base!, parts);
    }

    private static RecipePart ReadPart(PartInFile? part, string recipeName, string fileName)
    {
        if (part is null || IsEmpty(part.Tables))
        {
            throw new InvalidDataException($"Each part of \"{recipeName}\" in {fileName} needs the names of its tables.");
        }

        PartWay way = WayCalled(part.Way)
            ?? throw new InvalidDataException($"Each part of \"{recipeName}\" in {fileName} needs a way: add, addTimes, percent or multiply.");

        if (way != PartWay.AddTimes)
        {
            return new RecipePart(part.Tables!, way);
        }
        if (string.IsNullOrWhiteSpace(part.Times))
        {
            throw new InvalidDataException($"A part of \"{recipeName}\" in {fileName} is added times a value (addTimes), so it needs the value's name in \"times\".");
        }
        return new RecipePart(part.Tables!, way, part.Times.Trim());
    }

    // The way a part is written in the file, or null if it's missing or not one of the four.
    // Capitals are ignored, as a file edited by hand may have them either way.
    internal static PartWay? WayCalled(string? way)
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

    // The file as it's saved: always version 2, every recipe with parts.
    private sealed record StacksFileToWrite(int FormatVersion, List<StackToWrite> Stacks);

    private sealed record StackToWrite(string Name, List<string> Base, List<PartToWrite> Parts);

    // Only an addTimes part has a value it's times, so the others leave "times" out.
    private sealed record PartToWrite(List<string> Tables, string Way,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Times);
}

/// <summary>
/// The user's own recipes, as read from the file.
/// </summary>
/// <param name="Exists">false when there's no file yet</param>
/// <param name="FormatVersion">the file's format version: 1 for a file with none</param>
/// <param name="Recipes">the recipes in it, in its order, without the built-in ones</param>
public sealed record RecipesFile(bool Exists, int FormatVersion, List<Recipe> Recipes);
