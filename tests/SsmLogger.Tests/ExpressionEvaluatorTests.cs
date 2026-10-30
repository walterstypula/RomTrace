using SsmLogger.Core;

namespace SsmLogger.Tests;

public class ExpressionEvaluatorTests
{
    [Theory]
    [InlineData("x", 5, 5)]
    [InlineData("x/8", 4000, 500)]
    [InlineData("1+2*3", 0, 7)]
    [InlineData("(x-50)*9/5+32", 140, 194)]
    [InlineData("(x-128)*100/128", 64, -50)]
    [InlineData("x/.84", 84, 100)]
    [InlineData("-x+1", 3, -2)]
    [InlineData("14.7/(1+x)", 0, 14.7)]
    [InlineData("(x*7.8125e-3)-1.0", 256, 1)]
    [InlineData("(x--1.0e2)/1.0e-2", -50, 5000)]
    [InlineData("x*1.0E-4", 20000, 2)]
    [InlineData("x*1e+2", 3, 300)]
    [InlineData("x*2E2", 3, 600)]
    [InlineData("x*2e1", 3, 60)]
    public void Evaluate_GivesTheRightAnswer(string expression, double x, double expected)
    {
        Assert.Equal(expected, ExpressionEvaluator.Evaluate(expression, x), precision: 6);
    }

    [Theory]
    [InlineData("x+")]
    [InlineData("(x")]
    [InlineData("x y")]
    [InlineData("P8*2")]
    [InlineData("x*1.0e")]
    [InlineData("x*1.0e-")]
    [InlineData("x*1.0E+")]
    public void Evaluate_BadExpression_Throws(string expression)
    {
        Assert.Throws<FormatException>(() => ExpressionEvaluator.Evaluate(expression, 1));
    }
}
