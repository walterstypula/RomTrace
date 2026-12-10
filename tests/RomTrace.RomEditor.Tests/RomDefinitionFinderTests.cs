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
        Assert.Equal("a.json", Assert.Single(found.Unreadable).File);
    }

    [Fact]
    public void Find_AFileInANewerFormat_ThatAloneHasTheRom_KeepsTheOtherUnreadableFiles_ForTheLog()
    {
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions(Path.Combine("sub", "rom.json"), """
            { "formatVersion": 2, "roms": [ { "romId": { "xmlId": "TEST0001", "internalIdAddress": "0x10", "internalIdString": "TEST0001" } } ] }
            """);
        WriteDefinitions("broken.json", "{ not json");

        var ex = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));

        // Named relative to the definitions folder, as the status names files.
        Assert.StartsWith(Path.Combine("sub", "rom.json") + ": it uses format version 2", ex.Message);
        Assert.Equal(["broken.json", Path.Combine("sub", "rom.json")], ex.Unreadable.Select(file => file.File));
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
    public void Find_NoFolder_OrNoFiles_SaysWhatToDo_InWordsForAnyFormat()
    {
        var noFolder = Assert.Throws<RomDefinitionException>(() => _finder.Find(Path.Combine(_rom.Folder, "nope"), TestRom.Bytes()));
        Assert.StartsWith("There's no ECU definitions folder", noFolder.Message);
        Assert.Contains("Pick the folder that holds your ECU definitions in Settings.", noFolder.Message);
        Assert.DoesNotContain("RomDefsXmlToJson", noFolder.Message);

        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        var noFiles = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));
        Assert.EndsWith("that RomTrace can read. It reads RomTrace JSON definitions.", noFiles.Message);
        Assert.DoesNotContain(".json)", noFiles.Message);
    }

    [Fact]
    public void Find_TheFormatsName_IsGiven()
    {
        Assert.Equal("RomTrace JSON", _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()).Format);
    }

    // A ROM that builds on NEARBASE, and the ID text the made-up ROM has.
    private const string RomOnNearBase = """
        { "roms": [ { "base": "NEARBASE", "romId": { "xmlId": "TEST0001", "internalIdAddress": "0x10", "internalIdString": "TEST0001" } } ] }
        """;

    // A NEARBASE base, told apart from the others of the same ID by its memModel.
    private static string NearBase(string memModel) =>
        $$"""{ "roms": [ { "romId": { "xmlId": "NEARBASE", "memModel": "{{memModel}}" } } ] }""";

    // The memModel of the base the ROM was given.
    private string BaseUsed() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()).Chain[1].RomId!.MemModel!;

    [Fact]
    public void Find_ABase_IsTakenFromTheRomsOwnSetOfDefinitions_NotAnotherWithTheSameId()
    {
        // In file order "metric" comes before "standard", but the ROM is in "standard".
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions(Path.Combine("metric", "Bases", "base.json"), NearBase("metric"));
        WriteDefinitions(Path.Combine("standard", "Bases", "base.json"), NearBase("standard"));
        WriteDefinitions(Path.Combine("standard", "Impreza", "rom.json"), RomOnNearBase);

        Assert.Equal("standard", BaseUsed());
    }

    [Fact]
    public void Find_ABaseInsideTheRomsFolder_ComesBeforeOneInTheFolderAbove()
    {
        // In file order the definitions folder's own "top.json" comes first of all.
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions("top.json", NearBase("top"));
        WriteDefinitions(Path.Combine("standard", "Bases", "base.json"), NearBase("standard"));
        WriteDefinitions(Path.Combine("standard", "rom.json"), RomOnNearBase);

        Assert.Equal("standard", BaseUsed());
    }

    [Fact]
    public void Find_ABaseInTheRomsOwnFolder_ComesBeforeOneInItsSubfolders()
    {
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions(Path.Combine("standard", "Bases", "a.json"), NearBase("subfolder"));
        WriteDefinitions(Path.Combine("standard", "z.json"), NearBase("own folder"));
        WriteDefinitions(Path.Combine("standard", "rom.json"), RomOnNearBase);

        Assert.Equal("own folder", BaseUsed());
    }

    [Fact]
    public void Find_TheSecondBase_IsLookedForNearestTheRomsFile_NotTheFirstBases()
    {
        // The ROM is in "a" and builds on MID, which is only in "b". MID builds on LAST, which
        // both folders have: the one beside the ROM is used.
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions(Path.Combine("a", "rom.json"), """
            { "roms": [ { "base": "MID", "romId": { "xmlId": "TEST0001", "internalIdAddress": "0x10", "internalIdString": "TEST0001" } } ] }
            """);
        WriteDefinitions(Path.Combine("b", "mid.json"), """{ "roms": [ { "base": "LAST", "romId": { "xmlId": "MID" } } ] }""");
        WriteDefinitions(Path.Combine("a", "last.json"), """{ "roms": [ { "romId": { "xmlId": "LAST", "memModel": "beside the ROM" } } ] }""");
        WriteDefinitions(Path.Combine("b", "last.json"), """{ "roms": [ { "romId": { "xmlId": "LAST", "memModel": "beside MID" } } ] }""");

        FoundDefinition found = _finder.Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal(["TEST0001", "MID", "LAST"], found.Chain.Select(rom => rom.RomId!.XmlId));
        Assert.Equal("beside the ROM", found.Chain[2].RomId!.MemModel);
    }

    [Fact]
    public void Find_AFileWithACapitalExtension_IsFound()
    {
        File.Move(Path.Combine(_rom.DefinitionFolder, "sample.json"), Path.Combine(_rom.DefinitionFolder, "SAMPLE.JSON"));

        Assert.Equal("SAMPLE.JSON", _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()).File);
    }

    [Fact]
    public void Find_AHiddenFile_IsFound()
    {
        // A name starting with "." is hidden on macOS and Linux; the attribute hides it on Windows.
        string hidden = Path.Combine(_rom.DefinitionFolder, ".hidden.json");
        File.Move(Path.Combine(_rom.DefinitionFolder, "sample.json"), hidden);
        File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);

        Assert.Equal(".hidden.json", _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()).File);
    }

    [Fact]
    public void Find_AMacsDotUnderscoreFile_IsLeftOut_NotNamedAsUnreadable()
    {
        // What a Mac leaves beside each file it copies to a USB stick: not a definition at all.
        WriteDefinitions("._sample.json", "\0\u0005\u0016\u0007 Mac OS X");

        FoundDefinition found = _finder.Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal("sample.json", found.File);
        Assert.Empty(found.Unreadable);
    }

    [Fact]
    public void Find_ABaseOnlyHigherUp_IsStillFound()
    {
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions(Path.Combine("other", "base.json"), NearBase("other"));
        WriteDefinitions(Path.Combine("standard", "Impreza", "rom.json"), RomOnNearBase);

        Assert.Equal("other", BaseUsed());
    }

    [Fact]
    public void Find_AFileThatCantBeRead_IsNamed_AndTheRomIsStillFound()
    {
        WriteDefinitions("broken.json", "{ not json");

        FoundDefinition found = _finder.Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal("sample.json", found.File);
        UnreadableFile unreadable = Assert.Single(found.Unreadable);
        Assert.Equal("broken.json", unreadable.File);
        Assert.NotEmpty(unreadable.Problem);
    }

    [Fact]
    public void Find_NothingHasTheRom_NamesTheFilesThatCouldntBeRead()
    {
        WriteDefinitions("broken.json", "{ not json");
        byte[] bytes = TestRom.Bytes();
        bytes[0x17] = (byte)'2'; // TEST0002

        var ex = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, bytes));

        Assert.Contains("None of the definitions", ex.Message);
        Assert.EndsWith("Passed over 1 definition file that couldn't be read or used: broken.json (RomTrace's own log says why).", ex.Message);
        Assert.Equal("broken.json", Assert.Single(ex.Unreadable).File);
    }

    [Fact]
    public void Find_AMissingBase_AlsoNamesTheFilesThatCouldntBeRead()
    {
        // The base may well be in the file that couldn't be read.
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteDefinitions("rom.json", RomOnNearBase);
        WriteDefinitions("base.json", "{ not json");

        var ex = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));

        Assert.StartsWith("TEST0001 builds on NEARBASE, which isn't in any definition file", ex.Message);
        Assert.Contains("read or used: base.json", ex.Message);
        // The first error is kept inside, so the log shows where it came from.
        Assert.IsType<RomDefinitionException>(ex.InnerException);
        Assert.StartsWith("TEST0001 builds on NEARBASE", ex.InnerException.Message);
    }

    [Fact]
    public void UnreadableSentence_NamesTheFirstThree_AndCountsTheRest()
    {
        var unreadable = new List<UnreadableFile>();
        foreach (string name in new[] { "a.xml", "b.xml", "c.xml", "d.xml", "e.xml" })
        {
            unreadable.Add(new UnreadableFile(name, "can't read"));
        }

        Assert.Equal(
            " Passed over 5 definition files that couldn't be read or used: a.xml, b.xml, c.xml and 2 more (RomTrace's own log says why).",
            RomDefinitionFinder.UnreadableSentence(unreadable));
        Assert.Equal("", RomDefinitionFinder.UnreadableSentence([]));
    }

    [Fact]
    public void NameSome_JoinsTheNamesInPlainEnglish()
    {
        Assert.Equal("a", RomDefinitionFinder.NameSome(["a"]));
        Assert.Equal("a and b", RomDefinitionFinder.NameSome(["a", "b"]));
        Assert.Equal("a, b and c", RomDefinitionFinder.NameSome(["a", "b", "c"]));
        Assert.Equal("a, b, c and 1 more", RomDefinitionFinder.NameSome(["a", "b", "c", "d"]));
    }

    [Fact]
    public void Find_TooManyFiles_SaysToPickTheRightFolder()
    {
        string many = Path.Combine(_rom.DefinitionFolder, "many");
        Directory.CreateDirectory(many);
        for (int i = 0; i < RomDefinitionFinder.MostFiles; i++)
        {
            File.WriteAllBytes(Path.Combine(many, $"{i}.xml"), []);
        }

        var ex = Assert.Throws<RomDefinitionException>(() => _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));

        Assert.StartsWith($"There are more than {RomDefinitionFinder.MostFiles} .json and .xml files in", ex.Message);
        Assert.EndsWith("pick the folder that holds only your ECU definitions.", ex.Message);

        // One fewer, and it's fine.
        File.Delete(Path.Combine(many, "0.xml"));
        Assert.Equal("sample.json", _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()).File);
    }

    [NotAsRootFact]
    public void Find_ASubfolderTheUserCantRead_IsPassedOver()
    {
        string locked = Path.Combine(_rom.DefinitionFolder, "locked");
        Directory.CreateDirectory(locked);
        File.WriteAllText(Path.Combine(locked, "a.json"), "{}");

        using (LockedFolder.Lock(locked))
        {
            Assert.Equal("sample.json", _finder.Find(_rom.DefinitionFolder, TestRom.Bytes()).File);
        }
    }

    [Fact]
    public void IsThisRom_IdPastTheEndOfTheFile_IsFalse()
    {
        var romId = new DefinitionRomId { XmlId = "A", InternalIdAddress = "3FE", InternalIdString = "TEST0001" };

        Assert.False(RomDefinitionFinder.IsThisRom(romId, new byte[1024]));
    }

    // A found definition made of these ROMs, the ROM's own first, as the chain has them.
    private static FoundDefinition FoundWithChain(params DefinitionRom[] chain) =>
        new("made-up.json", chain, AlsoMatching: [], Format: "RomTrace JSON", Unreadable: []);

    [Fact]
    public void ChecksumModule_TheRomsOwn_WinsOverItsBases()
    {
        FoundDefinition found = FoundWithChain(
            new DefinitionRom { RomId = new DefinitionRomId { XmlId = "MADE0001", ChecksumModule = " ownsum " } },
            new DefinitionRom { RomId = new DefinitionRomId { XmlId = "MADEBASE", ChecksumModule = "basesum" } });

        Assert.Equal("ownsum", found.ChecksumModule);
    }

    [Fact]
    public void ChecksumModule_WhenTheRomHasNone_IsTheFirstBasesThatHasOne()
    {
        FoundDefinition found = FoundWithChain(
            new DefinitionRom { RomId = new DefinitionRomId { XmlId = "MADE0001", ChecksumModule = "  " } },
            new DefinitionRom { RomId = new DefinitionRomId { XmlId = "MADEMID" } },
            new DefinitionRom { RomId = new DefinitionRomId { XmlId = "MADEBASE", ChecksumModule = "basesum" } });

        Assert.Equal("basesum", found.ChecksumModule);
    }
}
