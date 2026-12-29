namespace RomTrace.PatchMaker.Tests;

public sealed class PatchDataReaderTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("romtrace-patchdata-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Read_GivesEverythingInAGoodFile()
    {
        PatchData data = Read(PatchDataText.Good);

        Assert.Equal("MADEUP01", data.InternalId);
        Assert.Equal("0102030405", data.RomId);
        Assert.Equal("SH-2E", data.Processor);
        Assert.Equal(new ExpectedPointer(0x1000, 0x2000), data.StartUpPointer);
        Assert.Equal(0x3002u, data.BlockWrite.Address);
        Assert.Equal("2FE62FD62FC6E500E601", Convert.ToHexString(data.BlockWrite.Holds));
        Assert.Equal((0xFFFF8002u, 0xFFEu), (data.FreeRam.Start, data.FreeRam.Length));
        Assert.Equal((0x8002u, 0x3FFEu), (data.FreeRom.Start, data.FreeRom.Length));
        Assert.Equal(["Test Timing", "Test Timing B", "Test Fuel", "Test Idle/Cruise (Warm)"], data.Tables.Select(t => t.Name));

        PatchableTable timing = data.Tables[0];
        Assert.Equal("Timing", timing.Group);
        Assert.True(timing.Picked);
        Assert.Equal(["Test Timing B"], timing.GoesWith);
        Assert.Equal((0x5000u, 5, 3, (byte)1, 15u), (timing.Cells, timing.Across, timing.Down, timing.ValueSize, timing.Length));
        Assert.Equal([new TablePointer(0x1100, 0x4000, TablePointerKind.TwoAxis)], timing.Pointers);

        Assert.False(data.Tables[2].Picked);
        Assert.Empty(data.Tables[2].GoesWith);
        Assert.Equal(TablePointerKind.OneAxis, data.Tables[2].Pointers[0].Kind);
        Assert.Equal([new TablePointer(0x110C, 0x5030, TablePointerKind.Value), new TablePointer(0x1110, 0x5030, TablePointerKind.Value)],
            data.Tables[3].Pointers);
        Assert.Empty(data.ToCheck);
    }

    [Theory]
    [InlineData("[\"The RAM: log it.\", \"The tables.\"]", new[] { "The RAM: log it.", "The tables." })]
    [InlineData("[]", new string[0])]
    [InlineData("null", new string[0])]
    public void Read_GivesWhatStillHasToBeChecked(string inFile, string[] toCheck)
    {
        Assert.Equal(toCheck, Read(WithToCheck(inFile)).ToCheck);
    }

    [Theory]
    [InlineData("[\"The RAM.\", \"\"]")]
    [InlineData("[\" \"]")]
    [InlineData("[null]")]
    public void Read_RefusesAnEmptyThingToCheck(string inFile)
    {
        Assert.Contains("one of the things to check in it is empty", WhyRefusedWith(WithToCheck(inFile)));
    }

    private static string WithToCheck(string toCheck) =>
        PatchDataText.Good.Replace("\"formatVersion\": 1,", $"\"formatVersion\": 1, \"toCheck\": {toCheck},");

    [Fact]
    public void Read_SaysTheEcuIsntKnown_AndWhereTheFileGoes_WhenThereIsNoFile()
    {
        string message = WhyRefused("MADEUP01");
        Assert.Contains("doesn't know this ROM's ECU", message);
        Assert.Contains($"\"MADEUP01.json\" in the \"{Path.GetFileName(folder)}\" folder", message);
    }

    [Fact]
    public void Read_SaysTheEcuIsntKnown_WhenThereIsNoFolder()
    {
        var ex = Assert.Throws<PatchRefusedException>(() => PatchDataReader.Read(Path.Combine(folder, "none"), "MADEUP01"));
        Assert.Contains("doesn't know this ROM's ECU", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("..\\MADEUP01")]
    [InlineData("../MADEUP01")]
    [InlineData("MADE UP")]
    [InlineData("MADEUP01.json")]
    [InlineData("C:MADEUP01")]
    public void Read_NeverPutsAnOddIdInAPath(string internalId)
    {
        Assert.Contains("letters and digits", WhyRefused(internalId));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM1")]
    public void Read_RefusesAnIdThatWindowsKeepsForItself(string internalId)
    {
        Assert.Contains("keeps for itself", WhyRefused(internalId));
    }

    [Fact]
    public void Read_NeverShowsTheFoldersPath()
    {
        Write("MADEUP01", "{ not json");
        string message = WhyRefused("MADEUP01");
        Assert.Contains("\"MADEUP01.json\" can't be used", message);
        Assert.DoesNotContain(folder, message);
    }

    [Fact]
    public void Read_RefusesAFileThatIsTooBig()
    {
        Assert.Contains("too big", WhyRefusedWith(PatchDataText.Good + new string(' ', 1024 * 1024)));
    }

    // Each row changes one thing in the good file, and says what the refusal has to name.
    [Theory]
    [InlineData("\"formatVersion\": 1", "\"formatVersion\": 2", "newer version of RomTrace")]
    [InlineData("\"formatVersion\": 1", "\"formatVersion\": 0", "version 0")]
    [InlineData("\"formatVersion\": 1,", "", "which version")]
    [InlineData("\"internalId\": \"MADEUP01\"", "\"internalId\": \"MADEUP02\"", "for the ROM \"MADEUP02\"")]
    [InlineData("\"goesWith\": [\"Test Timing B\"]", "\"goWith\": [\"Test Timing B\"]", "goWith")]
    [InlineData("\"processor\": \"SH-2E\",", "", "processor")]
    [InlineData("\"processor\": \"SH-2E\"", "\"processor\": null", "processor")]
    [InlineData("\"romId\": \"0102030405\"", "\"romId\": \"0102030405\", \"romId\": \"0102030406\"", "romId")]
    [InlineData("0102030405", "01020304", "ROM ID")]
    [InlineData("0102030405", "01020304XY", "ROM ID")]
    [InlineData("\"address\": \"1000\"", "\"address\": \"0x1000\"", "start-up pointer")]
    [InlineData("\"address\": \"1000\"", "\"address\": \"1002\"", "multiple of 4")]
    [InlineData("\"address\": \"1000\"", "\"address\": \"100001000\"", "start-up pointer")]
    [InlineData("2FE62FD62FC6E500E601", "2FE", "block write function")]
    [InlineData("2FE62FD62FC6E500E601", "", "no bytes")]
    [InlineData("\"start\": \"FFFF8002\"", "\"start\": \"00FF8002\"", "free RAM")]
    [InlineData("\"start\": \"FFFF8002\"", "\"start\": \"FFFEFFFE\"", "free RAM")]
    [InlineData("\"start\": \"FFFF8002\"", "\"start\": \"FFFFFFFE\"", "free RAM")]
    [InlineData("\"length\": \"0FFE\"", "\"length\": \"0\"", "no bytes")]
    [InlineData("\"name\": \"Test Fuel\"", "\"name\": \"Test Idle/Cruise (Warm)\"", "two tables called")]
    [InlineData("\"name\": \"Test Fuel\"", "\"name\": \" \"", "no name")]
    [InlineData("[\"Test Timing B\"]", "[\"Test Timing C\"]", "\"Test Timing C\"")]
    [InlineData("[\"Test Timing B\"]", "[null]", "isn't in the file")]
    [InlineData("\"valueSize\": 2", "\"valueSize\": 3", "1, 2 or 4")]
    [InlineData("\"cells\": \"5020\"", "\"cells\": \"5021\"", "multiple of 2")]
    [InlineData("\"cells\": \"5010\"", "\"cells\": \"500E\"", "\"Test Timing\" and the cells of \"Test Timing B\"")]
    [InlineData("\"across\": 1, \"down\": 6", "\"across\": 0, \"down\": 6", "0 across")]
    [InlineData("\"across\": 1, \"down\": 6", "\"across\": 1, \"down\": -6", "-6 down")]
    [InlineData("\"across\": 1, \"down\": 6", "\"across\": 65536, \"down\": 65536", "65536 across")]
    [InlineData("\"kind\": \"oneAxis\"", "\"kind\": \"threeAxis\"", "threeAxis")]
    [InlineData("\"address\": \"1108\"", "\"address\": \"1106\"", "multiple of 4")]
    [InlineData("\"address\": \"1108\"", "\"address\": \"1104\"", "overlap at 1104")]
    [InlineData("\"address\": \"1108\"", "\"address\": \"1000\"", "start-up pointer and a pointer")]
    [InlineData("\"address\": \"1108\"", "\"address\": \"3000\"", "block write function")]
    [InlineData("\"address\": \"1108\"", "\"address\": \"3008\"", "block write function")]
    [InlineData("\"address\": \"1108\"", "\"address\": \"5000\"", "cells of \"Test Timing\"")]
    [InlineData("\"address\": \"1108\"", "\"address\": \"9000\"", "free ROM")]
    [InlineData("\"cells\": \"5020\"", "\"cells\": \"BFF0\"", "free ROM")]
    public void Read_RefusesAFileWithSomethingWrong(string good, string bad, string named)
    {
        Assert.Contains(good, PatchDataText.Good);
        Assert.Contains(named, WhyRefusedWith(PatchDataText.Good.Replace(good, bad)));
    }

    [Theory]
    [InlineData("[]", "no tables")]
    [InlineData("[null]", "empty")]
    [InlineData("""[{ "name": "A", "group": "", "cells": "5000", "across": 1, "down": 1, "valueSize": 1, "pointers": [] }]""", "no pointers")]
    [InlineData("""[{ "name": "A", "group": "", "cells": "5000", "across": 1, "down": 1, "valueSize": 1, "pointers": [null] }]""", "empty pointer")]
    public void Read_RefusesAListOfTablesWithNothingInIt(string tables, string named)
    {
        Assert.Contains(named, WhyRefusedWith(WithTables(tables)));
    }

    [Fact]
    public void Read_RefusesTooManyTablesOrPointers()
    {
        string pointer = """{ "address": "1000", "holds": "5000", "kind": "value" }""";
        string table = """{ "name": "A", "group": "", "cells": "5000", "across": 1, "down": 1, "valueSize": 1, "pointers": [POINTERS] }""";
        string tooManyTables = string.Join(",", Enumerable.Repeat(table, 201));
        string tooManyPointers = table.Replace("POINTERS", string.Join(",", Enumerable.Repeat(pointer, 17)));

        Assert.Contains("201 tables", WhyRefusedWith(WithTables($"[{tooManyTables.Replace("POINTERS", pointer)}]")));
        Assert.Contains("17 pointers", WhyRefusedWith(WithTables($"[{tooManyPointers}]")));
    }

    private static string WithTables(string tables)
    {
        int start = PatchDataText.Good.IndexOf("\"tables\": [", StringComparison.Ordinal);
        return PatchDataText.Good[..start] + $"\"tables\": {tables} }}";
    }

    private void Write(string internalId, string text) => File.WriteAllText(Path.Combine(folder, internalId + ".json"), text);

    private PatchData Read(string text)
    {
        Write("MADEUP01", text);
        return PatchDataReader.Read(folder, "MADEUP01");
    }

    private string WhyRefused(string internalId) =>
        Assert.Throws<PatchRefusedException>(() => PatchDataReader.Read(folder, internalId)).Message;

    private string WhyRefusedWith(string text)
    {
        Write("MADEUP01", text);
        return WhyRefused("MADEUP01");
    }
}
