using System.Xml;
using System.Xml.Linq;

namespace RomDefsXmlToJson;

/// <summary>
/// The definition file has something the converter can't turn into JSON without losing it,
/// like an attribute it doesn't know about or a number that isn't a number.
/// </summary>
public sealed class RomXmlException(string message) : Exception(message)
{
    /// <summary>
    /// Builds the message with the element's line number, e.g. "Line 572, &lt;table name="Base Timing"&gt;: ...".
    /// </summary>
    public static RomXmlException At(XElement element, string problem)
    {
        string where = $"<{element.Name.LocalName}{NameText(element)}>";
        if (element is IXmlLineInfo lineInfo && lineInfo.HasLineInfo())
        {
            where = $"Line {lineInfo.LineNumber}, {where}";
        }

        return new RomXmlException($"{where}: {problem}");
    }

    // Tables have a name, which is the easiest way to find them in the file.
    private static string NameText(XElement element) =>
        element.Attribute("name") is XAttribute name ? $" name=\"{name.Value}\"" : "";
}
