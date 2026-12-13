using System.Runtime.InteropServices;
using System.Text;
using RomTrace.Mcp.Protocol;

namespace RomTrace.Mcp.Tests;

/// <summary>
/// The wall round the folders the user allows.
/// </summary>
public sealed class AllowedFoldersTests : IDisposable
{
    private readonly TestFolders _folders = new();
    private readonly AllowedFolders _allowed;

    public AllowedFoldersTests()
    {
        _allowed = new AllowedFolders([_folders.Roms]);
    }

    public void Dispose() => _folders.Dispose();

    private void AssertRefused(string path, string because)
    {
        var error = Assert.Throws<ToolException>(() => _allowed.Check(path));
        Assert.Contains(because, error.Message);
    }

    [Fact]
    public void ARomInTheFolder_OrASubfolder_IsAllowed()
    {
        string rom = _folders.WriteRom("a.bin");
        string inSubfolder = _folders.WriteRom(Path.Combine("car", "my ~ rom~1.v2.HEX"));

        Assert.Equal(rom, _allowed.Check(rom));
        Assert.Equal(inSubfolder, _allowed.Check(inSubfolder));
    }

    [Fact]
    public void WithNoFolders_NothingIsAllowed()
    {
        string rom = _folders.WriteRom("a.bin");
        var none = new AllowedFolders([]);

        Assert.Contains("--rom-folder", Assert.Throws<ToolException>(() => none.Check(rom)).Message);
        Assert.Contains("--rom-folder", Assert.Throws<ToolException>(() => none.FindRoms(out _)).Message);
    }

    [Fact]
    public void OutsideTheFolder_IsRefused_EvenWhenItsNameStartsTheSame()
    {
        AssertRefused(_folders.WriteRom(Path.Combine(_folders.Outside, "a.bin")), "outside the folders");
        AssertRefused(_folders.WriteRom(_folders.Roms + "2" + Path.DirectorySeparatorChar + "a.bin"), "outside the folders");
        AssertRefused(_folders.WriteRom(_folders.Roms + ".bin"), "outside the folders");
        AssertRefused(_folders.Roms, "outside the folders");
    }

    [Fact]
    public void DotDot_IsRefused_WhereverItLeads()
    {
        _folders.WriteRom("a.bin");
        _folders.WriteRom(Path.Combine(_folders.Outside, "a.bin"));
        char separator = Path.DirectorySeparatorChar;

        foreach (string inside in new[] { "../outside/a.bin", "car/../../outside/a.bin", "car/../a.bin", "..", "./a.bin", "/a.bin", "car/./a.bin" })
        {
            AssertRefused(_folders.Roms + separator + inside.Replace('/', separator), "isn't written plainly");
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("a.bin")]
    [InlineData("roms/a.bin")]
    [InlineData("../roms/a.bin")]
    [InlineData("~/roms/a.bin")]
    [InlineData("file:///roms/a.bin")]
    public void ARelativePath_IsRefused(string path) => AssertRefused(path, "isn't a full path");

    [Fact]
    public void AControlCharacter_IsRefused() => AssertRefused(Path.Combine(_folders.Roms, "a\0.bin"), "isn't a full path");

    [Theory]
    [InlineData("a.txt")]
    [InlineData("a.bin.txt")]
    [InlineData("a")]
    [InlineData("bin")]
    public void OnlyRomFiles_AreAllowed(string name) => AssertRefused(_folders.WriteRom(name), "Only .bin and .hex");

    [Fact]
    public void LetterCase_CountsWhereItDoesOnTheSystem()
    {
        _folders.WriteRom("a.bin");
        string otherCase = Path.Combine(Path.GetDirectoryName(_folders.Roms)!, "ROMS", "a.bin");

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(otherCase, _allowed.Check(otherCase));
        }
        else
        {
            AssertRefused(otherCase, "outside the folders");
        }
    }

