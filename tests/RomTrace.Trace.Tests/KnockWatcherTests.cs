namespace RomTrace.Trace.Tests;

public sealed class KnockWatcherTests
{
    // Made-up settings, so the tests don't depend on the Subaru ones.
    private static readonly KnockSettings Settings = new()
    {
        FallingValues = ["Test Knock Correction"],
        RisingValues = ["Test Knock Count"],
        DetailValues = [],
    };

    private static LiveValue Value(string name, double? number, string id = "")
    {
        return new LiveValue(id, name, "", number?.ToString() ?? "", number);
    }

    [Fact]
    public void AFallingValueFalling_IsKnock_ButStayingPulledIsNot()
    {
        var watcher = new KnockWatcher();

        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", 0)], Settings));
        Assert.True(watcher.HeardKnock([Value("Test Knock Correction", -1.4)], Settings));
        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", -1.4)], Settings)); // the same knock
        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", -0.7)], Settings)); // coming back
        Assert.True(watcher.HeardKnock([Value("Test Knock Correction", -2.1)], Settings));
    }

    [Fact]
    public void ARisingValueGoingUp_IsKnock()
    {
        var watcher = new KnockWatcher();

        Assert.False(watcher.HeardKnock([Value("Test Knock Count", 3)], Settings));
        Assert.False(watcher.HeardKnock([Value("Test Knock Count", 3)], Settings));
        Assert.True(watcher.HeardKnock([Value("Test Knock Count", 4)], Settings));
        Assert.False(watcher.HeardKnock([Value("Test Knock Count", 0)], Settings)); // starting again from nothing
    }

    [Fact]
    public void AValueNotInTheSettings_IsNeverKnock_WhateverItsName()
    {
        var watcher = new KnockWatcher();

        watcher.HeardKnock([Value("Feedback Knock Correction", 0)], Settings);

        Assert.False(watcher.HeardKnock([Value("Feedback Knock Correction", -1.4)], Settings));
    }

    [Fact]
    public void ARowWithNoNumber_KeepsTheLastNumber()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Test Knock Correction", 0)], Settings);

        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", null)], Settings));
        Assert.True(watcher.HeardKnock([Value("Test Knock Correction", -1.4)], Settings));
    }

    [Fact]
    public void AValueMissingFromARow_IsForgotten()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Test Knock Count", 3)], Settings);

        watcher.HeardKnock([Value("Engine Speed", 2000)], Settings); // unticked
        Assert.False(watcher.HeardKnock([Value("Test Knock Count", 9)], Settings)); // ticked again: nothing to compare with
    }

    [Fact]
    public void TwoKnockValues_EitherOneCanShowKnock()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Test Knock Correction", 0), Value("Test Knock Count", 3)], Settings);

        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", 0), Value("Test Knock Count", 3)], Settings));
        Assert.True(watcher.HeardKnock([Value("Test Knock Correction", 0), Value("Test Knock Count", 4)], Settings));
    }

    [Fact]
    public void TheSameNameFromTheEcuAndADevice_AreKeptApart()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Test Knock Count", 3, id: "P20"), Value("Test Knock Count", 7)], Settings);

        // Each is the same as before; neither is compared with the other.
        Assert.False(watcher.HeardKnock([Value("Test Knock Count", 3, id: "P20"), Value("Test Knock Count", 7)], Settings));
    }

    [Fact]
    public void Forget_StartsAgain()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Test Knock Correction", 0)], Settings);

        watcher.Forget();

        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", -1.4)], Settings)); // nothing to compare with
    }

    [Fact]
    public void TwoIdenticalValues_AreEachComparedWithThemselves()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Test Knock Correction", 0), Value("Test Knock Correction", -3)], Settings);

        // Neither has changed.
        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", 0), Value("Test Knock Correction", -3)], Settings));
        // The first one falls.
        Assert.True(watcher.HeardKnock([Value("Test Knock Correction", -1), Value("Test Knock Correction", -3)], Settings));
        // The second one falls.
        Assert.True(watcher.HeardKnock([Value("Test Knock Correction", -1), Value("Test Knock Correction", -4)], Settings));
    }

    [Fact]
    public void AMissedReadingInOneOfTwoIdenticalValues_IsntKnock()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Test Knock Correction", 0), Value("Test Knock Correction", -3)], Settings);

        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", null), Value("Test Knock Correction", -3)], Settings));
        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", 0), Value("Test Knock Correction", -3)], Settings));
    }

    [Fact]
    public void UntickingOneOfTwoIdenticalValues_IsntKnock()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Test Knock Correction", 0), Value("Test Knock Correction", -3)], Settings);

        // The first is unticked. The second is still at -3, and mustn't be compared with the first one's 0.
        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", -3)], Settings));
        // From then on it's compared with itself.
        Assert.True(watcher.HeardKnock([Value("Test Knock Correction", -4)], Settings));
    }

    [Fact]
    public void TickingAnotherIdenticalValue_IsntKnock()
    {
        var watcher = new KnockWatcher();
        watcher.HeardKnock([Value("Test Knock Correction", 0)], Settings);

        // The one ticked comes first in the row, and has been at -3 all along.
        Assert.False(watcher.HeardKnock([Value("Test Knock Correction", -3), Value("Test Knock Correction", 0)], Settings));
        Assert.True(watcher.HeardKnock([Value("Test Knock Correction", -3), Value("Test Knock Correction", -1)], Settings));
    }
}
