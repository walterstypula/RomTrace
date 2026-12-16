using RomTrace.Core;
using RomTrace.Trace;

namespace RomTrace.RomEditor.Tests;

public sealed class AxisFollowingTests : IDisposable
{
    private const string Across = "across the top";

    private readonly TestRom _testRom = new();

    // Three values stored in the made-up ROM, so the axis can be followed.
    private readonly StoredValues _storedValues;

    public AxisFollowingTests()
    {
        TableDefinition timing = _testRom.Open().Tables.Single(table => table.Name == "Sample Timing");
        _storedValues = timing.XAxis!.Values!;
    }

    public void Dispose() => _testRom.Dispose();

    private Axis AxisOf(string name, string units, string? logParam = null)
    {
        return new Axis(name, logParam, units, _storedValues, Labels: null);
    }

    // The note for an axis of three cells, after checking that it agrees with where the car is
    // really placed by a row that has every known value.
    private static FollowNote? CheckedNote(Axis axis, params LoggableValue[] known)
    {
        FollowNote? note = AxisFollowing.Note(axis, size: 3, Across, known);

        var row = new List<LiveValue>();
        foreach (LoggableValue value in known)
        {
            row.Add(new LiveValue(value.Id, value.Name, value.Units, "1", 1));
        }
        double[] labels = axis.Values is null ? [] : [0.5, 1.0, 1.5];
        var traced = new TracedAxis(axis.LogParam, axis.Name, axis.Units, labels);
        var trace = new TableTrace(3, 1, traced, y: null, valueLogParam: null, valueUnits: "");
        Assert.Equal(trace.CanPlaceAlongX(row), note is null || note.CanFollow);
        // The axis as read from the ROM gets the same note as its definition does.
        Assert.Equal(note, AxisFollowing.NoteForTracedAxis(traced, size: 3, Across, known));

        return note;
    }

    private static void AssertCantFollow(string text, FollowNote? note)
    {
        Assert.Equal(new FollowNote(text, CanFollow: false), note);
    }

    [Fact]
    public void AnAxisReadFromTheRom_NeedsAValueForEachCell()
    {
        var load = new LoggableValue("P1", "Engine Load", "g/rev");
        var axis = new TracedAxis(null, "Engine Load", "g/rev", [0.5, 1.0]);

        Assert.Null(AxisFollowing.NoteForTracedAxis(axis, size: 2, Across, [load]));
        AssertCantFollow("The Engine Load axis has labels, not numbers, so the car can't be placed along it.",
            AxisFollowing.NoteForTracedAxis(axis, size: 3, Across, [load]));
        AssertCantFollow("The definition doesn't give the axis across the top, so the car can't be placed along it.",
            AxisFollowing.NoteForTracedAxis(null, size: 3, Across, [load]));
        Assert.Null(AxisFollowing.NoteForTracedAxis(null, size: 1, Across, [load]));
    }

    [Fact]
    public void AnAxisThatCanBeFollowed_HasNoNote()
    {
        var load = new LoggableValue("P1", "Engine Load", "g/rev");

        Assert.Null(CheckedNote(AxisOf("Engine Load", "g/rev"), load));
        Assert.Null(CheckedNote(AxisOf(" engine load ", "G/REV"), load));
        Assert.Null(CheckedNote(AxisOf("Another Name", "g/rev", "P1"), load));
        Assert.Null(CheckedNote(AxisOf("Engine Load", ""), load)); // no units takes any
        Assert.Null(CheckedNote(AxisOf("Engine Load", "g/rev", " "), load)); // a blank ID is no ID
    }

    [Fact]
    public void FixedLabels_CantBeFollowed()
    {
        var gear = new LoggableValue("P5", "Gear", "gear");

        AssertCantFollow("The Gear axis has labels, not numbers, so the car can't be placed along it.",
            CheckedNote(new Axis("Gear", "P5", "gear", Values: null, ["1st", "2nd", "3rd"]), gear));
        AssertCantFollow("The axis across the top has labels, not numbers, so the car can't be placed along it.",
            CheckedNote(new Axis("", null, "", Values: null, ["1st", "2nd", "3rd"]), gear));
    }

    [Fact]
    public void NoIdAndNoName_CantBeFollowed()
    {
        AssertCantFollow("The definition doesn't say which logged value the axis across the top is, and gives it no name.",
            CheckedNote(AxisOf(" ", "g/rev"), new LoggableValue("P1", "", "g/rev")));
    }

    [Fact]
    public void NoLoggedValueOfItsName()
    {
        AssertCantFollow("The definition doesn't say which logged value the Engine Load axis is, and no logged value is called \"Engine Load\".",
            CheckedNote(AxisOf("Engine Load", "g/rev"), new LoggableValue("P2", "Engine Speed", "rpm")));
    }

