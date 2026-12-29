using System.Reflection;

namespace RomTrace.PatchDataFinder.Tests;

/// <summary>
/// Drafting is work on files: it stays apart from the web server, the live session and the cables.
/// </summary>
public class ProjectReferenceTests
{
    [Fact]
    public void TheFinder_UsesOnlyTheseProjects()
    {
        var used = new List<string>();
        foreach (AssemblyName name in typeof(OpenRomDraft).Assembly.GetReferencedAssemblies())
        {
            if (!name.Name!.StartsWith("System."))
            {
                used.Add(name.Name);
            }
        }
        Assert.Equal(
            ["RomTrace.PatchMaker", "RomTrace.PatchMaker.Sh", "RomTrace.PatchMaker.ShRunner", "RomTrace.PatchRecord", "RomTrace.Profiles", "RomTrace.RomEditor"],
            used.Order());
    }
}
