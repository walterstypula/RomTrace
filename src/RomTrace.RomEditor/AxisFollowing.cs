using RomTrace.Core;
using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// What there is to say about following the car along each of a table's axes. Null for an axis
/// with nothing to say.
/// </summary>
internal sealed record FollowNotes(FollowNote? X, FollowNote? Y);

/// <summary>
/// Puts into words why the car can't be followed along a table's axis.
/// </summary>
/// <remarks>
/// Names and units are matched here by the same rules that place the car from a row of values,
/// so a note never says an axis can't be followed when a value in the list would be followed.
/// </remarks>
public static class AxisFollowing
{
    /// <summary>
    /// Says which axis it is, when it has no name.
    /// </summary>
    public const string AcrossTheTop = "across the top";

    /// <summary>
    /// The same for the other one.
    /// </summary>
    public const string DownTheSide = "down the side";

    /// <summary>
    /// The notes for both of a table's axes, from its definition and the values that can be logged.
    /// </summary>
    /// <param name="known">every value that can be logged, whatever the ECU; null when that isn't known</param>
    internal static FollowNotes Notes(TableDefinition table, IReadOnlyList<LoggableValue>? known)
    {
        FollowNote? x = Note(table.XAxis, table.SizeX, AcrossTheTop, known);
        FollowNote? y = Note(table.YAxis, table.SizeY, DownTheSide, known);
        return new FollowNotes(x, y);
    }

    /// <summary>
    /// What to say about one axis before any values are read, or null when there's nothing to say.
    /// </summary>
    /// <param name="axis">null when the definition doesn't give one, or doesn't say where it is in the ROM</param>
    /// <param name="size">how many cells the table has along the axis</param>
    /// <param name="place">"across the top" or "down the side", to say which axis it is when it has no name</param>
    /// <param name="known">every value that can be logged, whatever the ECU; null when that isn't known</param>
    internal static FollowNote? Note(Axis? axis, int size, string place, IReadOnlyList<LoggableValue>? known)
    {
        if (size == 1)
        {
            return null;
        }
        if (axis is null)
        {
            return NoAxis(place);
        }
        bool hasNumbers = axis.Values is not null && axis.Values.Count == size;
        return Note(axis.Name.Trim(), axis.LogParam, axis.Units, hasNumbers, place, known);
    }

    /// <summary>
    /// The same for an axis that has been read from the ROM.
    /// </summary>
    public static FollowNote? NoteForTracedAxis(TracedAxis? axis, int size, string place, IReadOnlyList<LoggableValue>? known)
    {
        // With only one cell along it, the car is always in that cell. A switch's size is one
        // both ways, so it has no notes either.
        if (size == 1)
        {
            return null;
        }
        if (axis is null)
        {
            return NoAxis(place);
        }
        bool hasNumbers = axis.Labels.Count == size;
        return Note(axis.Name.Trim(), axis.LogParam, axis.Units, hasNumbers, place, known);
    }

    private static FollowNote? Note(string name, string? logParam, string units, bool hasNumbers, string place, IReadOnlyList<LoggableValue>? known)
    {
        if (!hasNumbers)
        {
            string which = name.Length == 0 ? $"The axis {place}" : $"The {name} axis";
            return CantFollow($"{which} has labels, not numbers, so the car can't be placed along it.");
        }

        if (!string.IsNullOrWhiteSpace(logParam))
        {
            return known is null ? null : NoteById(logParam, name, place, units, known);
        }
        if (name.Length == 0)
        {
            return CantFollow($"The definition doesn't say which logged value the axis {place} is, and gives it no name.");
        }
        return known is null ? null : NoteByName(name, units, known);
    }

    /// <summary>
    /// What to say about one axis when a row of values has come in that can't place the car
    /// along it.
    /// </summary>
    /// <param name="note">what was said about the axis before any values were read, or null</param>
    /// <param name="value">the row's value that the axis follows, which has no number; null when it isn't in the row</param>
    /// <param name="replayed">true when the row is from a log, false when it's live</param>
    public static FollowNote? NoteForRow(TracedAxis? axis, FollowNote? note, LiveValue? value, bool replayed)
    {
        // With no axis, there's no value to name, so the note is all there is to say.
        if (axis is null)
        {
            return note;
        }
        // The value being there shows that the axis can be followed, whatever the note says: a
        // device's values aren't among the known ones the note was made from.
        if (value is not null)
        {
            string noNumber = replayed ? "has no value here." : "has no value right now.";
            return CantFollow($"{ValueFollowedBy(axis)} {noNumber}");
        }
        // The reason it can never be followed says more than that it isn't in this row.
        if (note is not null && !note.CanFollow)
        {
            return note;
        }
        string notInRow = replayed ? "isn't in this log." : "isn't being read.";
        return CantFollow($"{ValueFollowedBy(axis)} {notInRow}");
    }

