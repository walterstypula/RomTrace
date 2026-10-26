namespace SsmLogger.Profiles.Tests;

public sealed class ProfileManagerTests : IDisposable
{
    // Each test gets a folder of its own, standing in for .ssmlogger\profiles.
    private readonly string _folder = Directory.CreateTempSubdirectory("SsmLoggerProfiles").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A new ProfileManager on the same folder is like starting SsmLogger again.
    private ProfileManager StartAgain()
    {
        var profiles = new ProfileManager(_folder);
        profiles.LoadLastUsed();
        return profiles;
    }

    // For Load: every parameter can be ticked, as when nothing is connected.
    private static bool AnythingCanBeTicked(string key) => true;

    // What LoggerSession does when the user saves: save, then remember it for next time.
    private static void SaveAndRemember(ProfileManager profiles, string name)
    {
        profiles.Save(name);
        profiles.RememberCurrentProfile();
    }

    [Fact]
    public void Ticks_AreNotSaved_UntilSavedToAProfile()
    {
        ProfileManager profiles = StartAgain();

        profiles.Tick("P1", on: true);

        Assert.Empty(StartAgain().Ticked);
    }

    [Fact]
    public void StartingAgain_TicksWhatTheProfileUsedLastHas()
    {
        ProfileManager profiles = StartAgain();
        profiles.Tick("P1", on: true);
        profiles.Tick("P2", on: true);
        SaveAndRemember(profiles, "Track day");
        profiles.Tick("P2", on: false); // not saved, so it doesn't count next time

        ProfileManager next = StartAgain();

        Assert.Equal(["P1", "P2"], next.Ticked.Order());
        Assert.Equal("Track day", next.CurrentProfile);
    }

    [Fact]
    public void StartingAgain_UsesTheProfileLoadedLast()
    {
        ProfileManager profiles = StartAgain();
        profiles.Tick("P1", on: true);
        SaveAndRemember(profiles, "Track day");
        profiles.Tick("P1", on: false);
        profiles.Tick("P2", on: true);
        SaveAndRemember(profiles, "Street");

        profiles.Load("Track day", AnythingCanBeTicked);
        profiles.RememberCurrentProfile();

        Assert.Equal(["P1"], StartAgain().Ticked);
    }

    [Fact]
    public void StartingAgain_AfterTheProfileUsedLastIsDeleted_TicksNothing()
    {
        ProfileManager profiles = StartAgain();
        profiles.Tick("P1", on: true);
        SaveAndRemember(profiles, "Track day");

        profiles.Delete("Track day");
        profiles.RememberCurrentProfile();

        ProfileManager next = StartAgain();
        Assert.Empty(next.Ticked);
        Assert.Null(next.CurrentProfile);
    }

    [Fact]
    public void ABrokenProfileUsedLast_Throws_WhenStarting()
    {
        File.WriteAllText(Path.Combine(_folder, "Track day.json"), "{ not json");
        File.WriteAllText(Path.Combine(_folder, "last-used.txt"), "Track day");

        Assert.ThrowsAny<System.Text.Json.JsonException>(() => new ProfileManager(_folder).LoadLastUsed());
    }

    [Fact]
    public void AProfileWithNoParametersList_IsABrokenFile()
    {
        File.WriteAllText(Path.Combine(_folder, "Track day.json"), """{ "parameters": null }""");

        Assert.ThrowsAny<System.Text.Json.JsonException>(
            () => new ProfileManager(_folder).Load("Track day", AnythingCanBeTicked));
    }

    [Fact]
    public void SaveAndLoad_ANamedProfile()
    {
        ProfileManager profiles = StartAgain();
        profiles.Tick("P1", on: true);
        profiles.Tick("P2", on: true);
        profiles.Save("Track day");
        profiles.Tick("P1", on: false);
        profiles.Tick("P3", on: true);

        LogProfile? loaded = profiles.Load("Track day", AnythingCanBeTicked);

        Assert.NotNull(loaded);
        Assert.Equal(["P1", "P2"], profiles.Ticked.Order());
        Assert.Equal("Track day", profiles.CurrentProfile);
        Assert.Equal(["Track day"], profiles.Names());
    }

    [Fact]
    public void AProfile_DoesNotChange_WhenTicking()
    {
        ProfileManager profiles = StartAgain();
        profiles.Tick("P1", on: true);
        profiles.Save("Track day");

        profiles.Tick("P2", on: true);

        Assert.Equal(["P1"], new ProfileStore(_folder).Load("Track day")!.Parameters);
    }

    [Fact]
    public void Load_TicksOnlyWhatCanBeTicked_AndTheProfileKeepsTheRest()
    {
        ProfileManager profiles = StartAgain();
        profiles.Tick("P1", on: true);
        profiles.Tick("Only on another car", on: true);
        profiles.Save("Mixed");

        profiles.Load("Mixed", key => key == "P1");

        Assert.Equal(["P1"], profiles.Ticked);
        Assert.Equal(["Only on another car", "P1"], new ProfileStore(_folder).Load("Mixed")!.Parameters);
    }

    [Fact]
    public void Load_AnUnknownName_ChangesNothing()
    {
        ProfileManager profiles = StartAgain();
        profiles.Tick("P1", on: true);

        Assert.Null(profiles.Load("Not there", AnythingCanBeTicked));
        Assert.Null(profiles.Load(@"..\outside", AnythingCanBeTicked));
        Assert.Equal(["P1"], profiles.Ticked);
    }

    [Fact]
    public void NamesThatDifferOnlyInCase_AreTheSameProfile()
    {
        ProfileManager profiles = StartAgain();
        profiles.Tick("P1", on: true);
        profiles.Save("Track day");
        profiles.Tick("P2", on: true);

        profiles.Save("TRACK DAY"); // replaces it, and keeps its name

        Assert.Equal(["Track day"], profiles.Names());
        Assert.Equal("Track day", profiles.CurrentProfile);
        Assert.Equal(["P1", "P2"], profiles.Load("track day", AnythingCanBeTicked)!.Parameters);
        Assert.Equal("Track day", profiles.CurrentProfile);
        Assert.True(profiles.Delete("track DAY"));
        Assert.Empty(profiles.Names());
    }

    [Fact]
    public void Delete_RemovesTheProfile_AndForgetsItWasCurrent()
    {
        ProfileManager profiles = StartAgain();
        profiles.Save("Track day");

        Assert.True(profiles.Delete("Track day"));

        Assert.Empty(profiles.Names());
        Assert.Null(profiles.CurrentProfile);
        Assert.False(profiles.Delete("Track day"));
    }

    [Fact]
    public void Delete_AProfileRemovedByHand_StopsShowingItAsCurrent()
    {
        ProfileManager profiles = StartAgain();
        profiles.Save("Track day");
        File.Delete(Path.Combine(_folder, "Track day.json"));

        Assert.False(profiles.Delete("Track day"));

        Assert.Null(profiles.CurrentProfile);
    }
}
