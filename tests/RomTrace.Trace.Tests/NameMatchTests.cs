using RomTrace.Trace;

namespace RomTrace.Trace.Tests;

public sealed class NameMatchTests
{
    [Theory]
    [InlineData("Made Up Speed", "Made Up Speed")]
    [InlineData("made up SPEED", "Made Up Speed")]
    [InlineData("  Made Up Speed ", "Made Up Speed")]
    [InlineData("Made Up Speed", " made up speed  ")]
    public void Matches(string axisName, string loggedName)
    {
        Assert.True(NameMatch.Matches(axisName, loggedName));
    }

    [Theory]
    [InlineData("Made Up Speed", "Made Up Speed 2")]
    [InlineData("Made Up Speed", "Made  Up Speed")] // only spaces at the ends are ignored
    [InlineData("Speed", "Made Up Speed")]          // the whole name, not part of it
    [InlineData("", "")]                           // an axis with no name matches nothing
    [InlineData("  ", "  ")]
    public void DoesNotMatch(string axisName, string loggedName)
    {
        Assert.False(NameMatch.Matches(axisName, loggedName));
    }
}
