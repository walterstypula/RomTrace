using System.Reflection;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// Making a patch is work on a file: it stays apart from the web server, the live session, the
/// cables and live tuning, and the processors are handed to it.
/// </summary>
public class ProjectReferenceTests
{
    [Fact]
    public void ThePatchMaker_UsesOnlyTheseProjects()
    {
        var used = new List<string>();
        foreach (AssemblyName name in typeof(RomPatcher).Assembly.GetReferencedAssemblies())
        {
            if (!name.Name!.StartsWith("System."))
            {
                used.Add(name.Name);
            }
        }
        Assert.Equal(["RomTrace.PatchRecord", "RomTrace.RomEditor"], used.Order());
    }
}
