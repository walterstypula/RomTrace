namespace SsmLogger.RomEditor.Tests;

public sealed class TableInterpolationTests
{
    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(1, 0, 2)]
    [InlineData(0.5, 0, 1.5)]
    [InlineData(0.5, 0.5, 3)]     // the middle of 1, 2, 4 and 5
    [InlineData(1, 1, 5)]         // the last column and row: nothing past them to go towards
    public void ValueAt_WorksOutTheValueBetweenTheCellsAround(double column, double row, double expected)
    {
        // 1 2
        // 4 5
        Assert.Equal(expected, TableInterpolation.ValueAt([1, 2, 4, 5], 2, 2, column, row));
    }
}
