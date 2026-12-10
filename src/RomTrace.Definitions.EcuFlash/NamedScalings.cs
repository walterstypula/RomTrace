using System.Xml.Linq;

namespace RomTrace.Definitions.EcuFlash;

/// <summary>
/// A &lt;scaling&gt; found by its name.
/// </summary>
/// <param name="Element">the scaling</param>
/// <param name="File">the file it's in, for a message about a value in it that can't be read</param>
/// <param name="DefinedTwice">
/// true if the file has two scalings of this name that say different things, so which is meant
/// can't be told
/// </param>
internal sealed record NamedScaling(XElement Element, string File, bool DefinedTwice);

/// <summary>
/// The scalings of a ROM and the files it includes, which its tables name. A name is looked for
/// in the ROM's own file first, then in the file it includes, then in that one's, so a ROM's own
/// scaling wins over a base's of the same name, even for a table the base gives.
/// </summary>
internal sealed class NamedScalings
{
    // One list for each file, in the order they're looked in.
    private readonly List<Dictionary<string, NamedScaling>> _byFile = [];

    /// <param name="romsInChain">the ROM first, then the base it includes, and so on</param>
    public static NamedScalings From(IReadOnlyList<RomInFile> romsInChain)
    {
        var scalings = new NamedScalings();
        foreach (RomInFile rom in romsInChain)
        {
            scalings._byFile.Add(ScalingsIn(rom));
        }
        return scalings;
    }

    /// <summary>
    /// The scaling with this name, or null if no file in the chain has one.
    /// </summary>
    /// <remarks>Names must match exactly, capitals and spaces too.</remarks>
    public NamedScaling? Find(string name)
    {
        foreach (Dictionary<string, NamedScaling> scalingsInFile in _byFile)
        {
            if (scalingsInFile.TryGetValue(name, out NamedScaling? scaling))
            {
                return scaling;
            }
        }
        return null;
    }

    /// <summary>
    /// The named scalings at the top of one file.
    /// </summary>
    private static Dictionary<string, NamedScaling> ScalingsIn(RomInFile rom)
    {
        var scalings = new Dictionary<string, NamedScaling>(StringComparer.Ordinal);
        foreach (XElement scaling in rom.Element.Elements("scaling"))
        {
            string? name = scaling.Attribute("name")?.Value;
            if (name is null)
            {
                continue;
            }

            if (!scalings.TryGetValue(name, out NamedScaling? earlier))
            {
                scalings[name] = new NamedScaling(scaling, rom.File, DefinedTwice: false);
            }
            else if (!SameElements.HaveSameContents(earlier.Element, scaling))
            {
                // Real files sometimes have this. Guessing which one is meant could write the
                // wrong bytes, so the tables using it are left out instead.
                scalings[name] = earlier with { DefinedTwice = true };
            }
        }
        return scalings;
    }
}
