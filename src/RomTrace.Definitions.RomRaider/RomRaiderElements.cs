using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.RomRaider;

/// <summary>
/// Turns the elements of a RomRaider definition file into the records the editor uses.
/// </summary>
/// <remarks>
/// The XML names are the records' names in lower case (storageaddress is StorageAddress),
/// apart from a scaling's to_byte, which is ToByte. Text is kept exactly as written, so table
/// names keep their spaces: "Target Boost" and "Target Boost " are two different tables.
///
/// Anything left out of the XML is left null, never empty. A ROM's table that gives only an
/// address then takes everything else from its base's table of the same name.
/// </remarks>
internal static class RomRaiderElements
{
    /// <summary>
    /// One &lt;rom&gt;, with its tables.
    /// </summary>
    /// <param name="file">the file it's in, for a message about a value that can't be read</param>
    /// <exception cref="RomDefinitionException">a number the editor needs can't be read</exception>
    public static DefinitionRom ReadRom(XElement rom, string file)
    {
        XElement? romId = rom.Element("romid");
        var tables = new List<DefinitionTable>();
        foreach (XElement table in rom.Elements("table"))
        {
            tables.Add(ReadTable(table, file));
        }

        return new DefinitionRom
        {
            Base = rom.Attribute("base")?.Value,
            RomId = romId is null ? null : ReadRomId(romId),
            Tables = tables,
        };
    }

    /// <summary>
    /// &lt;romid&gt;: which ROM this is, and how to recognise it.
    /// </summary>
    public static DefinitionRomId ReadRomId(XElement romId) => new()
    {
        XmlId = ChildText(romId, "xmlid"),
        InternalIdAddress = ChildText(romId, "internalidaddress"),
        InternalIdString = ChildText(romId, "internalidstring"),
        Year = ChildText(romId, "year"),
        Market = ChildText(romId, "market"),
        Make = ChildText(romId, "make"),
        Model = ChildText(romId, "model"),
        SubModel = ChildText(romId, "submodel"),
        Transmission = ChildText(romId, "transmission"),
        FileSize = ChildText(romId, "filesize"),
        MemModel = ChildText(romId, "memmodel"),
        ChecksumModule = ChildText(romId, "checksummodule"),
    };

    /// <summary>
    /// &lt;table&gt;: a table, one of its axes (a table inside a table), or a switch.
    /// </summary>
    private static DefinitionTable ReadTable(XElement table, string file)
    {
        var axes = new List<DefinitionTable>();
        foreach (XElement axis in table.Elements("table"))
        {
            axes.Add(ReadTable(axis, file));
        }

        var data = new List<string>();
        foreach (XElement label in table.Elements("data"))
        {
            data.Add(label.Value.Trim());
        }

        // Labels that are all blank, like a lone <data />, say nothing. They're taken as not
        // given, so they don't hide the base's labels.
        if (AllBlank(data))
        {
            data.Clear();
        }

        var states = new List<DefinitionState>();
        foreach (XElement state in table.Elements("state"))
        {
            states.Add(new DefinitionState
            {
                Name = state.Attribute("name")?.Value,
                Data = state.Attribute("data")?.Value,
            });
        }

        return new DefinitionTable
        {
            Type = table.Attribute("type")?.Value,
            Name = table.Attribute("name")?.Value,
            Category = table.Attribute("category")?.Value,
            StorageType = table.Attribute("storagetype")?.Value,
            Endian = table.Attribute("endian")?.Value,
            SizeX = WholeNumber(table, "sizex", file),
            SizeY = WholeNumber(table, "sizey", file),
            Elements = WholeNumber(table, "elements", file),
            LogParam = table.Attribute("logparam")?.Value,
            StorageAddress = table.Attribute("storageaddress")?.Value,
            Scalings = NullIfEmpty(Scalings(table, file)),
            Description = ChildText(table, "description"),
            Tables = NullIfEmpty(axes),
            Data = NullIfEmpty(data),
            States = NullIfEmpty(states),
        };
    }

