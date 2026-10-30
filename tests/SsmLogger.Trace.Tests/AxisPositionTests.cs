namespace SsmLogger.Trace.Tests;

public sealed class AxisPositionTests
{
    [Theory]
    [InlineData(1000, 0)]
    [InlineData(2000, 1)]
    [InlineData(3000, 1.5)]
    [InlineData(4000, 2)]
    [InlineData(500, 0)]   // before the first label
    [InlineData(9000, 2)]  // past the last
    public void Find_OnAnAxisGoingUp(double value, double expected)
    {
        Assert.Equal(expected, AxisPosition.Find([1000, 2000, 4000], value), precision: 9);
    }

    [Theory]
    [InlineData(40, 0)]
    [InlineData(25, 1.25)]
    [InlineData(10, 2)]
    [InlineData(50, 0)]
    [InlineData(0, 2)]
    public void Find_OnAnAxisGoingDown(double value, double expected)
    {
        Assert.Equal(expected, AxisPosition.Find([40, 30, 10], value), precision: 9);
    }

    [Fact]
    public void Find_WithOneLabel_IsAlwaysThatLabel()
    {
        Assert.Equal(0, AxisPosition.Find([5], 99));
    }

    [Fact]
    public void Find_BetweenTwoEqualLabels_IsTheFirst()
    {
        Assert.Equal(1, AxisPosition.Find([0, 10, 10, 20], 10));
    }
}
