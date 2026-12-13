namespace RomTrace.Replay.Tests;

/// <summary>
/// A test that's skipped where this user can't make links to files. Windows lets only an
/// administrator, or anyone with its Developer Mode on.
/// </summary>
public sealed class CanMakeLinksFactAttribute : FactAttribute
{
    public CanMakeLinksFactAttribute()
    {
        if (!CanMakeLinks())
        {
            Skip = "Making links needs an administrator, or Windows' Developer Mode.";
        }
    }

    private static bool CanMakeLinks()
    {
        string folder = Directory.CreateTempSubdirectory("RomTraceLinks").FullName;
        try
        {
            File.CreateSymbolicLink(Path.Combine(folder, "link"), Path.Combine(folder, "file"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
