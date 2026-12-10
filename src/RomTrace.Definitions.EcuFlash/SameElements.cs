using System.Xml.Linq;

namespace RomTrace.Definitions.EcuFlash;

/// <summary>
/// Telling whether two elements of a definition file say the same thing.
/// </summary>
internal static class SameElements
{
    /// <summary>
    /// True if the two elements say the same: the same attributes with the same values, in any
    /// order, and the same elements inside them, in the same order. Comments and text inside
    /// them are compared too, so a difference there counts as well: two copies that differ in
    /// any way are taken as different, which is the safe way to go wrong.
    /// </summary>
    public static bool HaveSameContents(XElement first, XElement second)
    {
        List<XAttribute> firstAttributes = first.Attributes().ToList();
        if (firstAttributes.Count != second.Attributes().Count())
        {
            return false;
        }
        foreach (XAttribute attribute in firstAttributes)
        {
            if (second.Attribute(attribute.Name)?.Value != attribute.Value)
            {
                return false;
            }
        }

        List<XNode> firstChildren = first.Nodes().ToList();
        List<XNode> secondChildren = second.Nodes().ToList();
        if (firstChildren.Count != secondChildren.Count)
        {
            return false;
        }
        for (int i = 0; i < firstChildren.Count; i++)
        {
            if (!XNode.DeepEquals(firstChildren[i], secondChildren[i]))
            {
                return false;
            }
        }
        return true;
    }
}
