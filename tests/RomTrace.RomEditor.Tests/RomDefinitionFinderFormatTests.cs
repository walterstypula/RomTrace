using RomTrace.Definitions.Json;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// How the finder chooses between formats of definition file, with the JSON format and a
/// made-up one that reads .xml files of one ROM a line.
/// </summary>
public sealed class RomDefinitionFinderFormatTests : IDisposable
{
    private readonly TestRom _rom = new();
    private readonly LineDefinitionFormat _lines = new();

    public void Dispose() => _rom.Dispose();

    private void WriteFile(string name, string text) => File.WriteAllText(Path.Combine(_rom.DefinitionFolder, name), text);

    private RomDefinitionFinder JsonThenLines() => new([new JsonDefinitionFormat(), _lines]);

    private RomDefinitionFinder LinesThenJson() => new([_lines, new JsonDefinitionFormat()]);

    [Fact]
    public void Find_TheFormatFirstInTheList_Wins_WhereverItsFileIs()
    {
        // "a.xml" comes before "sample.json" by name, but the order of the formats decides.
        WriteFile("a.xml", "TEST0001 - 10 TEST0001");

        FoundDefinition jsonFirst = JsonThenLines().Find(_rom.DefinitionFolder, TestRom.Bytes());
        Assert.Equal("sample.json", jsonFirst.File);
        Assert.Equal(["a.xml"], jsonFirst.AlsoMatching);

        FoundDefinition linesFirst = LinesThenJson().Find(_rom.DefinitionFolder, TestRom.Bytes());
        Assert.Equal("a.xml", linesFirst.File);
        Assert.Equal(["sample.json"], linesFirst.AlsoMatching);
    }

