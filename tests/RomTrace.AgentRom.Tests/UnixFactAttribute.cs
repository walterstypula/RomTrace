namespace RomTrace.AgentRom.Tests;

/// <summary>
/// A test of something that's only there on macOS and Linux.
/// </summary>
public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Windows has no socket file for this.";
        }
    }
}
