using System.Globalization;
using System.Text;

namespace RomTrace.RomEditor;

/// <summary>
/// What the builder for combined tables needs: a recipe made there checked against the open ROM,
/// what each of its parts follows in plain words, and the user's own recipes with one saved or
/// removed.
/// </summary>
/// <remarks>
/// A recipe comes from the page as JSON, so any of it can be missing, whatever the types say.
/// Recipe names are compared ignoring capitals, as they're listed with the ROM's own tables,
/// where capitals don't tell two names apart.
/// </remarks>
internal static class CombinedTableBuilder
{
    public const string NoFolder = "RomTrace has no folder to keep combined tables in, so it couldn't be saved.";

    /// <summary>
    /// Everything wrong with a recipe, each in one sentence: first what the builder still needs,
    /// then the first reason it can't be worked out on this ROM. Empty when it can be saved.
    /// </summary>
    /// <param name="oldName">the name of the combined table being changed, or null for a new one</param>
    /// <param name="recipes">every recipe there is, built-in and the user's own, to check the name against</param>
    /// <param name="combined">the combined table it makes on this ROM, whenever its tables can be lined up, even if something else is wrong; otherwise null</param>
    public static List<string> Problems(RomImage rom, RecipeInfo recipe, string? oldName, IReadOnlyList<TableStack> recipes, out CombinedTable? combined)
    {
        combined = null;
        if (!HasTablesToCombine(rom))
        {
            // Nothing else can be put right on this ROM.
            return ["There's nothing to combine: none of this ROM's tables has values to work with."];
        }

        var problems = new List<string>();
        AddIfThere(problems, NameProblem(rom, NameOf(recipe), oldName, recipes));

        List<string> tableProblems = WhatsMissing(recipe);
        problems.AddRange(tableProblems);
        if (tableProblems.Count > 0)
        {
            // Without all its tables and ways, it can't be tried on the ROM.
            return problems;
        }

        combined = CombinedTable.Make(rom, ToStack(recipe), out string? reason);
        AddIfThere(problems, reason);
        return problems;
    }

    // A table with values can be a base; a ROM with only switches has nothing to combine.
    private static bool HasTablesToCombine(RomImage rom)
    {
        foreach (TableDefinition table in rom.Tables)
        {
            if (table.Cells is not null && !table.IsChecksum)
            {
                return true;
            }
        }
        return false;
    }

    private static void AddIfThere(List<string> problems, string? problem)
    {
        if (problem is not null)
        {
            problems.Add(problem);
        }
    }

    /// <summary>
    /// What's wrong with the name, or null when nothing is.
    /// </summary>
    private static string? NameProblem(RomImage rom, string name, string? oldName, IReadOnlyList<TableStack> recipes)
    {
        if (WithoutHiddenCharacters(name).Trim().Length == 0)
        {
            return "Give it a name.";
        }
        if (HasHiddenCharacters(name))
        {
            return "The name has characters in it that can't be seen, like a tab or a line break. Take them out.";
        }
        if (name.Length > LongestName)
        {
            return $"The name can be up to {LongestName} characters long.";
        }
        return CombinedTable.WhyTheNameIsTaken(rom, name) ?? NameTaken(name, oldName, recipes);
    }

    // Long enough for any name of a table or a value, short enough to fit in the list.
    private const int LongestName = 100;

    // Plenty for any real recipe, and it keeps one sent by mistake, or on purpose, small.
    private const int MostParts = 20;
    private const int MostNamesToTry = 20;

    // Control characters (a tab, a line break) and format characters (like a mark that turns
    // text right to left) can't be seen, so a name could look like another one, or read back
    // to front, in the list.
    private static bool IsHidden(char c) => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format;

    private static bool HasHiddenCharacters(string text)
    {
        foreach (char c in text)
        {
            if (IsHidden(c))
            {
                return true;
            }
        }
        return false;
    }

    private static string WithoutHiddenCharacters(string text)
    {
        var visible = new StringBuilder();
        foreach (char c in text)
        {
            if (!IsHidden(c))
            {
                visible.Append(c);
            }
        }
        return visible.ToString();
    }

    /// <summary>
    /// "Another combined table is called ..." when a recipe other than the one being changed has
    /// this name, or null. Keeping its own name, in other capitals or not, is fine.
    /// </summary>
    private static string? NameTaken(string name, string? oldName, IReadOnlyList<TableStack> recipes)
    {
        if (oldName is not null && SameName(name, oldName))
        {
            return null;
        }
        foreach (TableStack recipe in recipes)
        {
            if (SameName(recipe.Name, name))
            {
                return $"Another combined table is called {recipe.Name}.";
            }
        }
        return null;
    }

