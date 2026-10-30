namespace SsmLogger.RomEditor.Tests;

public sealed class HeatMapTests
{
    [Fact]
    public void TheLowestIsBlue_TheHighestIsRed_AndTheMiddleIsGreen()
    {
        Assert.Equal("#60a5fa", HeatMap.ColourFor(0, 0, 100));
        Assert.Equal("#4ade80", HeatMap.ColourFor(50, 0, 100));
        Assert.Equal("#f87171", HeatMap.ColourFor(100, 0, 100));
    }

    [Fact]
    public void AValueBetweenTwoColours_IsABlendOfThem()
    {
        // 12.5 is halfway from blue (0) to cyan (25).
        Assert.Equal("#41bcf4", HeatMap.ColourFor(12.5, 0, 100));
        // 87.5 is halfway from yellow (75) to red (100).
        Assert.Equal("#f99e43", HeatMap.ColourFor(87.5, 0, 100));
    }

    [Fact]
    public void AValueOutsideTheRange_GetsTheNearestEndsColour()
    {
        Assert.Equal("#60a5fa", HeatMap.ColourFor(-10, 0, 100));
        Assert.Equal("#f87171", HeatMap.ColourFor(150, 0, 100));
    }

    [Fact]
    public void ColoursFor_RunsFromTheLowestValueToTheHighest()
    {
        Assert.Equal(["#f87171", "#60a5fa", "#4ade80"], HeatMap.ColoursFor([30, -10, 10]));
    }

    [Fact]
    public void ColoursFor_ValuesThatAreAllTheSame_GetOneColour()
    {
        Assert.Equal(["#60a5fa", "#60a5fa"], HeatMap.ColoursFor([7, 7]));
    }

    [Fact]
    public void ColoursFor_AValueThatIsntANumber_GetsNoColour()
    {
        Assert.Equal(["#60a5fa", "", "#f87171"], HeatMap.ColoursFor([1, double.NaN, 2]));
        Assert.Equal([""], HeatMap.ColoursFor([double.PositiveInfinity]));
    }
}
