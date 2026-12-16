namespace RomTrace.AgentRom.Tests;

/// <summary>
/// A test of something only Windows has.
/// </summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Only Windows has rights on a pipe.";
        }
    }
}
