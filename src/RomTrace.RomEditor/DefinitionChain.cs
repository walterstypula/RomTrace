namespace RomTrace.RomEditor;

/// <summary>
/// Follows a ROM's definition to the base it builds on, and that one's base, and so on. Every
/// format of definition files does this the same way.
/// </summary>
public static class DefinitionChain
{
    // Real chains are two or three long. Ten means a loop, like A builds on B builds on A.
    private const int LongestChain = 10;

    /// <summary>
    /// The ROM, then its base, then that one's base...
    /// </summary>
    /// <param name="rom">the ROM's own definition</param>
    /// <param name="findBase">finds a base by its ID, or gives null if there's no such base</param>
    /// <exception cref="RomDefinitionException">a base is missing, or the bases go round in a loop</exception>
    public static IReadOnlyList<DefinitionRom> Walk(DefinitionRom rom, Func<string, DefinitionRom?> findBase)
    {
        var chain = new List<DefinitionRom> { rom };
        DefinitionRom current = rom;
        while (!string.IsNullOrWhiteSpace(current.Base))
        {
            if (chain.Count >= LongestChain)
            {
                throw new RomDefinitionException($"{rom.RomId?.XmlId}'s bases go round in a loop.");
            }

            string baseId = current.Base;
            DefinitionRom? baseRom = findBase(baseId);
            if (baseRom is null)
            {
                throw new RomDefinitionException(
                    $"{current.RomId?.XmlId} builds on {baseId}, which isn't in any definition file of the same format in the definitions folder.");
            }

            chain.Add(baseRom);
            current = baseRom;
        }
        return chain;
    }

    /// <summary>
    /// True if two ROM IDs are the same. Capitals don't count: definitions write them both ways.
    /// </summary>
    public static bool SameId(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
