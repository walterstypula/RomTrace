using RomTrace.Mcp.Protocol;
using RomTrace.RomEditor;

namespace RomTrace.Mcp.Tests;

public sealed class RomDraftsTests
{
    private static readonly FoundDefinition Found = new("made-up.json", [new DefinitionRom { RomId = new DefinitionRomId { XmlId = "MADEUP01" } }], [], "test", []);

    private static StoredValues TwoBytesAt(int address) => new(address, 2, StorageType.Parse("uint8", null), Scaling.Raw);

    private static TableDefinition TableAt(string name, int address) => new()
    {
        Name = name,
        Category = "Made up",
        Kind = TableKind.Table2D,
        SizeX = 2,
        Cells = TwoBytesAt(address),
        XAxis = new Axis("Load", null, "", TwoBytesAt(0), null),
    };

    // Two tables that share an axis, at the start.
    private static RomImage Rom() =>
        RomImage.Create("a.bin", new byte[16], [TableAt("First", 4), TableAt("Second", 8)], EcuKind.ThirtyTwoBit, checksumModule: null);

    [Fact]
    public void AnId_IsNeverUsedAgain()
    {
        var drafts = new RomDrafts();
        RomDraft first = drafts.Add("a.bin", DateTime.UnixEpoch, 16, Rom(), Found, []);
        drafts.Remove(first);

        RomDraft second = drafts.Add("a.bin", DateTime.UnixEpoch, 16, Rom(), Found, []);

        Assert.Equal("rom-1", first.Id);
        Assert.Equal("rom-2", second.Id);
        Assert.Same(second, drafts.FindByPath("a.bin"));
        Assert.Throws<ToolException>(() => drafts.Get("rom-1"));
    }

    [Fact]
    public void CountChanges_CountsAValueTwoTablesShareOnce()
    {
        RomDraft draft = new RomDrafts().Add("a.bin", DateTime.UnixEpoch, 16, Rom(), Found, []);
        Assert.Equal(0, draft.CountChanges());

        draft.Rom.Apply([new ByteEdit(1, [0], [5]), new ByteEdit(8, [0], [5])], whatChanged: null);

        Assert.Equal(2, draft.CountChanges());
    }
}
