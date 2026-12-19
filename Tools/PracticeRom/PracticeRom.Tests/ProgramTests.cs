using RomTrace.PatchRecord;

namespace PracticeRom.Tests;

public sealed class ProgramTests : IDisposable
{
    // Each test gets an empty folder of its own.
    private readonly string folder = Directory.CreateTempSubdirectory("PracticeRomTests").FullName;

    private readonly StringWriter output = new();
    private readonly StringWriter error = new();

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Run_WritesTheThreeFiles_AndMakesTheFolder()
    {
        string newFolder = Path.Combine(folder, "new", "practice");

        int exitCode = Program.Run([newFolder], output, error);

        Assert.Equal(0, exitCode);
        Assert.Equal("", error.ToString());
        byte[] rom = File.ReadAllBytes(Path.Combine(newFolder, Program.RomName));
        Assert.Equal(PatchRecordStatus.Ok, PatchRecordFinder.Find(rom).Status);
        Assert.Equal(DefinitionText.Make(), File.ReadAllText(Path.Combine(newFolder, Program.DefinitionName)));
        Assert.Equal(PatchDataText.Make(), File.ReadAllText(Path.Combine(newFolder, Program.PatchDataName)));
        Assert.Equal(3, Directory.GetFiles(newFolder).Length);
        Assert.Contains("Never flash it", output.ToString());
    }

    [Fact]
    public void Run_GivesEachPatchItsOwnNumber()
    {
        Program.Run([Path.Combine(folder, "one")], output, error);
        Program.Run([Path.Combine(folder, "two")], output, error);

        Assert.NotEqual(PatchNumberIn("one"), PatchNumberIn("two"));
    }

    private uint PatchNumberIn(string subfolder) =>
        PatchRecordFinder.Find(File.ReadAllBytes(Path.Combine(folder, subfolder, Program.RomName))).Patch!.PatchNumber;

    [Theory]
    [InlineData(Program.RomName)]
    [InlineData(Program.DefinitionName)]
    [InlineData(Program.PatchDataName)]
    public void Run_NeverWritesOverAFile_NorLeavesTheOthers(string name)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "mine");

        int exitCode = Program.Run([folder], output, error);

        Assert.Equal(1, exitCode);
        Assert.Contains(path, error.ToString());
        Assert.Equal("mine", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void Run_WhereAFileIsInTheFoldersPlace_SaysSo()
    {
        string path = Path.Combine(folder, "file");
        File.WriteAllText(path, "mine");

        Assert.Equal(1, Program.Run([path], output, error));
        Assert.Contains("Couldn't write", error.ToString());
        Assert.Equal("mine", File.ReadAllText(path));
    }

    [Theory]
    [InlineData()]
    [InlineData("")]
    [InlineData("--help")]
    [InlineData("one", "two")]
    public void Run_WithWrongArguments_ShowsTheUsage(params string[] args)
    {
        Assert.Equal(2, Program.Run(args, output, error));
        Assert.Contains("Usage: PracticeRom <folder>", error.ToString());
    }
}
