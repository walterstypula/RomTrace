using System.Text;
using System.Xml;

namespace LoggerXmlToJson;

/// <summary>
/// Command line: LoggerXmlToJson convert &lt;logger.xml&gt; [output.json]
/// </summary>
public static class Program
{
    private const string Usage = """
        Converts a RomRaider logger definition file (logger.xml) to JSON.

        Usage: LoggerXmlToJson convert <logger.xml> [output.json]

        Without output.json, the JSON goes next to the XML file, with a .json extension.
        """;

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>
    /// Runs the command and returns the exit code: 0 = converted, 1 = couldn't convert, 2 = wrong arguments.
    /// </summary>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length is < 2 or > 3 || args[0] != "convert")
        {
            error.WriteLine(Usage);
            return 2;
        }

        string inputPath = args[1];
        string outputPath = args.Length == 3 ? args[2] : Path.ChangeExtension(inputPath, ".json");
        if (string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
        {
            error.WriteLine("The output file can't be the input file.");
            return 2;
        }

        try
        {
            // Convert everything before writing, so a file that fails halfway doesn't leave a half-written JSON file.
            LoggerDefinition definition = LoggerXmlReader.Load(inputPath);
            string json = LoggerJson.Serialize(definition);
            File.WriteAllText(outputPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            output.WriteLine($"Wrote {outputPath}");
            foreach (Protocol protocol in definition.Protocols)
            {
                output.WriteLine($"  {protocol.Id}: {Summary(protocol)}");
            }
            return 0;
        }
        catch (Exception ex) when (ex is LoggerXmlException or XmlException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Couldn't convert {inputPath}: {ex.Message}");
            return 1;
        }
    }

    // e.g. "238 parameters (8 calculated), 172 switches, 171 extended parameters (21217 ROM addresses)"
    private static string Summary(Protocol protocol)
    {
        var parts = new List<string>();
        if (protocol.Transports is { } transports)
        {
            parts.Add($"{transports.Count} transports");
        }
        if (protocol.Parameters is { } parameters)
        {
            parts.Add($"{parameters.Count} parameters ({parameters.Count(p => p.Depends is not null)} calculated)");
        }
        if (protocol.Switches is { } switches)
        {
            parts.Add($"{switches.Count} switches");
        }
        if (protocol.DtCodes is { } codes)
        {
            parts.Add($"{codes.Count} trouble codes");
        }
        if (protocol.EcuParams is { } ecuParams)
        {
            int addresses = ecuParams.Sum(p => p.Ecus?.Sum(e => e.RomIds.Count) ?? 0);
            parts.Add($"{ecuParams.Count} extended parameters ({addresses} ROM addresses)");
        }
        if (protocol.Dyno is { } cars)
        {
            parts.Add($"{cars.Count} dyno cars");
        }
        return parts.Count > 0 ? string.Join(", ", parts) : "nothing to log";
    }
}
