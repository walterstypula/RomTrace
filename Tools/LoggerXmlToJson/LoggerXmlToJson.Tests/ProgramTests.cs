namespace LoggerXmlToJson.Tests;

public sealed class ProgramTests : IDisposable
{
    // Each test gets an empty folder of its own.
    private readonly string folder = Directory.CreateTempSubdirectory("LoggerXmlToJsonTests").FullName;

    private readonly StringWriter output = new();
    private readonly StringWriter error = new();

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string CopySample()
    {
        string path = Path.Combine(folder, "logger.xml");
        File.Copy(LoggerXmlReaderTests.SampleXmlPath, path);
        return path;
    }

    [Fact]
    public void Convert_WithoutOutputPath_WritesJsonNextToTheXml()
    {
        string xmlPath = CopySample();

        int exitCode = Program.Run(["convert", xmlPath], output, error);

        Assert.Equal(0, exitCode);
        string jsonPath = Path.Combine(folder, "logger.json");
        Assert.Equal(LoggerJson.Serialize(LoggerXmlReader.Load(xmlPath)), File.ReadAllText(jsonPath));
        Assert.Contains("SSM: 4 parameters (1 calculated), 2 switches, 1 trouble codes, 1 extended parameters (4 ROM addresses)", output.ToString());
        Assert.Contains("NCS: 1 transports, 1 parameters (0 calculated), 1 dyno cars", output.ToString());
    }

    [Fact]
    public void Convert_WithOutputPath_WritesThere()
    {
        string xmlPath = CopySample();
        string jsonPath = Path.Combine(folder, "out", "converted.json");
        Directory.CreateDirectory(Path.GetDirectoryName(jsonPath)!);

        int exitCode = Program.Run(["convert", xmlPath, jsonPath], output, error);

        Assert.Equal(0, exitCode);
        Assert.True(File.Exists(jsonPath));
        Assert.False(File.ReadAllBytes(jsonPath).AsSpan().StartsWith((byte[])[0xEF, 0xBB, 0xBF])); // UTF-8 without a BOM
    }

    [Fact]
    public void Convert_FileWithUnknownAttribute_WritesNothing()
    {
        string xmlPath = Path.Combine(folder, "logger.xml");
        File.WriteAllText(xmlPath, """<logger><protocols><protocol id="SSM" colour="red" /></protocols></logger>""");

        int exitCode = Program.Run(["convert", xmlPath], output, error);

        Assert.Equal(1, exitCode);
        Assert.Contains("Unknown attribute colour=\"red\"", error.ToString());
        Assert.False(File.Exists(Path.Combine(folder, "logger.json")));
    }

    [Fact]
    public void Convert_MissingFile_Fails()
    {
        int exitCode = Program.Run(["convert", Path.Combine(folder, "missing.xml")], output, error);

        Assert.Equal(1, exitCode);
        Assert.Contains("Couldn't convert", error.ToString());
    }

    [Theory]
    [InlineData]
    [InlineData("logger.xml")]
    [InlineData("export", "logger.xml")]
    [InlineData("convert", "a.xml", "b.json", "c")]
    public void WrongArguments_ShowUsage(params string[] args)
    {
        int exitCode = Program.Run(args, output, error);

        Assert.Equal(2, exitCode);
        Assert.Contains("Usage: LoggerXmlToJson convert <logger.xml> [output.json]", error.ToString());
    }

    [Fact]
    public void Convert_OutputSameAsInput_Refuses()
    {
        string xmlPath = CopySample();

        int exitCode = Program.Run(["convert", xmlPath, xmlPath], output, error);

        Assert.Equal(2, exitCode);
        Assert.Equal(File.ReadAllText(LoggerXmlReaderTests.SampleXmlPath), File.ReadAllText(xmlPath));
    }
}