    /// <summary>
    /// The table's &lt;scaling&gt;s, in file order. Usually there's one.
    /// </summary>
    private static List<DefinitionScaling> Scalings(XElement table, string file)
    {
        var scalings = new List<DefinitionScaling>();
        foreach (XElement child in table.Elements())
        {
            // Some files misspell <scaling> as <scalin>. It's plainly a scaling, so it's read as
            // one, in its place among the others.
            string name = child.Name.LocalName;
            bool isScaling = name == "scaling" || name == "scalin";

            // An empty <scaling /> says nothing. Read as a scaling, it would hide the base's
            // scaling, limits and all, so it's skipped.
            if (isScaling && child.HasAttributes)
            {
                scalings.Add(ReadScaling(child, file));
            }
        }
        return scalings;
    }

    private static DefinitionScaling ReadScaling(XElement scaling, string file) => new()
    {
        Units = scaling.Attribute("units")?.Value,
        Expression = scaling.Attribute("expression")?.Value,
        ToByte = scaling.Attribute("to_byte")?.Value,
        Format = scaling.Attribute("format")?.Value,
        FineIncrement = NumberIfReadable(scaling, "fineincrement"),
        CoarseIncrement = NumberIfReadable(scaling, "coarseincrement"),
        Min = Limit(scaling, "min", file),
        Max = Limit(scaling, "max", file),
    };

    // The trimmed text of the first child element with this name, like <xmlid>MADE0001</xmlid>,
    // or null if there isn't one.
    private static string? ChildText(XElement parent, string name) => parent.Element(name)?.Value.Trim();

    /// <summary>
    /// The attribute as a whole number, or null if the element doesn't have it.
    /// </summary>
    /// <exception cref="RomDefinitionException">it's there but isn't a whole number</exception>
    private static int? WholeNumber(XElement element, string name, string file)
    {
        string? text = element.Attribute(name)?.Value;
        if (text is null)
        {
            return null;
        }
        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            return value;
        }

        // A size read wrongly would put the table's cells over the wrong bytes, so it's never
        // guessed at or passed over.
        throw ValueProblem(element, $"{name}=\"{text}\" isn't a whole number.", file);
    }

    /// <summary>
    /// A scaling's min or max: the attribute as a number, like "0.5" or ".5", or null if the
    /// element doesn't have it.
    /// </summary>
    /// <exception cref="RomDefinitionException">it's there but isn't a number</exception>
    private static double? Limit(XElement element, string name, string file)
    {
        string? text = element.Attribute(name)?.Value;
        if (text is null)
        {
            return null;
        }
        if (TryReadNumber(text, out double value))
        {
            return value;
        }

        // Dropping a limit would let a value be set past it, so a limit that can't be read
        // is never passed over.
        throw ValueProblem(element, $"{name}=\"{text}\" isn't a number.", file);
    }

    /// <summary>
    /// The attribute as a number, or null if the element doesn't have it or it can't be read.
    /// </summary>
    /// <remarks>
    /// For a step the value moves by: one that can't be read is left to the usual step, as
    /// it can't put a value anywhere it shouldn't be.
    /// </remarks>
    private static double? NumberIfReadable(XElement element, string name)
    {
        string? text = element.Attribute(name)?.Value;
        if (text is not null && TryReadNumber(text, out double value))
        {
            return value;
        }
        return null;
    }

    private static bool TryReadNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static RomDefinitionException ValueProblem(XElement element, string problem, string file)
    {
        int line = element is IXmlLineInfo lineInfo ? lineInfo.LineNumber : 0;
        return new RomDefinitionException($"Couldn't read {Path.GetFileName(file)}, line {line}: {problem}");
    }

    private static List<T>? NullIfEmpty<T>(List<T> list) => list.Count > 0 ? list : null;

    private static bool AllBlank(List<string> texts)
    {
        foreach (string text in texts)
        {
            if (text.Length > 0)
            {
                return false;
            }
        }
        return true;
    }
}
