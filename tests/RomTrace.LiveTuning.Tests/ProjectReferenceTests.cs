using System.Reflection;
using RomTrace.AgentRom;
using RomTrace.Core;
using RomTrace.RomEditor;
using RomTrace.Session;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// Live tuning stays a part that can be taken out: what it's built on doesn't know about it.
/// </summary>
public sealed class ProjectReferenceTests
{
    // Everything used that isn't .NET's own.
    private static List<string> ProjectsUsedBy(Type type)
    {
        var names = new List<string>();
        foreach (AssemblyName used in type.Assembly.GetReferencedAssemblies())
        {
            if (!used.Name!.StartsWith("System."))
            {
                names.Add(used.Name);
            }
        }
        return names;
    }

    [Fact]
    public void LiveTuning_UsesOnlyTheseProjects()
    {
        Assert.Equal(["RomTrace.Core", "RomTrace.PatchRecord", "RomTrace.RomEditor"], ProjectsUsedBy(typeof(LiveTuner)).Order());
    }

    [Theory]
    [InlineData(typeof(RomSession))]
    [InlineData(typeof(IEcuConnection))]
    [InlineData(typeof(LoggerSession))]
    [InlineData(typeof(AgentAccess))]
    public void TheRest_DoesntUseAnyOfThePatchOrLiveTuningProjects(Type type)
    {
        Assert.DoesNotContain(ProjectsUsedBy(type), name =>
            name.StartsWith("RomTrace.Patch") || name.StartsWith("RomTrace.LiveTuning"));
    }
}
