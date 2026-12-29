namespace RomTrace.PatchDataFinder.Tests;

/// <summary>
/// The list decides what can be changed on a running engine, so a mistake in it matters.
/// </summary>
public class KnownTablesTests
{
    [Theory]
    [InlineData("Cut")]
    [InlineData("Limit")]
    [InlineData("Knock Detection")]
    [InlineData("Throttle Plate")]
    [InlineData("Requested Torque")]
    public void NothingThatProtectsTheEngine_OrMovesTheThrottle_IsInIt(string words)
    {
        Assert.DoesNotContain(KnownTables.All, table => table.Name.Contains(words, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EveryName_IsThereOnce()
    {
        Assert.Equal(KnownTables.All.Count, KnownTables.All.Select(table => table.Name).Distinct().Count());
    }

    [Fact]
    public void EveryTableThatGoesWithAnother_IsInItToo()
    {
        Assert.All(
            KnownTables.All.Where(table => table.GoesWith is not null),
            table => Assert.Contains(KnownTables.All, other => other.Name == table.GoesWith));
    }
}
