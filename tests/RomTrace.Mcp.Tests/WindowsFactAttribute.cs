namespace RomTrace.Mcp.Tests;

/// <summary>
/// A test about the way Windows reads paths, skipped on other systems.
/// </summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Only Windows reads paths this way.";
        }
    }
}
