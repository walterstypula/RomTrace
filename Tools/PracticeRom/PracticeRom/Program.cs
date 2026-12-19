using System.Security.Cryptography;
using RomTrace.Profiles;

namespace PracticeRom;

/// <summary>
/// Command line: PracticeRom &lt;folder&gt;
/// </summary>
public static class Program
{
    public const string RomName = "practice-rom.bin";
    public const string DefinitionName = "practice-rom.json";

    // RomTrace finds it by this name: the ID text in the ROM.
    public const string PatchDataName = RomLayout.RomId + ".json";

    private const string Usage = $"""
        Writes a made-up patched ROM, its definition and its patch data file, for trying RomTrace
        without a car.

        Usage: PracticeRom <folder>

        Makes {RomName}, {DefinitionName} and {PatchDataName} in the folder, and the
        folder too if it isn't there. It never writes over a file.
        """;

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>
    /// Runs the command and returns the exit code: 0 = written, 1 = couldn't write, 2 = wrong arguments.
    /// </summary>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]) || args[0].StartsWith('-'))
        {
            error.WriteLine(Usage);
            return 2;
        }

        string romPath = Path.Combine(args[0], RomName);
        string definitionPath = Path.Combine(args[0], DefinitionName);
        string patchDataPath = Path.Combine(args[0], PatchDataName);

        // All are looked for before any is written, so a new ROM isn't left beside an old
        // definition.
        foreach (string path in (string[])[romPath, definitionPath, patchDataPath])
        {
            if (File.Exists(path))
            {
                return AlreadyThere(path, error);
            }
        }

        try
        {
            Directory.CreateDirectory(args[0]);

            // A new number each time, as for any new patch.
            uint patchNumber = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
            if (!SafeFile.WriteNewBytes(romPath, RomBuilder.Build(patchNumber), "ROM"))
            {
                return AlreadyThere(romPath, error);
            }
            output.WriteLine($"Wrote {romPath}");

            if (!SafeFile.WriteNewText(definitionPath, DefinitionText.Make()))
            {
                return AlreadyThere(definitionPath, error);
            }
            output.WriteLine($"Wrote {definitionPath}");

            if (!SafeFile.WriteNewText(patchDataPath, PatchDataText.Make()))
            {
                return AlreadyThere(patchDataPath, error);
            }
            output.WriteLine($"Wrote {patchDataPath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            error.WriteLine($"Couldn't write the files: {ex.Message}");
            return 1;
        }

        output.WriteLine("It's only for trying RomTrace: there's no program in it. Never flash it to a car.");
        return 0;
    }

    private static int AlreadyThere(string path, TextWriter error)
    {
        error.WriteLine($"There's already a file {path}, and this never writes over one. Move it, or pick another folder.");
        return 1;
    }
}
