using SsmLogger.Trace;

namespace SsmLogger.Trace.Tests;

public sealed class UnitsMatchTests
{
    [Theory]
    [InlineData("rpm", "rpm")]
    [InlineData("RPM", "rpm")]
    [InlineData("Degrees F", "F")]
    [InlineData("Temperature (C)", "C")]
    [InlineData(" g/rev ", "g/rev")]
    [InlineData("", "psi")] // a table that gives no units takes any
    public void Matches(string tableUnits, string loggedUnits)
    {
        Assert.True(UnitsMatch.Matches(tableUnits, loggedUnits));
    }

    [Theory]
    [InlineData("Degrees F", "C")]
    [InlineData("kPa", "psi")]
    [InlineData("rpm", "")]
    [InlineData("Fahrenheit", "F")] // only whole words count
    public void DoesNotMatch(string tableUnits, string loggedUnits)
    {
        Assert.False(UnitsMatch.Matches(tableUnits, loggedUnits));
    }
}
