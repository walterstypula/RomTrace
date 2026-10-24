using System.Xml;
using System.Xml.Linq;

namespace LoggerXmlToJson;

/// <summary>
/// Reads a RomRaider logger.xml (logger definition file) into a <see cref="LoggerDefinition"/>.
/// </summary>
/// <remarks>
/// Every element and attribute the file has ends up in the result. If the file has one this
/// reader doesn't know about, it throws a <see cref="LoggerXmlException"/> rather than drop it.
/// XML comments are the exception: they're notes for people, so they're skipped, except the one
/// above &lt;logger&gt;, which is kept because older files put their version number there.
/// </remarks>
public static class LoggerXmlReader
{
    public static LoggerDefinition Load(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Load(stream);
    }

    public static LoggerDefinition Load(Stream stream)
    {
        // logger.xml starts with a DOCTYPE line, which the XML reader refuses unless told to ignore it.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using XmlReader reader = XmlReader.Create(stream, settings);
        XDocument document = XDocument.Load(reader, LoadOptions.SetLineInfo);

        XElement root = document.Root!;
        if (root.Name != "logger")
        {
            throw LoggerXmlException.At(root, "This isn't a logger definition file. It should start with <logger>.");
        }

        return ReadLogger(new ElementReader(root), HeaderComment(document));
    }

    // The comment(s) between the DOCTYPE and <logger>, e.g.
    // "ROMRAIDER STANDARD UNITS LOGGER DEFINITION FILE (VERSION 0.3.5b) 10-02-09".
    // Split into lines so a long one (newer files have a page of disclaimers) is readable in the JSON.
    private static List<string>? HeaderComment(XDocument document)
    {
        List<string> lines = document.Nodes()
            .TakeWhile(node => node is not XElement)
            .OfType<XComment>()
            .SelectMany(comment => comment.Value.Trim().Split('\n'))
            .Select(line => line.TrimEnd())
            .ToList();
        return lines.Count > 0 ? lines : null;
    }

    private static LoggerDefinition ReadLogger(ElementReader logger, List<string>? comment)
    {
        var result = new LoggerDefinition
        {
            Version = logger.Attribute("version"),
            Comment = comment,
            Protocols = logger.OptionalChild("protocols")?.Children("protocol").Select(ReadProtocol).ToList() ?? [],
        };
        logger.EnsureEverythingRead();
        return result;
    }

    private static Protocol ReadProtocol(ElementReader protocol)
    {
        // <parameters> has an attribute of its own, which goes on the protocol in the JSON.
        ElementReader? parameters = protocol.OptionalChild("parameters");
        string? parametersMode = parameters?.Attribute("mode");

        var result = new Protocol
        {
            Id = protocol.RequiredAttribute("id"),
            Baud = protocol.IntAttribute("baud"),
            DataBits = protocol.IntAttribute("databits"),
            StopBits = protocol.IntAttribute("stopbits"),
            Parity = protocol.IntAttribute("parity"),
            ConnectTimeout = protocol.IntAttribute("connect_timeout"),
            SendTimeout = protocol.IntAttribute("send_timeout"),
            P1Max = protocol.IntAttribute("p1_max"),
            P3Min = protocol.IntAttribute("p3_min"),
            P4Min = protocol.IntAttribute("p4_min"),
            Transports = ReadList(protocol, "transports", "transport", ReadTransport),
            ParametersMode = parametersMode,
            Parameters = ReadItems(parameters, "parameter", ReadParameter),
            Switches = ReadList(protocol, "switches", "switch", ReadSwitch),
            DtCodes = ReadList(protocol, "dtcodes", "dtcode", ReadDtCode),
            EcuParams = ReadList(protocol, "ecuparams", "ecuparam", ReadEcuParam),
            Dyno = ReadList(protocol, "dyno", "car", ReadCar),
        };
        protocol.EnsureEverythingRead();
        return result;
    }

    private static Transport ReadTransport(ElementReader transport)
    {
        var result = new Transport
        {
            Id = transport.RequiredAttribute("id"),
            Name = transport.Attribute("name"),
            Description = transport.Attribute("desc"),
            Modules = NullIfEmpty(transport.Children("module").Select(ReadModule).ToList()),
        };
        transport.EnsureEverythingRead();
        return result;
    }

