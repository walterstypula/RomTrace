namespace RomTrace.RomEditor;

/// <summary>
/// What the page shows about a combined table, made here so the page does no sums: its boxes,
/// the "Shown at" line, how each cell's total is made, and how it's worked out, in words.
/// </summary>
/// <remarks>
/// Typed values are shown on the open ROM's own scale: the IAM, kept as a share of the
/// advance, is 0 to 16 on a 16-bit ECU and 0 to 1 on any other.
/// </remarks>
internal static class CombinedTableText
{
    /// <summary>
    /// What the IAM's box is labelled with when the definition doesn't say what kind of ECU it is.
    /// </summary>
    public const string IamAsAShare = "IAM, as a share of the advance: 1 is all of it";

    /// <summary>
    /// The boxes above the grid, each at the value it's at now.
    /// </summary>
    public static List<TypedValueInfo> TypedValues(CombinedTable combined, IReadOnlyDictionary<string, double> typedValues, EcuKind kind)
    {
        var infos = new List<TypedValueInfo>();
        foreach (TypedBox box in combined.Boxes)
        {
            infos.Add(BoxInfo(box, combined.ValueOf(typedValues, box.Key), kind));
        }
        return infos;
    }

    /// <summary>
    /// The boxes the other ROM's combined table needs that this ROM's hasn't got (its part has
    /// a typed axis this ROM's hasn't), each at the value it's at there. Shown on the open ROM's
    /// own scale, as that's the scale a value typed into them is taken on.
    /// </summary>
    /// <param name="kind">the open ROM's kind of ECU</param>
    public static List<TypedValueInfo> TheirOwnBoxes(CombinedTable mine, CombinedTable theirs, IReadOnlyDictionary<string, double> typedValues, EcuKind kind)
    {
        var infos = new List<TypedValueInfo>();
        foreach (TypedBox box in theirs.Boxes)
        {
            if (TypedBoxes.Find(mine.Boxes, box.Key) is null)
            {
                infos.Add(BoxInfo(box, theirs.ValueOf(typedValues, box.Key), kind));
            }
        }
        return infos;
    }

    /// <param name="kept">the value as it's kept: for the IAM, a share of the advance</param>
    private static TypedValueInfo BoxInfo(TypedBox box, double kept, EcuKind kind)
    {
        double shown = TypedValueText.Shown(box.Key, kept, kind);
        if (TypedValueKeys.IsIam(box.Key))
        {
            string label = kind == EcuKind.Unknown ? IamAsAShare : box.Name;
            return new TypedValueInfo(box.Key, box.Name, box.Units, label, shown, 0, EcuKinds.IamTop(kind));
        }
        return new TypedValueInfo(box.Key, box.Name, box.Units, box.Name, shown, null, null);
    }

    /// <summary>
    /// "Shown at IAM 16 and Coolant 90 C.", so nobody takes the grid for the whole picture.
    /// Then a sentence for each part that typing an axis's value makes no difference to, so
    /// nobody wonders why the grid stays the same. Null when nothing is typed in.
    /// </summary>
    public static string? ShownAt(RomImage rom, CombinedTable combined, IReadOnlyList<TypedValueInfo> typed)
    {
        if (typed.Count == 0)
        {
            return null;
        }

        string text = $"Shown at {ValuesInWords(typed)}.";
        if (combined.UsesIam && rom.EcuKind == EcuKind.Unknown)
        {
            // Then the IAM is a share, not the ECU's own number, which needs saying.
            text += " RomTrace can't tell from the definition whether this is a 16-bit or 32-bit ECU, so the IAM is a share of the advance: 1 is all of it.";
        }
        foreach (LinedUpPart part in combined.Parts)
        {
            string? noDifference = NoDifference(rom, part, typed);
            if (noDifference is not null)
            {
                text += " " + noDifference;
            }
        }
        return text;
    }

