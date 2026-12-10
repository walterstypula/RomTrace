namespace RomTrace.RomEditor.Tests;

/// <summary>
/// A test that's skipped when it runs as root on macOS or Linux.
/// </summary>
/// <remarks>
/// Root can look inside any folder whatever its permissions say, so a test that locks a folder
/// would prove nothing there.
/// </remarks>
public sealed class NotAsRootFactAttribute : FactAttribute
{
    public NotAsRootFactAttribute()
    {
        if (!OperatingSystem.IsWindows() && Environment.UserName == "root")
        {
            Skip = "Root can read a locked folder anyway.";
        }
    }
}