    [Fact]
    public void Find_AFileNoFormatReads_IsLeftOut()
    {
        // With only the JSON format, an .xml file isn't a definition file at all.
        WriteFile("logger.xml", "TEST0001 - 10 TEST0001");
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));

        var ex = Assert.Throws<RomDefinitionException>(() => new RomDefinitionFinder(TestRom.DefinitionFormats).Find(_rom.DefinitionFolder, TestRom.Bytes()));
        Assert.Contains("There are no definition", ex.Message);
    }

    [Fact]
    public void Find_ABaseInAnotherFormat_IsPassedOver_EvenWhenItsNearer()
    {
        // Beside the ROM is a JSON OTHERBASE; the only one in the ROM's own format is a folder up.
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        Directory.CreateDirectory(Path.Combine(_rom.DefinitionFolder, "sub"));
        WriteFile(Path.Combine("sub", "base.json"), """{ "roms": [ { "romId": { "xmlId": "OTHERBASE", "memModel": "json" } } ] }""");
        WriteFile(Path.Combine("sub", "rom.xml"), "TEST0001 OTHERBASE 10 TEST0001");
        WriteFile("base.xml", "OTHERBASE - - -");

        FoundDefinition found = JsonThenLines().Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal("Lines", found.Format);
        Assert.Equal(["TEST0001", "OTHERBASE"], found.Chain.Select(rom => rom.RomId!.XmlId));
        Assert.Null(found.Chain[1].RomId!.MemModel);
    }

    [Fact]
    public void Find_ABase_IsLookedForOnlyInFilesOfTheRomsOwnFormat()
    {
        // The JSON file has a ROM called OTHERBASE, but a base in another format could mean
        // something else by the same name.
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteFile("base.json", """{ "roms": [ { "romId": { "xmlId": "OTHERBASE" } } ] }""");
        WriteFile("rom.xml", "TEST0001 OTHERBASE 10 TEST0001");

        var ex = Assert.Throws<RomDefinitionException>(() => JsonThenLines().Find(_rom.DefinitionFolder, TestRom.Bytes()));
        Assert.StartsWith("TEST0001 builds on OTHERBASE, which isn't in any definition file", ex.Message);

        WriteFile("base.xml", "OTHERBASE - - -");
        FoundDefinition found = JsonThenLines().Find(_rom.DefinitionFolder, TestRom.Bytes());
        Assert.Equal(["TEST0001", "OTHERBASE"], found.Chain.Select(rom => rom.RomId!.XmlId));
    }

    [Fact]
    public void Find_AFileWithAProblem_IsUsedOnlyToSayWhyNothingCanBeUsed()
    {
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteFile("rom.xml", "PROBLEM\nTEST0001 - 10 TEST0001");

        var ex = Assert.Throws<RomDefinitionException>(() => JsonThenLines().Find(_rom.DefinitionFolder, TestRom.Bytes()));
        Assert.EndsWith("rom.xml: this file has a problem", ex.Message);
    }

    [Fact]
    public void Find_AFileWithAProblemInTheFirstFormat_IsPassedOver_ForAnotherFormatsFile()
    {
        WriteFile("rom.xml", "PROBLEM\nTEST0001 - 10 TEST0001");

        FoundDefinition found = LinesThenJson().Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal("sample.json", found.File);
        Assert.Empty(found.AlsoMatching);
    }

    [Fact]
    public void Find_AFileThatCantBeReadAtAll_IsPassedOver_AndTheRomIsFoundInAnother()
    {
        WriteFile("a.xml", "UNREADABLE\nTEST0001 - 10 TEST0001");
        WriteFile("b.xml", "TEST0001 - 10 TEST0001");

        FoundDefinition found = LinesThenJson().Find(_rom.DefinitionFolder, TestRom.Bytes());

        Assert.Equal("b.xml", found.File);
        Assert.Equal(["sample.json"], found.AlsoMatching);
    }

    [Fact]
    public void Find_AFileThatCouldntBeRead_IsReadAgain_OnTheNextSearch()
    {
        // Like a file locked for a moment: its time and size don't change once it's free again.
        File.Delete(Path.Combine(_rom.DefinitionFolder, "sample.json"));
        WriteFile("rom.xml", "FAILONCE\nTEST0001 - 10 TEST0001");
        RomDefinitionFinder finder = JsonThenLines();

        var ex = Assert.Throws<RomDefinitionException>(() => finder.Find(_rom.DefinitionFolder, TestRom.Bytes()));
        Assert.Contains("None of the definitions", ex.Message);

        Assert.Equal("rom.xml", finder.Find(_rom.DefinitionFolder, TestRom.Bytes()).File);
    }

    /// <summary>
    /// A made-up format: .xml files with one ROM a line, "xmlId base idAddress idString", with
    /// "-" for none. A first line of "PROBLEM" makes the file one that can be read but not used;
    /// "UNREADABLE" one that can't be read at all; "FAILONCE" one that can't be read the first
    /// time it's asked for, like a file locked for a moment.
    /// </summary>
    private sealed class LineDefinitionFormat : IRomDefinitionFormat
    {
        private readonly HashSet<string> _failedOnce = [];

        public string Name => "Lines";

        public bool IsThisFormat(string file) => Path.GetExtension(file) == ".xml";

        public FileRoms ReadRomIds(string file)
        {
            string firstLine = File.ReadAllLines(file)[0];
            if (firstLine == "UNREADABLE")
            {
                return new FileRoms([], "can't read");
            }
            if (firstLine == "FAILONCE" && _failedOnce.Add(file))
            {
                return new FileRoms([], "locked");
            }

            var romIds = new List<DefinitionRomId>();
            foreach (DefinitionRom rom in Roms(file))
            {
                romIds.Add(rom.RomId!);
            }
            bool hasProblem = firstLine == "PROBLEM";
            return new FileRoms(romIds, hasProblem ? "this file has a problem" : null);
        }

        public IReadOnlyList<DefinitionRom> LoadChain(string file, string xmlId, Func<string, string?> fileWithRom)
        {
            DefinitionRom rom = Roms(file).First(r => r.RomId!.XmlId == xmlId);
            return DefinitionChain.Walk(rom, baseId =>
            {
                string? baseFile = fileWithRom(baseId);
                return baseFile is null ? null : Roms(baseFile).First(r => r.RomId!.XmlId == baseId);
            });
        }

        private static List<DefinitionRom> Roms(string file)
        {
            var roms = new List<DefinitionRom>();
            foreach (string line in File.ReadAllLines(file))
            {
                string[] parts = line.Split(' ');
                if (parts.Length != 4)
                {
                    continue;
                }
                roms.Add(new DefinitionRom
                {
                    Base = NoneIfDash(parts[1]),
                    RomId = new DefinitionRomId { XmlId = parts[0], InternalIdAddress = NoneIfDash(parts[2]), InternalIdString = NoneIfDash(parts[3]) },
                });
            }
            return roms;
        }

        private static string? NoneIfDash(string text) => text == "-" ? null : text;
    }
}
