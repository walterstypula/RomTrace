using System.Text.Json;
using RomTrace.AgentRom;

namespace RomTrace.Mcp.Tests;

public sealed class RomSaveToolTests : IDisposable
{
    private readonly TestFolders _folders = new();

    public void Dispose() => _folders.Dispose();

    private string InRoms(string name) => Path.Combine(_folders.Roms, name);

    private List<string?> FilesInRoms() => Directory.GetFileSystemEntries(_folders.Roms).Select(Path.GetFileName).Order().ToList();

    // Opens a made-up ROM as rom-1, with saving allowed.
    private RomToolCaller OpenRom(byte[]? bytes = null)
    {
        var tools = new RomToolCaller(_folders, allowSave: true);
        tools.Call("open_rom", new { path = _folders.WriteRom("a.bin", bytes) });
        return tools;
    }

    // Sets Sample Timing's first cell to 12 degrees, which is stored as 44.
    private static void ChangeOneCell(RomToolCaller tools) => tools.Call("change_table",
        new { romId = "rom-1", table = "Sample Timing", part = "cells", way = "set", amount = 12, range = new { toX = 1, toY = 1 } });

    private RomToolCaller OpenAndChangeRom(byte[]? bytes = null)
    {
        RomToolCaller tools = OpenRom(bytes);
        ChangeOneCell(tools);
        return tools;
    }

    private static string Refused(RomToolCaller tools, string? fileName = null)
    {
        object arguments = fileName is null ? new { romId = "rom-1" } : new { romId = "rom-1", fileName };
        return Assert.Throws<ToolException>(() => tools.Call("save_rom", arguments)).Message;
    }

    [Fact]
    public void WithoutAllowSave_NothingIsEverSaved()
    {
        string path = _folders.WriteRom("a.bin");
        TestAgent Changed(TestAgent agent) => agent.Then("open_rom", new { path })
            .Then("change_table", new { romId = "rom-1", table = "Sample Timing", part = "cells", way = "set", amount = 12 });

        string error = Changed(new TestAgent(_folders, _folders.Roms)).AskAndFail("save_rom", new { romId = "rom-1" });
        Assert.Contains("--allow-save", error);
        Assert.Equal(["a.bin"], FilesInRoms());

        // The real program saves with the option, so it's only the option that stopped it.
        Changed(new TestAgent(_folders, _folders.Roms) { AllowSave = true }).Ask("save_rom", new { romId = "rom-1" });
        Assert.Equal(["a-changed.bin", "a-changed.changes.txt", "a.bin"], FilesInRoms());
    }

    [Fact]
    public void ASavedRom_HasExactlyTheChanges_AndGoodChecksums_AndTheOriginalIsUntouched()
    {
        byte[] original = TestFolders.RomBytes();
        RomToolCaller tools = OpenAndChangeRom();

        JsonElement answer = tools.Call("save_rom", new { romId = "rom-1", fileName = "stage 1.bin" });

        string saved = InRoms("stage 1.bin");
        Assert.Equal(saved, answer.GetProperty("savedAs").GetString());
        Assert.True(answer.GetProperty("checksumsFixed").GetBoolean());
        Assert.DoesNotContain("NOT fixed", answer.GetProperty("checksums").GetString());
        Assert.Equal(original, File.ReadAllBytes(InRoms("a.bin")));

        // Only the cell, and the checksum's 4 bytes at 0x308, may differ.
        byte[] bytes = File.ReadAllBytes(saved);
        Assert.Equal(original.Length, bytes.Length);
        List<int> changed = Enumerable.Range(0, bytes.Length).Where(i => bytes[i] != original[i]).ToList();
        Assert.Equal(44, bytes[0x100]);
        Assert.Contains(0x100, changed);
        Assert.Contains(changed, address => address is >= 0x308 and < 0x30C);
        Assert.All(changed, address => Assert.True(address is 0x100 or (>= 0x308 and < 0x30C), $"0x{address:X} changed."));

        JsonElement again = tools.Call("open_rom", new { path = saved });
        Assert.Contains("good", again.GetProperty("checksums").GetString());
        JsonElement table = tools.Call("read_table", new { romId = again.GetProperty("romId").GetString(), table = "Sample Timing" });
        Assert.Equal("[[12,5,10],[15,20,25]]", table.GetProperty("rows").GetRawText());
    }

