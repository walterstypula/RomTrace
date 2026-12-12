using Microsoft.Extensions.Logging;

namespace RomTrace.RomEditor;

// The combined tables: working out the recipes for the open ROM, checking, saving and removing
// the user's own, and the values typed in above a combined table's grid.
public sealed partial class RomSession
{
    /// <summary>
    /// The recipes as they are now, and what a ROM makes of each of them.
    /// </summary>
    private WorkedOutRecipes WorkOutRecipes(RomImage rom)
    {
        // A mistake in the user's own recipes, of whatever kind, mustn't stop the ROM opening:
        // the built-in ones are still shown, and the status says what's wrong.
        List<Recipe> recipes;
        string problem = "";
        try
        {
            recipes = Recipes.Load(_recipesPath);
        }
        catch (InvalidDataException ex)
        {
            // Its message names only the file, and says what's wrong in it.
            _logger.LogWarning("Couldn't read {File}: {Problem}", Recipes.FileName, ex.Message);
            recipes = Recipes.Load(null);
            problem = $" Your own combined tables couldn't be read: {ex.Message}";
        }
        catch (Exception ex)
        {
            // Any other failure's own message, and the exception itself, would name the folder,
            // which holds the user's name, so only what kind of failure it was is kept.
            _logger.LogWarning("Couldn't read {File}: {Failure}", Recipes.FileName, ex.GetType().Name);
            recipes = Recipes.Load(null);
            problem = $" Your own combined tables couldn't be read from {Recipes.FileName}.";
        }

        List<CombinedTable> combined = CombinedTableFinder.FindAll(rom, recipes, out List<UnavailableCombinedTable> unavailable);
        foreach (UnavailableCombinedTable recipe in unavailable)
        {
            _logger.LogInformation("Combined table {Name} can't be worked out on {File}: {Reason}", recipe.Recipe.Name, rom.FileName, recipe.Reason);
        }
        return new WorkedOutRecipes(recipes, combined, unavailable, OtherRecipes(rom, recipes), problem);
    }

    /// <summary>
    /// The recipes whose base table the ROM hasn't got, each with why. They're not in the table
    /// list, only in the builder's.
    /// </summary>
    private static List<OtherRecipeInfo> OtherRecipes(RomImage rom, List<Recipe> recipes)
    {
        var others = new List<OtherRecipeInfo>();
        foreach (Recipe recipe in recipes)
        {
            string? reason = CombinedTableFinder.WhyTheBaseIsMissing(rom, recipe);
            if (reason is not null)
            {
                others.Add(new OtherRecipeInfo(recipe.Name, CombinedTableText.Recipe(recipe), Recipes.KindName(recipe.Kind), reason));
            }
        }
        return others;
    }

    /// <summary>
    /// Keeps the recipes worked out for the open ROM. A change typed against the ones before
    /// is refused from now on.
    /// </summary>
    private void UseRecipes(WorkedOutRecipes recipes)
    {
        // The ROM being compared with works its combined tables out from the same recipes, so
        // they're matched by name. First, and it only swaps in its new lists at the end, so if it
        // fails, both ROMs keep the lists they had.
        _compare?.WorkOutCombinedTables(recipes.Recipes);
        _recipes = recipes.Recipes;
        _combined = recipes.Combined;
        _unavailable = recipes.Unavailable;
        _otherRecipes = recipes.Others;
        _combinedNumber++;
    }

