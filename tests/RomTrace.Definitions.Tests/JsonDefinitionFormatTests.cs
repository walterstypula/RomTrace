using RomTrace.Definitions.Json;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.Tests;

/// <summary>
/// Reading RomTrace's own JSON definition files, with made-up ROMs in a temporary folder.
/// </summary>
public sealed class JsonDefinitionFormatTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("JsonDefinitionTests").FullName;
    private readonly JsonDefinitionFormat _json = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string WriteFile(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    // For a test where no base is in another file.
    private static string? NoOtherFile(string baseId) => null;

    [Theory]
    [InlineData("defs.json", true)]
    [InlineData("DEFS.JSON", true)]
    [InlineData("defs.xml", false)]
    [InlineData("defs.json.bak", false)]
    public void IsThisFormat_GoesByTheFileEnding(string name, bool isJson)
    {
        Assert.Equal(isJson, _json.IsThisFormat(Path.Combine(_folder, name)));
    }

    [Fact]
    public void ReadRomIds_ListsEveryRom_WithoutAProblem()
    {
        string file = WriteFile("defs.json", """
            { "formatVersion": 1, "roms": [
              { "base": "MADEBASE", "romId": { "xmlId": "MADE0001", "internalIdAddress": "10", "internalIdString": "MADE0001" } },
              { "romId": { "xmlId": "MADEBASE" } }
            ] }
            """);

        FileRoms roms = _json.ReadRomIds(file);

        Assert.Null(roms.Problem);
        Assert.Equal(["MADE0001", "MADEBASE"], roms.RomIds.Select(id => id.XmlId));
        Assert.Equal("MADE0001", roms.RomIds[0].InternalIdString);
    }

    [Fact]
    public void ReadRomIds_ABrokenFile_HasAProblem_AndNoRoms()
    {
        string file = WriteFile("broken.json", "{ not json");

        FileRoms roms = _json.ReadRomIds(file);

        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
    }

    [Fact]
    public void ReadRomIds_AFileThatIsntThere_HasAProblem_RatherThanThrowing()
    {
        FileRoms roms = _json.ReadRomIds(Path.Combine(_folder, "gone.json"));

        Assert.Empty(roms.RomIds);
        Assert.NotNull(roms.Problem);
    }

    [Fact]
    public void ReadRomIds_ANewerFormatVersion_ListsItsRoms_WithAProblem()
    {
        // Its ROMs are listed, so if it's the only file with the ROM, the user is told why.
        string file = WriteFile("newer.json", """
            { "formatVersion": 2, "roms": [ { "romId": { "xmlId": "MADE0001" } } ] }
            """);

        FileRoms roms = _json.ReadRomIds(file);

        Assert.Equal("MADE0001", Assert.Single(roms.RomIds).XmlId);
        Assert.Contains("uses format version 2, but this RomTrace reads version 1", roms.Problem);
    }

    [Fact]
    public void ReadRomIds_ANullInTheListOfRoms_IsPassedOver()
    {
        string file = WriteFile("nulls.json", """{ "roms": [ null, { "romId": { "xmlId": "MADE0001" } } ] }""");

        FileRoms roms = _json.ReadRomIds(file);

        Assert.Null(roms.Problem);
        Assert.Equal("MADE0001", Assert.Single(roms.RomIds).XmlId);
    }

    [Fact]
    public void ReadRomIds_ANullListOfRoms_HasNoRoms()
    {
        string file = WriteFile("noroms.json", """{ "roms": null }""");

        Assert.Empty(_json.ReadRomIds(file).RomIds);
    }

    [Fact]
    public void LoadChain_ANullInTheListOfRoms_IsPassedOver()
    {
        string file = WriteFile("nulls.json", """{ "roms": [ null, { "romId": { "xmlId": "MADE0001" } } ] }""");

        IReadOnlyList<DefinitionRom> chain = _json.LoadChain(file, "MADE0001", NoOtherFile);

        Assert.Equal("MADE0001", Assert.Single(chain).RomId!.XmlId);
    }

    [Fact]
    public void LoadChain_ANullListOfRoms_SaysItCouldntBeRead()
    {
        string file = WriteFile("noroms.json", """{ "roms": null }""");

        var ex = Assert.Throws<RomDefinitionException>(() => _json.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith($"Couldn't read {file}", ex.Message);
    }

    [Fact]
    public void LoadChain_AFileThatIsntThere_SaysItCouldntBeRead()
    {
        // Gone or locked since its IDs were read: the same message as a broken file, not a crash.
        string file = Path.Combine(_folder, "gone.json");

        var ex = Assert.Throws<RomDefinitionException>(() => _json.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith($"Couldn't read {file}", ex.Message);
    }

    [Fact]
    public void LoadChain_FollowsTheBases_InTheSameFile_WithTheirTables()
    {
        string file = WriteFile("defs.json", """
            { "roms": [
              { "base": "madebase", "romId": { "xmlId": "MADE0001" }, "tables": [ { "name": "Made Table", "storageAddress": "100" } ] },
              { "romId": { "xmlId": "MADEBASE" }, "tables": [ { "name": "Made Table", "storageType": "uint8" } ] }
            ] }
            """);

        IReadOnlyList<DefinitionRom> chain = _json.LoadChain(file, "made0001", NoOtherFile);

        Assert.Equal(["MADE0001", "MADEBASE"], chain.Select(rom => rom.RomId!.XmlId));
        Assert.Equal("100", chain[0].Tables[0].StorageAddress);
        Assert.Equal("uint8", chain[1].Tables[0].StorageType);
    }

    [Fact]
    public void LoadChain_ABaseInAnotherFile_IsReadFromTheFileItsGiven()
    {
        string romFile = WriteFile("rom.json", """{ "roms": [ { "base": "MADEMID", "romId": { "xmlId": "MADE0001" } } ] }""");
        // The middle base's own base is in the same file as it, not in the ROM's file.
        string baseFile = WriteFile("bases.json", """
            { "roms": [ { "base": "MADEBASE", "romId": { "xmlId": "MADEMID" } }, { "romId": { "xmlId": "MADEBASE" } } ] }
            """);
        var asked = new List<string>();

        IReadOnlyList<DefinitionRom> chain = _json.LoadChain(romFile, "MADE0001", baseId =>
        {
            asked.Add(baseId);
            return baseFile;
        });

        Assert.Equal(["MADE0001", "MADEMID", "MADEBASE"], chain.Select(rom => rom.RomId!.XmlId));
        Assert.Equal(["MADEMID"], asked);
    }

    [Fact]
    public void LoadChain_AMissingBase_SaysWhichOne()
    {
        string file = WriteFile("rom.json", """{ "roms": [ { "base": "NOWHERE", "romId": { "xmlId": "MADE0001" } } ] }""");

        var ex = Assert.Throws<RomDefinitionException>(() => _json.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith("MADE0001 builds on NOWHERE", ex.Message);
    }

    [Fact]
    public void LoadChain_ANewerFormatVersion_IsRefused()
    {
        // A newer layout could put the tables somewhere else, and edits in the wrong place.
        string file = WriteFile("newer.json", """{ "formatVersion": 2, "roms": [ { "romId": { "xmlId": "MADE0001" } } ] }""");

        var ex = Assert.Throws<RomDefinitionException>(() => _json.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.Contains("uses format version 2, but this RomTrace reads version 1", ex.Message);
    }

    [Fact]
    public void LoadChain_ABrokenFile_SaysItCouldntBeRead()
    {
        string file = WriteFile("broken.json", "{ not json");

        var ex = Assert.Throws<RomDefinitionException>(() => _json.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.StartsWith($"Couldn't read {file}", ex.Message);
    }
}
