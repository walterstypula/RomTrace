namespace RomTrace.RomEditor.Tests;

public sealed class EcuKindTests : IDisposable
{
    private readonly TestRom _testRom = new();

    public void Dispose() => _testRom.Dispose();

    [Theory]
    [InlineData("68HC16Y5", EcuKind.SixteenBit)]
    [InlineData("  68hc16y5 ", EcuKind.SixteenBit)]
    [InlineData("SH7058", EcuKind.ThirtyTwoBit)]
    [InlineData("sh7055", EcuKind.ThirtyTwoBit)]
    [InlineData("M32R", EcuKind.Unknown)]
    [InlineData("HC16", EcuKind.Unknown)] // the name must start with the family
    [InlineData("", EcuKind.Unknown)]
    [InlineData("   ", EcuKind.Unknown)]
    [InlineData(null, EcuKind.Unknown)]
    [InlineData("\t68HC16Y5\r\n", EcuKind.SixteenBit)] // other white space, as from a hand-typed file
    [InlineData("68HC16", EcuKind.SixteenBit)]
    [InlineData("SH7055", EcuKind.ThirtyTwoBit)]
    [InlineData("SH72531", EcuKind.ThirtyTwoBit)]
    [InlineData("S H7058", EcuKind.Unknown)]
    [InlineData("68HC1", EcuKind.Unknown)]
    [InlineData("x68HC16Y5", EcuKind.Unknown)]
    public void FromMemModel(string? memModel, EcuKind expected)
    {
        Assert.Equal(expected, EcuKinds.FromMemModel(memModel));
    }

    [Fact]
    public void Name_IsWhatThePageShows()
    {
        Assert.Equal("16-bit", EcuKinds.Name(EcuKind.SixteenBit));
        Assert.Equal("32-bit", EcuKinds.Name(EcuKind.ThirtyTwoBit));
        Assert.Null(EcuKinds.Name(EcuKind.Unknown));
    }

    private EcuKind KindFound() => new RomDefinitionFinder(TestRom.DefinitionFormats).Find(_testRom.DefinitionFolder, TestRom.Bytes()).EcuKind;

    [Fact]
    public void TheRomsOwnMemModel_Counts()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");

        Assert.Equal(EcuKind.SixteenBit, KindFound());
    }

    [Fact]
    public void NoMemModelAnywhereInTheChain_IsUnknown()
    {
        Assert.Equal(EcuKind.Unknown, KindFound());
    }

    [Fact]
    public void AMemModelOnlyInABase_Counts()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: null, baseMemModel: "SH7058");

        Assert.Equal(EcuKind.ThirtyTwoBit, KindFound());
    }

    [Fact]
    public void AnEmptyMemModelOnTheRom_IsPassedOver_ForItsBases()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "", baseMemModel: "SH7058");

        Assert.Equal(EcuKind.ThirtyTwoBit, KindFound());
    }

    [Fact]
    public void TheRomsOwnMemModel_WinsOverItsBases()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5", baseMemModel: "SH7058");

        Assert.Equal(EcuKind.SixteenBit, KindFound());
    }

    [Fact]
    public void AnUnknownMemModelOnTheRom_IsUnknown_WhateverItsBaseSays()
    {
        // The ROM's own says something, so its base isn't asked; RomTrace can't tell from it.
        _testRom.WriteDefinitions("sample.json", romMemModel: "M32R", baseMemModel: "SH7058");

        Assert.Equal(EcuKind.Unknown, KindFound());
    }

    [Fact]
    public void IamTop_Is16OnlyOnA16BitEcu()
    {
        Assert.Equal(16, EcuKinds.IamTop(EcuKind.SixteenBit));
        Assert.Equal(1, EcuKinds.IamTop(EcuKind.ThirtyTwoBit));
        Assert.Equal(1, EcuKinds.IamTop(EcuKind.Unknown));
    }

    // Writes the sample definitions with a memModel on each of the three in the chain: the ROM,
    // the base in the middle (TESTMID) and the last base (TESTBASE). Null leaves one out.
    private void WriteChain(string? romMemModel, string? middleMemModel, string? lastMemModel)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel, lastMemModel);
        string path = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string json = File.ReadAllText(path);
        const string middle = "\"romId\": { \"xmlId\": \"TESTMID\" }";
        Assert.Contains(middle, json);
        string memModel = middleMemModel is null ? "" : $", \"memModel\": \"{middleMemModel}\"";
        File.WriteAllText(path, json.Replace(middle, $"\"romId\": {{ \"xmlId\": \"TESTMID\"{memModel} }}"));
    }

    [Fact]
    public void TheNearestBaseWithAMemModel_WinsOverOnesFurtherDown()
    {
        WriteChain(romMemModel: null, middleMemModel: "68HC16Y5", lastMemModel: "SH7058");

        Assert.Equal(EcuKind.SixteenBit, KindFound());
    }

    [Fact]
    public void AMemModelOnlyInTheMiddleBase_Counts()
    {
        WriteChain(romMemModel: null, middleMemModel: "SH7058", lastMemModel: null);

        Assert.Equal(EcuKind.ThirtyTwoBit, KindFound());
    }

    [Fact]
    public void AnUnknownMemModelInTheNearestBase_IsUnknown_WhateverTheLastSays()
    {
        WriteChain(romMemModel: null, middleMemModel: "M32R", lastMemModel: "68HC16Y5");

        Assert.Equal(EcuKind.Unknown, KindFound());
    }

    [Fact]
    public void BlankMemModels_ArePassedOver_AllTheWayDown()
    {
        WriteChain(romMemModel: " ", middleMemModel: "", lastMemModel: "68hc16y5");

        Assert.Equal(EcuKind.SixteenBit, KindFound());
    }
}
