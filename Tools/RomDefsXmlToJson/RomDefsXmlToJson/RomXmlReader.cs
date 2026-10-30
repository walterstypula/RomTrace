using System.Xml;
using System.Xml.Linq;

namespace RomDefsXmlToJson;

/// <summary>
/// Reads a RomRaider ECU definition file into a <see cref="RomDefinition"/>.
/// </summary>
/// <remarks>
/// Every element and attribute the file has ends up in the result. If the file has one this
/// reader doesn't know about, it throws a <see cref="RomXmlException"/> rather than drop it.
/// XML comments are notes for people, so they're skipped.
/// </remarks>
public static class RomXmlReader
{
    public static RomDefinition Load(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Load(stream);
    }

    public static RomDefinition Load(Stream stream)
    {
        // Some definition files start with a DOCTYPE line, which the XML reader refuses unless told to ignore it.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using XmlReader reader = XmlReader.Create(stream, settings);
        XDocument document = XDocument.Load(reader, LoadOptions.SetLineInfo);

        var root = new ElementReader(document.Root!);
        List<Rom> roms;
        if (root.Name == "roms")
        {
            roms = root.Children("rom").Select(ReadRom).ToList();
            root.EnsureEverythingRead();
        }
        else if (root.Name == "rom")
        {
            // A few files have just the one ROM, without <roms> around it.
            roms = [ReadRom(root)];
        }
        else
        {
            throw RomXmlException.At(root.Element, "This isn't an ECU definition file. It should start with <roms> or <rom>.");
        }

        return new RomDefinition { Roms = roms };
    }

    private static Rom ReadRom(ElementReader rom)
    {
        var result = new Rom
        {
            Base = rom.Attribute("base"),
            RomId = ReadRomId(rom.OptionalChild("romid")),
            Notes = Notes(rom),
            Tables = rom.Children("table").Select(ReadTable).ToList(),
        };
        rom.EnsureEverythingRead();
        return result;
    }

    // Some files have notes written straight inside <rom>, between the tables, like "DONE" or
    // "// unchecked". They aren't comments, so they're kept, one string per bit of text.
    private static List<string>? Notes(ElementReader rom)
    {
        rom.Text(); // marks the text as read
        List<string> notes = rom.Element.Nodes()
            .OfType<XText>()
            .Select(text => text.Value.Trim())
            .Where(text => text.Length > 0)
            .ToList();
        return notes.Count > 0 ? notes : null;
    }

    private static RomId? ReadRomId(ElementReader? romId)
    {
        if (romId is null)
        {
            return null;
        }

        var result = new RomId
        {
            XmlId = ChildText(romId, "xmlid"),
            InternalIdAddress = ChildText(romId, "internalidaddress"),
            InternalIdString = ChildText(romId, "internalidstring"),
            EcuId = ChildText(romId, "ecuid"),
            Year = ChildText(romId, "year"),
            Market = ChildText(romId, "market"),
            Make = ChildText(romId, "make"),
            Model = ChildText(romId, "model"),
            SubModel = ChildText(romId, "submodel"),
            Transmission = ChildText(romId, "transmission"),
            MemModel = ChildText(romId, "memmodel"),
            FlashMethod = ChildText(romId, "flashmethod"),
            FileSize = ChildText(romId, "filesize"),
            ChecksumModule = ChildText(romId, "checksummodule"),
        };
        romId.EnsureEverythingRead();
        return result;
    }

    // The text of a child element like <xmlid>A2WC000E</xmlid>, or null if there isn't one.
    private static string? ChildText(ElementReader parent, string name)
    {
        ElementReader? child = parent.OptionalChild(name);
        if (child is null)
        {
            return null;
        }

        string text = child.Text();
        child.EnsureEverythingRead();
        return text;
    }

    private static Table ReadTable(ElementReader table)
    {
        var result = new Table
        {
            Type = table.Attribute("type"),
            Name = table.Attribute("name"),
            Category = table.Attribute("category"),
            StorageType = table.Attribute("storagetype"),
            Endian = table.Attribute("endian"),
            SizeX = table.IntAttribute("sizex"),
            SizeY = table.IntAttribute("sizey"),
            UserLevel = table.IntAttribute("userlevel"),
            LogParam = table.Attribute("logparam"),
            StorageAddress = table.Attribute("storageaddress"),
            BeforeRam = table.BoolAttribute("beforeram"),
            Elements = table.IntAttribute("elements"),
            Level = table.IntAttribute("level"),
            Address = table.Attribute("address"),
            Units = table.Attribute("units"),
            Scalings = NullIfEmpty(Scalings(table)),
            Description = ChildText(table, "description"),
            Tables = NullIfEmpty(table.Children("table").Select(ReadTable).ToList()),
            Data = NullIfEmpty(table.Children("data").Select(ReadData).ToList()),
            States = NullIfEmpty(table.Children("state").Select(ReadState).ToList()),
        };
        table.EnsureEverythingRead();
        return result;
    }

    private static List<Scaling> Scalings(ElementReader table)
    {
        // One file misspells a <scaling> as <scalin>. It's plainly a scaling, so it's read as one,
        // in its place among the others.
        var scalings = new List<Scaling>();
        List<ElementReader> elements = [.. table.Children("scaling"), .. table.Children("scalin")];
        foreach (ElementReader scaling in elements.OrderBy(LineNumber))
        {
            scalings.Add(ReadScaling(scaling));
        }
        return scalings;
    }

    private static int LineNumber(ElementReader element) =>
        element.Element is IXmlLineInfo lineInfo ? lineInfo.LineNumber : 0;

    private static Scaling ReadScaling(ElementReader scaling)
    {
        var result = new Scaling
        {
            Name = scaling.Attribute("name"),
            Units = scaling.Attribute("units"),
            Expression = scaling.Attribute("expression"),
            ToByte = scaling.Attribute("to_byte"),
            Format = scaling.Attribute("format"),
            FineIncrement = scaling.DecimalAttribute("fineincrement"),
            CoarseIncrement = scaling.DecimalAttribute("coarseincrement"),
        };
        scaling.EnsureEverythingRead();
        return result;
    }

    private static string ReadData(ElementReader data)
    {
        string text = data.Text();
        data.EnsureEverythingRead();
        return text;
    }

    private static State ReadState(ElementReader state)
    {
        var result = new State
        {
            Name = state.Attribute("name"),
            Data = state.Attribute("data"),
        };
        state.EnsureEverythingRead();
        return result;
    }

    private static List<T>? NullIfEmpty<T>(List<T> list) => list.Count > 0 ? list : null;
}
