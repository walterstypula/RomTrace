using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using RomTrace.RomEditor;

namespace RomTrace.Definitions.EcuFlash;

/// <summary>
/// Turns the elements of an EcuFlash definition file into the records the editor uses.
/// </summary>
/// <remarks>
/// A table names its scaling, and the scaling says how the numbers are stored and shown.
/// A base gives each table in full, without an address. A ROM gives the table's address, and
/// its axes' as child tables named "X" and "Y", or by the names the base gives them:
/// <code>
/// &lt;table name="Made Grid" address="100"&gt; &lt;table name="X" address="80"/&gt; &lt;table name="Y" address="90"/&gt; &lt;/table&gt;
/// </code>
/// Text is kept exactly as written, so table names keep their spaces. Anything left out of
/// the XML is left null, never empty, so a ROM's table takes what it doesn't give from its
/// base's table of the same name.
///
/// Something in a table that can't be read or shown doesn't stop the ROM opening: it's kept as
/// the table's (or axis's) Problem, and that table is left out with the reason.
/// </remarks>
internal static class EcuFlashElements
{
    // Attributes that change how a table's cells are laid out against its axes, which the
    // editor can't show. A table with any of them, set to anything but "false", is left out
    // rather than shown against the wrong axes.
    private static readonly string[] LayoutAttributes = ["swapxy", "flipx", "flipy"];

    // Attributes that, on a table or axis, would change which bytes are read or how. The
    // editor takes these from the scaling and the axes only, so a table with any of them is
    // left out rather than read from the wrong bytes.
    private static readonly string[] UnreadAttributes = ["storagetype", "endian", "sizex", "sizey", "offset", "ramoffset"];

    /// <summary>
    /// One &lt;rom&gt;, with its tables.
    /// </summary>
    /// <param name="file">the file it's in, for a message about a value that can't be read</param>
    /// <param name="scalings">the scalings of the ROM and the files it includes, that the tables name</param>
    /// <param name="bases">the bases the ROM builds on, already read, the nearest first</param>
    /// <exception cref="RomDefinitionException">it includes more than one file</exception>
    public static DefinitionRom ReadRom(XElement rom, string file, NamedScalings scalings, IReadOnlyList<DefinitionRom> bases)
    {
        var tables = new List<DefinitionTable>();

        // Each table name met so far, with its element and where its table is in the list, to
        // find a table given twice. Names are matched ignoring capitals, as tables are looked up.
        var firstWithName = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        var indexOfName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (XElement table in rom.Elements("table"))
        {
            // These files say which code fixes the checksums, not where the checksum table is
            // or how big it is. A table of unknown size must never be rewritten, so it isn't read.
            string? name = table.Attribute("name")?.Value;
            if (name is not null && TableDefinition.IsChecksumName(name))
            {
                continue;
            }

            if (name is null)
            {
                tables.Add(ReadTable(table, file, scalings, bases));
                continue;
            }

            if (!firstWithName.TryGetValue(name, out XElement? first))
            {
                firstWithName[name] = table;
                indexOfName[name] = tables.Count;
                tables.Add(ReadTable(table, file, scalings, bases));
            }
            else if (!SameElements.HaveSameContents(first, table))
            {
                // Which of the two is meant can't be told, and guessing could put the table over
                // the wrong bytes, so it's left out. A second copy that says the same is skipped.
                int index = indexOfName[name];
                tables[index] = tables[index] with
                {
                    Problem = $"lines {LineOf(first)} and {LineOf(table)} of {Path.GetFileName(file)}: "
                        + "it's defined twice in this file, saying different things, so which is meant can't be told.",
                };
            }
        }

        return ReadRomHeader(rom, file) with { Tables = tables };
    }