    /// <summary>
    /// What to say about one axis when a row of values has placed the car along it. Null, unless
    /// the value could be another one than the axis's.
    /// </summary>
    /// <param name="value">the row's value that placed the car; null for an axis one cell long, which needs none</param>
    public static FollowNote? NoteWhenPlaced(TracedAxis? axis, LiveValue? value)
    {
        // An axis that gives no ID follows any value of its name, so it doesn't matter which it is.
        if (axis is null || string.IsNullOrWhiteSpace(axis.LogParam) || value is null || value.OtherIds.Count == 0)
        {
            return null;
        }
        return new FollowNote(
            $"More than one logged value is called \"{value.Name}\", and the log doesn't say which its column is; the table takes it as {axis.LogParam}.",
            CanFollow: true);
    }

    // The value an axis follows, as the notes name it, e.g. "Engine Load (g/rev)".
    private static string ValueFollowedBy(TracedAxis axis)
    {
        string name = axis.Name.Trim();
        if (name.Length == 0)
        {
            name = $"Logged value {axis.LogParam}";
        }
        string units = axis.Units.Trim();
        return units.Length == 0 ? name : $"{name} ({units})";
    }

    private static FollowNote CantFollow(string text) => new(text, CanFollow: false);

    private static FollowNote NoAxis(string place) =>
        CantFollow($"The definition doesn't give the axis {place}, so the car can't be placed along it.");

    // For an axis whose definition gives the ID of the logged value it is.
    private static FollowNote? NoteById(string id, string name, string place, string tableUnits, IReadOnlyList<LoggableValue> known)
    {
        var matches = new List<LoggableValue>();
        foreach (LoggableValue value in known)
        {
            if (value.Id == id)
            {
                matches.Add(value);
            }
        }

        if (matches.Count == 0)
        {
            // logger.json may have the ID, but for a value worked out from others, which can't
            // be logged. The words are true for that too.
            string axis = name.Length == 0 ? $"the axis {place}" : $"the {name} axis";
            return CantFollow($"The definition says {axis} is logged value {id}, but logger.json has no value with that ID that RomTrace can log.");
        }
        if (InUnits(matches, tableUnits).Count == 0)
        {
            string shownName = name.Length == 0 ? matches[0].Name : name;
            return CantFollow(OnlyInOtherUnits(shownName, matches, tableUnits));
        }
        return null;
    }

    // For an axis whose definition gives only its name.
    private static FollowNote? NoteByName(string name, string tableUnits, IReadOnlyList<LoggableValue> known)
    {
        var matches = new List<LoggableValue>();
        foreach (LoggableValue value in known)
        {
            if (NameMatch.Matches(name, value.Name))
            {
                matches.Add(value);
            }
        }

        if (matches.Count == 0)
        {
            return CantFollow($"The definition doesn't say which logged value the {name} axis is, and no logged value is called \"{name}\".");
        }
        List<LoggableValue> inTableUnits = InUnits(matches, tableUnits);
        if (inTableUnits.Count == 0)
        {
            return CantFollow(OnlyInOtherUnits(name, matches, tableUnits));
        }

        int differentValues = CountIds(inTableUnits);
        if (differentValues > 1)
        {
            string howMany = differentValues == 2 ? "Two" : $"{differentValues}";
            string units = tableUnits.Trim();
            string inUnits = units.Length == 0 ? "" : $" in {units}";
            return new FollowNote($"{howMany} logged values are called \"{name}\"{inUnits}; the table follows the first one read.", CanFollow: true);
        }
        return null;
    }

    // e.g. "Engine Load is logged in g/rev and %, not in the table's units (kg/rev)."
    private static string OnlyInOtherUnits(string name, List<LoggableValue> matches, string tableUnits)
    {
        var units = new List<string>();
        foreach (LoggableValue value in matches)
        {
            string shown = value.Units.Trim().Length == 0 ? "no units" : value.Units.Trim();
            if (!units.Contains(shown))
            {
                units.Add(shown);
            }
        }
        return $"{name} is logged in {TypedValueText.List(units)}, not in the table's units ({tableUnits.Trim()}).";
    }

    private static List<LoggableValue> InUnits(List<LoggableValue> values, string tableUnits)
    {
        var matches = new List<LoggableValue>();
        foreach (LoggableValue value in values)
        {
            if (UnitsMatch.Matches(tableUnits, value.Units))
            {
                matches.Add(value);
            }
        }
        return matches;
    }

    // The same value in two units has one ID, so it counts once.
    private static int CountIds(List<LoggableValue> values)
    {
        var ids = new HashSet<string>();
        foreach (LoggableValue value in values)
        {
            ids.Add(value.Id);
        }
        return ids.Count;
    }
}
