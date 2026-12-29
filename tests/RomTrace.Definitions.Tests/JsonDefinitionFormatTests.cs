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
        Assert.StartsWith($"Couldn't read {Path.GetFileName(file)}: ", ex.Message);
    }

    [Fact]
    public void LoadChain_AFileThatIsntThere_SaysItCouldntBeRead()
    {
        // Gone or locked since its IDs were read: the same message as a broken file, not a crash.
        string file = Path.Combine(_folder, "gone.json");

        var ex = Assert.Throws<RomDefinitionException>(() => _json.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.Equal("Couldn't read gone.json: it isn't there any more.", ex.Message);
    }

    [Fact]
    public void ALockedFile_SaysSo_WithoutItsFolder()
    {
        // The message .NET gives holds the file's full path, and with it the user's name.
        string file = WriteFile("locked.json", """{ "roms": [ { "romId": { "xmlId": "MADE0001" } } ] }""");
        using var writer = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Equal("it's in use by another program or can't be opened.", _json.ReadRomIds(file).Problem);
        var ex = Assert.Throws<RomDefinitionException>(() => _json.LoadChain(file, "MADE0001", NoOtherFile));
        Assert.Equal("Couldn't read locked.json: it's in use by another program or can't be opened.", ex.Message);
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
    public void LoadChain_AProblemInTheFile_IsntRead()
    {
        // Only a reader of another format says a table can't be used; a JSON file never does.
        string file = WriteFile("problem.json", """
            { "roms": [ { "romId": { "xmlId": "MADE0001" }, "tables": [ { "name": "Made Table", "problem": "made up", "tables": [ { "type": "X Axis", "problem": "made up" } ] } ] } ] }
            """);

        DefinitionTable table = Assert.Single(Assert.Single(_json.LoadChain(file, "MADE0001", NoOtherFile)).Tables);

        Assert.Null(table.Problem);
        Assert.Null(Assert.Single(table.Tables!).Problem);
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
        Assert.StartsWith($"Couldn't read {Path.GetFileName(file)}: ", ex.Message);
    }

    [Fact]
    public void LoadChain_ReadsTheChecksumModule_AndAScalingsMinAndMax_InFormatVersion1()
    {
        // Both were added to version 1 without changing it, so an older file still reads.
        string file = WriteFile("limits.json", """
            { "formatVersion": 1, "roms": [ {
              "romId": { "xmlId": "MADE0001", "checksumModule": "madeupsum" },
              "tables": [ { "name": "Made Limit", "scalings": [ { "units": "kPa", "min": -5.5, "max": 120 } ] } ]
            } ] }
            """);

        DefinitionRom rom = Assert.Single(_json.LoadChain(file, "MADE0001", NoOtherFile));

        Assert.Equal("madeupsum", rom.RomId!.ChecksumModule);
        DefinitionScaling scaling = Assert.Single(rom.Tables[0].Scalings!);
        Assert.Equal(-5.5, scaling.Min);
        Assert.Equal(120, scaling.Max);
    }

    [Fact]
    public void LoadChain_AScalingWithoutMinOrMax_HasNeither()
    {
        string file = WriteFile("nolimits.json", """
            { "roms": [ { "romId": { "xmlId": "MADE0001" }, "tables": [ { "name": "Made", "scalings": [ { "units": "kPa" } ] } ] } ] }
            """);

        DefinitionRom rom = Assert.Single(_json.LoadChain(file, "MADE0001", NoOtherFile));

        Assert.Null(rom.RomId!.ChecksumModule);
        Assert.Null(rom.Tables[0].Scalings![0].Min);
        Assert.Null(rom.Tables[0].Scalings![0].Max);
    }

    // A made-up ROM with every property the file can hold set, and two of its tables.
    private static DefinitionRom EveryProperty() => new()
    {
        RomId = new DefinitionRomId
        {
            XmlId = "MADE0001", InternalIdAddress = "10", InternalIdString = "MADE0001", EcuId = "0011223344", Year = "99", Market = "XDM",
            Make = "Made", Model = "Up", SubModel = "GT", Transmission = "MT", FileSize = "1kb", MemModel = "SH7058",
            ChecksumModule = "madesum",
        },
        Tables =
        [
            new DefinitionTable
            {
                Type = "2D", Name = "Made Row", Category = "Made", StorageType = "uint8", Endian = "big", SizeX = 2, SizeY = 1,
                LogParam = "P1", StorageAddress = "0x40", Description = "Made-up <row> at 50°C.",
                Scalings = [new DefinitionScaling { Units = "°C", Expression = "x-40", ToByte = "x+40", Format = "0.0", FineIncrement = 0.5, CoarseIncrement = 5, Min = -40, Max = 215 }],
                Tables = [new DefinitionTable { Type = "Static X Axis", Name = "Made Step", Elements = 2, Data = ["one", "two"] }],
            },
            new DefinitionTable
            {
                Type = "Switch", Name = "Made Switch", StorageAddress = "0x60",
                States = [new DefinitionState { Name = "on", Data = "00 01" }],
            },
        ],
    };

    [Fact]
    public void Write_GivesTheseNames_SoTheyNeverChangeInUsersFiles()
    {
        // The model's property names are the file's names. If this fails because a property
        // was renamed, files already written would no longer be read the same.
        string written = _json.Write(EveryProperty());

        Assert.Equal("""
            {
              "formatVersion": 1,
              "roms": [
                {
                  "romId": {
                    "xmlId": "MADE0001",
                    "internalIdAddress": "10",
                    "internalIdString": "MADE0001",
                    "ecuId": "0011223344",
                    "year": "99",
                    "market": "XDM",
                    "make": "Made",
                    "model": "Up",
                    "subModel": "GT",
                    "transmission": "MT",
                    "fileSize": "1kb",
                    "memModel": "SH7058",
                    "checksumModule": "madesum"
                  },
                  "tables": [
                    {
                      "type": "2D",
                      "name": "Made Row",
                      "category": "Made",
                      "storageType": "uint8",
                      "endian": "big",
                      "sizeX": 2,
                      "sizeY": 1,
                      "logParam": "P1",
                      "storageAddress": "0x40",
                      "scalings": [
                        {
                          "units": "°C",
                          "expression": "x-40",
                          "toByte": "x+40",
                          "format": "0.0",
                          "fineIncrement": 0.5,
                          "coarseIncrement": 5,
                          "min": -40,
                          "max": 215
                        }
                      ],
                      "description": "Made-up <row> at 50°C.",
                      "tables": [
                        {
                          "type": "Static X Axis",
                          "name": "Made Step",
                          "elements": 2,
                          "data": [
                            "one",
                            "two"
                          ]
                        }
                      ]
                    },
                    {
                      "type": "Switch",
                      "name": "Made Switch",
                      "storageAddress": "0x60",
                      "states": [
                        {
                          "name": "on",
                          "data": "00 01"
                        }
                      ]
                    }
                  ]
                }
              ]
            }
            """.ReplaceLineEndings("\n"), written.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Write_ReadsBackTheSame()
    {
        string file = WriteFile("written.json", _json.Write(EveryProperty()));

        DefinitionRom read = Assert.Single(_json.LoadChain(file, "MADE0001", NoOtherFile));

        Assert.Null(_json.ReadRomIds(file).Problem);
        Assert.Equal(_json.Write(EveryProperty()), _json.Write(read));
    }

    [Fact]
    public void Write_RefusesARomThatBuildsOnABase()
    {
        // Written alone, the file would name a base it hasn't got.
        Assert.Throws<ArgumentException>(() => _json.Write(EveryProperty() with { Base = "MADEBASE" }));
    }

    [Fact]
    public void Write_RefusesATableWithAProblem_OrWithAnAxisThatHasOne()
    {
        // The problem can't go in the file, so the table would open from it as if nothing were wrong.
        DefinitionRom rom = EveryProperty();
        DefinitionRom withAProblem = rom with { Tables = [rom.Tables[0] with { Problem = "a made-up problem." }] };
        DefinitionTable axis = rom.Tables[0].Tables![0] with { Problem = "a made-up problem." };
        DefinitionRom withAnAxisProblem = rom with { Tables = [rom.Tables[0] with { Tables = [axis] }] };

        Assert.Throws<ArgumentException>(() => _json.Write(withAProblem));
        Assert.Throws<ArgumentException>(() => _json.Write(withAnAxisProblem));
    }
}