    private static Module ReadModule(ElementReader module)
    {
        var result = new Module
        {
            Id = module.RequiredAttribute("id"),
            Address = module.Attribute("address"),
            Description = module.Attribute("desc"),
            Tester = module.Attribute("tester"),
            FastPoll = module.BoolAttribute("fastpoll"),
        };
        module.EnsureEverythingRead();
        return result;
    }

    private static Parameter ReadParameter(ElementReader parameter)
    {
        AddressList addresses = ReadAddresses(parameter);
        var result = new Parameter
        {
            Id = parameter.RequiredAttribute("id"),
            Name = parameter.Attribute("name"),
            Description = parameter.Attribute("desc"),
            EcuByteIndex = parameter.IntAttribute("ecubyteindex"),
            EcuBit = parameter.IntAttribute("ecubit"),
            Target = parameter.IntAttribute("target"),
            Group = parameter.Attribute("group"),
            Subgroup = parameter.Attribute("subgroup"),
            GroupSize = parameter.IntAttribute("groupsize"),
            Addresses = addresses.Values,
            Length = addresses.Length,
            Bit = addresses.Bit,
            Depends = ReadList(parameter, "depends", "ref", ReadRef),
            Conversions = ReadList(parameter, "conversions", "conversion", ReadConversion),
        };
        parameter.EnsureEverythingRead();
        return result;
    }

    private static Ref ReadRef(ElementReader reference)
    {
        var result = new Ref
        {
            Parameter = reference.Attribute("parameter"),
            EcuParam = reference.Attribute("ecuparam"),
        };
        reference.EnsureEverythingRead();
        return result;
    }

    private static Conversion ReadConversion(ElementReader conversion)
    {
        var result = new Conversion
        {
            Units = conversion.Attribute("units"),
            Expression = conversion.Attribute("expr"),
            Format = conversion.Attribute("format"),
            StorageType = conversion.Attribute("storagetype"),
            Endian = conversion.Attribute("endian"),
            GaugeMin = conversion.DecimalAttribute("gauge_min"),
            GaugeMax = conversion.DecimalAttribute("gauge_max"),
            GaugeStep = conversion.DecimalAttribute("gauge_step"),
            Replacements = NullIfEmpty(conversion.Children("replace").Select(ReadReplacement).ToList()),
        };
        conversion.EnsureEverythingRead();
        return result;
    }

    private static Replacement ReadReplacement(ElementReader replace)
    {
        var result = new Replacement
        {
            Value = replace.Attribute("value"),
            With = replace.Attribute("with"),
        };
        replace.EnsureEverythingRead();
        return result;
    }

    private static Switch ReadSwitch(ElementReader @switch)
    {
        var result = new Switch
        {
            Id = @switch.RequiredAttribute("id"),
            Name = @switch.Attribute("name"),
            Description = @switch.Attribute("desc"),
            EcuByteIndex = @switch.IntAttribute("ecubyteindex"),
            Byte = @switch.Attribute("byte"),
            Bit = @switch.IntAttribute("bit"),
            Target = @switch.IntAttribute("target"),
            Group = @switch.Attribute("group"),
            Subgroup = @switch.Attribute("subgroup"),
            GroupSize = @switch.IntAttribute("groupsize"),
            StorageType = @switch.Attribute("storagetype"),
            Units = @switch.Attribute("units"),
        };
        @switch.EnsureEverythingRead();
        return result;
    }

    private static DtCode ReadDtCode(ElementReader code)
    {
        var result = new DtCode
        {
            Id = code.RequiredAttribute("id"),
            Name = code.Attribute("name"),
            Description = code.Attribute("desc"),
            TmpAddr = code.Attribute("tmpaddr"),
            MemAddr = code.Attribute("memaddr"),
            Bit = code.IntAttribute("bit"),
        };
        code.EnsureEverythingRead();
        return result;
    }

