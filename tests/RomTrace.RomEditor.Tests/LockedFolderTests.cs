namespace RomTrace.RomEditor.Tests;

public sealed class LockedFolderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "locked-folder-" + Guid.NewGuid().ToString("N"));

    public LockedFolderTests()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "a.txt"), "x");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [NotAsRootFact]
    public void Lock_StopsListing_AndDisposeAllowsItAgain()
    {
        using (LockedFolder.Lock(_folder))
        {
            Assert.ThrowsAny<UnauthorizedAccessException>(() => Directory.GetFiles(_folder));
        }

        Assert.Single(Directory.GetFiles(_folder));
    }

    private void FailWhileLocked()
    {
        using (LockedFolder.Lock(_folder))
        {
            throw new InvalidOperationException("a failing test");
        }
    }

    [Fact]
    public void Lock_IsUndone_WhenTheTestInsideItFails()
    {
        Assert.Throws<InvalidOperationException>(FailWhileLocked);

        Assert.Single(Directory.GetFiles(_folder));
    }
}
