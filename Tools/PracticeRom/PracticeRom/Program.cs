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

    private const string Usage = $"""
        Writes a made-up patched ROM and its definition, for trying RomTrace without a car.

        Usage: PracticeRom <folder>

        Makes {RomName} and {DefinitionName} in the folder, and the folder too if it isn't
        there. It never writes over a file.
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

        // Both are looked for before either is written, so a new ROM isn't left beside an old
        // definition.
        foreach (string path in (string[])[romPath, definitionPath])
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
