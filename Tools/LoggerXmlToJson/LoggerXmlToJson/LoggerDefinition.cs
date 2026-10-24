namespace LoggerXmlToJson;

// The JSON file's layout, one record per JSON object. System.Text.Json writes the properties
// in the order they're declared here, camelCased (EcuByteIndex -> "ecuByteIndex").
//
// The rules, so the JSON stays a faithful copy of the XML:
// - A property is null (and left out of the JSON) when the XML doesn't have that attribute or element.
//   An attribute that's there but empty, like desc="", stays "".
// - Addresses, hex values and formulas are kept as the exact text from the XML.
// - Lists keep the XML's order, duplicates included.
//
// README.md documents this format for people. Keep the two in step.

/// <summary>
/// The whole file: &lt;logger&gt;.
/// </summary>
public sealed record LoggerDefinition
{
    /// <summary>
    /// Version of this JSON layout. Goes up only if a change could break a program reading the JSON.
    /// </summary>
    public int FormatVersion { get; init; } = CurrentFormatVersion;

    public const int CurrentFormatVersion = 1;

    public string? Version { get; init; }           // <logger version="...">
    public List<string>? Comment { get; init; }     // the <!-- comment --> above <logger>, one string per line.
                                                    // Older files put their version number there.
    public List<Protocol> Protocols { get; init; } = [];
}

/// <summary>
/// &lt;protocol&gt;: one way of talking to the car, like "SSM", with everything you can log over it.
/// </summary>
public sealed record Protocol
{
    public required string Id { get; init; }    // e.g. "SSM"
    public int? Baud { get; init; }
    public int? DataBits { get; init; }
    public int? StopBits { get; init; }
    public int? Parity { get; init; }
    public int? ConnectTimeout { get; init; }   // connect_timeout, milliseconds
    public int? SendTimeout { get; init; }      // send_timeout, milliseconds
    public int? P1Max { get; init; }            // p1_max, p3_min, p4_min: KWP timing, only on the "NCS" protocol
    public int? P3Min { get; init; }
    public int? P4Min { get; init; }
    public List<Transport>? Transports { get; init; }   // <transports>
    public string? ParametersMode { get; init; }        // <parameters mode="...">
    public List<Parameter>? Parameters { get; init; }   // <parameters>
    public List<Switch>? Switches { get; init; }        // <switches>
    public List<DtCode>? DtCodes { get; init; }         // <dtcodes>: trouble codes
    public List<EcuParam>? EcuParams { get; init; }     // <ecuparams>: "extended" parameters, at a different address on each ROM
    public List<Car>? Dyno { get; init; }               // <dyno>: only in old files
}

/// <summary>
/// &lt;transport&gt;: a connection type, like CAN, and the modules (ECU, TCU...) you can reach over it.
/// </summary>
public sealed record Transport
{
    public required string Id { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }   // desc
    public List<Module>? Modules { get; init; } // the <module> elements
}

/// <summary>
/// &lt;module&gt;: one control unit on a transport.
/// </summary>
public sealed record Module
{
    public required string Id { get; init; }
    public string? Address { get; init; }       // hex text, e.g. "0x7E0"
    public string? Description { get; init; }   // desc
    public string? Tester { get; init; }        // hex text: the address the logger answers to
    public bool? FastPoll { get; init; }        // fastpoll="true"
}

/// <summary>
/// &lt;parameter&gt;: a standard parameter. Either it's read from ECU memory (Addresses),
/// or it's calculated from other parameters (Depends).
/// </summary>
public sealed record Parameter
{
    public required string Id { get; init; }    // e.g. "P901"
    public string? Name { get; init; }          // e.g. "Sample Temperature"
    public string? Description { get; init; }   // desc
    public int? EcuByteIndex { get; init; }     // ecubyteindex and ecubit: which bit of the ECU's init data
    public int? EcuBit { get; init; }           // says this ECU supports the parameter
    public int? Target { get; init; }           // 1 = ECU, 2 = TCU, 3 = both
    public string? Group { get; init; }
    public string? Subgroup { get; init; }
    public int? GroupSize { get; init; }        // groupsize
    public List<string>? Addresses { get; init; }  // the <address> elements, usually just one
    public int? Length { get; init; }           // <address length="...">: bytes to read. Missing means 1.
    public int? Bit { get; init; }              // <address bit="...">
    public List<Ref>? Depends { get; init; }    // <depends>: what a calculated parameter is calculated from
    public List<Conversion>? Conversions { get; init; }
}

