using System.Reflection;

namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// A processor's project is only used from the patch maker's side, so it stays easy to add another.
/// </summary>
public class ProjectReferenceTests
{
    [Fact]
    public void AProcessor_UsesOnlyThePatchMaker()
    {
        var used = new List<string>();
        foreach (AssemblyName name in typeof(Sh2eProcessor).Assembly.GetReferencedAssemblies())
        {
            if (!name.Name!.StartsWith("System."))
            {
                used.Add(name.Name);
            }
        }
        Assert.Equal(["RomTrace.PatchMaker"], used);
    }
}
