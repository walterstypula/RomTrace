namespace RomTrace.RomEditor.Tests;

public class ScalingTests
{
    private static Scaling WithFormat(string format) => new("", "x", "x", format, 1, 10);

    [Theory]
    [InlineData("#", 0, "0")]
    [InlineData("#", 0.4, "0")]
    [InlineData("#", 1234.6, "1235")]
    [InlineData("0.00", -0.001, "0.00")]
    [InlineData("0.00", -1.5, "-1.50")]
    [InlineData("#0.000", 2, "2.000")]
    [InlineData("#.00", 0.5, ".50")]
    public void Show_UsesTheFormat_AndShowsZeroAsZero(string format, double value, string expected)
    {
        Assert.Equal(expected, WithFormat(format).Show(value));
    }

    [Fact]
    public void ToValueAndBack_UseTheFormulas()
    {
        var scaling = new Scaling("degrees", "(x*3.515625e-1)-2.0e1", "(x+2.0e1)/3.515625e-1", "0.00", 0.35, 1);

        Assert.Equal(15.15625, scaling.ToValue(100));
        Assert.Equal(100, scaling.ToStored(15.15625), precision: 9);
    }

    [Fact]
    public void ToStored_WithoutAToByteFormula_Throws()
    {
        var scaling = new Scaling("", "x", null, "0", 1, 10);

        Assert.False(scaling.CanConvertBack);
        Assert.Throws<InvalidOperationException>(() => scaling.ToStored(1));
    }

    [Theory]
    [InlineData(-5.0, false)]
    [InlineData(14.7, false)]
    [InlineData(-5.1, true)]
    [InlineData(14.8, true)]
    public void IsPastLimits_GoesByMinAndMax(double value, bool past)
    {
        var scaling = new Scaling("AFR", "x", "x", "0.0", 0.1, 1, Min: -5, Max: 14.7);

        Assert.Equal(past, scaling.IsPastLimits(value));
    }

    [Fact]
    public void IsPastLimits_AValueAHairPastALimit_AsAFloatGivesIt_CountsAsAtTheLimit()
    {
        var scaling = new Scaling("AFR", "x", "x", "0.0", 0.1, 1, Max: 14.7);

        Assert.False(scaling.IsPastLimits(14.7 + 1e-7));
    }

    [Fact]
    public void IsPastLimits_WithNoLimits_IsNeverTrue()
    {
        var scaling = new Scaling("", "x", "x", "0", 1, 10);

        Assert.False(scaling.IsPastLimits(double.MaxValue));
        Assert.False(scaling.IsPastLimits(double.MinValue));
    }

    [Fact]
    public void IsPastLimits_NotANumber_IsPastThem_WhenThereAreAny()
    {
        Assert.True(new Scaling("", "x", "x", "0", 1, 10, Max: 5).IsPastLimits(double.NaN));
        Assert.True(new Scaling("", "x", "x", "0", 1, 10, Min: 5).IsPastLimits(double.NaN));
        Assert.False(new Scaling("", "x", "x", "0", 1, 10).IsPastLimits(double.NaN));
    }
}
