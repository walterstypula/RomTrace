using System.Text.Json;
using RomTrace.Trace;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// What the ROM tab says on a table about following the car along its axes.
/// </summary>
public sealed class FollowNoteSessionTests : IDisposable
{
    private const string NoLoadLogged =
        "The definition doesn't say which logged value the Engine Load axis is, and no logged value is called \"Engine Load\".";

    private readonly TestRom _testRom = new();
    private readonly string _loggerPath;
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public FollowNoteSessionTests()
    {
        _testRom.Write("test.bin");
        _loggerPath = Path.Combine(_testRom.Folder, "logger.json");
        string recipesPath = Path.Combine(_testRom.Folder, Recipes.FileName);
        File.WriteAllText(recipesPath, """
            { "stacks": [ { "name": "Sample Total", "base": ["Sample Advance"], "advance": ["Sample Timing"] } ] }
            """);
        _session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: recipesPath,
            loggerDefinitionsPath: () => _loggerPath);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private RomTraceMessage LastTrace => _sent.OfType<RomTraceMessage>().Last();

    // Writes a made-up logger.json with engine speed (P2) in it, and P1 with this name.
    private void WriteLoggerFile(string nameOfP1)
    {
        File.WriteAllText(_loggerPath, $$"""
            { "formatVersion": 1, "protocols": [ { "id": "SSM", "parameters": [
              { "id": "P1", "name": "{{nameOfP1}}", "ecuByteIndex": 9, "ecuBit": 3, "addresses": ["0x000101"],
                "conversions": [ { "units": "g/rev", "expression": "x", "format": "0" } ] },
              { "id": "P2", "name": "Engine Speed", "ecuByteIndex": 9, "ecuBit": 2, "addresses": ["0x000102"],
                "conversions": [ { "units": "rpm", "expression": "x", "format": "0" } ] }
            ] } ] }
            """);
    }

