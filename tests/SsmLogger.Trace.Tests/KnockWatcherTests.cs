namespace SsmLogger.Trace.Tests;

public sealed class KnockWatcherTests
{
    private static LiveValue Value(string name, double? number)
    {
        return new LiveValue("", name, "", number?.ToString() ?? "", number);
    }

    [Fact]
    public void TheKnockCorrectionFalling_IsKnock_ButStayingPulledIsNot()
    {
        var watcher = new KnockWatcher();

        Assert.False(watcher.HeardKnock([Value("Feedback Knock Correction", 0)]));
        Assert.True(watcher.HeardKnock([Value("Feedback Knock Correction", -1.4)]));
        Assert.False(watcher.HeardKnock([Value("Feedback Knock Correction", -1.4)])); // the same knock
        Assert.False(watcher.HeardKnock([Value("Feedback Knock Correction", -0.7)])); // coming back
        Assert.True(watcher.HeardKnock([Value("Feedback Knock Correction", -2.1)]));
    }

    [Theory]
    [InlineData("Knock Sum")]
    [InlineData("Knock Count")]
    [InlineData("Knock Signal 1")]
    public void ACountOrSignalGoingUp_IsKnock(string name)
    {
        var watcher = new KnockWatcher();

        Assert.False(watcher.HeardKnock([Value(name, 3)]));
        Assert.False(watcher.HeardKnock([Value(name, 3)]));
        Assert.True(watcher.HeardKnock([Value(name, 4)]));
        Assert.False(watcher.HeardKnock([Value(name, 0)])); // starting again from nothing
    }

    [Theory]
    [InlineData("Fine Learning Knock Correction")] // learned over many drives
    [InlineData("Engine Speed")]
    [InlineData("Knock Threshold")]
    public void OtherValues_AreNotKnock(string name)
    {
        var watcher = new KnockWatcher();

        watcher.HeardKnock([Value(name, 10)]);

        Assert.False(watcher.HeardKnock([Value(name, -10)]));
        Assert.False(watcher.HeardKnock([Value(name, 20)]));
    }

    [Fact]
    public void ARowWithNoValue_IsSkipped_AndTheNextIsComparedWithTheLastNumber()
    {
        var watcher = new KnockWatcher();

        watcher.HeardKnock([Value("Feedback Knock Correction", 0)]);

        Assert.False(watcher.HeardKnock([Value("Feedback Knock Correction", null)]));
        Assert.True(watcher.HeardKnock([Value("Feedback Knock Correction", -1.4)]));
    }

    [Fact]
    public void AValueMissingFromARow_IsForgotten()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Knock Count", 3)]);

        watcher.HeardKnock([Value("Engine Speed", 2000)]); // unticked
        Assert.False(watcher.HeardKnock([Value("Knock Count", 9)])); // ticked again: nothing to compare with
    }

    [Fact]
    public void TwoKnockValues_EitherOneCanShowKnock()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Feedback Knock Correction", 0), Value("Knock Count", 3)]);

        Assert.False(watcher.HeardKnock([Value("Feedback Knock Correction", 0), Value("Knock Count", 3)]));
        Assert.True(watcher.HeardKnock([Value("Feedback Knock Correction", 0), Value("Knock Count", 4)]));
    }

    [Fact]
    public void Forget_StartsAgain()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Feedback Knock Correction", 0)]);

        watcher.Forget();

        Assert.False(watcher.HeardKnock([Value("Feedback Knock Correction", -1.4)])); // nothing to compare with
    }
}
