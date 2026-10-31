namespace SsmLogger.Trace.Tests;

public sealed class KnockSettingsTests
{
    [Fact]
    public void AName_CountsWhenItHasTheText_IgnoringCapitals()
    {
        var settings = new KnockSettings
        {
            FallingValues = ["feedback knock"],
            RisingValues = ["Knock Count"],
            DetailValues = ["Engine Speed"],
        };

        Assert.True(settings.FallsOnKnock("Feedback Knock Correction (4-byte)*"));
        Assert.False(settings.FallsOnKnock("Fine Learning Knock Correction"));
        Assert.True(settings.RisesOnKnock("Knock Count"));
        Assert.True(settings.IsWorthShowing("Engine Speed"));
        Assert.True(settings.IsWorthShowing("Knock Count")); // a knock value is always shown
        Assert.False(settings.IsWorthShowing("Coolant Temperature"));
    }

    [Fact]
    public void ABlankLine_MatchesNothing()
    {
        // A null line can come from a hand-edited settings.json.
        var settings = new KnockSettings { FallingValues = ["", null!], RisingValues = [], DetailValues = [""] };

        Assert.False(settings.IsKnockValue("Anything"));
        Assert.False(settings.IsWorthShowing("Anything"));
    }

    [Fact]
    public void TheDefaults_AreTheSubaruPreset()
    {
        KnockPreset subaru = Assert.Single(KnockSettings.Presets);

        Assert.Equal("Subaru", subaru.Name);
        var defaults = new KnockSettings();
        Assert.Equal(defaults.FallingValues, subaru.Settings.FallingValues);
        Assert.Equal(defaults.RisingValues, subaru.Settings.RisingValues);
        Assert.Equal(defaults.DetailValues, subaru.Settings.DetailValues);
        Assert.Contains("Feedback Knock Correction", subaru.Settings.FallingValues);
    }
}