    /// <summary>
    /// For tests: reads the recipes again and works out the open ROM's combined tables with
    /// them, as saving or removing a combined table does. Open combined tables that can't be
    /// worked out any more are closed, and the status says why.
    /// </summary>
    internal async Task ReadRecipesAgainAsync()
    {
        await _gate.WaitAsync();
        try
        {
            ReadRecipesAgain();
        }
        finally
        {
            try
            {
                SendState();
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    // Only while holding _gate.
    private void ReadRecipesAgain()
    {
        RomImage rom = OpenRom();
        // Worked out before anything is changed, so if it fails, the old lists stay together.
        WorkedOutRecipes recipes = WorkOutRecipes(rom);
        UseRecipes(recipes);
        FollowTheOpenTablesNames();
        _status = "The combined tables were worked out again." + recipes.Problem;
        List<string> closed = CloseTablesThatCantBeShown(rom, removed: null);
        if (closed.Count > 0)
        {
            _status = string.Join(" ", closed);
        }
    }

    /// <summary>
    /// Checks a recipe being made in the builder against the open ROM, and answers with what it
    /// would be. Changes nothing.
    /// </summary>
    /// <param name="oldName">the combined table being changed, or null for a new one</param>
    /// <param name="checkId">sent back, so the page that asked knows the answer is its own</param>
    private void CheckCombined(RecipeInfo? recipe, string? oldName, string? checkId)
    {
        RomCombinedCheckMessage answer;
        try
        {
            answer = WorkOutCheck(Required(recipe, "recipe"), oldName, checkId);
        }
        catch (Exception ex)
        {
            // Only the page that asked is waiting for this, so it's told in its answer, not with
            // a message and a status that every page would show.
            _logger.LogWarning(ex, "Couldn't check a combined table");
            answer = new RomCombinedCheckMessage(checkId, [ex.Message], [], [], null);
        }
        Post(answer);
    }

    private RomCombinedCheckMessage WorkOutCheck(RecipeInfo recipe, string? oldName, string? checkId)
    {
        RomImage rom = OpenRom();
        List<string> problems = CombinedTableBuilder.Problems(rom, recipe, oldName, _recipes, out CombinedTable? combined);

        List<CheckedPartInfo> parts = [];
        List<TypedValueInfo> typed = [];
        RomTableMessage? preview = null;
        if (combined is not null)
        {
            parts = CombinedTableBuilder.PartsInWords(combined);
            typed = CombinedTableText.TypedValues(combined, _typedValues, rom.EcuKind);
            if (problems.Count == 0)
            {
                preview = ReadOnly(TableMessages.ForCombinedTable(rom, combined, _romNumber, _typedValues, _combinedNumber));
            }
        }
        return new RomCombinedCheckMessage(checkId, problems, parts, typed, preview);
    }

    // The preview is only to look at: a recipe not saved yet has nothing to change. With no
    // combinedNumber, a change sent from it is refused.
    private static RomTableMessage ReadOnly(RomTableMessage table) => table with
    {
        Editable = false,
        CombinedNumber = null,
        X = table.X is null ? null : table.X with { Editable = false },
        Y = table.Y is null ? null : table.Y with { Editable = false },
    };

    /// <summary>
    /// Saves a recipe made or changed in the builder to the user's file, then works the combined
    /// tables out again and shows it, if there's room for its tab.
    /// </summary>
    /// <param name="oldName">the combined table that was changed, or null for a new one</param>
    private void SaveCombined(RecipeInfo recipe, string? oldName)
    {
        RomImage rom = OpenRom();
        string path = _recipesPath ?? throw new InvalidOperationException(CombinedTableBuilder.NoFolder);
        RecipesFile file = ReadRecipesFileToChange(path);

        // Checked again against the file as it is now: another tab, or a hand edit, may have
        // taken the name since the builder last checked.
        List<string> problems = CombinedTableBuilder.Problems(rom, recipe, oldName, Recipes.WithBuiltIn(file.Recipes), out _);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(problems[0]);
        }

        Recipe saved = CombinedTableBuilder.ToRecipe(recipe);
        Recipes.Save(path, file, CombinedTableBuilder.WithSaved(file.Recipes, saved, oldName));
        _logger.LogInformation("Saved the combined table {Name} in {File}", saved.Name, Recipes.FileName);

        // Looked for before the recipes change. It's null when the table changed was only listed
        // faded: an open table of that name is then the ROM's own, and keeps its tab.
        string? oldTab = FindCombined(oldName)?.Name;
        WorkedOutRecipes recipes = WorkOutRecipes(rom);
        UseRecipes(recipes);
        if (oldTab is not null && !IsNewBesideTheBuiltIn(saved.Name, oldTab))
        {
            _openTables.Rename(oldTab, saved.Name);
        }
        _status = SavedText(saved.Name, oldName) + recipes.Problem;

        FollowTheOpenTablesNames();
        foreach (string closed in CloseTablesThatCantBeShown(rom, removed: null))
        {
            _status += " " + closed;
        }
        if (_openTables.IsFull && !_openTables.Contains(saved.Name))
        {
            _status += $" {saved.Name} wasn't opened, as {OpenTables.Most} tables are open, and that's the most there can be. Close one first.";
            return;
        }
        _openTables.Open(saved.Name);
    }

    // Whether saving a combined table made a new one, with the built-in one it was made from
    // still there under its own name.
    private static bool IsNewBesideTheBuiltIn(string name, string oldName)
    {
        return !string.Equals(oldName, name, StringComparison.OrdinalIgnoreCase) && CombinedTableBuilder.IsBuiltInName(oldName);
    }

    // What the status says once a combined table is saved.
    private string SavedText(string name, string? oldName)
    {
        if (FindCombined(name)?.Recipe.Kind == RecipeKind.ChangedBuiltIn)
        {
            return $"Saved your own copy of {name}. It's used instead of the built-in one.";
        }
        if (oldName is not null && IsNewBesideTheBuiltIn(name, oldName))
        {
            return $"Saved {name}. {oldName} is still there as it was.";
        }
        return $"Saved {name}.";
    }

    /// <summary>
    /// Removes the user's own combined table, or their copy of a built-in one, from their file,
    /// then works the combined tables out again. The ROM isn't changed.
    /// </summary>
    private void RemoveCombined(string name)
    {
        string path = _recipesPath ?? throw new InvalidOperationException(CombinedTableBuilder.NoFolder);
        RecipesFile file = ReadRecipesFileToChange(path);

        Recipe recipe = CombinedTableBuilder.Find(Recipes.WithBuiltIn(file.Recipes), name)
            ?? throw new ArgumentException($"There's no combined table called \"{name}\".");
        if (recipe.Kind == RecipeKind.BuiltIn)
        {
            throw new InvalidOperationException($"{recipe.Name} is built into RomTrace, so it can't be removed.");
        }

        Recipes.Save(path, file, CombinedTableBuilder.WithRemoved(file.Recipes, recipe.Name));
        _logger.LogInformation("Removed the combined table {Name} from {File}", recipe.Name, Recipes.FileName);

        _status = recipe.Kind == RecipeKind.ChangedBuiltIn
            ? $"Removed your copy of {recipe.Name}, so the built-in one is back. The ROM wasn't changed."
            : $"Removed {recipe.Name}. The ROM wasn't changed.";

        // With no ROM open, the recipes are read again when one is.
        if (_rom is not null)
        {
            WorkedOutRecipes recipes = WorkOutRecipes(_rom);
            UseRecipes(recipes);
            FollowTheOpenTablesNames();
            _status += recipes.Problem;
            foreach (string closed in CloseTablesThatCantBeShown(_rom, removed: recipe.Name))
            {
                _status += " " + closed;
            }
        }
    }

    /// <summary>
    /// Takes the open combined tables' names as they're written now. Recipes are found ignoring
    /// capitals, so an open one can come back in other capitals (the built-in one, once the
    /// user's copy is removed), and the page goes by the name exactly.
    /// </summary>
    private void FollowTheOpenTablesNames()
    {
        foreach (string name in _openTables.Names)
        {
            CombinedTable? combined = FindCombined(name);
            if (combined is not null)
            {
                _openTables.Rename(name, combined.Name);
            }
        }
    }

    /// <summary>
    /// Trimmed, or null when there's no name at all: spaces around a name don't count.
    /// </summary>
    private static string? TrimmedName(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    /// <summary>
    /// The user's recipes, read again just before changing them, so a change made by hand since
    /// the ROM was opened isn't lost. A file that can't be read is never saved over.
    /// </summary>
    private RecipesFile ReadRecipesFileToChange(string path)
    {
        // The new messages don't carry the exceptions they come from, as those would put the
        // folder, which holds the user's name, into the log.
        try
        {
            return Recipes.ReadFile(path);
        }
        catch (InvalidDataException ex)
        {
            // Its message names only the file.
            throw new InvalidOperationException($"Your combined tables couldn't be read, so the file was left as it is: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Couldn't read {File}: {Failure}", Recipes.FileName, ex.GetType().Name);
            throw new InvalidOperationException($"Your combined tables couldn't be read from {Recipes.FileName}, so the file was left as it is.");
        }
    }

    /// <summary>
    /// Closes the open combined tables, in front or behind, that can't be worked out any more, or
    /// whose recipe has gone. Returns a sentence for each, saying why, for the status.
    /// </summary>
    /// <param name="removed">
    /// the combined table the user has just removed, or null. The status says it was removed, so
    /// there's no sentence for it, unless the built-in one that came back in its place can't be
    /// worked out on this ROM and is listed faded.
    /// </param>
    private List<string> CloseTablesThatCantBeShown(RomImage rom, string? removed)
    {
        var sentences = new List<string>();
        foreach (string name in _openTables.Names)
        {
            if (FindCombined(name) is not null || rom.FindTable(name) is not null)
            {
                continue;
            }

            _openTables.Close(name);
            UnavailableCombinedTable? unavailable = FindUnavailable(name);
            if (unavailable is not null)
            {
                sentences.Add($"{name} was closed, as it can't be worked out on this ROM any more. {unavailable.Reason}");
            }
            else if (!string.Equals(name, removed, StringComparison.OrdinalIgnoreCase))
            {
                sentences.Add($"{name} was closed: there's no combined table called that any more.");
            }
        }
        return sentences;
    }

    /// <summary>
    /// Sets a value typed in above a combined table's grid.
    /// </summary>
    /// <param name="key">the box's key, as the table message gave it</param>
    /// <param name="amount">on the open ROM's own scale: the IAM the way its ECU counts it</param>
    private void SetTypedValue(string key, double amount)
    {
        RomImage rom = OpenRom();
        TypedBox box = FindBox(key)
            ?? throw new ArgumentException($"None of this ROM's combined tables has a value called \"{key}\".");

        if (TypedValueKeys.IsIam(box.Key))
        {
            _typedValues[box.Key] = IamShare(rom.EcuKind, amount);
            _status = $"Combined tables are worked out with an IAM of {TypedValueText.Number(amount)}.";
        }
        else
        {
            // NaN and infinity can't be worked out at, and would give a grid of nothing.
            if (!double.IsFinite(amount))
            {
                throw new ArgumentException($"{box.Name} needs a number.");
            }
            _typedValues[box.Key] = amount;
            _status = $"Combined tables are worked out with {TypedValueText.NameAndValue(box.Name, amount, box.Units)}.";
            _status += PastTheEnds(rom, box, amount);
        }
        _combinedNumber++;
    }

    /// <summary>
    /// The IAM as a share of the advance, from an amount on this kind of ECU's own scale.
    /// </summary>
    private static double IamShare(EcuKind kind, double amount)
    {
        double top = EcuKinds.IamTop(kind);
        // NaN isn't a number at all, and would slip past the other two checks; infinity isn't
        // an amount of advance either.
        if (!double.IsFinite(amount) || amount < 0 || amount > top)
        {
            throw new ArgumentException(IamRange(kind));
        }
        return amount / top;
    }

    // What the IAM can be set to, for the message when a number outside it is typed.
    private static string IamRange(EcuKind kind) => kind switch
    {
        EcuKind.SixteenBit => "The IAM goes from 0 to 16 on this ECU.",
        EcuKind.ThirtyTwoBit => "The IAM goes from 0 to 1 on this ECU.",
        _ => "The IAM goes from 0 to 1, as a share of the advance: 1 is all of it.",
    };

    /// <summary>
    /// A sentence for the status when a typed value is past the end of an axis read at it, or
    /// "". The value at the axis's end is used there, so the grid doesn't change past it.
    /// </summary>
    private string PastTheEnds(RomImage rom, TypedBox box, double amount)
    {
        var axes = new List<string>();
        AddAxesPastTheirEnds(_combined, rom, box.Key, amount, axes);

        // While comparing, the other ROM's combined tables are worked out at the same value, and
        // its axes can end somewhere else, even for a box this ROM's tables need too.
        if (_compare is not null)
        {
            AddAxesPastTheirEnds(_compare.CombinedTables, _compare.Rom, box.Key, amount, axes);
        }

        if (axes.Count == 0)
        {
            return "";
        }
        if (axes.Count == 1)
        {
            return $" That's past the end of {axes[0]}, so the value at its end is used.";
        }
        return $" That's past the end of {TypedValueText.List(axes)}, so the values at their ends are used.";
    }

    // Adds each axis of these combined tables, read on the ROM given, that the value is past the
    // end of, unless it's listed already.
    private static void AddAxesPastTheirEnds(IEnumerable<CombinedTable> tables, RomImage romWithAxes, string key, double amount, List<string> axes)
    {
        foreach (CombinedTable combined in tables)
        {
            foreach (string axis in combined.AxesPastTheirEnds(romWithAxes, key, amount))
            {
                // A part can be in several combined tables.
                if (!axes.Contains(axis))
                {
                    axes.Add(axis);
                }
            }
        }
    }

    // The box with this key, ignoring capitals: the open ROM's, or while comparing, one only the
    // other ROM's combined tables need, as that's shown above the grid too.
    private TypedBox? FindBox(string key)
    {
        TypedBox? box = FindOwnBox(key);
        if (box is not null || _compare is null)
        {
            return box;
        }
        return FindBoxIn(_compare.CombinedTables, key);
    }

    // The open ROM's box with this key, ignoring capitals, from whichever combined table has it.
    private TypedBox? FindOwnBox(string key) => FindBoxIn(_combined, key);

    private static TypedBox? FindBoxIn(IEnumerable<CombinedTable> tables, string key)
    {
        foreach (CombinedTable combined in tables)
        {
            TypedBox? box = TypedBoxes.Find(combined.Boxes, key);
            if (box is not null)
            {
                return box;
            }
        }
        return null;
    }

    /// <summary>
    /// Refuses a change to a combined table's cells sent before its recipe or typed values last
    /// changed: the totals it was sent against aren't the ones shown now.
    /// </summary>
    /// <param name="nothingDone">the end of the message: "nothing was changed" or "nothing was copied"</param>
    private void CheckCombinedNumber(RomCommand command, string nothingDone)
    {
        int combinedNumber = command.CombinedNumber ?? throw new ArgumentException("The command has no combinedNumber.");
        if (combinedNumber != _combinedNumber)
        {
            throw new InvalidOperationException($"A combined table's recipe or typed values changed after this was sent, so {nothingDone}.");
        }
    }
}
