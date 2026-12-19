using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker;

/// <summary>
/// A table of the data file, as the user can pick it.
/// </summary>
/// <param name="GoesWith">every other table that has to be picked with it, also by way of another</param>
/// <param name="Problem">why it can't be picked, or ""</param>
internal sealed record TableChoice(PatchableTable Table, IReadOnlyList<string> GoesWith, bool Picked, string Problem);

/// <summary>
/// Which tables can be picked for a patch, and which of them go in or out together.
/// </summary>
internal static class TableChoices
{
    /// <summary>
    /// Every table of the data file, in its order.
    /// </summary>
    /// <param name="defined">the tables of the ROM's definition</param>
    /// <param name="patch">the patch that's in the ROM: what it covers is picked. Null to start with the file's own choice</param>
    public static List<TableChoice> Make(PatchData data, IReadOnlyList<TableDefinition> defined, RomPatch? patch)
    {
        var choices = new List<TableChoice>();
        foreach (List<PatchableTable> group in GroupsOf(data.Tables))
        {
            string problem = ProblemOf(group, defined);
            bool picked = problem == "" && group.Any(table => patch is null ? table.Picked : Covers(patch, table));
            foreach (PatchableTable table in group)
            {
                List<string> others = data.Tables.Where(other => other != table && group.Contains(other)).Select(other => other.Name).ToList();
                choices.Add(new TableChoice(table, others, picked, problem));
            }
        }

        List<PatchableTable> order = data.Tables.ToList();
        return choices.OrderBy(choice => order.IndexOf(choice.Table)).ToList();
    }

    /// <summary>
    /// The tables with these names, in the file's order.
    /// </summary>
    /// <exception cref="PatchRefusedException">they can't be patched together; the message is for the user</exception>
    public static List<PatchableTable> Pick(IReadOnlyList<TableChoice> choices, IReadOnlyList<string> names)
    {
        var wanted = new HashSet<string>(names);
        if (wanted.Count == 0)
        {
            throw new PatchRefusedException("No tables are picked, so there's nothing to patch.");
        }

        var picked = new List<PatchableTable>();
        foreach (TableChoice choice in choices)
        {
            string name = choice.Table.Name;
            if (!wanted.Remove(name))
            {
                continue;
            }
            if (choice.Problem != "")
            {
                throw new PatchRefusedException($"\"{name}\" can't be picked. {choice.Problem}");
            }
            foreach (string other in choice.GoesWith)
            {
                if (!names.Contains(other))
                {
                    throw new PatchRefusedException($"\"{name}\" can only be picked together with \"{other}\".");
                }
            }
            picked.Add(choice.Table);
        }
        if (wanted.Count > 0)
        {
            throw new PatchRefusedException($"\"{wanted.First()}\" isn't in the patch data file.");
        }
        return picked;
    }

    private static bool Covers(RomPatch patch, PatchableTable table) =>
        patch.Tables.Any(patched => patched.RomAddress == table.Cells && patched.Length == table.Length);

    // Why the whole group can't be picked, as one of its tables can't.
    private static string ProblemOf(List<PatchableTable> group, IReadOnlyList<TableDefinition> defined)
    {
        foreach (PatchableTable table in group)
        {
            if (!defined.Any(other => HasSameCells(other, table)))
            {
                return $"The ROM's definition has no table with the same cells as \"{table.Name}\", so RomTrace couldn't show what's in it.";
            }
        }
        return "";
    }

    private static bool HasSameCells(TableDefinition defined, PatchableTable table) =>
        defined.Cells is not null
        && defined.Cells.Address == table.Cells
        && defined.Cells.ByteCount == table.Length
        && defined.Cells.Storage.Size == table.ValueSize;

    // If A goes with B, and B with C, all three are one group. It doesn't matter which of two
    // tables names the other.
    private static List<List<PatchableTable>> GroupsOf(IReadOnlyList<PatchableTable> tables)
    {
        var groupOf = new Dictionary<string, List<PatchableTable>>();
        foreach (PatchableTable table in tables)
        {
            groupOf[table.Name] = [table];
        }
        foreach (PatchableTable table in tables)
        {
            foreach (string other in table.GoesWith)
            {
                Join(groupOf, groupOf[table.Name], groupOf[other]);
            }
        }
        return groupOf.Values.Distinct().ToList();
    }

    private static void Join(Dictionary<string, List<PatchableTable>> groupOf, List<PatchableTable> group, List<PatchableTable> other)
    {
        if (group == other)
        {
            return;
        }
        group.AddRange(other);
        foreach (PatchableTable table in other)
        {
            groupOf[table.Name] = group;
        }
    }
}