    /// <summary>
    /// What the builder still needs before the recipe can be tried on a ROM: its first table,
    /// at least one part, a table and a way for each part, and the value's name for an addTimes
    /// part, and no more names, or longer ones, than can be kept. Each said once.
    /// </summary>
    private static List<string> WhatsMissing(RecipeInfo recipe)
    {
        var missing = new List<string>();
        List<string> baseNames = NamesIn(recipe.Base);
        if (baseNames.Count == 0)
        {
            missing.Add("Pick the first table.");
        }
        AddNamesToTryProblems(missing, baseNames);
        if (recipe.Parts is null || recipe.Parts.Count == 0)
        {
            missing.Add("Add a table to combine with it.");
            return missing;
        }
        if (recipe.Parts.Count > MostParts)
        {
            missing.Add($"Up to {MostParts} tables can be combined with the first one.");
            return missing;
        }

        foreach (RecipePartInfo? part in recipe.Parts)
        {
            List<string> partNames = NamesIn(part?.Tables);
            if (part is null || partNames.Count == 0)
            {
                AddOnce(missing, "Pick a table for each part.");
                continue;
            }
            AddNamesToTryProblems(missing, partNames);
            PartWay? way = TableStacks.WayCalled(part.Way);
            if (way is null)
            {
                AddOnce(missing, "Pick how each table is used: add, add × a value, add as a percentage or multiply by.");
            }
            else if (way == PartWay.AddTimes)
            {
                string? timesProblem = TimesProblem(part.Times);
                if (timesProblem is not null)
                {
                    AddOnce(missing, timesProblem);
                }
            }
        }
        return missing;
    }

    private static readonly string TooManyNamesToTry = $"Each table can have up to {MostNamesToTry} names to try.";

    private static readonly string TableNameTooLong = $"A table's name can be up to {LongestName} characters long.";

    /// <summary>
    /// Adds what's wrong with one table's names to try, each said once: too many of them, or one
    /// too long. Only names given count, not ones left empty.
    /// </summary>
    private static void AddNamesToTryProblems(List<string> problems, List<string> names)
    {
        if (names.Count > MostNamesToTry)
        {
            AddOnce(problems, TooManyNamesToTry);
        }
        foreach (string name in names)
        {
            if (name.Length > LongestName)
            {
                AddOnce(problems, TableNameTooLong);
            }
        }
    }

    // What's wrong with the name of the value an addTimes part is times, or null.
    private static string? TimesProblem(string? times)
    {
        if (times is null || WithoutHiddenCharacters(times).Trim().Length == 0)
        {
            return "Add × a value needs the value's name.";
        }
        if (HasHiddenCharacters(times))
        {
            return "The value's name has characters in it that can't be seen, like a tab or a line break. Take them out.";
        }
        if (times.Trim().Length > LongestName)
        {
            return $"The value's name can be up to {LongestName} characters long.";
        }
        return null;
    }

    private static void AddOnce(List<string> problems, string problem)
    {
        if (!problems.Contains(problem))
        {
            problems.Add(problem);
        }
    }

    /// <summary>
    /// The recipe as RomTrace keeps it, from how the page sent it. Only for a recipe with all its
    /// tables and ways (see <see cref="Problems"/>). Every name to try is kept, in its order, so
    /// it still works on a ROM whose definition calls a table by another of them.
    /// </summary>
    public static TableStack ToStack(RecipeInfo recipe)
    {
        var parts = new List<TablePart>();
        foreach (RecipePartInfo part in recipe.Parts)
        {
            PartWay way = TableStacks.WayCalled(part.Way)
                ?? throw new ArgumentException($"There's no way of combining tables called \"{part.Way}\".");
            string? times = way == PartWay.AddTimes ? part.Times?.Trim() : null;
            parts.Add(new TablePart(NamesIn(part.Tables), way, times));
        }
        return new TableStack(NameOf(recipe), NamesIn(recipe.Base), parts);
    }

    private static string NameOf(RecipeInfo recipe) => (recipe.Name ?? "").Trim();

