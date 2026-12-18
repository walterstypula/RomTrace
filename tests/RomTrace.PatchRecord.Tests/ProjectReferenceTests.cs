using System.Reflection;

namespace RomTrace.PatchRecord.Tests;

public sealed class ProjectReferenceTests
{
    // Everything that works with a patch uses the record, so it must not bring anything with it.
    // Only .NET's own parts are allowed.
    [Fact]
    public void PatchRecord_UsesNoOtherProject()
    {
        foreach (AssemblyName used in typeof(RomPatch).Assembly.GetReferencedAssemblies())
        {
            Assert.StartsWith("System.", used.Name);
        }
    }
}