    [Fact]
    public void LoggedOnlyInOtherUnits_SaysWhich()
    {
        LoggableValue[] known =
        [
            new("P1", "Engine Load", "g/rev"),
            new("P1", "Engine Load", "%"),
            new("P6", "Engine Load", "%"), // said once
            new("P7", "Engine Load", ""),
        ];

        AssertCantFollow("Engine Load is logged in g/rev, % and no units, not in the table's units (kg/rev).",
            CheckedNote(AxisOf("Engine Load", "kg/rev"), known));
        // With an ID, only that value's units count, and its own name is used if the axis has none.
        AssertCantFollow("Engine Load is logged in g/rev and %, not in the table's units (kg/rev).",
            CheckedNote(AxisOf("", "kg/rev", "P1"), known));
    }

    [Fact]
    public void AnIdThatCantBeLogged_IsSaid_EvenWhenAValueHasTheAxisName()
    {
        var load = new LoggableValue("P1", "Engine Load", "g/rev");

        AssertCantFollow("The definition says the Engine Load axis is logged value P999, but logger.json has no value with that ID that RomTrace can log.",
            CheckedNote(AxisOf("Engine Load", "g/rev", "P999"), load));
        AssertCantFollow("The definition says the axis across the top is logged value P999, but logger.json has no value with that ID that RomTrace can log.",
            CheckedNote(AxisOf("", "g/rev", "P999"), load));
    }

    [Fact]
    public void SeveralValuesOfItsName_IsOnlySomethingToKnow()
    {
        var first = new LoggableValue("P1", "Engine Load", "g/rev");
        var second = new LoggableValue("E7", "Engine Load", "g/rev");
        var third = new LoggableValue("E8", "Engine Load", "g/rev");

        Assert.Equal(new FollowNote("Two logged values are called \"Engine Load\" in g/rev; the table follows the first one read.", CanFollow: true),
            CheckedNote(AxisOf("Engine Load", "g/rev"), first, second));
        Assert.Equal(new FollowNote("3 logged values are called \"Engine Load\"; the table follows the first one read.", CanFollow: true),
            CheckedNote(AxisOf("Engine Load", ""), first, second, third));

        // One value in two units is still one value, and an ID says which of several it is.
        Assert.Null(CheckedNote(AxisOf("Engine Load", ""), first, first with { Units = "%" }));
        Assert.Null(CheckedNote(AxisOf("Engine Load", "g/rev", "P1"), first, second));
    }

    [Fact]
    public void NamesWithSpacesAndQuotes_AreSaidAsTheyAre_AndAnEmptyListMatchesNothing()
    {
        var load = new LoggableValue("P1", "Engine Load", "g/rev");

        // A name with a quote in it goes in the sentence as it is.
        AssertCantFollow("The definition doesn't say which logged value the Boost \"A\" Target axis is, and no logged value is called \"Boost \"A\" Target\".",
            CheckedNote(AxisOf("Boost \"A\" Target", "psi"), load));
        // Nothing can be logged, so nothing matches, which isn't the same as not knowing.
        Assert.NotNull(CheckedNote(AxisOf("Engine Load", "g/rev")));
    }

    [Fact]
    public void OneCellAlong_HasNoNote_WithAnAxisOrWithout()
    {
        Assert.Null(AxisFollowing.Note(new Axis("Gear", null, "", Values: null, ["1st"]), size: 1, Across, []));
        Assert.Null(AxisFollowing.Note(AxisOf("Engine Load", "g/rev"), size: 1, Across, []));
        Assert.Null(AxisFollowing.Note(null, size: 1, Across, []));
    }

    [Fact]
    public void ASwitch_HasNoNotes()
    {
        TableDefinition table = _testRom.Open().Tables.Single(table => table.Kind == TableKind.Switch && !table.IsChecksum);

        Assert.Equal(new FollowNotes(null, null), AxisFollowing.Notes(table, []));
    }

    [Fact]
    public void NoAxis_WithSeveralCells_CantBeFollowed()
    {
        const string NoAxis = "The definition doesn't give the axis across the top, so the car can't be placed along it.";

        AssertCantFollow(NoAxis, AxisFollowing.Note(null, size: 3, Across, []));
        AssertCantFollow(NoAxis, AxisFollowing.Note(null, size: 3, Across, known: null));
        // And it's the truth: no row can place the car.
        var trace = new TableTrace(3, 1, x: null, y: null, valueLogParam: null, valueUnits: "");
        Assert.False(trace.CanPlaceAlongX([new LiveValue("P1", "Engine Load", "g/rev", "1", 1)]));
    }