    [Fact]
    public void TheChangeList_SaysWhatChanged_WhereItCameFrom_AndNotToFlashIt()
    {
        RomToolCaller tools = OpenAndChangeRom();
        tools.Call("change_table", new { romId = "rom-1", table = "Sample Timing", part = "y", way = "set", amount = 2500, range = new { fromY = 2 } });

        JsonElement answer = tools.Call("save_rom", new { romId = "rom-1" });

        Assert.Equal(InRoms("a-changed.changes.txt"), answer.GetProperty("changeList").GetString());
        Assert.Equal(2, answer.GetProperty("changesInRom").GetInt32());
        Assert.Contains("don't flash", answer.GetProperty("important").GetString());
        string[] lines = File.ReadAllLines(InRoms("a-changed.changes.txt"));
        Assert.Equal("Changes an AI agent made to a ROM, saved by RomTrace.Mcp.", lines[0]);
        Assert.Contains(ChangeList.DontFlashYet, lines);
        Assert.Contains("New ROM:    a-changed.bin", lines);
        Assert.Contains("Made from:  a.bin", lines);
        Assert.Contains("Definition: made-up.json", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("Warning:"));
        Assert.Contains("ID in ROM:  MADEUP01", lines);
        Assert.Contains(lines, line => line.StartsWith("Saved:      20"));
        Assert.Contains(lines, line => line.StartsWith("Checksums:  "));
        Assert.Equal(
            [
                "Sample Timing (degrees)",
                "  x 1, y 1: 0 -> 12",
                "",
                "Sample Timing, y axis (rpm) - the definition gives no min or max",
                "  y 2: 2000 -> 2500",
            ],
            lines[^5..]);
    }

    [Fact]
    public void ANameWithALineBreak_CantPassForALineOfTheChangeList()
    {
        _folders.ChangeDefinitions("\"Sample Timing\"", "\"Sample\\nTiming\"");
        RomToolCaller tools = OpenRom();
        tools.Call("change_table", new { romId = "rom-1", table = "Sample\nTiming", part = "cells", way = "set", amount = 12 });

        tools.Call("save_rom", new { romId = "rom-1" });

        Assert.Contains("Sample Timing (degrees)", File.ReadAllLines(InRoms("a-changed.changes.txt")));
    }

    [Fact]
    public void SavingClosesTheRom()
    {
        RomToolCaller tools = OpenAndChangeRom();

        tools.Call("save_rom", new { romId = "rom-1" });

        Assert.Throws<ToolException>(() => tools.Call("list_changes", new { romId = "rom-1" }));
    }

    [Theory]
    [InlineData("a.bin")]
    [InlineData("taken.bin")]
    [InlineData("folder.bin")]
    [InlineData("listed.bin")]
    public void NothingIsEverOverwritten(string fileName)
    {
        RomToolCaller tools = OpenAndChangeRom();
        File.WriteAllText(InRoms("taken.bin"), "someone's ROM");
        File.WriteAllText(InRoms("listed.changes.txt"), "someone's list");
        Directory.CreateDirectory(InRoms("folder.bin"));
        List<string?> before = FilesInRoms();

        Assert.Contains("there already", Refused(tools, fileName));

        Assert.Equal(before, FilesInRoms());
        Assert.Equal("someone's ROM", File.ReadAllText(InRoms("taken.bin")));
        Assert.Equal("someone's list", File.ReadAllText(InRoms("listed.changes.txt")));
        Assert.Equal(TestFolders.RomBytes(), File.ReadAllBytes(InRoms("a.bin")));
        // Its changes are still there, to be saved under another name.
        tools.Call("save_rom", new { romId = "rom-1", fileName = "free.bin" });
    }

    [Theory]
    [InlineData("../b.bin")]
    [InlineData("..\\b.bin")]
    [InlineData("sub/b.bin")]
    [InlineData("C:\\b.bin")]
    [InlineData("C:b.bin")]
    [InlineData("/b.bin")]
    [InlineData("\\\\server\\share\\b.bin")]
    [InlineData("a.bin:b.bin")]
    [InlineData("b\n.bin")]
    [InlineData("b?.bin")]
    [InlineData("CON")]
    [InlineData("CON.bin")]
    [InlineData("con.bin")]
    [InlineData("COM1.bin")]
    [InlineData("nul.x.bin")]
    [InlineData("b.bin.")]
    [InlineData("b.bin ")]
    [InlineData("b .bin")]
    [InlineData(" b.bin")]
    [InlineData(".bin")]
    [InlineData("...bin")]
    [InlineData("b")]
    [InlineData("b.exe")]
    [InlineData("b.txt")]
    [InlineData(" ")]
    public void AFolder_ADevice_OrAnotherKindOfFile_CantBeNamed(string fileName)
    {
        RomToolCaller tools = OpenAndChangeRom();

        Refused(tools, fileName);

        Assert.Equal(["a.bin"], FilesInRoms());
        Assert.Empty(Directory.GetFileSystemEntries(_folders.Outside));
    }

