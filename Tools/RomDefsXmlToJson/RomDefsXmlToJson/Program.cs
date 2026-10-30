using System.Text;
using System.Xml;

namespace RomDefsXmlToJson;

/// <summary>
/// Command line: RomDefsXmlToJson convert &lt;file.xml&gt; [output.json], or
/// RomDefsXmlToJson convert-folder &lt;xmlFolder&gt; &lt;jsonFolder&gt;
/// </summary>
public static class Program
{
    private const string Usage = """
        Converts RomRaider ECU definition files to JSON.

        Usage: RomDefsXmlToJson convert <file.xml> [output.json]
               RomDefsXmlToJson convert-folder <xmlFolder> <jsonFolder>

        Without output.json, the JSON goes next to the XML file, with a .json extension.
        convert-folder converts every .xml file in xmlFolder and its subfolders, and puts the
        JSON in the same place inside jsonFolder.
        """;

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>
    /// Runs the command and returns the exit code: 0 = converted, 1 = couldn't convert (all of it), 2 = wrong arguments.
    /// </summary>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length is 2 or 3 && args[0] == "convert")
        {
            string inputPath = args[1];
            string outputPath = args.Length == 3 ? args[2] : Path.ChangeExtension(inputPath, ".json");
            if (SamePath(inputPath, outputPath))
            {
                error.WriteLine("The output file can't be the input file.");
                return 2;
            }

            return ConvertFile(inputPath, outputPath, output, error) ? 0 : 1;
        }

        if (args.Length == 3 && args[0] == "convert-folder")
        {
            return ConvertFolder(args[1], args[2], output, error);
        }

        error.WriteLine(Usage);
        return 2;
    }

    private static int ConvertFolder(string xmlFolder, string jsonFolder, TextWriter output, TextWriter error)
    {
        if (!Directory.Exists(xmlFolder))
        {
            error.WriteLine($"There's no folder {xmlFolder}.");
            return 2;
        }
        if (SamePath(xmlFolder, jsonFolder))
        {
            error.WriteLine("The JSON folder can't be the XML folder.");
            return 2;
        }

        List<string> xmlFiles = Directory.GetFiles(xmlFolder, "*.xml", SearchOption.AllDirectories).ToList();
        xmlFiles.Sort(StringComparer.OrdinalIgnoreCase);

        int converted = 0;
        foreach (string xmlPath in xmlFiles)
        {
            // metric\ecu_defs.xml goes to jsonFolder\metric\ecu_defs.json.
            string relativePath = Path.GetRelativePath(xmlFolder, xmlPath);
            string jsonPath = Path.Combine(jsonFolder, Path.ChangeExtension(relativePath, ".json"));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(jsonPath)!);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"Couldn't make the folder for {jsonPath}: {ex.Message}");
                continue;
            }

            if (ConvertFile(xmlPath, jsonPath, output, error))
            {
                converted++;
            }
        }

        output.WriteLine($"Converted {converted} of {xmlFiles.Count} files.");
        // Some converted and some didn't: the ones that did are still worth having, so that
        // counts as success. Only nothing converted at all is a failure.
        return converted > 0 || xmlFiles.Count == 0 ? 0 : 1;
    }

    private static bool ConvertFile(string inputPath, string outputPath, TextWriter output, TextWriter error)
    {
        try
        {
            // Convert everything before writing, so a file that fails halfway doesn't leave a half-written JSON file.
            RomDefinition definition = RomXmlReader.Load(inputPath);
            string json = RomJson.Serialize(definition);
            File.WriteAllText(outputPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            output.WriteLine($"Wrote {outputPath}: {Summary(definition)}");
            return true;
        }
        catch (Exception ex) when (ex is RomXmlException or XmlException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Couldn't convert {inputPath}: {ex.Message}");
            return false;
        }
    }

    // e.g. "2 ROMs (A2WC000E, 32BITBASE), 1316 tables"
    private static string Summary(RomDefinition definition)
    {
        var ids = new List<string>();
        foreach (Rom rom in definition.Roms)
        {
            ids.Add(rom.RomId?.XmlId ?? "no xmlid");
        }
        string idText = ids.Count <= 4 ? $" ({string.Join(", ", ids)})" : "";
        int tables = definition.Roms.Sum(rom => rom.Tables.Count);
        return $"{definition.Roms.Count} ROMs{idText}, {tables} tables";
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