    private static EcuParam ReadEcuParam(ElementReader parameter)
    {
        var result = new EcuParam
        {
            Id = parameter.RequiredAttribute("id"),
            Name = parameter.Attribute("name"),
            Description = parameter.Attribute("desc"),
            Target = parameter.IntAttribute("target"),
            Group = parameter.Attribute("group"),
            Subgroup = parameter.Attribute("subgroup"),
            GroupSize = parameter.IntAttribute("groupsize"),
            Ecus = NullIfEmpty(parameter.Children("ecu").Select(ReadEcu).ToList()),
            Conversions = ReadList(parameter, "conversions", "conversion", ReadConversion),
        };
        parameter.EnsureEverythingRead();
        return result;
    }

    private static Ecu ReadEcu(ElementReader ecu)
    {
        // Newer files list several ROMs that share an address in one id: "A1B2C3D4E5,F6G7H8I9J0".
        List<string> romIds = ecu.RequiredAttribute("id")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        AddressList addresses = ReadAddresses(ecu);
        var result = new Ecu
        {
            RomIds = romIds,
            Addresses = addresses.Values,
            Length = addresses.Length,
            Bit = addresses.Bit,
        };
        ecu.EnsureEverythingRead();
        return result;
    }

    private static Car ReadCar(ElementReader car)
    {
        // Each value is a child element holding text, like <carmass>1500</carmass>.
        string? Value(string name) => car.OptionalChild(name) is ElementReader child ? ReadText(child) : null;

        var result = new Car
        {
            Type = Value("type"),
            CarMass = Value("carmass"),
            FinalRatio = Value("finalratio"),
            RollCoeff = Value("rollcoeff"),
            DragCoeff = Value("dragcoeff"),
            FrontalArea = Value("frontalarea"),
            Transmission = Value("transmission"),
            GearRatio1 = Value("gearratio1"),
            GearRatio2 = Value("gearratio2"),
            GearRatio3 = Value("gearratio3"),
            GearRatio4 = Value("gearratio4"),
            GearRatio5 = Value("gearratio5"),
            GearRatio6 = Value("gearratio6"),
            TireWidth = Value("tirewidth"),
            TireAspect = Value("tireaspect"),
            WheelSize = Value("wheelsize"),
        };
        car.EnsureEverythingRead();
        return result;
    }

    private static string ReadText(ElementReader element)
    {
        string text = element.Text();
        element.EnsureEverythingRead();
        return text;
    }

    /// <summary>
    /// The &lt;address&gt; elements of a parameter or ecu. In the JSON the addresses become a list
    /// of strings, and their length and bit attributes move up next to it.
    /// </summary>
    private record AddressList(List<string>? Values, int? Length, int? Bit);

    private static AddressList ReadAddresses(ElementReader owner)
    {
        List<ElementReader> addresses = owner.Children("address");
        if (addresses.Count == 0)
        {
            return new AddressList(null, null, null);
        }

        var values = new List<string>();
        var lengths = new HashSet<int?>();
        var bits = new HashSet<int?>();
        foreach (ElementReader address in addresses)
        {
            lengths.Add(address.IntAttribute("length"));
            bits.Add(address.IntAttribute("bit"));
            values.Add(ReadText(address));
        }

        // RomRaider uses one length and bit for all of an element's addresses. If the file gives
        // different ones, they wouldn't fit in a single "length" or "bit" in the JSON.
        if (lengths.Count > 1 || bits.Count > 1)
        {
            throw LoggerXmlException.At(owner.Element, "Its <address> elements have different length or bit attributes.");
        }

        return new AddressList(values, lengths.Single(), bits.Single());
    }

    /// <summary>
    /// Reads a list that sits in a wrapper element, like &lt;conversions&gt;&lt;conversion/&gt;...&lt;/conversions&gt;.
    /// Null if there's no wrapper element.
    /// </summary>
    private static List<T>? ReadList<T>(ElementReader owner, string listName, string itemName, Func<ElementReader, T> readItem) =>
        ReadItems(owner.OptionalChild(listName), itemName, readItem);

    private static List<T>? ReadItems<T>(ElementReader? list, string itemName, Func<ElementReader, T> readItem)
    {
        if (list is null)
        {
            return null;
        }

        List<T> items = list.Children(itemName).Select(readItem).ToList();
        list.EnsureEverythingRead();
        return items;
    }

    // A list without a wrapper element, like an ecuparam's <ecu> elements, is left out of the JSON when it's empty.
    private static List<T>? NullIfEmpty<T>(List<T> items) => items.Count > 0 ? items : null;
}