    // The table names given, without any left empty. Each as it was picked: a table's name
    // must match the definition's exactly.
    private static List<string> NamesIn(IReadOnlyList<string?>? names)
    {
        var kept = new List<string>();
        foreach (string? name in names ?? [])
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                kept.Add(name);
            }
        }
        return kept;
    }

    private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The recipe of this name, ignoring capitals, or null.
    /// </summary>
    public static TableStack? Find(IReadOnlyList<TableStack> recipes, string name)
    {
        foreach (TableStack recipe in recipes)
        {
            if (SameName(recipe.Name, name))
            {
                return recipe;
            }
        }
        return null;
    }

    /// <summary>
    /// For each part, the table used, its units, and what it follows in plain words.
    /// </summary>
    public static List<CheckedPartInfo> PartsInWords(CombinedTable combined)
    {
        var parts = new List<CheckedPartInfo>();
        foreach (LinedUpPart part in combined.Parts)
        {
            parts.Add(new CheckedPartInfo(part.Table.Name, part.Table.Cells!.Scaling.Units, Follows(combined, part)));
        }
        return parts;
    }

    /// <summary>
    /// What a part is read at, like "Engine Speed and Engine Load, like the base", "Coolant Temp,
    /// typed in", or both joined by "; ". A part one cell each way is "One value for every cell".
    /// </summary>
    private static string Follows(CombinedTable combined, LinedUpPart part)
    {
        var likeTheBase = new List<string>();
        var typedIn = new List<string>();
        // Down the side first, then across, as a table is talked of: by rpm, then by load.
        AddAxis(combined, part.Table.SizeY, part.DownGoesBy, part.DownTypedKey, likeTheBase, typedIn);
        AddAxis(combined, part.Table.SizeX, part.AcrossGoesBy, part.AcrossTypedKey, likeTheBase, typedIn);
        if (part.Way == PartWay.AddTimes)
        {
            typedIn.Add(TypedBoxes.ValueName(part.Times!));
        }

        var groups = new List<string>();
        if (likeTheBase.Count > 0)
        {
            groups.Add($"{TypedValueText.List(likeTheBase)}, like the base");
        }
        if (typedIn.Count > 0)
        {
            groups.Add($"{TypedValueText.List(typedIn)}, typed in");
        }
        if (groups.Count == 0)
        {
            return "One value for every cell";
        }
        return string.Join("; ", groups);
    }

    /// <summary>
    /// Adds one of a part's axes to what it follows: the base's axis it goes by, or the box it's
    /// typed in. Nothing for an axis one cell long, which is the same all along.
    /// </summary>
    private static void AddAxis(CombinedTable combined, int size, Axis? goesBy, string? typedKey, List<string> likeTheBase, List<string> typedIn)
    {
        if (size <= 1)
        {
            return;
        }
        if (goesBy is not null)
        {
            AddOnce(likeTheBase, AxisName(goesBy));
            return;
        }
        if (typedKey is not null)
        {
            TypedBox box = TypedBoxes.Find(combined.Boxes, typedKey)
                ?? throw new InvalidOperationException($"There's no box for {typedKey}.");
            AddOnce(typedIn, box.Name);
        }
    }

    // An axis by its name, or by the logged value it follows when it has no name.
    private static string AxisName(Axis axis)
    {
        if (!string.IsNullOrWhiteSpace(axis.Name))
        {
            return axis.Name.Trim();
        }
        return axis.LogParam?.Trim() ?? "an axis with no name";
    }

    /// <summary>
    /// The user's own recipes once <paramref name="saved"/> is saved.
    /// </summary>
    /// <remarks>
    /// One of the user's own, or their copy of a built-in one under its own name, is put in the
    /// old one's place, so the file keeps its order; under a new name, the user's own one is
    /// renamed. A built-in one, or the user's copy of one, saved under a new name is a new
    /// recipe, and the one it came from stays as it is. Anything else is added at the end.
    /// </remarks>
    /// <param name="inFile">the user's own recipes, as read from the file just now</param>
    /// <param name="oldName">the name of the combined table that was changed, trimmed, or null for a new one</param>
    public static List<TableStack> WithSaved(IReadOnlyList<TableStack> inFile, TableStack saved, string? oldName)
    {
        var stacks = new List<TableStack>(inFile);
        if (oldName is null)
        {
            stacks.Add(saved);
            return stacks;
        }

        int place = FirstPlaceOf(stacks, oldName);
        bool builtInSavedUnderNewName = IsBuiltInName(oldName) && !SameName(saved.Name, oldName);
        if (place < 0 || builtInSavedUnderNewName)
        {
            stacks.Add(saved);
            return stacks;
        }

        // A file edited by hand can have the name twice; the old one mustn't come back from there.
        // None before the first one's place is taken out, so that place is still there.
        stacks.RemoveAll(stack => SameName(stack.Name, oldName));
        stacks.Insert(place, saved);
        return stacks;
    }

    /// <summary>
    /// The user's own recipes without the one of this name (every one of the name, ignoring
    /// capitals).
    /// </summary>
    public static List<TableStack> WithRemoved(IReadOnlyList<TableStack> inFile, string name)
    {
        var stacks = new List<TableStack>(inFile);
        stacks.RemoveAll(stack => SameName(stack.Name, name));
        return stacks;
    }

    private static int FirstPlaceOf(List<TableStack> stacks, string name)
    {
        for (int i = 0; i < stacks.Count; i++)
        {
            if (SameName(stacks[i].Name, name))
            {
                return i;
            }
        }
        return -1;
    }

    public static bool IsBuiltInName(string name)
    {
        foreach (TableStack builtIn in TableStacks.BuiltIn)
        {
            if (SameName(builtIn.Name, name))
            {
                return true;
            }
        }
        return false;
    }
}
