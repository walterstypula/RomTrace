namespace RomTrace.RomEditor.Tests;

public sealed class RomDefinitionFinderTests : IDisposable
{
    private readonly TestRom _rom = new();
    private readonly RomDefinitionFinder _finder = new(TestRom.DefinitionFormats);

    public void Dispose() => _rom.Dispose();

    private void WriteDefinitions(string relativePath, string json)
    {
        string path = Path.Combine(_rom.DefinitionFolder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    [Fact]
    public void Find_MatchesTheIdInTheFile_AndFollowsTheBases()
    {
        FoundDefinition found = _finder.Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal("sample.json", found.File);
        Assert.Equal("TEST0001", found.RomId.XmlId);
        Assert.Equal(["TEST0001", "TESTMID", "TESTBASE"], found.Chain.Select(rom => rom.RomId!.XmlId));
        Assert.Empty(found.AlsoMatching);
    }

    [Fact]
    public void Find_ADifferentIdInTheFile_FindsNothing()
    {
        byte[] bytes = TestRom.Bytes();
        bytes[0x17] = (byte)'2'; // TEST0002

        var ex = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, bytes));
        Assert.Contains("None of the definitions", ex.Message);
    }

    [Fact]
    public void Find_SeveralFilesHaveTheRom_TheFolderItselfWins_AndTheOthersAreNamed()
    {
        // In name order, "metric\..." would come before "sample.json", but subfolders come last.
        WriteDefinitions(Path.Combine("metric", "a.json"), File.ReadAllText(TestRom.SampleDefinitionsPath));
        WriteDefinitions("z.json", File.ReadAllText(TestRom.SampleDefinitionsPath));

        FoundDefinition found = _finder.Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal("sample.json", found.File);
        Assert.Equal(["z.json", Path.Combine("metric", "a.json")], found.AlsoMatching);
    }

    [Fact]
    public void Find_ABaseInAnotherFile_IsFound()
    {
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions("rom.json", """
            { "roms": [ { "base": "OTHERBASE", "romId": { "xmlId": "TEST0001", "internalIdAddress": "0x10", "internalIdString": "TEST0001" } } ] }
            """);
        WriteDefinitions("base.json", """{ "roms": [ { "romId": { "xmlId": "OTHERBASE" } } ] }""");

        FoundDefinition found = _finder.Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal(["TEST0001", "OTHERBASE"], found.Chain.Select(rom => rom.RomId!.XmlId));
    }

    [Fact]
    public void Find_ANewerFormatVersion_IsRefused()
    {
        // A newer layout could put the tables somewhere else, and edits in the wrong place.
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions("rom.json", """
            { "formatVersion": 2, "roms": [ { "romId": { "xmlId": "TEST0001", "internalIdAddress": "0x10", "internalIdString": "TEST0001" } } ] }
            """);

        var ex = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));
        Assert.Contains("uses format version 2, but this RomTrace reads version 1", ex.Message);
    }

    [Fact]
    public void Find_ANewerFormatFileFirst_IsPassedOver_ForOneThatCanBeRead()
    {
        // "a.json" comes before "sample.json", and has the ROM too, but in a layout too new to read.
        WriteDefinitions("a.json", """
            { "formatVersion": 2, "roms": [ { "romId": { "xmlId": "TEST0001", "internalIdAddress": "0x10", "internalIdString": "TEST0001" } } ] }
            """);

        FoundDefinition found = _finder.Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal("sample.json", found.File);
    }

    [Fact]
    public void Find_ABaseInANewerFormatFileFirst_IsPassedOver_ForOneThatCanBeRead()
    {
        // "a.json" comes before "b.json", and has the base too, but in a layout too new to read.
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions("rom.json", """
            { "roms": [ { "base": "OTHERBASE", "romId": { "xmlId": "TEST0001", "internalIdAddress": "0x10", "internalIdString": "TEST0001" } } ] }
            """);
        WriteDefinitions("a.json", """{ "formatVersion": 2, "roms": [ { "romId": { "xmlId": "OTHERBASE" } } ] }""");
        WriteDefinitions("b.json", """{ "roms": [ { "romId": { "xmlId": "OTHERBASE" } } ] }""");

        FoundDefinition found = _finder.Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal(["TEST0001", "OTHERBASE"], found.Chain.Select(rom => rom.RomId!.XmlId));
    }

    [Fact]
    public void Find_AMissingBase_SaysWhichOne()
    {
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions("rom.json", """
            { "roms": [ { "base": "NOWHERE", "romId": { "xmlId": "TEST0001", "internalIdAddress": "10", "internalIdString": "TEST0001" } } ] }
            """);

        var ex = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));
        Assert.StartsWith("TEST0001 builds on NOWHERE, which isn't in any definition file", ex.Message);
    }

    [Fact]
    public void Find_BasesInALoop_Throws()
    {
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions("rom.json", """
            { "roms": [
              { "base": "LOOP", "romId": { "xmlId": "TEST0001", "internalIdAddress": "10", "internalIdString": "TEST0001" } },
              { "base": "TEST0001", "romId": { "xmlId": "LOOP" } }
            ] }
            """);

        var ex = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));
        Assert.Contains("loop", ex.Message);
    }

    [Fact]
    public void Find_ABrokenFile_IsSkipped()
    {
        WriteDefinitions("broken.json", "{ not json");

        Assert.Equal("sample.json", _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()).File);
    }

    [Fact]
    public void Find_AFileThatChanges_IsReadAgain()
    {
        Assert.Equal("sample.json", _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()).File);

        string path = Path.Combine(_rom.DefinitionFolder, "sample.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"TEST0001\"", "\"TEST9999\""));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

        Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));
    }

    [Fact]
    public void Find_NoFolder_OrNoFiles_SaysHowToMakeThem()
    {
        var noFolder = Assert.Throws<RomDefinitionException>(() => _finder.Find(Path.Combine(_rom.Folder, "nope"), TestRom.Bytes()));
        Assert.Contains("RomDefsXmlToJson", noFolder.Message);

        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        var noFiles = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));
        Assert.Contains("no definition (.json) files", noFiles.Message);
    }

    [Fact]
    public void IsThisRom_IdPastTheEndOfTheFile_IsFalse()
    {
        var romId = new DefinitionRomId { XmlId = "A", InternalIdAddress = "3FE", InternalIdString = "TEST0001" };

        Assert.False(RomDefinitionFinder.IsThisRom(romId, new byte[1024]));
    }
}