    /// <summary>
    /// "Fuel Temp Comp is 0 at every Coolant, so changing that makes no difference to it." for a
    /// part whose cells, as they are now, don't vary along an axis typed in. Null for any other.
    /// </summary>
    private static string? NoDifference(RomImage rom, LinedUpPart part, IReadOnlyList<TypedValueInfo> typed)
    {
        if (part.AcrossTypedKey is null && part.DownTypedKey is null)
        {
            return null;
        }

        TableDefinition table = part.Table;
        List<double> cells = rom.ReadAllValues(table.Cells!);
        bool sameAcross = IsSameAcross(cells, table.SizeX);
        bool sameDown = IsSameDown(cells, table.SizeX);
        bool everyCellIsTheSame = sameAcross && sameDown;

        // One box can be both axes' value. Typing in it then moves along both at once, so it
        // makes no difference only when every cell is the same.
        bool oneBoxForBoth = part.AcrossTypedKey is not null && part.DownTypedKey is not null
            && TypedValueKeys.Same(part.AcrossTypedKey, part.DownTypedKey);
        if (oneBoxForBoth && !everyCellIsTheSame)
        {
            return null;
        }

        var axisNames = new List<string>();
        if (part.AcrossTypedKey is not null && sameAcross)
        {
            axisNames.Add(Find(typed, part.AcrossTypedKey).Name);
        }
        if (part.DownTypedKey is not null && sameDown && !oneBoxForBoth)
        {
            axisNames.Add(Find(typed, part.DownTypedKey).Name);
        }
        if (axisNames.Count == 0)
        {
            return null;
        }

        string value = everyCellIsTheSame ? table.Cells!.Scaling.Show(cells[0]) : "the same";
        string those = axisNames.Count == 1 ? "that" : "those";
        return $"{table.Name} is {value} at every {TypedValueText.List(axisNames)}, so changing {those} makes no difference to it.";
    }