/// <summary>
/// &lt;ref&gt; inside &lt;depends&gt;: a parameter that a calculated parameter uses.
/// </summary>
public sealed record Ref
{
    public string? Parameter { get; init; }     // <ref parameter="P902"/>
    public string? EcuParam { get; init; }      // <ref ecuparam="E1"/>
}

/// <summary>
/// &lt;conversion&gt;: how to turn the raw value into one set of units.
/// </summary>
public sealed record Conversion
{
    public string? Units { get; init; }         // e.g. "rpm"
    public string? Expression { get; init; }    // expr: the formula, where x is the raw value, e.g. "x*8"
    public string? Format { get; init; }        // number format for display, e.g. "0.00"
    public string? StorageType { get; init; }   // storagetype, e.g. "float". Missing means an unsigned integer.
    public string? Endian { get; init; }        // "little" or "big". Missing means big.
    public decimal? GaugeMin { get; init; }     // gauge_min, gauge_max, gauge_step: the dial for this value
    public decimal? GaugeMax { get; init; }
    public decimal? GaugeStep { get; init; }
    public List<Replacement>? Replacements { get; init; }  // the <replace> elements
}

/// <summary>
/// &lt;replace&gt;: show this text instead of a particular value, e.g. 1 -> "On".
/// </summary>
public sealed record Replacement
{
    public string? Value { get; init; }
    public string? With { get; init; }
}

/// <summary>
/// &lt;switch&gt;: a single on/off bit, like "Clutch Switch".
/// </summary>
public sealed record Switch
{
    public required string Id { get; init; }    // e.g. "S1"
    public string? Name { get; init; }
    public string? Description { get; init; }   // desc
    public int? EcuByteIndex { get; init; }
    public string? Byte { get; init; }          // hex address of the byte that holds the bit, e.g. "0x000061"
    public int? Bit { get; init; }              // 0 to 7
    public int? Target { get; init; }
    public string? Group { get; init; }
    public string? Subgroup { get; init; }
    public int? GroupSize { get; init; }
    public string? StorageType { get; init; }
    public string? Units { get; init; }
}

/// <summary>
/// &lt;dtcode&gt;: a diagnostic trouble code, stored as one bit in two places.
/// </summary>
public sealed record DtCode
{
    public required string Id { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }   // desc
    public string? TmpAddr { get; init; }       // tmpaddr: hex address of the "temporary" (current) code byte
    public string? MemAddr { get; init; }       // memaddr: hex address of the "memorized" (stored) code byte
    public int? Bit { get; init; }
}

/// <summary>
/// &lt;ecuparam&gt;: an extended parameter. It lives at a different address on each ROM.
/// </summary>
public sealed record EcuParam
{
    public required string Id { get; init; }    // e.g. "E1"
    public string? Name { get; init; }
    public string? Description { get; init; }   // desc
    public int? Target { get; init; }
    public string? Group { get; init; }
    public string? Subgroup { get; init; }
    public int? GroupSize { get; init; }
    public List<Ecu>? Ecus { get; init; }       // the <ecu> elements: where to find it on each ROM
    public List<Conversion>? Conversions { get; init; }
}

/// <summary>
/// &lt;ecu&gt; inside &lt;ecuparam&gt;: the address on one or more ROMs.
/// </summary>
public sealed record Ecu
{
    public required List<string> RomIds { get; init; }  // id="A,B,C" becomes ["A", "B", "C"]
    public List<string>? Addresses { get; init; }        // the <address> elements, usually just one
    public int? Length { get; init; }                    // <address length="...">. Missing means 1.
    public int? Bit { get; init; }                       // <address bit="...">
}

/// <summary>
/// &lt;car&gt; inside &lt;dyno&gt; (old files only). Values are kept as the text in the XML.
/// </summary>
public sealed record Car
{
    public string? Type { get; init; }
    public string? CarMass { get; init; }
    public string? FinalRatio { get; init; }
    public string? RollCoeff { get; init; }
    public string? DragCoeff { get; init; }
    public string? FrontalArea { get; init; }
    public string? Transmission { get; init; }
    public string? GearRatio1 { get; init; }
    public string? GearRatio2 { get; init; }
    public string? GearRatio3 { get; init; }
    public string? GearRatio4 { get; init; }
    public string? GearRatio5 { get; init; }
    public string? GearRatio6 { get; init; }
    public string? TireWidth { get; init; }
    public string? TireAspect { get; init; }
    public string? WheelSize { get; init; }
}