    private async Task OpenAsync(string table)
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: table));
    }

    private static readonly LiveValue Speed = new("P2", "Engine Speed", "rpm", "1000", 1000);
    private static readonly LiveValue DeviceLoad = new("", "Engine Load", "g/rev", "0.5", 0.5);

    private static FollowNote CantFollow(string text) => new(text, CanFollow: false);

    // Sample Advance's axes have names, but no logger parameters.
    [Theory]
    [InlineData("Sample Advance")]
    [InlineData("Sample Total")] // a combined table has its base table's axes
    public async Task ATable_SaysWhyItCantFollowTheCar_WithNoEcu(string table)
    {
        WriteLoggerFile(nameOfP1: "Made Up Load");

        await OpenAsync(table);

        Assert.Equal(table, LastTable.Name);
        Assert.Equal(CantFollow(NoLoadLogged), LastTable.XFollowNote);
        Assert.Null(LastTable.YFollowNote);
    }

    [Fact]
    public async Task ATable_SaysNothing_WhenItCanFollowTheCar_OrWithNoLoggerFile()
    {
        await OpenAsync("Sample Advance");
        Assert.Null(LastTable.XFollowNote);

        WriteLoggerFile(nameOfP1: "Engine Load");
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Advance"));
        Assert.Null(LastTable.XFollowNote);
        Assert.Null(LastTable.YFollowNote);
    }

    // Takes Sample Advance's axes' addresses out of the definitions, so it's shown without them.
    private void TakeOutTheAxesOfSampleAdvance()
    {
        string path = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string json = File.ReadAllText(path);
        const string XAddress = ", \"storageAddress\": \"2D8\"";
        const string YAddress = ", \"storageAddress\": \"2E0\"";
        Assert.Contains(XAddress, json);
        Assert.Contains(YAddress, json);
        File.WriteAllText(path, json.Replace(XAddress, "").Replace(YAddress, ""));
    }

    [Fact]
    public async Task ATableWithoutItsAxes_SaysSo_BeforeAndAfterARow()
    {
        TakeOutTheAxesOfSampleAdvance();
        WriteLoggerFile(nameOfP1: "Engine Load");
        FollowNote noX = CantFollow("The definition doesn't give the axis across the top, so the car can't be placed along it.");
        FollowNote noY = CantFollow("The definition doesn't give the axis down the side, so the car can't be placed along it.");

        await OpenAsync("Sample Advance");
        Assert.Null(LastTable.X);
        Assert.Null(LastTable.Y);
        Assert.Equal(noX, LastTable.XFollowNote);
        Assert.Equal(noY, LastTable.YFollowNote);

        _session.ShowLiveValues([Speed]);
        Assert.Null(LastTrace.Position);
        Assert.Equal(noX, LastTrace.XFollowNote);
        Assert.Equal(noY, LastTrace.YFollowNote);
    }

    [Fact]
    public async Task ATickedValueWithNoNumberYet_IsNotSaidToBeUnread()
    {
        WriteLoggerFile(nameOfP1: "Engine Load");
        await OpenAsync("Sample Timing");

        _session.ShowLiveValues([Speed, new LiveValue("P1", "Engine Load", "g/rev", "", null)]);

        Assert.Equal(CantFollow("Engine Load (g/rev) has no value right now."), LastTrace.XFollowNote);
    }

    [Fact]
    public async Task ADeviceValueWithNoNumber_IsSaidToHaveNone_NotToBeMissing()
    {
        // logger.json has no value of the axis's name: only the device does.
        WriteLoggerFile(nameOfP1: "Made Up Load");
        await OpenAsync("Sample Advance");
        LiveValue noNumber = DeviceLoad with { Text = "", Number = null };

        _session.ShowLiveValues([Speed, noNumber]);
        Assert.Equal(CantFollow("Engine Load (g/rev) has no value right now."), LastTrace.XFollowNote);

        _session.UseReplayedLogs([new LogRows("drive.csv", [TimeSpan.Zero], [[Speed, noNumber]])]);
        _session.ShowReplayedValues([Speed, noNumber]);
        Assert.Equal(CantFollow("Engine Load (g/rev) has no value here."), LastTrace.XFollowNote);
        Assert.Null(LastTrace.YFollowNote);
    }

    [Fact]
    public async Task AReplayedValueThatCouldBeAnother_PlacesTheCar_AndSaysSo()
    {
        WriteLoggerFile(nameOfP1: "Engine Load");
        await OpenAsync("Sample Timing"); // its load axis is P1
        var load = new LiveValue("P7", "Engine Load", "g/rev", "0.5", 0.5) { OtherIds = ["P1"] };

        _session.UseReplayedLogs([new LogRows("drive.csv", [TimeSpan.Zero], [[Speed, load]])]);
        _session.ShowReplayedValues([Speed, load]);

        Assert.NotNull(LastTrace.Position);
        Assert.Equal(1, LastTrace.Hits.Sum());
        Assert.NotNull(LastTrace.XFollowNote);
        Assert.True(LastTrace.XFollowNote.CanFollow);
        Assert.Contains("the table takes it as P1", LastTrace.XFollowNote.Text);
        Assert.Null(LastTrace.YFollowNote);
    }

    [Fact]
    public async Task AnEntryInTheLoggerFileWithNoIdOrName_DoesntStopATableOpening()
    {
        File.WriteAllText(_loggerPath, """
            { "formatVersion": 1, "protocols": [ { "id": "SSM", "parameters": [
              { "ecuByteIndex": 9, "ecuBit": 3, "addresses": ["0x000101"],
                "conversions": [ { "units": "g/rev", "expression": "x", "format": "0" } ] },
              { "id": "P2", "ecuByteIndex": 9, "ecuBit": 2, "addresses": ["0x000102"],
                "conversions": [ { "units": "rpm", "expression": "x", "format": "0" } ] }
            ] } ] }
            """);

        await OpenAsync("Sample Advance");

        Assert.Equal("Sample Advance", LastTable.Name);
        Assert.Equal(CantFollow(NoLoadLogged), LastTable.XFollowNote);
    }

    [Fact]
    public async Task ARowWithoutTheAxisValue_SaysSo_LiveAndReplayed()
    {
        WriteLoggerFile(nameOfP1: "Engine Load");
        await OpenAsync("Sample Timing");

        _session.ShowLiveValues([Speed]);
        Assert.Null(LastTrace.Position);
        Assert.Equal(CantFollow("Engine Load (g/rev) isn't being read."), LastTrace.XFollowNote);
        Assert.Null(LastTrace.YFollowNote);

        _session.UseReplayedLogs([new LogRows("drive.csv", [TimeSpan.Zero], [[Speed]])]);
        _session.ShowReplayedValues([Speed]);
        Assert.Equal(CantFollow("Engine Load (g/rev) isn't in this log."), LastTrace.XFollowNote);
        Assert.Null(LastTrace.YFollowNote);
    }

    [Fact]
    public async Task ARow_KeepsTheTablesNote_UnlessItPlacesTheCar()
    {
        WriteLoggerFile(nameOfP1: "Made Up Load");
        await OpenAsync("Sample Advance");

        _session.ShowLiveValues([Speed]);
        Assert.Equal(CantFollow(NoLoadLogged), LastTrace.XFollowNote);

        // logger.json doesn't have a device's values, but they can be followed.
        _session.ShowLiveValues([Speed, DeviceLoad]);
        Assert.NotNull(LastTrace.Position);
        Assert.Null(LastTrace.XFollowNote);
        Assert.Null(LastTrace.YFollowNote);
    }

    [Fact]
    public async Task TheMessageSentWhenLogsAreUsed_HasTheTablesNotes()
    {
        WriteLoggerFile(nameOfP1: "Made Up Load");
        await OpenAsync("Sample Advance");

        _session.UseReplayedLogs([new LogRows("drive.csv", [TimeSpan.Zero], [[Speed]])]);

        Assert.Empty(LastTrace.Values);
        Assert.Equal(CantFollow(NoLoadLogged), LastTrace.XFollowNote);
        Assert.Null(LastTrace.YFollowNote);
    }

    [Fact]
    public async Task ATableShownAgain_UsesTheLoggerFileAsItIsNow()
    {
        WriteLoggerFile(nameOfP1: "Made Up Load");
        await OpenAsync("Sample Advance");

        WriteLoggerFile(nameOfP1: "Engine Load");
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Advance"));

        Assert.Null(LastTable.XFollowNote);
        _session.ShowLiveValues([Speed]);
        Assert.Equal(CantFollow("Engine Load (g/rev) isn't being read."), LastTrace.XFollowNote);
    }

    [Fact]
    public async Task ThePage_GetsTheNotesUnderTheseNames()
    {
        WriteLoggerFile(nameOfP1: "Made Up Load");
        await OpenAsync("Sample Advance");
        _session.ShowLiveValues([]);

        JsonElement table = JsonSerializer.SerializeToElement(LastTable, JsonSerializerOptions.Web);
        JsonElement note = table.GetProperty("xFollowNote");
        Assert.Equal(NoLoadLogged, note.GetProperty("text").GetString());
        Assert.False(note.GetProperty("canFollow").GetBoolean());

        JsonElement trace = JsonSerializer.SerializeToElement(LastTrace, JsonSerializerOptions.Web);
        Assert.Equal(NoLoadLogged, trace.GetProperty("xFollowNote").GetProperty("text").GetString());
        Assert.Equal("Engine Speed (rpm) isn't being read.", trace.GetProperty("yFollowNote").GetProperty("text").GetString());
    }
}
