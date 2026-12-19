using RomTrace.Definitions.EcuFlash;
using RomTrace.Definitions.Json;
using RomTrace.Definitions.RomRaider;
using RomTrace.PatchMaker;
using RomTrace.PatchRecord;
using RomTrace.Profiles;
using RomTrace.RomEditor;

namespace PatchDataFinder;

/// <summary>
/// Command line: PatchDataFinder &lt;ROM file&gt; &lt;definitions folder&gt; &lt;ROM ID&gt; &lt;output folder&gt;
/// </summary>
public static class Program
{
    private const int RomIdBytes = 5;

    private const string Usage = """
        Looks through a ROM and drafts its patch data file, which RomTrace needs to make a live
        tuning patch for it. Only for 32-bit ECUs.

        Usage: PatchDataFinder <ROM file> <definitions folder> <ROM ID> <output folder>

        The ROM ID is the one the ECU gives on connecting, 10 hex digits long. A definition can have
        it too, as its ecuid.

        It only reads the ROM, and never writes over a file. The draft has to be checked by hand
        before a ROM patched with it is flashed: see the README.
        """;

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>
    /// Runs the command and returns the exit code: 0 = drafted, 1 = couldn't draft it, 2 = wrong arguments.
    /// </summary>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length != 4 || args.Any(arg => string.IsNullOrWhiteSpace(arg) || arg.StartsWith('-')) || !IsRomId(args[2]))
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            return MakeDraft(romPath: args[0], definitionsFolder: args[1], romId: args[2].ToUpperInvariant(), outputFolder: args[3], output, error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or RomDefinitionException or PatchRefusedException)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int MakeDraft(string romPath, string definitionsFolder, string romId, string outputFolder, TextWriter output, TextWriter error)
    {
        byte[] bytes = RomFiles.Read(romPath);
        FoundDefinition definition = new RomDefinitionFinder([new JsonDefinitionFormat(), new EcuFlashDefinitionFormat(), new RomRaiderDefinitionFormat()])
            .Find(definitionsFolder, bytes);
        output.WriteLine($"Definition: {definition.File} ({definition.Format})");

        string? problem = WhyNotPossible(bytes, definition);
        if (problem is not null)
        {
            error.WriteLine(problem);
            return 1;
        }

        Draft draft = Draft.Make(new Rom(bytes), TableResolver.Resolve(definition.Chain, bytes.Length).Tables);
        ShowTables(draft.Tables, output);

        List<string> missing = draft.Missing();
        if (missing.Count > 0)
        {
            error.WriteLine("Nothing was written, as this wasn't found for certain:");
            WriteList(missing, error);
            return 1;
        }

        string internalId = definition.RomId.InternalIdString!;
        string path = Path.Combine(outputFolder, internalId + ".json");
        Directory.CreateDirectory(outputFolder);
        if (!SafeFile.WriteNewText(path, DraftText.Make(draft, internalId, romId)))
        {
            error.WriteLine($"There's already a file {path}, and this never writes over one. Move it, or pick another folder.");
            return 1;
        }
        CheckRomTraceAccepts(outputFolder, internalId, path);
        output.WriteLine($"Wrote {path}");

        ShowWhatToCheck(draft, bytes, romId, output);
        return 0;
    }

    // A draft that RomTrace refuses is no use, so it isn't left behind.
    private static void CheckRomTraceAccepts(string folder, string internalId, string path)
    {
        try
        {
            PatchDataReader.Read(folder, internalId);
        }
        catch (PatchRefusedException)
        {
            File.Delete(path);
            throw;
        }
    }

    private static string? WhyNotPossible(byte[] bytes, FoundDefinition definition)
    {
        if (definition.EcuKind != EcuKind.ThirtyTwoBit)
        {
            return "The definition doesn't say this is a ROM of a 32-bit ECU, and a patch can only be made for those.";
        }
        if (PatchRecordFinder.Find(bytes).Status != PatchRecordStatus.None)
        {
            return "This ROM has a RomTrace patch in it already. Use the ROM from before the patch, or take the patch out first.";
        }

        // It becomes the file's name, so it can't be any text a definition happens to have.
        string? internalId = definition.RomId.InternalIdString;
        if (string.IsNullOrEmpty(internalId) || !internalId.All(char.IsAsciiLetterOrDigit))
        {
            return "The ID text in this ROM isn't only letters and digits, so it can't have a patch data file.";
        }
        return null;
    }

    private static bool IsRomId(string text) => text.Length == RomIdBytes * 2 && text.All(char.IsAsciiHexDigit);

    private static void ShowTables(FoundTables tables, TextWriter output)
    {
        output.WriteLine($"Tables found: {tables.Tables.Count}");
        WriteList(tables.Tables.Select(table => $"{table.Group}: {table.Name}"), output);
        if (tables.LeftOut.Count > 0)
        {
            output.WriteLine($"Tables left out: {tables.LeftOut.Count}");
            WriteList(tables.LeftOut, output);
        }
    }

    private static void ShowWhatToCheck(Draft draft, byte[] bytes, string romId, TextWriter output)
    {
        MemoryRange ram = draft.FreeRam!;
        MemoryRange rom = draft.FreeRom!;
        var checks = new List<string>
        {
            $"Free RAM, {ram.Start:X} to {ram.End - 1:X}: a guess. Log it on the unpatched car, in all kinds of driving. If it ever changes, pick another part.",
            $"Free ROM, {rom.Start:X} to {rom.End - 1:X}: it's empty, but your flash tool may use it.",
            $"Start-up function, {draft.StartUpPointer!.Holds:X}, and block write function, {draft.BlockWrite!.Address:X}: found by how they start, which doesn't prove it. Check that they are what they should be.",
            "The tables: check that each is the one its name says, that the program doesn't use its values in another way, and that it doesn't read anything else through the same pointers.",
        };
        if (bytes.AsSpan().IndexOf(Convert.FromHexString(romId)) < 0)
        {
            checks.Add($"ROM ID {romId}: it isn't in this ROM, though it usually is. Check it against what the ECU gives on connecting.");
        }
        foreach (TableWithoutPartner table in draft.Tables.WithoutPartner)
        {
            checks.Add($"{table.Name}: it isn't picked, as the table that goes with it, {table.Partner}, isn't in the draft. The engine may use that one at times, with the ROM's values.");
        }

        // The patch puts a marker of its own in the RAM too.
        long pickedLength = PatchMarker.Size + draft.Tables.Tables.Where(table => table.Picked).Sum(table => RoundUp(table.Length));
        if (pickedLength > ram.Length)
        {
            checks.Add($"The tables that are picked take {pickedLength:X} bytes (hex) and the free RAM has only {ram.Length:X}, so pick fewer.");
        }

        output.WriteLine("It's only a draft. Check these before you flash a ROM patched with it, and go through the README's list too:");
        WriteList(checks, output);
    }

    // Every table starts on a multiple of 4.
    private static long RoundUp(long length) => (length + 3) / 4 * 4;

    private static void WriteList(IEnumerable<string> lines, TextWriter output)
    {
        foreach (string line in lines)
        {
            output.WriteLine($"  - {line}");
        }
    }
}