    /// <summary>
    /// One &lt;rom&gt;'s ID and the base it includes, without its tables.
    /// </summary>
    /// <exception cref="RomDefinitionException">it includes more than one file</exception>
    public static DefinitionRom ReadRomHeader(XElement rom, string file)
    {
        // These files have no element that moves every address in the ROM by an offset, so
        // there's nothing here to refuse for that. An offset on one table is refused with it.
        XElement? romId = rom.Element("romid");
        return new DefinitionRom
        {
            Base = IncludedId(rom, file),
            RomId = romId is null ? null : ReadRomId(romId),
        };
    }

    /// <summary>
    /// &lt;romid&gt;: which ROM this is, and how to recognise it.
    /// </summary>
    /// <remarks>
    /// The ROM is recognised by the text at an address (internalidaddress and
    /// internalidstring), which is how Subaru definitions say it. The ID given as hex bytes
    /// (internalidhex) isn't read, so a file that has only that is taken as a base, which no
    /// ROM is matched to directly.
    /// </remarks>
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
    /// The ID of the base file the ROM includes, or null if it includes none.
    /// </summary>
    /// <exception cref="RomDefinitionException">it includes more than one file</exception>
    private static string? IncludedId(XElement rom, string file)
    {
        List<XElement> includes = rom.Elements("include").ToList();
        if (includes.Count > 1)
        {
            // Which one's tables win isn't clear, so the ROM isn't guessed at.
            string xmlId = rom.Element("romid")?.Element("xmlid")?.Value.Trim() ?? "(no ID)";
            throw new RomDefinitionException(
                $"ROM {MessageText.Shorten(xmlId)} in {Path.GetFileName(file)} includes more than one file, which RomTrace can't read yet.");
        }
        if (includes.Count == 0)
        {
            return null;
        }

        string included = includes[0].Value.Trim();
        return included.Length > 0 ? included : null;
    }

    /// <summary>
    /// A table, with its axes.
    /// </summary>
    private static DefinitionTable ReadTable(XElement table, string file, NamedScalings scalings, IReadOnlyList<DefinitionRom> bases)
    {
        // If there's more than one problem, the one kept is the first one found: the table's
        // own attributes, then its scaling.
        var problem = new FirstProblem();
        CheckLayout(table, problem);
        CheckUnreadAttributes(table, problem);
        string? address = Address(table, file, problem);
        TableScaling? scaling = StatedScaling(table, file, scalings, problem);

        // The table's size comes from its axes: how many values each has.
        var axes = new List<DefinitionTable>();
        int? sizeX = null;
        int? sizeY = null;
        foreach (XElement axisElement in table.Elements("table"))
        {
            DefinitionTable axis = ReadAxis(axisElement, table.Attribute("name")?.Value, file, scalings, bases);
            axes.Add(axis);
            if (IsAxisOfDirection(axis.Type, "X"))
            {
                sizeX ??= axis.Elements;
            }
            else if (IsAxisOfDirection(axis.Type, "Y"))
            {
                sizeY ??= axis.Elements;
            }
        }

        return new DefinitionTable
        {
            Type = TableType(table, scaling, problem),
            Name = table.Attribute("name")?.Value,
            Category = table.Attribute("category")?.Value,
            StorageType = scaling?.StorageType,
            Endian = scaling?.Endian,
            SizeX = sizeX,
            SizeY = sizeY,
            StorageAddress = address,
            Scalings = scaling?.Scaling is null ? null : [scaling.Scaling],
            Description = ChildText(table, "description"),
            Tables = axes.Count > 0 ? axes : null,
            States = scaling?.States,
            Problem = problem.Text,
        };
    }

    /// <summary>
    /// The table's type, as the editor names them.
    /// </summary>
    /// <remarks>
    /// A "1D" table is one value: a "2D" table of one, or a "Switch" when its scaling is a list
    /// of states. A list of states on a bigger table isn't something the editor can show.
    /// </remarks>
    private static string? TableType(XElement table, TableScaling? scaling, FirstProblem problem)
    {
        string? type = table.Attribute("type")?.Value;
        bool isStates = scaling?.States is not null;
        if (type is not null && string.Equals(type.Trim(), "1D", StringComparison.OrdinalIgnoreCase))
        {
            return isStates ? "Switch" : "2D";
        }
        if (type is not null && isStates)
        {
            problem.Note($"it's a {MessageText.Shorten(type)} table whose scaling is a list of states, which RomTrace can't show.");
        }
        return type;
    }

