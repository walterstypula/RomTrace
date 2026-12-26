using System.Buffers.Binary;
using System.Text;
using RomTrace.Definitions.Json;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// A made-up 1 KB ROM to go with TestData\sample-rom-defs.json, in a temporary folder of its
/// own, with the definitions in a "defs" folder inside it.
/// </summary>
public sealed class TestRom : IDisposable
{
    public static readonly string SampleDefinitionsPath = Path.Combine(AppContext.BaseDirectory, "TestData", "sample-rom-defs.json");

    // The formats of definition file the tests read.
    public static readonly IReadOnlyList<IRomDefinitionFormat> DefinitionFormats = [new JsonDefinitionFormat()];

    public TestRom()
    {
        Folder = Directory.CreateTempSubdirectory("RomEditorTests").FullName;
        DefinitionFolder = Path.Combine(Folder, "defs");
        Directory.CreateDirectory(DefinitionFolder);
        File.Copy(SampleDefinitionsPath, Path.Combine(DefinitionFolder, "sample.json"));
    }

    public string Folder { get; }

    public string DefinitionFolder { get; }

    public void Dispose() => Directory.Delete(Folder, recursive: true);

    /// <summary>
    /// The bytes of the made-up ROM, with good checksums. What's where is listed below.
    /// </summary>
    public static byte[] Bytes()
    {
        var bytes = new byte[1024];
        Encoding.ASCII.GetBytes("TEST0001").CopyTo(bytes, 0x10);

        // Sample Timing's X axis: floats 0.5, 1.0, 1.5. Big endian, though the definition says
        // little, as real definitions often do.
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xE0), 0.5f);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xE4), 1.0f);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0xE8), 1.5f);

        // Its Y axis: big-endian uint16 500 and 1000, which are 1000 and 2000 rpm (x*2)
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xF0), 500);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xF2), 1000);

        // Its cells, row by row: stored 20 to 70, which are 0 to 25 degrees ((x*.5)-10)
        byte[] timing = [20, 30, 40, 50, 60, 70];
        timing.CopyTo(bytes, 0x100);

        // Sample Switch: on
        bytes[0x1A1] = 1;

        // Sample Limit: little-endian int16 -50 and 1200, which are -5.0 and 120.0 kPa (x/10)
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(0x1B0), -50);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(0x1B2), 1200);

        // Sample Row: 1, 2, 3, with an X axis of 10, 20, 30 (gears 1, 2, 3)
        byte[] row = [1, 2, 3];
        row.CopyTo(bytes, 0x1C0);
        byte[] gears = [10, 20, 30];
        gears.CopyTo(bytes, 0x1C8);

        // Sample Scalar: big-endian float 3.25
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0x1E0), 3.25f);

        // Sample Read Only: 7
        bytes[0x1F0] = 7;

        // Sample Advance, 2 by 2, on axes of its own: loads 0.5 and 1.5 (floats), and 1000 and
        // 2000 rpm (500 and 1000, x*2). Its cells, row by row: stored 4 to 16, which are 1 to 4
        // degrees (x*.25).
        byte[] advance = [4, 8, 12, 16];
        advance.CopyTo(bytes, 0x2D0);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0x2D8), 0.5f);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(0x2DC), 1.5f);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0x2E0), 500);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0x2E2), 1000);

        // Checksum Fix at 0x300: two entries, 0x000 to 0x200 and 0x320 to 0x400.
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x300), 0x000);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x304), 0x200);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x30C), 0x320);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x310), 0x400);
        SubaruChecksum.Fix(bytes, ChecksumTable);

        return bytes;
    }

    /// <summary>
    /// The sample's checksum table, as the definitions describe it.
    /// </summary>
    public static readonly TableDefinition ChecksumTable = new()
    {
        Name = "Checksum Fix",
        Category = "Checksum Fix",
        Kind = TableKind.Switch,
        SwitchAddress = 0x300,
        SwitchSize = 24,
    };

    /// <summary>
    /// The made-up ROM with another ID, like "TEST0002", 8 letters long, with its checksums
    /// still good.
    /// </summary>
    public static byte[] BytesWithId(string id)
    {
        byte[] bytes = Bytes();
        Encoding.ASCII.GetBytes(id).CopyTo(bytes, 0x10);
        SubaruChecksum.Fix(bytes, ChecksumTable);
        return bytes;
    }

    /// <summary>
    /// Writes a copy of the sample definitions into the definitions folder, with a memModel
    /// for the ROM and for its last base (null leaves one out), and the ROM's ID changed to
    /// <paramref name="id"/>. Written as "sample.json", it replaces the sample.
    /// </summary>
    public void WriteDefinitions(string fileName, string? romMemModel, string? baseMemModel = null, string id = "TEST0001")
    {
        string json = File.ReadAllText(SampleDefinitionsPath);
        json = ReplaceOnce(json,
            "\"xmlId\": \"TEST0001\", \"internalIdAddress\": \"10\", \"internalIdString\": \"TEST0001\"",
            $"\"xmlId\": \"{id}\", \"internalIdAddress\": \"10\", \"internalIdString\": \"{id}\"{MemModelJson(romMemModel)}");
        json = ReplaceOnce(json,
            "\"romId\": { \"xmlId\": \"TESTBASE\" }",
            $"\"romId\": {{ \"xmlId\": \"TESTBASE\"{MemModelJson(baseMemModel)} }}");
        File.WriteAllText(Path.Combine(DefinitionFolder, fileName), json);
    }

    /// <summary>
    /// Changes the recipes for combined tables by hand while a ROM is open, then removes one of
    /// them, which has the session read the file and work the combined tables out again.
    /// </summary>
    public Task UseRecipesAsync(RomSession session, params string[] recipes)
    {
        string extra = """{ "name": "Extra", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] }""";
        string all = string.Join(", ", [.. recipes, extra]);
        File.WriteAllText(Path.Combine(Folder, Recipes.FileName), $$"""{ "formatVersion": 2, "stacks": [ {{all}} ] }""");
        return session.RunAsync(new RomCommand("rom.removeCombined", Table: "Extra"));
    }

    // The memModel as one more property, to go straight after another, or "" for none.
    private static string MemModelJson(string? memModel) => memModel is null ? "" : $", \"memModel\": \"{memModel}\"";

    // Fails loudly if the sample has changed so the text isn't there exactly once, rather than
    // leave a test checking nothing, or changing more than it meant to.
    private static string ReplaceOnce(string text, string oldText, string newText)
    {
        int first = text.IndexOf(oldText, StringComparison.Ordinal);
        if (first < 0)
        {
            throw new InvalidOperationException($"The sample definitions no longer have {oldText}");
        }
        if (text.IndexOf(oldText, first + 1, StringComparison.Ordinal) >= 0)
        {
            throw new InvalidOperationException($"The sample definitions have {oldText} more than once");
        }
        return text.Replace(oldText, newText);
    }

    /// <summary>
    /// Writes the ROM into the test's folder and returns its path.
    /// </summary>
    public string Write(string name = "test.bin", byte[]? bytes = null)
    {
        string path = Path.Combine(Folder, name);
        File.WriteAllBytes(path, bytes ?? Bytes());
        return path;
    }

    /// <summary>
    /// The ROM opened with the sample definitions.
    /// </summary>
    public RomImage Open(byte[]? bytes = null, EcuKind ecuKind = EcuKind.Unknown)
    {
        bytes ??= Bytes();
        FoundDefinition found = new RomDefinitionFinder(TestRom.DefinitionFormats).Find(DefinitionFolder, bytes);
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, bytes.Length);
        return RomImage.Create("test.bin", bytes, resolved.Tables, ecuKind, checksumModule: null);
    }
}
