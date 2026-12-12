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
///
/// Something in a table that can't be read or shown doesn't stop the ROM opening: it's kept as
/// the table's (or axis's) Problem, and that table is left out with the reason.
/// </remarks>
internal static class RomRaiderElements
{
    // Attributes that change how a table's cells are laid out against its axes, which the
    // editor can't show. A table with any of them, set to anything but "false", is left out
    // rather than shown against the wrong axes.
    private static readonly string[] LayoutAttributes = ["swapxy", "flipx", "flipy", "inverted"];

    /// <summary>
    /// One &lt;rom&gt;, with its tables.
    /// </summary>
    /// <param name="file">the file it's in, for a message about a value that can't be read</param>
    /// <exception cref="RomDefinitionException">the ROM moves every table's address, which the editor can't do</exception>
    public static DefinitionRom ReadRom(XElement rom, string file)
    {
        XElement? romId = rom.Element("romid");
        if (romId is not null)
        {
            RefuseShiftedAddresses(romId, file);
        }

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
    /// A &lt;ramoffset&gt; in &lt;romid&gt; moves the address of every table in the ROM. The
    /// editor reads each table at the address written, so with any offset but zero every
    /// table would be read from, and saved to, the wrong bytes. The whole ROM is refused
    /// instead, as no table of it can be trusted.
    /// </summary>
    /// <exception cref="RomDefinitionException">it gives an offset that isn't zero, or one that can't be read</exception>
    private static void RefuseShiftedAddresses(XElement romId, string file)
    {
        // Matched ignoring capitals, so a file writing it differently is still refused.
        foreach (XElement child in romId.Elements())
        {
            if (!string.Equals(child.Name.LocalName, "ramoffset", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string text = child.Value.Trim();
            if (IsHexZero(text))
            {
                continue;
            }

            string xmlId = ChildText(romId, "xmlid") ?? "(no ID)";
            throw new RomDefinitionException(
                $"ROM {xmlId} in {Path.GetFileName(file)} gives ramoffset \"{text}\", which moves the address of " +
                "every table. RomTrace can't read a ROM like that yet, so it isn't opened.");
        }
    }

    // True for a hex zero as definitions write it: "0", "00" or "0x0".
    private static bool IsHexZero(string text)
    {
        string hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        return long.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long value)
            && value == 0;
    }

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

        // If there's more than one problem, the one kept is the first one found: the table's
        // own attributes, then its scalings.
        var problem = new FirstProblem();
        CheckLayout(table, problem);
        int? sizeX = WholeNumber(table, "sizex", file, problem);
        int? sizeY = WholeNumber(table, "sizey", file, problem);
        int? elements = WholeNumber(table, "elements", file, problem);
        List<DefinitionScaling> scalings = Scalings(table, file, problem);

        return new DefinitionTable
        {
            Type = table.Attribute("type")?.Value,
            Name = table.Attribute("name")?.Value,
            Category = table.Attribute("category")?.Value,
            StorageType = table.Attribute("storagetype")?.Value,
            Endian = table.Attribute("endian")?.Value,
            SizeX = sizeX,
            SizeY = sizeY,
            Elements = elements,
            LogParam = table.Attribute("logparam")?.Value,
            StorageAddress = table.Attribute("storageaddress")?.Value,
            Scalings = NullIfEmpty(scalings),
            Description = ChildText(table, "description"),
            Tables = NullIfEmpty(axes),
            Data = NullIfEmpty(data),
            States = NullIfEmpty(states),
            Problem = problem.Text,
        };
    }

    /// <summary>
    /// The table's &lt;scaling&gt;s, in file order. Usually there's one.
    /// </summary>
    /// <param name="problem">where a number that can't be read is noted, for the table the scalings are on</param>
    private static List<DefinitionScaling> Scalings(XElement table, string file, FirstProblem problem)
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
                scalings.Add(ReadScaling(child, file, problem));
            }
        }
        return scalings;
    }

    private static DefinitionScaling ReadScaling(XElement scaling, string file, FirstProblem problem) => new()
    {
        Units = scaling.Attribute("units")?.Value,
        Expression = scaling.Attribute("expression")?.Value,
        ToByte = scaling.Attribute("to_byte")?.Value,
        Format = scaling.Attribute("format")?.Value,
        FineIncrement = Step(scaling, "fineincrement", file, problem),
        CoarseIncrement = Step(scaling, "coarseincrement", file, problem),
        Min = Limit(scaling, "min", file, problem),
        Max = Limit(scaling, "max", file, problem),
    };

    /// <summary>
    /// Notes a problem if the table has a layout attribute the editor can't show.
    /// </summary>
    /// <remarks>
    /// Only "false" (any capitals, spaces at the ends ignored) is taken as off. Anything else,
    /// like "1" or "yes", might mean on, so it's never taken as false.
    /// </remarks>
    private static void CheckLayout(XElement table, FirstProblem problem)
    {
        foreach (string name in LayoutAttributes)
        {
            string? text = table.Attribute(name)?.Value;
            if (text is null)
            {
                continue;
            }
            if (string.Equals(text.Trim(), "false", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            problem.Note($"it has {name}=\"{text}\", which RomTrace can't show yet.");
        }
    }

    // The trimmed text of the first child element with this name, like <xmlid>MADE0001</xmlid>,
    // or null if there isn't one.
    private static string? ChildText(XElement parent, string name) => parent.Element(name)?.Value.Trim();

    /// <summary>
    /// The attribute as a whole number, or null if the element doesn't have it, or if it's
    /// there but isn't a whole number. Then a problem is noted.
    /// </summary>
    private static int? WholeNumber(XElement element, string name, string file, FirstProblem problem)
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
        // guessed at or passed over: the table is left out.
        problem.Note(AtLine(element, file, $"{name}=\"{text}\" isn't a whole number."));
        return null;
    }

    /// <summary>
    /// A scaling's min or max: the attribute as a number, like "0.5" or ".5", or null if the
    /// element doesn't have it, or if it's there but isn't a number, or is infinity or NaN.
    /// Then a problem is noted.
    /// </summary>
    private static double? Limit(XElement element, string name, string file, FirstProblem problem)
    {
        string? text = element.Attribute(name)?.Value;
        if (text is null)
        {
            return null;
        }
        if (!TryReadNumber(text, out double value))
        {
            // Dropping a limit would let a value be set past it, so a limit that can't be read
            // is never passed over: the table is left out.
            problem.Note(AtLine(element, file, $"{name}=\"{text}\" isn't a number."));
            return null;
        }
        if (!double.IsFinite(value))
        {
            // "1e999" reads as infinity. A limit of infinity, or NaN, isn't a limit, and the
            // table couldn't be saved again, so it's left out too.
            problem.Note(AtLine(element, file, $"{name}=\"{text}\" isn't a number RomTrace can use."));
            return null;
        }
        return value;
    }

    /// <summary>
    /// A scaling's step: the attribute as a number, or null if the element doesn't have it or
    /// it can't be read. A step of infinity or NaN notes a problem.
    /// </summary>
    /// <remarks>
    /// A step that can't be read is left to the usual step, as it can't put a value anywhere
    /// it shouldn't be. But one that reads as infinity or NaN would turn any value it's added
    /// to into infinity or NaN, so the table is left out.
    /// </remarks>
    private static double? Step(XElement element, string name, string file, FirstProblem problem)
    {
        string? text = element.Attribute(name)?.Value;
        if (text is null || !TryReadNumber(text, out double value))
        {
            return null;
        }
        if (!double.IsFinite(value))
        {
            problem.Note(AtLine(element, file, $"{name}=\"{text}\" isn't a number RomTrace can use."));
            return null;
        }
        return value;
    }

    private static bool TryReadNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    // A problem with where it is, like "line 12 of defs.xml: ...". Only the file's name is
    // given, not its folder.
    private static string AtLine(XElement element, string file, string problem)
    {
        int line = element is IXmlLineInfo lineInfo ? lineInfo.LineNumber : 0;
        return $"line {line} of {Path.GetFileName(file)}: {problem}";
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

    /// <summary>
    /// The first reason found that a table or axis can't be used: the table's own attributes,
    /// then its scalings. Later ones are dropped, as one reason is enough to leave it out.
    /// </summary>
    private sealed class FirstProblem
    {
        public string? Text { get; private set; }

        public void Note(string problem)
        {
            Text ??= problem;
        }
    }
}