    /// <summary>
    /// One of a table's axes. A child table named "X" or "Y" with no type is a ROM giving
    /// where its base's axis is: it gets the axis's type and no name, so the base's name stays.
    /// With any other name and no type, it's the base's axis of that name.
    /// </summary>
    private static DefinitionTable ReadAxis(
        XElement axis, string? tableName, string file, NamedScalings scalings, IReadOnlyList<DefinitionRom> bases)
    {
        var problem = new FirstProblem();
        string? name = axis.Attribute("name")?.Value;
        string? type = axis.Attribute("type")?.Value;
        if (type is null && (name == "X" || name == "Y"))
        {
            type = name + " Axis";
            name = null;
        }
        else if (type is null)
        {
            type = BaseAxisType(tableName, name, bases);
            if (type is null && axis.Attribute("elements") is not null)
            {
                // Passed over, the size it gives would be lost, and the table's cells could be
                // read from the wrong bytes. With no size, only the axis itself is missing.
                problem.Note(AtLine(axis, file, "it has no type, and which of its base's axes it is can't be told."));
            }
        }

        CheckLayout(axis, problem);
        CheckUnreadAttributes(axis, problem);
        string? address = Address(axis, file, problem);
        int? elements = WholeNumber(axis, "elements", file, problem);
        TableScaling? scaling = StatedScaling(axis, file, scalings, problem);
        if (scaling?.States is not null)
        {
            problem.Note("its scaling is a list of states, which an axis can't be.");
        }

        var labels = new List<string>();
        foreach (XElement label in axis.Elements("data"))
        {
            labels.Add(label.Value.Trim());
        }

        return new DefinitionTable
        {
            Type = type,
            Name = name,
            StorageType = scaling?.StorageType,
            Endian = scaling?.Endian,
            Elements = elements,
            StorageAddress = address,
            Scalings = scaling?.Scaling is null ? null : [scaling.Scaling],
            Data = AllBlank(labels) ? null : labels,
            Problem = problem.Text,
        };
    }

