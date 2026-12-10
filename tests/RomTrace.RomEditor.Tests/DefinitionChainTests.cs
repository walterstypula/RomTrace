namespace RomTrace.RomEditor.Tests;

public sealed class DefinitionChainTests
{
    private static DefinitionRom Rom(string xmlId, string? baseId = null) =>
        new() { Base = baseId, RomId = new DefinitionRomId { XmlId = xmlId } };

    // Finds a base among the given ROMs, by its ID.
    private static Func<string, DefinitionRom?> Among(params DefinitionRom[] roms) =>
        baseId => roms.FirstOrDefault(rom => DefinitionChain.SameId(rom.RomId?.XmlId, baseId));

    [Fact]
    public void Walk_FollowsEachBase_TheRomFirst()
    {
        IReadOnlyList<DefinitionRom> chain = DefinitionChain.Walk(
            Rom("ROM", "MID"), Among(Rom("BASE"), Rom("mid", "BASE")));

        Assert.Equal(["ROM", "mid", "BASE"], chain.Select(rom => rom.RomId!.XmlId));
    }

    [Fact]
    public void Walk_ARomWithNoBase_IsAChainOfOne()
    {
        IReadOnlyList<DefinitionRom> chain = DefinitionChain.Walk(Rom("ROM"), Among());

        Assert.Equal("ROM", Assert.Single(chain).RomId!.XmlId);
    }

    [Fact]
    public void Walk_AMissingBase_SaysWhichOne()
    {
        var ex = Assert.Throws<RomDefinitionException>(() => DefinitionChain.Walk(Rom("ROM", "MID"), Among(Rom("MID", "NOWHERE"))));

        Assert.StartsWith("MID builds on NOWHERE, which isn't in any definition file of the same format", ex.Message);
    }

    [Fact]
    public void Walk_BasesInALoop_Throws()
    {
        var ex = Assert.Throws<RomDefinitionException>(() => DefinitionChain.Walk(Rom("A", "B"), Among(Rom("B", "A"), Rom("A", "B"))));

        Assert.Equal("A's bases go round in a loop.", ex.Message);
    }
}