    [WindowsFact]
    public void AFolderThatBecameALink_IsntSavedTo()
    {
        var tools = new RomToolCaller(_folders, allowSave: true);
        string path = _folders.WriteRom(Path.Combine("sub", "a.bin"));
        tools.Call("open_rom", new { path });
        ChangeOneCell(tools);
        Directory.Delete(InRoms("sub"), recursive: true);
        TestFolders.MakeJunction(InRoms("sub"), _folders.Outside);

        Assert.Contains("is a link", Refused(tools));

        Assert.Empty(Directory.GetFileSystemEntries(_folders.Outside));
        Directory.Delete(InRoms("sub")); // only the junction, so cleaning up can't go through it
    }

    [Fact]
    public void ARomWhoseChecksumsWereWrong_IsntSaved()
    {
        byte[] bytes = TestFolders.RomBytes();
        bytes[0x104]++;
        RomToolCaller tools = OpenAndChangeRom(bytes);

        Assert.Contains("bad read", Refused(tools));

        Assert.Equal(["a.bin"], FilesInRoms());
    }

    [Fact]
    public void A16BitRom_IsSaved_AndSaysItsChecksumsArentFixed()
    {
        _folders.MakeDefinitions16Bit();
        RomToolCaller tools = OpenAndChangeRom();

        JsonElement answer = tools.Call("save_rom", new { romId = "rom-1" });

        Assert.False(answer.GetProperty("checksumsFixed").GetBoolean());
        Assert.Contains("NOT fixed", answer.GetProperty("checksums").GetString());
        Assert.Contains("NOT fixed", File.ReadAllText(InRoms("a-changed.changes.txt")));
        byte[] expected = TestFolders.RomBytes();
        expected[0x100] = 44;
        Assert.Equal(expected, File.ReadAllBytes(InRoms("a-changed.bin")));
    }

    [Fact]
    public void A32BitRomWithNoChecksumTable_IsSaved_AndSaysTheyArentFixed()
    {
        _folders.ChangeDefinitions("Checksum Fix", "Something Else");
        RomToolCaller tools = OpenAndChangeRom();

        JsonElement answer = tools.Call("save_rom", new { romId = "rom-1" });

        Assert.False(answer.GetProperty("checksumsFixed").GetBoolean());
        Assert.Contains("NOT fixed", answer.GetProperty("checksums").GetString());
    }

    [Fact]
    public void ARomWithNoChanges_IsntSaved()
    {
        RomToolCaller tools = OpenRom();

        Assert.Contains("nothing to save", Refused(tools));

        Assert.Equal(["a.bin"], FilesInRoms());
    }

    [Fact]
    public void AnOriginalThatChangedOnDisk_IsSaid()
    {
        RomToolCaller tools = OpenAndChangeRom();
        File.SetLastWriteTimeUtc(InRoms("a.bin"), DateTime.UtcNow.AddMinutes(1));

        JsonElement answer = tools.Call("save_rom", new { romId = "rom-1" });

        Assert.Contains("has changed on disk", answer.GetProperty("warnings")[0].GetString());
        Assert.Contains("has changed on disk", File.ReadAllText(InRoms("a-changed.changes.txt")));
    }

