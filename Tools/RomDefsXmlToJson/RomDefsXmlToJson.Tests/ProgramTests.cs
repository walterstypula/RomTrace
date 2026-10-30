namespace RomDefsXmlToJson.Tests;

public sealed class ProgramTests : IDisposable
{
    // Each test gets an empty folder of its own.
    private readonly string folder = Directory.CreateTempSubdirectory("RomDefsXmlToJsonTests").FullName;

    private readonly StringWriter output = new();
    private readonly StringWriter error = new();

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string CopySample(string relativePath)
    {
        string path = Path.Combine(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(RomXmlReaderTests.SampleXmlPath, path);
        return path;
    }

    [Fact]
    public void Convert_WithoutOutputPath_WritesJsonNextToTheXml()
    {
        string xmlPath = CopySample("defs.xml");

        int exitCode = Program.Run(["convert", xmlPath], output, error);

        Assert.Equal(0, exitCode);
        string jsonPath = Path.Combine(folder, "defs.json");
        Assert.Equal(RomJson.Serialize(RomXmlReader.Load(xmlPath)), File.ReadAllText(jsonPath));
        Assert.Contains("2 ROMs (TEST0001, TESTBASE), 10 tables", output.ToString());
    }

    [Fact]
    public void Convert_WithOutputPath_WritesThere_WithoutABom()
    {
        string xmlPath = CopySample("defs.xml");
        string jsonPath = Path.Combine(folder, "converted.json");

        int exitCode = Program.Run(["convert", xmlPath, jsonPath], output, error);

        Assert.Equal(0, exitCode);
        Assert.False(File.ReadAllBytes(jsonPath).AsSpan().StartsWith((byte[])[0xEF, 0xBB, 0xBF]));
    }

    [Fact]
    public void Convert_FileWithUnknownAttribute_WritesNothing()
    {
        string xmlPath = Path.Combine(folder, "defs.xml");
        File.WriteAllText(xmlPath, """<roms><rom colour="red" /></roms>""");

        int exitCode = Program.Run(["convert", xmlPath], output, error);

        Assert.Equal(1, exitCode);
        Assert.Contains("Unknown attribute colour=\"red\"", error.ToString());
        Assert.False(File.Exists(Path.Combine(folder, "defs.json")));
    }

    [Fact]
    public void Convert_OntoItself_IsRefused()
    {
        string xmlPath = CopySample("defs.xml");

        Assert.Equal(2, Program.Run(["convert", xmlPath, xmlPath], output, error));
    }

    [Fact]
    public void ConvertFolder_ConvertsSubfoldersToo_AndSkipsABadFile()
    {
        string xmlFolder = Path.Combine(folder, "xml");
        CopySample(Path.Combine("xml", "one.xml"));
        CopySample(Path.Combine("xml", "metric", "two.xml"));
        File.WriteAllText(Path.Combine(xmlFolder, "bad.xml"), "<roms><rom><nonsense /></rom></roms>");
        string jsonFolder = Path.Combine(folder, "json");

        int exitCode = Program.Run(["convert-folder", xmlFolder, jsonFolder], output, error);

        Assert.Equal(0, exitCode);
        Assert.True(File.Exists(Path.Combine(jsonFolder, "one.json")));
        Assert.True(File.Exists(Path.Combine(jsonFolder, "metric", "two.json")));
        Assert.False(File.Exists(Path.Combine(jsonFolder, "bad.json")));
        Assert.Contains("bad.xml", error.ToString());
        Assert.Contains("Converted 2 of 3 files.", output.ToString());
    }

    [Fact]
    public void ConvertFolder_NothingConverts_Fails()
    {
        string xmlFolder = Path.Combine(folder, "xml");
        Directory.CreateDirectory(xmlFolder);
        File.WriteAllText(Path.Combine(xmlFolder, "bad.xml"), "not xml");

        Assert.Equal(1, Program.Run(["convert-folder", xmlFolder, Path.Combine(folder, "json")], output, error));
    }

    [Fact]
    public void ConvertFolder_MissingFolder_IsRefused()
    {
        Assert.Equal(2, Program.Run(["convert-folder", Path.Combine(folder, "nope"), Path.Combine(folder, "json")], output, error));
    }

    [Theory]
    [InlineData]
    [InlineData("convert")]
    [InlineData("translate", "a.xml")]
    [InlineData("convert-folder", "a")]
    public void WrongArguments_ShowUsage(params string[] args)
    {
        Assert.Equal(2, Program.Run(args, output, error));
        Assert.Contains("Usage:", error.ToString());
    }
}
