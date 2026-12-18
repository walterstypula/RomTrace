namespace RomTrace.PatchRecord.Tests;

/// <summary>
/// The marker in the car's RAM, and comparing it with the open ROM's patch.
/// </summary>
public sealed class PatchMarkerTests
{
    private static readonly RomPatch Patch = SamplePatch.Patch;

    private static MarkerCheck Check(PatchMarker marker) => PatchMarker.Check(marker.ToBytes(), Patch);

    // The patch in the car writes these bytes itself, so they're written out here.
    [Fact]
    public void ToBytes_HasTheAgreedLayout()
    {
        PatchMarker marker = PatchMarker.AtKeyOn(Patch) with { SessionNumber = 0x11223344 };

        Assert.Equal("000101A203040500CAFE123411223344", Convert.ToHexString(marker.ToBytes()));
    }

    [Fact]
    public void WhatsWritten_ReadsBack()
    {
        PatchMarker marker = PatchMarker.AtKeyOn(Patch) with { SessionNumber = 0xFEDCBA98 };

        Assert.Equal(marker, PatchMarker.Read(marker.ToBytes()));
    }

    [Fact]
    public void AtKeyOn_MatchesItsPatch_WithSessionZero()
    {
        MarkerCheck check = Check(PatchMarker.AtKeyOn(Patch));

        Assert.Equal(MarkerMatch.Matches, check.Match);
        Assert.Equal("", check.Problem);
        Assert.Equal(0u, check.Marker!.SessionNumber);
    }

    [Fact]
    public void AnySessionNumber_Matches_AndIsGivenBack()
    {
        MarkerCheck check = Check(PatchMarker.AtKeyOn(Patch) with { SessionNumber = 99 });

        Assert.Equal(MarkerMatch.Matches, check.Match);
        Assert.Equal(99u, check.Marker!.SessionNumber);
    }

    [Fact]
    public void ARomIdInSmallLetters_IsTheSame()
    {
        RomPatch patch = Patch with { RomId = Patch.RomId.ToLowerInvariant() };

        Assert.Equal(MarkerMatch.Matches, PatchMarker.Check(PatchMarker.AtKeyOn(Patch).ToBytes(), patch).Match);
    }

    [Fact]
    public void ClearedRam_IsNoMarker()
    {
        MarkerCheck check = PatchMarker.Check(new byte[16], Patch);

        Assert.Equal(MarkerMatch.NoMarker, check.Match);
        Assert.Null(check.Marker);
        Assert.Contains("no RomTrace patch marker", check.Problem);
    }

    [Fact]
    public void SomethingInTheZerosPlace_IsNoMarker()
    {
        byte[] bytes = PatchMarker.AtKeyOn(Patch).ToBytes();
        bytes[7] = 1;

        Assert.Equal(MarkerMatch.NoMarker, PatchMarker.Check(bytes, Patch).Match);
    }

    [Fact]
    public void AnotherVersion_IsSaid()
    {
        MarkerCheck check = Check(PatchMarker.AtKeyOn(Patch) with { Version = 2 });

        Assert.Equal(MarkerMatch.DifferentVersion, check.Match);
        Assert.Equal(
            "The car has no patch marker this RomTrace knows (version 2): the ROM in it isn't patched, or was patched by another version.",
            check.Problem);
    }

    [Fact]
    public void AnotherRomId_IsSaid()
    {
        MarkerCheck check = Check(PatchMarker.AtKeyOn(Patch) with { RomId = "0102030406" });

        Assert.Equal(MarkerMatch.DifferentRomId, check.Match);
        Assert.Contains("0102030406", check.Problem);
        Assert.Contains(Patch.RomId, check.Problem);
    }

    [Fact]
    public void AnotherPatchOfTheSameRom_IsSaid()
    {
        MarkerCheck check = Check(PatchMarker.AtKeyOn(Patch) with { PatchNumber = 7 });

        Assert.Equal(MarkerMatch.DifferentPatch, check.Match);
        Assert.Contains("00000007", check.Problem);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(17)]
    public void TheWrongNumberOfBytes_IsRefused(int count)
    {
        Assert.Throws<ArgumentException>(() => PatchMarker.Read(new byte[count]));
    }
}