    /// <summary>
    /// Whether every row has one value all the way across. The cells are row by row.
    /// </summary>
    private static bool IsSameAcross(List<double> cells, int sizeX)
    {
        for (int index = 0; index < cells.Count; index++)
        {
            int firstInRow = index - index % sizeX;
            if (cells[index] != cells[firstInRow])
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Whether every column has one value all the way down. The cells are row by row.
    /// </summary>
    private static bool IsSameDown(List<double> cells, int sizeX)
    {
        for (int index = 0; index < cells.Count; index++)
        {
            int firstInColumn = index % sizeX;
            if (cells[index] != cells[firstInColumn])
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// The typed values in words, like "IAM 16 and Coolant 90 C", or "" with none.
    /// </summary>
    public static string ValuesInWords(IReadOnlyList<TypedValueInfo> typed)
    {
        var values = new List<string>();
        foreach (TypedValueInfo value in typed)
        {
            values.Add(TypedValueText.NameAndValue(value.Name, value.Value, value.Units));
        }
        return TypedValueText.List(values);
    }

    /// <summary>
    /// How it's worked out, in words: each table and how it's used, the value each box is at,
    /// and which table typing changes.
    /// </summary>
    public static string Description(CombinedTable combined, IReadOnlyList<TypedValueInfo> typed, EcuKind kind)
    {
        var sentences = new List<string> { combined.Formula + "." };
        foreach (LinedUpPart part in combined.Parts)
        {
            string? readAt = PartReadAt(part, typed);
            if (readAt is not null)
            {
                sentences.Add(readAt);
            }
        }
        foreach (TypedValueInfo value in typed)
        {
            if (!TypedValueKeys.IsValue(value.Key))
            {
                continue; // an axis's value, said with its part above
            }
            if (TypedValueKeys.IsIam(value.Key) && kind == EcuKind.Unknown)
            {
                sentences.Add($"{value.Name} is {TypedValueText.Number(value.Value)}, as a share of the advance: 1 is all of it.");
            }
            else
            {
                sentences.Add($"{value.Name} is {TypedValueText.Number(value.Value)}.");
            }
        }
        sentences.Add($"Changing a value changes {combined.Base.Name}.");
        return string.Join(" ", sentences);
    }

    /// <summary>
    /// "Fuel Temp Comp is read at Coolant 90 C." for a part with an axis typed in, or null.
    /// </summary>
    private static string? PartReadAt(LinedUpPart part, IReadOnlyList<TypedValueInfo> typed)
    {
        var values = new List<string>();
        foreach (string? key in new[] { part.AcrossTypedKey, part.DownTypedKey })
        {
            if (key is null)
            {
                continue;
            }
            TypedValueInfo value = Find(typed, key);
            string words = TypedValueText.NameAndValue(value.Name, value.Value, value.Units);
            // Both axes can share one box.
            if (!values.Contains(words))
            {
                values.Add(words);
            }
        }
        if (values.Count == 0)
        {
            return null;
        }
        return $"{part.Table.Name} is read at {TypedValueText.List(values)}.";
    }

    private static TypedValueInfo Find(IReadOnlyList<TypedValueInfo> typed, string key)
    {
        foreach (TypedValueInfo value in typed)
        {
            if (TypedValueKeys.Same(value.Key, key))
            {
                return value;
            }
        }
        throw new InvalidOperationException($"There's no box for {key}.");
    }

    /// <summary>
    /// For each cell, how its total is made, one line for the base and each part, then the
    /// total, like "Base Timing 12.1\n+ Advance 4.20 × IAM 16\n= 16.3". Each value is shown
    /// with its own table's scaling.
    /// </summary>
    public static List<string> Breakdown(RomImage rom, CombinedTable combined, IReadOnlyDictionary<string, double> typedValues, List<double> totals)
    {
        Scaling baseScaling = combined.Base.Cells!.Scaling;
        List<double> baseValues = rom.ReadAllValues(combined.Base.Cells!);
        var partValues = new List<List<double>>();
        foreach (LinedUpPart part in combined.Parts)
        {
            partValues.Add(combined.ValuesAtBaseCells(rom, part, typedValues, fromFile: false));
        }

        var breakdown = new List<string>();
        for (int index = 0; index < baseValues.Count; index++)
        {
            var lines = new List<string> { $"{combined.Base.Name} {baseScaling.Show(baseValues[index])}" };
            for (int i = 0; i < combined.Parts.Count; i++)
            {
                lines.Add(PartLine(rom, combined, combined.Parts[i], partValues[i][index], typedValues));
            }
            lines.Add($"= {baseScaling.Show(totals[index])}");
            breakdown.Add(string.Join("\n", lines));
        }
        return breakdown;
    }

    /// <summary>
    /// One part's line in a cell's breakdown, like "+ Advance 4.20 × IAM 16" or "× Fuel Comp +4.00%".
    /// </summary>
    private static string PartLine(RomImage rom, CombinedTable combined, LinedUpPart part, double value, IReadOnlyDictionary<string, double> typedValues)
    {
        string name = part.Table.Name;
        string shown = part.Table.Cells!.Scaling.Show(value);
        switch (part.Way)
        {
            case PartWay.Add:
                return $"+ {name} {shown}";
            case PartWay.AddTimes:
                string key = TypedValueKeys.ForValue(part.Times!);
                double times = TypedValueText.Shown(key, combined.TimesValue(part, typedValues), rom.EcuKind);
                return $"+ {name} {shown} × {TypedBoxes.ValueName(part.Times!)} {TypedValueText.Number(times)}";
            case PartWay.Percent:
                // Written as a change, +4% or -1%, as a percentage compensation is thought of.
                return $"× {name} {WithSign(shown)}%";
            case PartWay.Multiply:
                return $"× {name} {shown}";
            default:
                throw new InvalidOperationException($"There's no way of putting a part together called {part.Way}.");
        }
    }

    // "+4.00" for "4.00"; a negative value already has its sign.
    private static string WithSign(string shown) => shown.StartsWith('-') ? shown : "+" + shown;

    /// <summary>
    /// A recipe as it's written in the file.
    /// </summary>
    public static RecipeInfo Recipe(Recipe recipe)
    {
        var parts = new List<RecipePartInfo>();
        foreach (RecipePart part in recipe.Parts)
        {
            parts.Add(new RecipePartInfo(part.Tables, Recipes.WayName(part.Way), part.Times));
        }
        return new RecipeInfo(recipe.Name, recipe.Base, parts);
    }
}
