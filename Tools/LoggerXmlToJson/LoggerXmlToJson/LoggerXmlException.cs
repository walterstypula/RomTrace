using System.Xml;
using System.Xml.Linq;

namespace LoggerXmlToJson;

/// <summary>
/// The logger.xml file has something the converter can't turn into JSON without losing it,
/// like an attribute it doesn't know about or a number that isn't a number.
/// </summary>
public sealed class LoggerXmlException(string message) : Exception(message)
{
    /// <summary>
    /// Builds the message with the element's line number, e.g. "Line 572, &lt;parameter id="P200"&gt;: ...".
    /// </summary>
    public static LoggerXmlException At(XElement element, string problem)
    {
        string where = $"<{element.Name.LocalName}{IdText(element)}>";
        if (element is IXmlLineInfo lineInfo && lineInfo.HasLineInfo())
        {
            where = $"Line {lineInfo.LineNumber}, {where}";
        }

        return new LoggerXmlException($"{where}: {problem}");
    }

    // Most elements have an id, which is the easiest way to find them in the file.
    private static string IdText(XElement element) =>
        element.Attribute("id") is XAttribute id ? $" id=\"{id.Value}\"" : "";
}