    [WindowsFact]
    public void OnWindows_ForwardSlashes_AreTheSameAsBackslashes()
    {
        string rom = _folders.WriteRom("a.bin");

        Assert.Equal(rom, _allowed.Check(rom.Replace('\\', '/')));
    }

    [WindowsFact]
    public void OnWindows_ADevicePath_IsRefused()
    {
        string rom = _folders.WriteRom("a.bin");

        foreach (string start in new[] { @"\\?\", @"\\.\", "//?/", "//./", @"\/?\", @"\??\" })
        {
            AssertRefused(start + rom, "isn't a full path");
        }
        AssertRefused(rom[2..], "isn't a full path"); // without its drive
        AssertRefused(rom[..2] + "a.bin", "isn't a full path"); // C:a.bin
    }

    [WindowsFact]
    public void OnWindows_ANetworkPath_IsRefused_WithoutLookingForTheServer()
    {
        // Looking for a server that isn't there takes seconds, so a quick answer shows it wasn't.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        AssertRefused(@"\\no-such-server.invalid\share\a.bin", "outside the folders");
        AssertRefused("//no-such-server.invalid/share/a.bin", "outside the folders");
        AssertRefused(@"\\no-such-server.invalid\share\longna~1\..\a.bin", "outside the folders");

        Assert.True(watch.ElapsedMilliseconds < 1000, $"It took {watch.ElapsedMilliseconds} ms.");
    }

    [WindowsFact]
    public void OnWindows_ANetworkFolder_LetsInOnlyItsOwnPaths()
    {
        var allowed = new AllowedFolders([@"\\no-such-server.invalid\share\roms"]);

        // These are refused for what's after the folder, so they got past the folder's check.
        Assert.Contains("Only .bin and .hex", Assert.Throws<ToolException>(() => allowed.Check(@"\\no-such-server.invalid\share\roms\a.txt")).Message);
        Assert.Contains("outside the folders", Assert.Throws<ToolException>(() => allowed.Check(@"\\no-such-server.invalid\share\a.bin")).Message);
        Assert.Contains("outside the folders", Assert.Throws<ToolException>(() => allowed.Check(@"\\other-server.invalid\share\roms\a.bin")).Message);
    }

    [WindowsFact]
    public void OnWindows_AHiddenStream_IsRefused()
    {
        string rom = _folders.WriteRom("a.bin");
        File.WriteAllText(rom + ":hidden.bin", "hidden");

        AssertRefused(rom + ":hidden.bin", "isn't written plainly");
        AssertRefused(rom + "::$DATA", "isn't written plainly");
        AssertRefused(_folders.Roms + @":hidden.bin", "outside the folders");
    }

    [WindowsFact]
    public void OnWindows_ADotOrSpaceAtTheEnd_OrADevicesName_IsRefused()
    {
        _folders.WriteRom("a.bin");
        _folders.WriteRom(@"car\a.bin");

        foreach (string inside in new[] { "a.bin.", "a.bin ", "a.bin. .", @"car.\a.bin", @"car \a.bin", @"car...\a.bin" })
        {
            AssertRefused(_folders.Roms + @"\" + inside, "isn't written plainly");
        }
        foreach (string device in new[] { "CON.bin", "con.v2.bin", "NUL .bin", "COM1.bin", "lpt\u00B9.hex", "CONIN$.bin", @"aux\a.bin" })
        {
            AssertRefused(_folders.Roms + @"\" + device, "isn't written plainly");
        }
        // These only look like one.
        foreach (string name in new[] { "CONTROL.bin", "COM.bin", "COM12.bin", "my con.bin" })
        {
            Assert.Equal(_folders.Roms + @"\" + name, _allowed.Check(_folders.Roms + @"\" + name));
        }
    }

    [WindowsFact]
    public void OnWindows_ALinkToAServer_IsRefused_WithoutLookingForTheServer_EvenWithATildeAfterIt()
    {
        // A ~ makes Windows look on the disk for a short name, and that would go through the link.
        string junction = Path.Combine(_folders.Roms, "junction");
        MakeJunction(junction, _folders.Outside);

        AssertRefused(Path.Combine(junction, "longna~1.bin"), "is a link");
        AssertRefused(Path.Combine(junction, "longna~1", "a.bin"), "is a link");
        Directory.Delete(junction); // only the junction, so cleaning up can't go through it
    }

    [WindowsFact]
    public void OnWindows_AShortName_IsRefused()
    {
        // The short name ends in .BIN, but the file isn't a ROM. Windows can be told not to make
        // short names, and then there's nothing to test.
        string notARom = _folders.WriteRom("a very long file name.bintext");
        string shortPath = ShortPathOf(notARom);
        if (!shortPath.Contains('~'))
        {
            return;
        }

        string shortName = Path.GetFileName(shortPath);
        AssertRefused(Path.Combine(_folders.Roms, shortName), "isn't written plainly");
    }

    [CanMakeLinksFact]
    public void ALink_IsRefused_AndNotListed()
    {
        string outside = _folders.WriteRom(Path.Combine(_folders.Outside, "a.bin"));
        string fileLink = Path.Combine(_folders.Roms, "link.bin");
        string folderLink = Path.Combine(_folders.Roms, "folder");
        File.CreateSymbolicLink(fileLink, outside);
        Directory.CreateSymbolicLink(folderLink, _folders.Outside);

        AssertRefused(fileLink, "is a link");
        AssertRefused(Path.Combine(folderLink, "a.bin"), "is a link");
        Assert.Empty(_allowed.FindRoms(out _));
    }

    // Anyone can make one of these on Windows, unlike a link, so this one always runs there.
    [WindowsFact]
    public void OnWindows_AJunction_IsRefused_AndNotListed_ButMayBeTheAllowedFolderItself()
    {
        _folders.WriteRom(Path.Combine(_folders.Outside, "a.bin"));
        string junction = Path.Combine(_folders.Roms, "junction");
        MakeJunction(junction, _folders.Outside);
        string rom = Path.Combine(junction, "a.bin");

        AssertRefused(rom, "is a link");
        Assert.Empty(_allowed.FindRoms(out _));

        var junctionAllowed = new AllowedFolders([junction]);
        Assert.Equal(rom, junctionAllowed.Check(rom));
        Assert.Equal(rom, Assert.Single(junctionAllowed.FindRoms(out _)).FullName);
        Directory.Delete(junction); // only the junction, so cleaning up can't go through it
    }

    [Fact]
    public void FindRoms_GivesOnlyRoms_OnceEach_InOrder()
    {
        string second = _folders.WriteRom(Path.Combine("car", "b.HEX"));
        string first = _folders.WriteRom("a.bin");
        _folders.WriteRom("notes.txt");
        var overlapping = new AllowedFolders([_folders.Roms, Path.Combine(_folders.Roms, "car"), Path.Combine(_folders.Roms, "gone")]);

        Assert.Equal([first, second], overlapping.FindRoms(out bool stoppedEarly).Select(rom => rom.FullName));
        Assert.False(stoppedEarly);
    }

    [Fact]
    public void FindRoms_StopsWhenThereIsTooMuchToLookAt()
    {
        _folders.WriteRom("a.bin");
        _folders.WriteRom("b.bin");
        _folders.WriteRom("c.bin");

        Assert.Equal(2, new AllowedFolders([_folders.Roms], mostLookedAt: 2).FindRoms(out bool stoppedEarly).Count);
        Assert.True(stoppedEarly);
    }

    private static void MakeJunction(string junction, string target)
    {
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{target}\"")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        using var process = System.Diagnostics.Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private static string ShortPathOf(string path)
    {
        var shortPath = new StringBuilder(1000);
        Assert.NotEqual(0u, GetShortPathNameW(path, shortPath, (uint)shortPath.Capacity));
        return shortPath.ToString();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetShortPathNameW(string path, StringBuilder shortPath, uint size);
}
