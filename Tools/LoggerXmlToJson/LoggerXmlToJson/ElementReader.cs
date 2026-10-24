using System.Globalization;
using System.Xml.Linq;

namespace LoggerXmlToJson;

/// <summary>
/// Reads one XML element and keeps track of which attributes, child elements and text were read.
/// </summary>
/// <remarks>
/// When the converter is done with an element it calls <see cref="EnsureEverythingRead"/>.
/// Anything left over (an attribute or element the converter doesn't know about) is an error,
/// so nothing in the XML is ever silently left out of the JSON.
/// </remarks>
public sealed class ElementReader(XElement element)
{
    private readonly HashSet<XName> readAttributes = [];
    private readonly HashSet<XElement> readChildren = [];
    private bool textRead;

    public XElement Element => element;

    public string Name => element.Name.LocalName;

    /// <summary>
    /// The attribute's value, exactly as written, or null if the element doesn't have it.
    /// </summary>
    public string? Attribute(string name)
    {
        readAttributes.Add(name);
        return element.Attribute(name)?.Value;
    }

    public string RequiredAttribute(string name) =>
        Attribute(name) ?? throw LoggerXmlException.At(element, $"The {name} attribute is missing.");

    public int? IntAttribute(string name)
    {
        string? text = Attribute(name);
        if (text is null)
        {
            return null;
        }

        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw LoggerXmlException.At(element, $"{name}=\"{text}\" should be a whole number.");
    }

    public decimal? DecimalAttribute(string name)
    {
        string? text = Attribute(name);
        if (text is null)
        {
            return null;
        }

        // decimal rather than double, so "0.1" comes out as 0.1 and not 0.1000000000000000055511.
        return decimal.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value)
            ? value
            : throw LoggerXmlException.At(element, $"{name}=\"{text}\" should be a number.");
    }

    public bool? BoolAttribute(string name)
    {
        string? text = Attribute(name);
        if (text is null)
        {
            return null;
        }

        return bool.TryParse(text.Trim(), out bool value)
            ? value
            : throw LoggerXmlException.At(element, $"{name}=\"{text}\" should be true or false.");
    }

    /// <summary>
    /// All child elements with this name, in file order.
    /// </summary>
    public List<ElementReader> Children(string name)
    {
        List<XElement> children = element.Elements(name).ToList();
        readChildren.UnionWith(children);
        return children.Select(child => new ElementReader(child)).ToList();
    }

    /// <summary>
    /// The one child element with this name, or null if there isn't one.
    /// </summary>
    public ElementReader? OptionalChild(string name)
    {
        List<ElementReader> children = Children(name);
        if (children.Count > 1)
        {
            throw LoggerXmlException.At(element, $"There should be at most one <{name}>, but there are {children.Count}.");
        }

        return children.SingleOrDefault();
    }

    /// <summary>
    /// The element's text, trimmed. "  0x0003A7 " becomes "0x0003A7".
    /// </summary>
    public string Text()
    {
        textRead = true;
        return element.Value.Trim();
    }

    /// <summary>
    /// Throws if the element has an attribute, child element or text that nobody read.
    /// </summary>
    public void EnsureEverythingRead()
    {
        foreach (XAttribute attribute in element.Attributes())
        {
            if (!attribute.IsNamespaceDeclaration && !readAttributes.Contains(attribute.Name))
            {
                throw LoggerXmlException.At(element, $"Unknown attribute {attribute.Name.LocalName}=\"{attribute.Value}\". " +
                    "The converter would leave it out of the JSON, so it stops instead.");
            }
        }

        foreach (XElement child in element.Elements())
        {
            if (!readChildren.Contains(child))
            {
                throw LoggerXmlException.At(child, $"Unknown element inside <{Name}>. " +
                    "The converter would leave it out of the JSON, so it stops instead.");
            }
        }

        // Whitespace between elements doesn't count. Comments aren't text, so they're fine too.
        if (!textRead)
        {
            string text = string.Concat(element.Nodes().OfType<XText>().Select(t => t.Value)).Trim();
            if (text.Length > 0)
            {
                throw LoggerXmlException.At(element, $"Unexpected text \"{text}\".");
            }
        }
    }
}