    [Fact]
    public void Notes_SayWhichAxisHasNoName()
    {
        TableDefinition timing = _testRom.Open().Tables.Single(table => table.Name == "Sample Timing");
        TableDefinition noNames = timing with
        {
            XAxis = timing.XAxis! with { Name = "", LogParam = null },
            YAxis = timing.YAxis! with { Name = "", LogParam = null },
        };

        FollowNotes notes = AxisFollowing.Notes(noNames, []);

        AssertCantFollow("The definition doesn't say which logged value the axis across the top is, and gives it no name.", notes.X);
        AssertCantFollow("The definition doesn't say which logged value the axis down the side is, and gives it no name.", notes.Y);
    }

    [Fact]
    public void WithoutTheKnownValues_OnlyWhatTheDefinitionTells_IsSaid()
    {
        Assert.NotNull(AxisFollowing.Note(new Axis("Gear", null, "", Values: null, ["1st", "2nd", "3rd"]), size: 3, Across, known: null));
        Assert.NotNull(AxisFollowing.Note(AxisOf("", "g/rev"), size: 3, Across, known: null));
        Assert.Null(AxisFollowing.Note(AxisOf("Engine Load", "g/rev"), size: 3, Across, known: null));
        Assert.Null(AxisFollowing.Note(AxisOf("Engine Load", "g/rev", "P999"), size: 3, Across, known: null));
    }

    [Fact]
    public void NoteForRow_KeepsTheReasonItCanNeverBeFollowed_ElseSaysWhatTheRowLacks()
    {
        var load = new TracedAxis(null, "Engine Load", "g/rev", [0.5, 1.0, 1.5]);
        var never = new FollowNote("Never.", CanFollow: false);
        var several = new FollowNote("Several.", CanFollow: true);

        Assert.Equal(never, AxisFollowing.NoteForRow(load, never, value: null, replayed: false));
        AssertCantFollow("Engine Load (g/rev) isn't being read.", AxisFollowing.NoteForRow(load, several, value: null, replayed: false));
        AssertCantFollow("Engine Load (g/rev) isn't in this log.", AxisFollowing.NoteForRow(load, several, value: null, replayed: true));
        AssertCantFollow("Engine Load (g/rev) isn't being read.", AxisFollowing.NoteForRow(load, null, value: null, replayed: false));
        AssertCantFollow("Engine Load isn't being read.", AxisFollowing.NoteForRow(load with { Units = "" }, null, value: null, replayed: false));
        AssertCantFollow("Logged value P8 (rpm) isn't being read.",
            AxisFollowing.NoteForRow(new TracedAxis("P8", "", "rpm", [1, 2]), null, value: null, replayed: false));
        Assert.Equal(never, AxisFollowing.NoteForRow(null, never, value: null, replayed: false));
    }

    [Fact]
    public void NoteForRow_AValueWithNoNumber_SaysSo_WhateverTheNoteWas()
    {
        var load = new TracedAxis(null, "Engine Load", "g/rev", [0.5, 1.0, 1.5]);
        var never = new FollowNote("Never.", CanFollow: false);
        var noNumber = new LiveValue("", "Engine Load", "g/rev", "", null);

        AssertCantFollow("Engine Load (g/rev) has no value right now.", AxisFollowing.NoteForRow(load, never, noNumber, replayed: false));
        AssertCantFollow("Engine Load (g/rev) has no value here.", AxisFollowing.NoteForRow(load, never, noNumber, replayed: true));
        AssertCantFollow("Engine Load (g/rev) has no value right now.", AxisFollowing.NoteForRow(load, null, noNumber, replayed: false));
    }

    [Fact]
    public void NoteWhenPlaced_SaysWhenTheValueCouldBeAnother_IfTheAxisSaysWhichItIs()
    {
        var byId = new TracedAxis("P7", "Load", "g/rev", [0.5, 1.0, 1.5]);
        var sure = new LiveValue("P7", "Engine Load", "g/rev", "1", 1);
        LiveValue unsure = sure with { Id = "P1", OtherIds = ["P7"] };

        Assert.Equal(new FollowNote("More than one logged value is called \"Engine Load\", and the log doesn't say which its column is; the table takes it as P7.", CanFollow: true),
            AxisFollowing.NoteWhenPlaced(byId, unsure));
        Assert.Null(AxisFollowing.NoteWhenPlaced(byId, sure));
        Assert.Null(AxisFollowing.NoteWhenPlaced(byId with { LogParam = null }, unsure)); // any value of its name will do
        Assert.Null(AxisFollowing.NoteWhenPlaced(byId, value: null));
        Assert.Null(AxisFollowing.NoteWhenPlaced(axis: null, value: null));
    }
}
