using System.Reflection;

namespace RomTrace.PatchMaker.ShRunner.Tests;

/// <summary>
/// The pretend processor checks what another project makes, so neither may use the other.
/// </summary>
public class ProjectReferenceTests
{
    [Fact]
    public void ARunner_UsesOnlyThePatchMaker()
    {
        var used = new List<string>();
        foreach (AssemblyName name in typeof(Sh2eRunner).Assembly.GetReferencedAssemblies())
        {
            if (!name.Name!.StartsWith("System."))
            {
                used.Add(name.Name);
            }
        }
        Assert.Equal(["RomTrace.PatchMaker"], used);
    }
}
