namespace SsmLogger.Profiles.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    // Each test gets a folder of its own, standing in for .ssmlogger\profiles.
    private readonly string _folder = Directory.CreateTempSubdirectory("SsmLoggerProfiles").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("Track day")]
    [InlineData("WRX boost")]
    [InlineData("CONSOLE")] // only the exact reserved names are refused
    public void CheckName_AGoodName_IsFine(string name)
    {
        Assert.Null(ProfileStore.CheckName(name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" leading space")]
    [InlineData("trailing space ")]
    [InlineData("has.dot")]
    [InlineData("..")]
    [InlineData(@"..\outside")]
    [InlineData("a/b")]
    [InlineData("a:b*")]
    [InlineData("tab\there")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("Com1")]
    [InlineData("COM0")]
    [InlineData("lpt0")]
    [InlineData("COM¹")] // COM with a superscript 1
    [InlineData("LPT³")]
    [InlineData("CONIN$")]
    [InlineData("conout$")]
    public void CheckName_ABadName_SaysWhy(string? name)
    {
        Assert.NotNull(ProfileStore.CheckName(name));
    }

    [Fact]
    public void Save_ABadName_Throws_SoNothingIsWrittenOutsideTheFolder()
    {
        var store = new ProfileStore(Path.Combine(_folder, "profiles"));

        Assert.Throws<ArgumentException>(() => store.Save(@"..\outside", new LogProfile()));
        Assert.Empty(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void SaveAndLoad_KeepTheParameters_AndLeaveNoTemporaryFile()
    {
        var store = new ProfileStore(_folder);
        var profile = new LogProfile { Parameters = ["P1", "P2"] };

        store.Save("Track day", profile);
        store.Save("Track day", profile); // replacing one works too
        LogProfile loaded = store.Load("Track day")!;

        Assert.Equal(["P1", "P2"], loaded.Parameters);
        Assert.Equal(["Track day.json"], Directory.GetFiles(_folder).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("""{ "parameters": null }""")]
    [InlineData("""{ "parameters": ["P1", null] }""")]
    [InlineData("""{ "parameters": ["P1", ""] }""")]
    [InlineData("""{ "parameters": ["P1", "   "] }""")]
    public void Load_AHandEditWithAMissingParameter_IsABrokenFile(string json)
    {
        File.WriteAllText(Path.Combine(_folder, "Track day.json"), json);

        Assert.ThrowsAny<System.Text.Json.JsonException>(() => new ProfileStore(_folder).Load("Track day"));
    }

    [Fact]
    public void Names_AreSortedAlphabetically()
    {
        var store = new ProfileStore(_folder);
        store.Save("b", new LogProfile());
        store.Save("A", new LogProfile());
        store.Save("c", new LogProfile());
        store.SetLastUsed("A");

        Assert.Equal(["A", "b", "c"], store.Names());
    }

    [Fact]
    public void Names_WithNoFolderYet_IsEmpty()
    {
        Assert.Empty(new ProfileStore(Path.Combine(_folder, "not there")).Names());
    }

    [Fact]
    public void Names_LeaveOutFilesNamedByHand_ThatCanNotBeLoaded()
    {
        var store = new ProfileStore(_folder);
        store.Save("Track day", new LogProfile());
        File.WriteAllText(Path.Combine(_folder, "v1.2 track.json"), "{}");

        Assert.Equal(["Track day"], store.Names());
    }

    [Fact]
    public void LastUsed_IsTheOneSetLast_WithItsNameAsSaved()
    {
        var store = new ProfileStore(_folder);
        Assert.Null(store.LastUsed());
        store.Save("Track day", new LogProfile());

        store.SetLastUsed("track DAY");

        Assert.Equal("Track day", store.LastUsed());
    }

    [Fact]
    public void LastUsed_ForAProfileThatIsGone_IsNull()
    {
        var store = new ProfileStore(_folder);
        store.Save("Track day", new LogProfile());
        store.SetLastUsed("Track day");
        store.Delete("Track day");

        Assert.Null(store.LastUsed());
    }

    [Fact]
    public void SetLastUsed_Null_ForgetsIt()
    {
        var store = new ProfileStore(_folder);
        store.Save("Track day", new LogProfile());
        store.SetLastUsed("Track day");

        store.SetLastUsed(null);

        Assert.Null(store.LastUsed());
        Assert.False(File.Exists(Path.Combine(_folder, "last-used.txt")));
    }
}
