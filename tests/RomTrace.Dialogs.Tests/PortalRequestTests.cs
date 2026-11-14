using RomTrace.Dialogs.Linux;
using Tmds.DBus.Protocol;

namespace RomTrace.Dialogs.Tests;

/// <summary>
/// Asking the Linux desktop's file chooser portal, and reading its answer. Nothing here needs Linux.
/// </summary>
public sealed class PortalRequestTests
{
    [Fact]
    public void RequestPath_IsMadeFromTheUniqueName()
    {
        Assert.Equal("/org/freedesktop/portal/desktop/request/1_42/romtrace1", PortalRequest.RequestPath(":1.42", "romtrace1"));
    }

    [Fact]
    public void Options_GiveTheStartFolderAsBytesEndingInZero()
    {
        Dictionary<string, VariantValue> options = PortalRequest.Options("/home/me", suggestedName: null, pickFolder: false);

        Assert.Equal("/home/me\0"u8.ToArray(), options["current_folder"].GetArray<byte>());
        Assert.False(options.ContainsKey("current_name"));
        Assert.False(options.ContainsKey("directory"));
    }

    [Fact]
    public void Options_ForSaving_SuggestTheName()
    {
        Dictionary<string, VariantValue> save = PortalRequest.Options(startFolder: null, "my rom-changed.bin", pickFolder: false);

        Assert.Equal("my rom-changed.bin", save["current_name"].GetString());
        Assert.False(save.ContainsKey("current_folder"));
    }

    [Fact]
    public void Options_ForPickingAFolder_AskForAFolder()
    {
        Dictionary<string, VariantValue> folder = PortalRequest.Options(startFolder: null, suggestedName: null, pickFolder: true);

        Assert.True(folder["directory"].GetBool());
    }

    [Fact]
    public void Options_ListROMFilesFirst_ThenEverything()
    {
        // A wrong shape here would make the desktop refuse every Open and Save.
        VariantValue filters = PortalRequest.Unwrap(PortalRequest.Options(startFolder: null, suggestedName: null, pickFolder: false)["filters"]);

        Assert.Equal(2, filters.Count);
        VariantValue romFiles = filters.GetItem(0);
        Assert.Equal("ROM files", romFiles.GetItem(0).GetString());
        Assert.Equal("*.bin", romFiles.GetItem(1).GetItem(0).GetItem(1).GetString());
        Assert.Equal("*.hex", romFiles.GetItem(1).GetItem(1).GetItem(1).GetString());
        Assert.Equal("All files", filters.GetItem(1).GetItem(0).GetString());
    }

    [Fact]
    public void APickedFile_IsItsPath()
    {
        var results = new Dictionary<string, VariantValue>
        {
            ["uris"] = VariantValue.Array(new[] { "file:///home/me/ROMs/my%20rom.bin" }),
        };

        Assert.Equal("/home/me/ROMs/my rom.bin", PortalRequest.PathFromResponse(0, results));
    }

    [Fact]
    public void AFileWithLettersBeyondEnglish_IsDecoded()
    {
        Assert.Equal("/home/me/réglage.bin", PortalRequest.PathFromUri("file:///home/me/r%C3%A9glage.bin"));
    }

    [Fact]
    public void PickedButNothingSent_IsNull()
    {
        Assert.Null(PortalRequest.PathFromResponse(0, []));
    }

    [Fact]
    public void Options_ListROMFilesForFilesOnly()
    {
        Assert.True(PortalRequest.Options(startFolder: null, suggestedName: null, pickFolder: false).ContainsKey("filters"));
        Assert.False(PortalRequest.Options(startFolder: null, suggestedName: null, pickFolder: true).ContainsKey("filters"));
    }

    [Fact]
    public void Cancel_IsNull()
    {
        Assert.Null(PortalRequest.PathFromResponse(1, []));
    }

    [Fact]
    public void AWindowThatEndedAnotherWay_SaysSo()
    {
        Assert.Throws<InvalidOperationException>(() => PortalRequest.PathFromResponse(2, []));
    }

    [Fact]
    public void AnAddressThatIsntAFile_IsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => PortalRequest.PathFromUri("https://example.com/my.bin"));
    }

    [Fact]
    public void AWrappedValue_IsUnwrapped()
    {
        VariantValue wrapped = VariantValue.Variant(VariantValue.UInt32(4));

        Assert.Equal(4u, PortalRequest.Unwrap(wrapped).GetUInt32());
    }
}
