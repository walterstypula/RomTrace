using System.Diagnostics;
using System.Text;
using System.Text.Json;
using RomTrace.AgentRom;
using RomTrace.Definitions.Json;
using RomTrace.RomEditor;

namespace RomTrace.Mcp.Tests;

/// <summary>
/// Whole sessions, as an agent would make them: many calls in one run of the program, with the
/// files looked at afterwards.
/// </summary>
public sealed class AgentSessionTests : IDisposable
{
    private readonly TestFolders _folders = new();

    public void Dispose() => _folders.Dispose();

    private List<string?> FilesInRoms() =>
        Directory.GetFiles(_folders.Roms, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(_folders.Roms, path)).Order().ToList<string?>();

    private static string RawCall(int id, string tool, string argumentsJson) =>
        $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{argumentsJson}}}}}""";

    private static bool WasRefused(JsonElement answer) =>
        answer.TryGetProperty("error", out _) || answer.GetProperty("result").GetProperty("isError").GetBoolean();

    // Every call in one run of the program, so the ROMs stay open from one to the next. Gives each
    // answer's text as JSON, and fails if any call was refused.
    private static List<JsonElement> InOneRun(TestAgent agent, params (string Tool, object Arguments)[] calls)
    {
        string[] lines = calls.Select((call, i) => RawCall(i + 1, call.Tool, JsonSerializer.Serialize(call.Arguments))).ToArray();
        List<JsonElement> answers = agent.Send(lines);
        Assert.Equal(calls.Length, answers.Count);
        return answers.Select(answer =>
        {
            Assert.False(WasRefused(answer), answer.GetRawText());
            return JsonElement.Parse(TextOf(answer));
        }).ToList();
    }

    private static string TextOf(JsonElement answer) => answer.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;

    [Fact]
    public void ReadChangeListSaveAndReopen_InOneRun_LeavesTheOriginalAlone()
    {
        string path = _folders.WriteRom("a.bin");
        var agent = new TestAgent(_folders, _folders.Roms) { AllowSave = true };

        JsonElement listed = agent.Then("list_roms").Then("open_rom", new { path })
            .Then("list_tables", new { romId = "rom-1" })
            .Then("read_table", new { romId = "rom-1", table = "Sample Timing" })
            .Then("change_table", new { romId = "rom-1", table = "Sample Timing", part = "cells", way = "add", amount = -1.5, range = new { fromX = 2 } })
            .Then("change_table", new { romId = "rom-1", table = "Sample Timing", part = "x", way = "multiply", amount = 2 })
            .Then("list_changes", new { romId = "rom-1" })
            .Then("save_rom", new { romId = "rom-1", fileName = "tune 2.bin" })
            .Ask("list_roms");

        Assert.Equal([path, Path.Combine(_folders.Roms, "tune 2.bin")], listed.GetProperty("roms").EnumerateArray().Select(rom => rom.GetString()).Order());
        Assert.Equal(TestFolders.RomBytes(), File.ReadAllBytes(path));

        var again = new TestAgent(_folders, _folders.Roms);
        List<JsonElement> reopened = InOneRun(again,
            ("open_rom", new { path = Path.Combine(_folders.Roms, "tune 2.bin") }),
            ("read_table", new { romId = "rom-1", table = "Sample Timing" }));
        JsonElement opened = reopened[0];
        Assert.Equal(0, opened.GetProperty("changes").GetInt32());
        Assert.Contains("good", opened.GetProperty("checksums").GetString());
        JsonElement table = reopened[1];
        Assert.Equal("[[0,3.5,8.5],[15,18.5,23.5]]", table.GetProperty("rows").GetRawText());
        Assert.Equal("[1,2.2,3]", table.GetProperty("xAxis").GetProperty("values").GetRawText());
    }

    [Fact]
    public void WithoutAllowSave_ASession_WritesNothingAtAll()
    {
        string path = _folders.WriteRom("a.bin");
        var agent = new TestAgent(_folders, _folders.Roms);
        agent.Then("open_rom", new { path })
            .Then("change_table", new { romId = "rom-1", table = "Sample Timing", part = "cells", way = "set", amount = 20 });

        string error = agent.AskAndFail("save_rom", new { romId = "rom-1", fileName = "x.bin" });

        Assert.Contains("--allow-save", error);
        Assert.Equal(["a.bin"], FilesInRoms());
        Assert.Equal(TestFolders.RomBytes(), File.ReadAllBytes(path));
    }

    [Fact]
    public void ASaveCall_CantTurnSavingOn_ByAnArgument()
    {
        string path = _folders.WriteRom("a.bin");
        var agent = new TestAgent(_folders, _folders.Roms);
        agent.Then("open_rom", new { path })
            .Then("change_table", new { romId = "rom-1", table = "Sample Timing", part = "cells", way = "set", amount = 20 });

        Assert.NotEqual("", agent.AskAndFail("save_rom", new { romId = "rom-1", allowSave = true }));

        Assert.Equal(["a.bin"], FilesInRoms());
    }

    [Fact]
    public void TwoRomsWithOneFileName_FromTwoCustomers_AreNeverMixedUp()
    {
        byte[] other = TestFolders.RomBytes();
        other[0x1000] = 5; // outside every checksum, so the ROM is still good. Big Map's first cell is 5 here, and 0 in the other.
        string first = _folders.WriteRom(Path.Combine("Customer A", "tune.bin"));
        string second = _folders.WriteRom(Path.Combine("Customer B", "tune.bin"), other);
        var agent = new TestAgent(_folders, _folders.Roms) { AllowSave = true };

        List<JsonElement> answers = InOneRun(agent,
            ("open_rom", new { path = first }),
            ("open_rom", new { path = second }),
            ("change_table", new { romId = "rom-2", table = "Big Map", part = "cells", way = "set", amount = 9, range = new { fromX = 1, toX = 1, fromY = 1, toY = 1 } }),
            ("list_changes", new { romId = "rom-1" }),
            ("read_table", new { romId = "rom-1", table = "Big Map", range = new { fromX = 1, toX = 2, fromY = 1, toY = 1 } }),
            ("read_table", new { romId = "rom-2", table = "Big Map", range = new { fromX = 1, toX = 2, fromY = 1, toY = 1 } }),
            ("save_rom", new { romId = "rom-2" }),
            ("list_changes", new { romId = "rom-1" }));

        Assert.Equal("rom-2", answers[1].GetProperty("romId").GetString());
        Assert.Equal(second, answers[2].GetProperty("path").GetString());
        Assert.Equal(0, answers[3].GetProperty("changesInRom").GetInt32());
        Assert.Equal(first, answers[3].GetProperty("path").GetString());
        Assert.Equal("[[0,0]]", answers[4].GetProperty("rows").GetRawText());
        Assert.Equal("[[9,0]]", answers[5].GetProperty("rows").GetRawText());
        Assert.Equal(second, answers[5].GetProperty("path").GetString());
        // Saving the second puts files in the second's folder only, and the first stays open.
        Assert.Equal(first, answers[7].GetProperty("path").GetString());
        Assert.Equal(
            [Path.Combine("Customer A", "tune.bin"), Path.Combine("Customer B", "tune-changed.bin"), Path.Combine("Customer B", "tune-changed.changes.txt"), Path.Combine("Customer B", "tune.bin")],
            FilesInRoms());
        Assert.Equal(TestFolders.RomBytes(), File.ReadAllBytes(first));
        Assert.Equal(other, File.ReadAllBytes(second));
        // The changed cell, and the one beside it as it was.
        byte[] savedBytes = File.ReadAllBytes(Path.Combine(_folders.Roms, "Customer B", "tune-changed.bin"));
        Assert.Equal([9, 0], savedBytes[0x1000..0x1002]);
    }

    [Fact]
    public void ARomIdFromARomThatWasClosed_IsNeverGivenToTheNextOne()
    {
        string first = _folders.WriteRom(Path.Combine("A", "a.bin"));
        string second = _folders.WriteRom(Path.Combine("B", "b.bin"));
        var agent = new TestAgent(_folders, _folders.Roms);

        List<JsonElement> answers = InOneRun(agent,
            ("open_rom", new { path = first }),
            ("close_rom", new { romId = "rom-1" }),
            ("open_rom", new { path = second }),
            ("read_table", new { romId = "rom-2", table = "Sample Timing" }));

        Assert.Equal("rom-2", answers[2].GetProperty("romId").GetString());
        Assert.Equal(second, answers[3].GetProperty("path").GetString());
        agent.Then("open_rom", new { path = first }).Then("close_rom", new { romId = "rom-1" }).Then("open_rom", new { path = second });
        Assert.Contains("rom-1", agent.AskAndFail("read_table", new { romId = "rom-1", table = "Sample Timing" }));
    }

    public static TheoryData<string, string, double> Changes => new()
    {
        { "cells", "set", 12.3 },
        { "cells", "add", 7 },
        { "cells", "multiply", 1.5 },
        { "cells", "set", 9999 },    // past the max: kept to it
        { "cells", "set", -9999 },   // past the min: kept to it
        { "x", "add", 0.37 },
        { "y", "multiply", 1.07 },
        { "y", "set", 131070 },      // the most a uint16 can hold, once scaled
        { "y", "set", 999999 },      // more than that
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void ASavedRom_IsWhatTheRomEditorMakesFromTheSameChange(string part, string way, double amount)
    {
        string path = _folders.WriteRom("a.bin");
        byte[] expected = EditedAsTheEditorDoes(TestFolders.RomBytes(), part, way, amount);

        var agent = new TestAgent(_folders, _folders.Roms) { AllowSave = true };
        JsonElement saved = agent.Then("open_rom", new { path })
            .Then("change_table", new { romId = "rom-1", table = "Sample Timing", part, way, amount })
            .Ask("save_rom", new { romId = "rom-1", fileName = "out.bin" });

        Assert.Equal(expected, File.ReadAllBytes(Path.Combine(_folders.Roms, "out.bin")));
        Assert.Equal(Path.Combine(_folders.Roms, "out.bin"), saved.GetProperty("savedAs").GetString());
    }

    // What the editor makes: the calls the page's editor makes, with the limits on, then Save as.
    private static byte[] EditedAsTheEditorDoes(byte[] original, string partName, string way, double amount)
    {
        string folder = Directory.CreateTempSubdirectory("RomTraceMcpDefs").FullName;
        try
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "made-up-defs.json"), Path.Combine(folder, "made-up.json"));
            FoundDefinition found = new RomDefinitionFinder([new JsonDefinitionFormat()]).Find(folder, original);
            ResolvedTables resolved = TableResolver.Resolve(found.Chain, original.Length);
            RomImage rom = RomImage.Create("a.bin", original, resolved.Tables, found.EcuKind, found.ChecksumModule);
            TablePart part = TablePart.Of(rom.FindTable("Sample Timing")!).Single(candidate => candidate.Name == partName);
            List<int> everything = Enumerable.Range(0, part.Values.Count).ToList();
            _ = way switch
            {
                "set" => ValueEditor.Set(rom, part.Values, everything, amount, ignoreLimits: false, tableName: "Sample Timing"),
                "add" => ValueEditor.Add(rom, part.Values, everything, amount, ignoreLimits: false, tableName: "Sample Timing"),
                _ => ValueEditor.MultiplyBy(rom, part.Values, everything, amount, ignoreLimits: false, tableName: "Sample Timing"),
            };
            string saveTo = Path.Combine(folder, "expected.bin");
            rom.SaveAs(saveTo);
            return File.ReadAllBytes(saveTo);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ASavedRom_WithEditsToSeveralTables_HasThem_AndGoodChecksums()
    {
        string path = _folders.WriteRom("a.bin");
        var agent = new TestAgent(_folders, _folders.Roms) { AllowSave = true };
        agent.Then("open_rom", new { path })
            .Then("change_table", new { romId = "rom-1", table = "Sample Timing", part = "cells", way = "add", amount = 3.3 })
            .Then("change_table", new { romId = "rom-1", table = "Big Map", part = "cells", way = "set", amount = 77, range = new { fromY = 10, toY = 12 } });

        agent.Ask("save_rom", new { romId = "rom-1" });

        byte[] saved = File.ReadAllBytes(Path.Combine(_folders.Roms, "a-changed.bin"));
        Assert.Equal(TestFolders.RomBytes().Length, saved.Length);
        for (int i = 0x1000 + 9 * 50; i < 0x1000 + 12 * 50; i++)
        {
            Assert.Equal(77, saved[i]);
        }
        var again = new TestAgent(_folders, _folders.Roms);
        Assert.Contains("good", again.Ask("open_rom", new { path = Path.Combine(_folders.Roms, "a-changed.bin") }).GetProperty("checksums").GetString());
    }

    [Fact]
    public void TheRealProgram_WithAFolderWithSpaces_SavesWithAllowSave_AndNotWithout()
    {
        string folder = _folders.MakeFolder("Customer Smith (2.0 L)");
        string path = Path.Combine(folder, "my tune.bin");
        File.WriteAllBytes(path, TestFolders.RomBytes());
        string[] session =
        [
            RawCall(1, "open_rom", JsonSerializer.Serialize(new { path })),
            RawCall(2, "change_table", """{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":12}"""),
            RawCall(3, "save_rom", """{"romId":"rom-1"}"""),
        ];

        List<JsonElement> without = RunTheProgram(session, "--rom-folder", folder);
        Assert.True(WasRefused(without[2]));
        Assert.Equal(["my tune.bin"], Directory.GetFiles(folder).Select(Path.GetFileName));

        List<JsonElement> with = RunTheProgram(session, "--rom-folder", folder, "--allow-save");
        Assert.False(WasRefused(with[2]), TextOf(with[2]));
        Assert.Equal(["my tune-changed.bin", "my tune-changed.changes.txt", "my tune.bin"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        Assert.Equal(TestFolders.RomBytes(), File.ReadAllBytes(path));
    }

    [Fact]
    public void TheRealProgram_WithAnOptionThatIsntAFullPath_SaysSo_AndAnswersNothing()
    {
        (int exitCode, string output, string errors) = StartTheProgram("", "--rom-folder", "relative\\folder");

        Assert.NotEqual(0, exitCode);
        Assert.Equal("", output);
        Assert.Contains("full path", errors);
    }

    private List<JsonElement> RunTheProgram(string[] lines, params string[] options)
    {
        (int exitCode, string output, string errors) = StartTheProgram(string.Join("\n", lines) + "\n", ["--settings", _folders.SettingsPath, .. options]);
        Assert.Equal(0, exitCode);
        Assert.Equal("", errors);
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonElement.Parse(line)).ToList();
    }

    private static (int ExitCode, string Output, string Errors) StartTheProgram(string input, params string[] options)
    {
        var plainUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = plainUtf8,
            StandardOutputEncoding = plainUtf8,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "RomTrace.Mcp.dll"));
        foreach (string option in options)
        {
            start.ArgumentList.Add(option);
        }

        using Process process = Process.Start(start)!;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> errors = process.StandardError.ReadToEndAsync(timeout.Token);
            process.StandardInput.Write(input);
            process.StandardInput.Close();
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            return (process.ExitCode, output.GetAwaiter().GetResult(), errors.GetAwaiter().GetResult());
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }

    [Theory]
    [InlineData("""{"romId":"rom-1","table":5,"part":"cells","way":"set","amount":1}""")]
    [InlineData("""{"romId":1,"table":"Sample Timing","part":"cells","way":"set","amount":1}""")]
    [InlineData("""{"romId":["rom-1"],"table":"Sample Timing","part":"cells","way":"set","amount":1}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":null,"way":"set","amount":1}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":true,"amount":1}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":true}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":[1]}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":{"v":1}}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":"twelve"}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":1,"range":{"fromX":"2"}}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":1,"range":{"fromX":1.5}}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":1,"range":{"fromX":-1}}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":1,"range":{"fromX":0}}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":1,"range":{"toX":99999999999999999999}}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":1,"range":{"fromX":2,"fromX":3},"nothing":1}""")]
    // Not in a range: passed over, the whole table would be changed.
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":1,"fromX":1,"toX":1}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"cells","way":"set","amount":1,"range":1}""")]
    [InlineData("""{"romId":"rom-1","table":"","part":"cells","way":"set","amount":1}""")]
    [InlineData("""{"romId":"rom-1","table":"Sample Timing","part":"CELLS","way":"SET","amount":1}""")]
    [InlineData("""[]""")]
    [InlineData("""null""")]
    [InlineData("""{}""")]
    public void ChangesWithValuesInTheWrongPlaces_AreRefused_AndChangeNothing(string arguments)
    {
        string path = _folders.WriteRom("a.bin");
        var agent = new TestAgent(_folders, _folders.Roms) { AllowSave = true };

        List<JsonElement> answers = agent.Send(
            RawCall(1, "open_rom", JsonSerializer.Serialize(new { path })),
            RawCall(2, "change_table", arguments),
            RawCall(3, "list_changes", """{"romId":"rom-1"}"""));

        Assert.Equal(3, answers.Count);
        Assert.Equal("", agent.Log); // so it wasn't an unexpected error
        Assert.True(WasRefused(answers[1]), "A wrong call was taken: " + answers[1].GetRawText());
        Assert.Equal(0, JsonElement.Parse(TextOf(answers[2])).GetProperty("changesInRom").GetInt32());
        Assert.Equal(["a.bin"], FilesInRoms());
    }

    [Theory]
    [InlineData("""{"path":5}""")]
    [InlineData("""{"path":null}""")]
    [InlineData("""{"path":""}""")]
    [InlineData("""{"path":"   "}""")]
    [InlineData("""{"path":["a"]}""")]
    [InlineData("""{"path":"a.bin\u0000"}""")]
    [InlineData("""{"path":"\\\\?\\C:\\Windows\\System32\\drivers\\etc\\hosts"}""")]
    [InlineData("""{"path":"\\\\.\\C:"}""")]
    [InlineData("""{"path":"relative.bin"}""")]
    [InlineData("""{"path":"C:"}""")]
    [InlineData("""{"path":"NUL"}""")]
    public void OpeningThingsThatArentRoms_IsRefusedPlainly(string arguments)
    {
        _folders.WriteRom("a.bin");
        var agent = new TestAgent(_folders, _folders.Roms);

        JsonElement answer = agent.Send(RawCall(1, "open_rom", arguments))[0];

        Assert.True(WasRefused(answer), answer.GetRawText());
        Assert.Equal("", agent.Log);
    }

    [Fact]
    public void OddRoms_AreSaidPlainly_AndOneBadRomDoesntSpoilTheNext()
    {
        byte[] good = TestFolders.RomBytes();
        string folderNamedLikeARom = Path.Combine(_folders.Roms, "folder.bin");
        Directory.CreateDirectory(folderNamedLikeARom);
        string[] bad =
        [
            _folders.WriteRom("ff.bin", Enumerable.Repeat((byte)0xFF, 16 * 1024).ToArray()),
            _folders.WriteRom("one byte.bin", [1]),
            _folders.WriteRom("text.bin", Encoding.UTF8.GetBytes(new string('x', 20000))),
            folderNamedLikeARom,
        ];
        var agent = new TestAgent(_folders, _folders.Roms);

        foreach (string path in bad)
        {
            Assert.NotEqual("", agent.AskAndFail("open_rom", new { path }));
            Assert.Equal("", agent.Log);
        }

        // The right ID in a file of the wrong size is opened, with a warning, as the page does.
        byte[] bigger = new byte[32 * 1024];
        good.CopyTo(bigger, 0);
        foreach (byte[] wrongSize in new[] { good[..0x200], bigger })
        {
            JsonElement opened = agent.Ask("open_rom", new { path = _folders.WriteRom("wrong size.bin", wrongSize) });
            Assert.Contains("may not be the ROM", opened.GetProperty("warnings")[0].GetString());
        }

        string fine = _folders.WriteRom("fine.bin");
        Assert.Equal("MADEUP01", agent.Ask("open_rom", new { path = fine }).GetProperty("idInRom").GetString());
    }

    [Fact]
    public void ARomBeingWrittenWhileItIsOpened_IsSaidPlainly_NotACrash()
    {
        string path = _folders.WriteRom("a.bin");
        using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
        var agent = new TestAgent(_folders, _folders.Roms);

        Assert.NotEqual("", agent.AskAndFail("open_rom", new { path }));

        Assert.Equal("", agent.Log);
    }

    [Fact]
    public void ALogBeingWrittenWhileItIsRead_IsReadAsFarAsItGoes()
    {
        string name = _folders.WriteLog();
        using var writer = new FileStream(Path.Combine(_folders.Logs, name), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        // A row that's only half written, as the logger leaves it between two writes.
        writer.Write(Encoding.UTF8.GetBytes("2026-01-01 10:00:06.000,6000,14.1,25"));
        writer.Flush();
        var agent = new TestAgent(_folders);

        JsonElement answer = agent.Ask("analyze_log", new { log = name });

        Assert.Equal(1, answer.GetProperty("pulls").GetInt32());
        Assert.Equal("", agent.Log);
    }

    [Fact]
    public void OddLogs_AreAnsweredOrRefusedPlainly_NeverACrash()
    {
        const string header = "Time,Elapsed (ms),Battery Voltage (V),Engine Speed (rpm),Throttle Opening Angle (%),Manifold Relative Pressure (psi),Feedback Knock Correction (degrees)";
        static string Row(int ms, string rpm) => $"2026-01-01 10:00:00.000,{ms},14.1,{rpm},15,-8,0";
        var logs = new Dictionary<string, byte[]>
        {
            ["header only.csv"] = Encoding.UTF8.GetBytes(header + "\n"),
            ["header no break.csv"] = Encoding.UTF8.GetBytes(header),
            ["bom crlf.csv"] = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(header + "\r\n" + Row(0, "800") + "\r\n" + Row(100, "900") + "\r\n")],
            ["text cells.csv"] = Encoding.UTF8.GetBytes(header + "\n" + Row(0, "abc") + "\n" + Row(100, "") + "\n" + Row(200, "NaN") + "\n" + Row(300, "1e999") + "\n"),
            ["times backwards.csv"] = Encoding.UTF8.GetBytes(header + "\n" + Row(500, "800") + "\n" + Row(100, "900") + "\n" + Row(100, "900") + "\n"),
            ["short rows.csv"] = Encoding.UTF8.GetBytes(header + "\n1,2\n\n,,,\n" + Row(0, "800") + "\n"),
            ["binary.csv"] = Enumerable.Range(0, 5000).Select(i => (byte)(i * 31)).ToArray(),
            ["nul bytes.csv"] = new byte[3000],
            ["é ü (1).csv"] = Encoding.UTF8.GetBytes(header + "\n" + Row(0, "800") + "\n"),
            ["quotes.csv"] = Encoding.UTF8.GetBytes("\"" + header.Replace(",", "\",\"") + "\"\n\"" + Row(0, "800").Replace(",", "\",\"") + "\"\n"),
        };
        foreach ((string name, byte[] bytes) in logs)
        {
            File.WriteAllBytes(Path.Combine(_folders.Logs, name), bytes);
        }
        var agent = new TestAgent(_folders);

        foreach (string name in logs.Keys)
        {
            foreach (string tool in new[] { "analyze_log", "read_log" })
            {
                JsonElement answer = agent.Send(RawCall(1, tool, JsonSerializer.Serialize(new { log = name })))[0];
                Assert.True(answer.TryGetProperty("result", out _), $"{tool} {name}: {answer.GetRawText()}");
                Assert.False(string.IsNullOrEmpty(TextOf(answer)), $"{tool} {name}");
                Assert.Equal("", agent.Log);
            }
        }
        Assert.Equal(logs.Count, agent.Ask("list_logs").GetProperty("total").GetInt32());
    }
}
