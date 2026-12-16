using System.Text.Json;
using System.Text.Json.Nodes;
using RomTrace.Definitions.Json;
using RomTrace.RomEditor;
using RomTrace.RomEditor.Tests;
using RomTrace.Trace;

namespace RomTrace.AgentRom.Tests;

/// <summary>
/// What's given of a table so a log can be placed in it.
/// </summary>
/// <remarks>
/// Sample Timing is 3 across and 2 down: loads 0.5, 1.0 and 1.5, and 1000 and 2000 rpm.
/// </remarks>
public sealed class TableShapeTests : IAsyncLifetime
{
    private readonly TestRom _testRom = new();
    private readonly RomSession _session;
    private readonly AgentAccess _access;

    public TableShapeTests()
    {
        _testRom.Write("test.bin");
        _session = new RomSession(() => _testRom.DefinitionFolder, [new JsonDefinitionFormat()], new FakeFileDialogs());
        _access = new AgentAccess(_session);
    }

    public async Task InitializeAsync()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        _access.Run(new AgentCommand("agent.allow", _session.OpenRomNumber, On: true));
    }

    public Task DisposeAsync()
    {
        _testRom.Dispose();
        return Task.CompletedTask;
    }

    private Task<JsonObject> DescribeAsync(string table)
    {
        var arguments = new ToolArguments(JsonSerializer.SerializeToElement(new { table }));
        return _access.RunAsync(_access.SwitchNumber!.Value, rom => TableShape.Describe(rom, arguments));
    }

    // Read back from text, as it is at the other end of the link.
    private async Task<TableShape> ShapeOfAsync(string table)
    {
        JsonObject answer = await DescribeAsync(table);
        return TableShape.Read(JsonNode.Parse(answer.ToJsonString())!.AsObject());
    }

    private static void AssertAxis(string? logParam, string name, string units, double[] values, TracedAxis? axis)
    {
        Assert.NotNull(axis);
        Assert.Equal((logParam, name, units), (axis.LogParam, axis.Name, axis.Units));
        Assert.Equal(values, axis.Labels);
    }

    [Fact]
    public async Task ATablesShape_IsItsSizeAndAxes()
    {
        TableShape shape = await ShapeOfAsync("Sample Timing");

        Assert.Equal((3, 2), (shape.SizeX, shape.SizeY));
        AssertAxis("P1", "Engine Load", "g/rev", [0.5, 1.0, 1.5], shape.X);
        AssertAxis("P2", "Engine Speed", "rpm", [1000, 2000], shape.Y);
    }

    [Fact]
    public async Task AnAxisTheUserJustChanged_IsGivenAsItIsNow_WithAllItsDigits()
    {
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "x", Indexes: [1], Value: "1.1", RomNumber: _session.OpenRomNumber));

        TableShape shape = await ShapeOfAsync("Sample Timing");

        // What a 4-byte float has for 1.1, not the 1.1 that's shown.
        Assert.Equal([0.5, (double)1.1f, 1.5], shape.X!.Labels);
        Assert.NotEqual(1.1, shape.X.Labels[1]);
    }

    [Fact]
    public async Task FixedLabels_AndNoAxis_HaveNoValues()
    {
        TableShape limit = await ShapeOfAsync("Sample Limit");
        TracedAxis labels = Assert.Single(new[] { limit.X, limit.Y }, axis => axis is not null)!;
        Assert.Empty(labels.Labels);

        TableShape scalar = await ShapeOfAsync("Sample Scalar");
        Assert.Equal((1, 1), (scalar.SizeX, scalar.SizeY));
        Assert.Null(scalar.X);
        Assert.Null(scalar.Y);
    }

    [Fact]
    public async Task AnAxisValueThatIsntANumber_IsStillNotOneAfterTheLink()
    {
        byte[] bytes = TestRom.Bytes();
        new byte[] { 0x7F, 0xC0, 0, 0 }.CopyTo(bytes, 0xE4); // not a number, as a float
        File.WriteAllBytes(Path.Combine(_testRom.Folder, "nan.bin"), bytes);
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "nan.bin")));
        _access.Run(new AgentCommand("agent.allow", _session.OpenRomNumber, On: true));

        TableShape shape = await ShapeOfAsync("Sample Timing");

        Assert.Equal([0.5, double.NaN, 1.5], shape.X!.Labels);
    }

    [Theory]
    [InlineData("Sample Switch", "is a switch")]
    [InlineData("Checksum Fix", "holds the ROM's checksums")]
    [InlineData("Sample Nothing", "has no table \"Sample Nothing\"")]
    public async Task ATableALogHasNoPlaceIn_IsRefused(string table, string why)
    {
        var refused = await Assert.ThrowsAsync<ToolException>(() => DescribeAsync(table));

        Assert.Contains(why, refused.Message);
    }

    [Fact]
    public async Task GivingTheShape_ChangesNothing()
    {
        await DescribeAsync("Sample Timing");

        Assert.False(await _session.EditOpenRomAsync(_session.OpenRomNumber, null, TimeSpan.FromSeconds(5),
            rom => new RomEdit<bool>(rom.Rom.HasUnsavedChanges)));
    }
}