    /// <summary>
    /// The type of the axis with this name in the bases' table of this name, like "X Axis".
    /// Null if there isn't one, or if both an X and a Y axis have the name.
    /// </summary>
    private static string? BaseAxisType(string? tableName, string? axisName, IReadOnlyList<DefinitionRom> bases)
    {
        if (tableName is null || axisName is null)
        {
            return null;
        }

        string? xType = null;
        string? yType = null;
        foreach (DefinitionRom rom in bases)
        {
            foreach (DefinitionTable table in rom.Tables)
            {
                if (!string.Equals(table.Name, tableName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                foreach (DefinitionTable axis in table.Tables ?? [])
                {
                    if (!string.Equals(axis.Name, axisName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (IsAxisOfDirection(axis.Type, "X"))
                    {
                        xType ??= axis.Type;
                    }
                    else if (IsAxisOfDirection(axis.Type, "Y"))
                    {
                        yType ??= axis.Type;
                    }
                }
            }
        }

        if (xType is not null && yType is not null)
        {
            return null;
        }
        return xType ?? yType;
    }

    // True for "X Axis" and "Static X Axis" when direction is "X", and the same for "Y".
    private static bool IsAxisOfDirection(string? type, string direction) =>
        type is not null && type.Contains(direction + " Axis", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Where the table is. Files write it as address or as storageaddress. If both are given
    /// and differ, which is meant can't be told, so a problem is noted.
    /// </summary>
    private static string? Address(XElement table, string file, FirstProblem problem)
    {
        string? address = table.Attribute("address")?.Value;
        string? storageAddress = table.Attribute("storageaddress")?.Value;
        if (address is not null && storageAddress is not null
            && !string.Equals(address.Trim(), storageAddress.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            problem.Note(AtLine(table, file,
                $"address=\"{MessageText.Shorten(address)}\" and storageaddress=\"{MessageText.Shorten(storageAddress)}\" differ."));
        }
        return address ?? storageAddress;
    }

    /// <summary>
    /// The scaling a table or axis names, if it may name one here; null if it doesn't.
    /// </summary>
    /// <remarks>
    /// An element with a type gives the table in full, so it must name a scaling: that's the
    /// only place that says how its numbers are stored. A static axis is the exception, as its
    /// values are written in the file, not read from the ROM. An element with no type is a ROM
    /// saying where its base's table is. It keeps the base's scaling, so naming another one
    /// would change how the base's table is read, which isn't followed yet.
    /// </remarks>
    private static TableScaling? StatedScaling(XElement table, string file, NamedScalings scalings, FirstProblem problem)
    {
        string? type = table.Attribute("type")?.Value;
        bool namesScaling = !string.IsNullOrWhiteSpace(table.Attribute("scaling")?.Value);
        if (type is null)
        {
            if (namesScaling)
            {
                problem.Note("it changes its base table's scaling, which RomTrace can't follow yet.");
            }
            return null;
        }

        if (!namesScaling)
        {
            if (!type.Contains("Static", StringComparison.OrdinalIgnoreCase))
            {
                problem.Note(AtLine(table, file, "it names no scaling, so how its numbers are stored isn't known."));
            }
            return null;
        }
        return ScalingOf(table, file, scalings, problem);
    }

    /// <summary>
    /// The scaling the table names, read for the table: how its numbers are shown, or its list
    /// of states, and how they're stored. Null if it names none. If the scaling can't be used,
    /// a problem is noted.
    /// </summary>
    private static TableScaling? ScalingOf(XElement table, string file, NamedScalings scalings, FirstProblem problem)
    {
        string? name = table.Attribute("scaling")?.Value;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        string shownName = MessageText.Shorten(name);
        NamedScaling? found = scalings.Find(name);
        if (found is null)
        {
            // Without it, how the numbers are stored isn't known.
            problem.Note(AtLine(table, file, $"its scaling \"{shownName}\" isn't in this file or the ones it includes."));
            return null;
        }
        if (found.DefinedTwice)
        {
            problem.Note($"its scaling \"{shownName}\" is in {Path.GetFileName(found.File)} twice, saying different things, so which is meant can't be told.");
            return null;
        }

        XElement scaling = found.Element;
        string? storageType = scaling.Attribute("storagetype")?.Value;
        if (storageType is not null && string.Equals(storageType.Trim(), "bloblist", StringComparison.OrdinalIgnoreCase))
        {
            return new TableScaling(null, null, null, States(scaling, found.File, problem));
        }

        // Read with a type it doesn't state, every number would be read from the wrong bytes,
        // so neither the type nor, for a number of more than one byte, the byte order is
        // guessed.
        string? endian = scaling.Attribute("endian")?.Value;
        if (string.IsNullOrWhiteSpace(storageType))
        {
            problem.Note(AtLine(scaling, found.File, $"its scaling \"{shownName}\" doesn't say how its numbers are stored."));
        }
        else if (IsWholeNumberOfManyBytes(storageType) && string.IsNullOrWhiteSpace(endian))
        {
            problem.Note(AtLine(scaling, found.File,
                $"its scaling \"{shownName}\" is {MessageText.Shorten(storageType)} but doesn't say which byte comes first (endian)."));
        }

        // These files give one step. The big step is ten of them.
        double? increment = Step(scaling, "inc", found.File, problem);
        var definitionScaling = new DefinitionScaling
        {
            Units = scaling.Attribute("units")?.Value,
            Expression = scaling.Attribute("toexpr")?.Value,
            ToByte = scaling.Attribute("frexpr")?.Value,
            Format = NetFormat(scaling.Attribute("format")?.Value),
            FineIncrement = increment,
            CoarseIncrement = increment * 10,
            Min = Limit(scaling, "min", found.File, problem),
            Max = Limit(scaling, "max", found.File, problem),
        };
        return new TableScaling(definitionScaling, storageType, endian, null);
    }

    /// <summary>
    /// True for a whole number stored in more than one byte, like "uint16", whose bytes can be
    /// in either order.
    /// </summary>
    /// <remarks>
    /// A float isn't one of them: floats are always read big endian, whatever a file says.
    /// </remarks>
    private static bool IsWholeNumberOfManyBytes(string storageType)
    {
        string name = storageType.Trim().ToLowerInvariant();
        return name is "uint16" or "int16" or "uint32" or "int32";
    }

    /// <summary>
    /// A list scaling's states: &lt;data name="on" value="41F00000"/&gt;, each value a run of
    /// hex bytes, written for the editor as "41 F0 00 00".
    /// </summary>
    /// <remarks>
    /// The bytes are kept in the order the file gives them, which is the order they're in in
    /// the ROM: they aren't a number, so there's no byte order to turn around.
    /// </remarks>
    private static List<DefinitionState> States(XElement scaling, string file, FirstProblem problem)
    {
        var states = new List<DefinitionState>();
        foreach (XElement state in scaling.Elements("data"))
        {
            string value = state.Attribute("value")?.Value ?? "";
            string? bytes = SpacedHexBytes(value);
            if (bytes is null)
            {
                // A state's bytes read wrongly would be written into the ROM, so they're never
                // guessed at: the table is left out.
                problem.Note(AtLine(state, file, $"value=\"{MessageText.Shorten(value)}\" isn't a run of hex bytes."));
            }
            states.Add(new DefinitionState
            {
                Name = state.Attribute("name")?.Value,
                Data = bytes,
            });
        }
        return states;
    }

    /// <summary>
    /// "41F00000" as "41 F0 00 00", or null if it isn't whole bytes of hex. Spaces in it are
    /// skipped.
    /// </summary>
    internal static string? SpacedHexBytes(string value)
    {
        string hex = value.Replace(" ", "", StringComparison.Ordinal).Trim();
        if (hex.Length == 0 || hex.Length % 2 != 0)
        {
            return null;
        }

        var spaced = new StringBuilder();
        for (int i = 0; i < hex.Length; i += 2)
        {
            if (!Uri.IsHexDigit(hex[i]) || !Uri.IsHexDigit(hex[i + 1]))
            {
                return null;
            }
            if (spaced.Length > 0)
            {
                spaced.Append(' ');
            }
            spaced.Append(hex, i, 2);
        }
        return spaced.ToString().ToUpperInvariant();
    }

    /// <summary>
    /// A printf format, like "%.2f", as .NET writes the same, like "0.00". Null for one that
    /// isn't a plain number format, so the usual format is used.
    /// </summary>
    internal static string? NetFormat(string? printfFormat)
    {
        if (printfFormat is null)
        {
            return null;
        }

        string text = printfFormat.Trim();
        if (text is "%d" or "%i" or "%u")
        {
            return "0";
        }
        if (text.Length < 2 || text[0] != '%' || text[^1] != 'f')
        {
            return null;
        }

        // What's between: a width, which doesn't matter here, then perhaps a dot and the
        // number of decimals, like "5.2" or ".2". With no dot, printf shows six.
        string between = text[1..^1];
        int dot = between.IndexOf('.');
        string width = dot < 0 ? between : between[..dot];
        string decimalsText = dot < 0 ? "6" : between[(dot + 1)..];
        if (!AllDigits(width) || decimalsText.Length == 0 || !AllDigits(decimalsText))
        {
            return null;
        }

        // TryParse, as a number of decimals too big for an int must give null, not throw.
        if (!int.TryParse(decimalsText, NumberStyles.None, CultureInfo.InvariantCulture, out int decimals) || decimals > 10)
        {
            return null;
        }
        return decimals == 0 ? "0" : "0." + new string('0', decimals);
    }

    private static bool AllDigits(string text)
    {
        foreach (char c in text)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
        }
        return true;
    }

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
            problem.Note($"it has {name}=\"{MessageText.Shorten(text)}\", which RomTrace can't show yet.");
        }
    }

    /// <summary>
    /// Notes a problem if the table has an attribute that would change how its bytes are read,
    /// but which isn't read on a table.
    /// </summary>
    /// <remarks>
    /// Only these are refused. Real files carry other attributes on tables that change nothing
    /// about the bytes (like the user level a table is shown at), and those are skipped.
    /// </remarks>
    private static void CheckUnreadAttributes(XElement table, FirstProblem problem)
    {
        foreach (string name in UnreadAttributes)
        {
            if (table.Attribute(name) is not null)
            {
                problem.Note($"it has {name}, which RomTrace doesn't read on a table yet.");
            }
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
        problem.Note(AtLine(element, file, $"{name}=\"{MessageText.Shorten(text)}\" isn't a whole number."));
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
            problem.Note(AtLine(element, file, $"{name}=\"{MessageText.Shorten(text)}\" isn't a number."));
            return null;
        }
        if (!double.IsFinite(value))
        {
            // "1e999" reads as infinity. A limit of infinity, or NaN, isn't a limit, and the
            // table couldn't be saved again, so it's left out too.
            problem.Note(AtLine(element, file, $"{name}=\"{MessageText.Shorten(text)}\" isn't a number RomTrace can use."));
            return null;
        }
        return value;
    }

    /// <summary>
    /// A scaling's step: the attribute as a number, or null if the element doesn't have it or
    /// it can't be read. A step of infinity or NaN, or one so big that ten of them would be,
    /// notes a problem.
    /// </summary>
    /// <remarks>
    /// A step that can't be read is left to the usual step, as it can't put a value anywhere
    /// it shouldn't be. But one that reads as infinity or NaN would turn any value it's added
    /// to into infinity or NaN, so the table is left out. Ten steps make the big step, so
    /// those must be a number too.
    /// </remarks>
    private static double? Step(XElement element, string name, string file, FirstProblem problem)
    {
        string? text = element.Attribute(name)?.Value;
        if (text is null || !TryReadNumber(text, out double value))
        {
            return null;
        }
        // Ten steps make the big step, so ten of these must be a number too. This also
        // catches infinity and NaN themselves.
        if (!double.IsFinite(value * 10))
        {
            problem.Note(AtLine(element, file, $"{name}=\"{MessageText.Shorten(text)}\" isn't a number RomTrace can use."));
            return null;
        }
        return value;
    }

    private static bool TryReadNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    // A problem with where it is, like "line 12 of base.xml: ...". Only the file's name is
    // given, not its folder.
    private static string AtLine(XElement element, string file, string problem)
    {
        return $"line {LineOf(element)} of {Path.GetFileName(file)}: {problem}";
    }

    // The line the element starts on, or 0 if the file was read without line numbers.
    private static int LineOf(XElement element) => element is IXmlLineInfo lineInfo ? lineInfo.LineNumber : 0;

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
    /// A table's scaling, as read for it.
    /// </summary>
    /// <param name="Scaling">how the numbers are shown, or null for a list of states</param>
    /// <param name="StorageType">how each number is stored, like "uint16"</param>
    /// <param name="Endian">"big" or "little"</param>
    /// <param name="States">the states, for a scaling that's a list of them; otherwise null</param>
    private sealed record TableScaling(DefinitionScaling? Scaling, string? StorageType, string? Endian, List<DefinitionState>? States);

    /// <summary>
    /// The first reason found that a table or axis can't be used. Later ones are dropped, as
    /// one reason is enough to leave it out.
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
