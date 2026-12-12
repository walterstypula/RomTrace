using System.Text;
using RomTrace.Definitions.EcuFlash;
using RomTrace.Definitions.Json;
using RomTrace.Definitions.RomRaider;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.Tests;

/// <summary>
/// Saving the open ROM's definition as RomTrace JSON, from a RomRaider definition, through the
/// ROM editor's commands, as the page does it. The definitions are made up, in a temporary
/// folder.
/// </summary>
public sealed class SaveDefinitionAsJsonTests : IDisposable
{
    private static readonly string RomRaiderFolder = Path.Combine(AppContext.BaseDirectory, "TestData", "SameRom", "RomRaider");

    private readonly string _folder = Directory.CreateTempSubdirectory("SaveDefinitionAsJsonTests").FullName;
    private readonly string _definitionFolder;
    private readonly string _romPath;
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public SaveDefinitionAsJsonTests()
    {
        _definitionFolder = Path.Combine(_folder, "defs");
        Directory.CreateDirectory(_definitionFolder);

        // A 1 KB ROM with the made-up ID the definitions look for, and nothing else.
        var bytes = new byte[1024];
        Encoding.ASCII.GetBytes("SAME0001").CopyTo(bytes, 0x10);
        _romPath = Path.Combine(_folder, "same.bin");
        File.WriteAllBytes(_romPath, bytes);

        var json = new JsonDefinitionFormat();
        _session = new RomSession(() => _definitionFolder,
            [json, new RomRaiderDefinitionFormat(), new EcuFlashDefinitionFormat()],
            writeDefinitionAsJson: json.Write);
        _session.Send += _sent.Add;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomErrorMessage? LastError => _sent.OfType<RomErrorMessage>().LastOrDefault();

    // Each table in the list, with its category and kind.
    private List<string> TableNames() =>
        LastState.Tables.Select(table => $"{table.Name} in {table.Category}, {table.Kind}").ToList();

    private Task OpenAsync() => _session.RunAsync(new RomCommand("rom.open", File: _romPath));

    private Task SaveDefinitionAsync() => _session.RunAsync(new RomCommand("rom.saveDefinitionAsJson"));

    [Fact]
    public async Task AfterSaving_OpeningAgain_UsesTheJson_AndNamesTheOtherFile()
    {
        File.Copy(Path.Combine(RomRaiderFolder, "same-rom.xml"), Path.Combine(_definitionFolder, "same-rom.xml"));
        await OpenAsync();
        Assert.Equal("RomRaider", LastState.Rom!.DefinitionFormat);
        List<string> tablesBefore = TableNames();

        await SaveDefinitionAsync();
        string saved = Path.Combine(_definitionFolder, "SAME0001.json");
        Assert.Null(LastError);
        Assert.Equal($"Saved the definition as {saved}. RomTrace uses it for this ROM from the next time it's opened. To go back to the original definition, delete SAME0001.json.", LastState.Status);

        await OpenAsync();

        Assert.Null(LastError);
        Assert.Equal("RomTrace JSON", LastState.Rom!.DefinitionFormat);
        Assert.Equal("SAME0001.json", LastState.Rom.DefinitionFile);
        Assert.Contains(" Its definition is SAME0001.json (RomTrace JSON). This ROM is also in same-rom.xml, but SAME0001.json was used.", LastState.Status);
        Assert.Equal(tablesBefore, TableNames());
    }

    [Fact]
    public async Task ARomOpenedFromTheJsonFormat_CannotBeSavedAsJsonAgain()
    {
        // The ROM editor recognises a JSON definition by the format's name, so renaming either
        // one without the other makes this fail.
        File.Copy(Path.Combine(RomRaiderFolder, "same-rom.xml"), Path.Combine(_definitionFolder, "same-rom.xml"));
        await OpenAsync();
        await SaveDefinitionAsync();
        await OpenAsync();
        Assert.Equal(new JsonDefinitionFormat().Name, LastState.Rom!.DefinitionFormat);
        string saved = Path.Combine(_definitionFolder, "SAME0001.json");
        string before = File.ReadAllText(saved);

        await SaveDefinitionAsync();

        Assert.Equal("This ROM's definition is already RomTrace JSON.", LastError!.Text);
        Assert.Equal(before, File.ReadAllText(saved));
    }

    [Fact]
    public async Task TablesWithAProblem_AreLeftOutOfTheSavedFile_AndCounted()
    {
        File.WriteAllText(Path.Combine(_definitionFolder, "made.xml"), """
            <roms>
              <rom>
                <romid><xmlid>SAME0001</xmlid><internalidaddress>10</internalidaddress><internalidstring>SAME0001</internalidstring></romid>
                <table type="2D" name="Made Fine" storageaddress="40" sizey="2" />
                <table type="2D" name="Made Swapped" storageaddress="60" sizey="2" swapxy="true" />
                <table type="2D" name="Made Odd Size" storageaddress="80" sizey="two" />
              </rom>
            </roms>
            """);
        await OpenAsync();

        await SaveDefinitionAsync();

        Assert.Null(LastError);
        Assert.Contains(" 2 tables couldn't be used, so they were left out", LastState.Status);
        string saved = Path.Combine(_definitionFolder, "SAME0001.json");
        DefinitionRom rom = Assert.Single(new JsonDefinitionFormat().LoadChain(saved, "SAME0001", baseId => null));
        Assert.Equal(["Made Fine"], rom.Tables.Select(table => table.Name));
        Assert.DoesNotContain("Made Swapped", File.ReadAllText(saved));
    }

    [Fact]
    public async Task SavingTwice_KeepsTheFirstFile_AndLeavesNoTemporaryFile()
    {
        File.Copy(Path.Combine(RomRaiderFolder, "same-rom.xml"), Path.Combine(_definitionFolder, "same-rom.xml"));
        await OpenAsync();
        await SaveDefinitionAsync();
        string saved = Path.Combine(_definitionFolder, "SAME0001.json");
        File.AppendAllText(saved, " ");
        string firstText = File.ReadAllText(saved);

        await SaveDefinitionAsync();

        Assert.Null(LastError);
        Assert.StartsWith("There's already a SAME0001.json in the ECU definitions folder, so nothing was saved.", LastState.Status);
        Assert.Equal(firstText, File.ReadAllText(saved));
        Assert.Equal(["SAME0001.json", "same-rom.xml"], Directory.GetFiles(_definitionFolder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }
}