    [Fact]
    public void TheWarningsFromOpening_AreSaidAgain_AndTheChangeListNamesNoFolders()
    {
        // The definitions are in a folder with a customer's name, as the ROM is.
        string definitions = Directory.CreateDirectory(Path.Combine(_folders.Definitions, "Customer Smith")).FullName;
        File.Move(Path.Combine(_folders.Definitions, "made-up.json"), Path.Combine(definitions, "made-up.json"));
        File.Copy(Path.Combine(definitions, "made-up.json"), Path.Combine(definitions, "made-up 2.json"));
        File.WriteAllText(Path.Combine(definitions, "broken.json"), """{ "formatVersion": 999, "roms": [] }""");
        byte[] tooBig = [.. TestFolders.RomBytes(), .. new byte[1024]];
        var tools = new RomToolCaller(_folders, allowSave: true);
        tools.Call("open_rom", new { path = _folders.WriteRom(Path.Combine("Customer Smith", "a.bin"), tooBig) });
        ChangeOneCell(tools);

        JsonElement answer = tools.Call("save_rom", new { romId = "rom-1" });

        List<string?> warnings = answer.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()).ToList();
        Assert.Equal(3, warnings.Count);
        Assert.Contains("17 KB, but the definition says 16kb", warnings[0]);
        Assert.Contains("1 other definition file has this ROM too", warnings[1]);
        Assert.Contains("missed: broken.json.", warnings[2]);
        string[] lines = File.ReadAllLines(InRoms(Path.Combine("Customer Smith", "a-changed.changes.txt")));
        Assert.Equal(warnings.Select(warning => $"Warning:    {warning}"), lines.Where(line => line.StartsWith("Warning:")));
        Assert.DoesNotContain(lines, line => line.Contains("Smith"));
    }

    [Fact]
    public void TheChangeList_SaysWhichValuesArePastTheirLimits()
    {
        byte[] bytes = TestFolders.RomBytes();
        // Two cells of 60 degrees, with a max of 50.
        bytes[0x100] = 140;
        bytes[0x101] = 140;
        _folders.MakeDefinitions16Bit(); // so the changed bytes don't make its checksums wrong
        RomToolCaller tools = OpenRom(bytes);
        tools.Call("change_table", new { romId = "rom-1", table = "Sample Timing", part = "cells", way = "add", amount = -5, range = new { toX = 1, toY = 1 } });
        tools.Call("change_table", new { romId = "rom-1", table = "Sample Timing", part = "cells", way = "set", amount = 50, range = new { fromX = 2, toX = 2, toY = 1 } });

        tools.Call("save_rom", new { romId = "rom-1" });

        Assert.Equal(
            ["  x 1, y 1: 60 -> 55 (above the definition's max of 50)", "  x 2, y 1: 60 -> 50"],
            File.ReadAllLines(InRoms("a-changed.changes.txt"))[^2..]);
    }

    [Fact]
    public void ASaveThatFails_KeepsTheChanges()
    {
        var tools = new RomToolCaller(_folders, allowSave: true);
        string path = _folders.WriteRom(Path.Combine("sub", "a.bin"));
        tools.Call("open_rom", new { path });
        ChangeOneCell(tools);
        Directory.Delete(InRoms("sub"), recursive: true);

        Assert.Contains("still open, with its changes", Refused(tools));

        Assert.Equal(1, tools.Call("list_changes", new { romId = "rom-1" }).GetProperty("changesInRom").GetInt32());
    }

    [WindowsFact]
    public void IfOnlyTheChangeListFails_TheAnswerSaysSo_AndGivesTheChanges()
    {
        RomToolCaller tools = OpenAndChangeRom();
        // Windows takes a name of up to 255 letters: the ROM's fits, and the longer list's doesn't.
        string fileName = new string('b', 250) + ".bin";

        JsonElement answer = tools.Call("save_rom", new { romId = "rom-1", fileName });

        Assert.True(File.Exists(InRoms(fileName)));
        Assert.False(answer.TryGetProperty("changeList", out _));
        Assert.Contains("was saved, but without", answer.GetProperty("changeListProblem").GetString());
        Assert.Equal("""[{"table":"Sample Timing","part":"cells","x":1,"y":1,"old":0,"new":12}]""", answer.GetProperty("changes").GetRawText());
        Assert.Equal(1, answer.GetProperty("changesTotal").GetInt32());
        Assert.Contains("don't flash", answer.GetProperty("important").GetString());
    }

    [WindowsFact]
    public void IfOnlyTheChangeListFails_AndThereAreManyChanges_TheAnswerGivesSome_AndSaysHowManyThereAre()
    {
        RomToolCaller tools = OpenAndChangeRom();
        tools.Call("change_table", new { romId = "rom-1", table = "Big Map", part = "cells", way = "set", amount = 60, range = new { toY = 6 } });

        // As above, the ROM's name fits, and the longer list's doesn't.
        JsonElement answer = tools.Call("save_rom", new { romId = "rom-1", fileName = new string('b', 250) + ".bin" });

        Assert.Equal(250, answer.GetProperty("changes").GetArrayLength());
        Assert.Equal(301, answer.GetProperty("changesTotal").GetInt32());
        Assert.Contains("There are 301, and only the first 250", answer.GetProperty("changeListProblem").GetString());
    }
}
