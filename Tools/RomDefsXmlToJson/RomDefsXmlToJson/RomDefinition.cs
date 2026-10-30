namespace RomDefsXmlToJson;

// The JSON file's layout, one record per JSON object. System.Text.Json writes the properties
// in the order they're declared here, camelCased (StorageAddress -> "storageAddress").
//
// The rules, so the JSON stays a faithful copy of the XML:
// - A property is null (and left out of the JSON) when the XML doesn't have that attribute or element.
//   An attribute that's there but empty, like units="", stays "".
// - Addresses, formulas and table names are kept as the exact text from the XML. Table names
//   keep their spaces: "Target Boost" and "Target Boost " are two different tables.
// - Lists keep the XML's order, duplicates included.
//
// README.md documents this format for people. Keep the two in step.

/// <summary>
/// The whole file: &lt;roms&gt;, or a single &lt;rom&gt;.
/// </summary>
public sealed record RomDefinition
{
    /// <summary>
    /// Version of this JSON layout. Goes up only if a change could break a program reading the JSON.
    /// </summary>
    public int FormatVersion { get; init; } = CurrentFormatVersion;

    public const int CurrentFormatVersion = 1;

    public List<Rom> Roms { get; init; } = [];
}

/// <summary>
/// &lt;rom&gt;: one ROM, or a base that other ROMs build on.
/// </summary>
public sealed record Rom
{
    public string? Base { get; init; }          // <rom base="...">: the xmlId of the ROM this one builds on
    public RomId? RomId { get; init; }          // <romid>
    public List<string>? Notes { get; init; }   // text written straight inside <rom>, like "DONE"
    public List<Table> Tables { get; init; } = [];
}

/// <summary>
/// &lt;romid&gt;: which ROM this is, and how to recognise it in a .bin file.
/// </summary>
public sealed record RomId
{
    public string? XmlId { get; init; }             // e.g. "A2WC000E"; other ROMs name it in base="..."
    public string? InternalIdAddress { get; init; } // hex address of the ID in the .bin, e.g. "2000"
    public string? InternalIdString { get; init; }  // the text found there
    public string? EcuId { get; init; }
    public string? Year { get; init; }
    public string? Market { get; init; }
    public string? Make { get; init; }
    public string? Model { get; init; }
    public string? SubModel { get; init; }
    public string? Transmission { get; init; }
    public string? MemModel { get; init; }
    public string? FlashMethod { get; init; }
    public string? FileSize { get; init; }          // e.g. "512kb"
    public string? ChecksumModule { get; init; }    // e.g. "subarudbw"
}

/// <summary>
/// &lt;table&gt;: a table, an axis of one (a table inside a table), or a switch.
/// </summary>
public sealed record Table
{
    public string? Type { get; init; }              // "3D", "2D", "X Axis", "Y Axis", "Static X Axis", "Static Y Axis", "Switch"
    public string? Name { get; init; }
    public string? Category { get; init; }
    public string? StorageType { get; init; }       // "float", "uint8", "uint16", "int8", "int16"
    public string? Endian { get; init; }            // "big" or "little"
    public int? SizeX { get; init; }
    public int? SizeY { get; init; }
    public int? UserLevel { get; init; }            // 1 (everyone) to 5 (experts)
    public string? LogParam { get; init; }          // the logger parameter with the same value, e.g. "P8"
    public string? StorageAddress { get; init; }    // hex, e.g. "56A98" or "0xc0c78"
    public bool? BeforeRam { get; init; }
    public int? Elements { get; init; }
    public int? Level { get; init; }
    public string? Address { get; init; }
    public string? Units { get; init; }
    public List<Scaling>? Scalings { get; init; }   // <scaling>; a few files have more than one per table
    public string? Description { get; init; }       // <description>
    public List<Table>? Tables { get; init; }       // the axes
    public List<string>? Data { get; init; }        // <data>: a static axis's labels
    public List<State>? States { get; init; }       // <state>: a switch's settings
}

/// <summary>
/// &lt;scaling&gt;: how to turn the stored numbers into values people read, and back.
/// </summary>
public sealed record Scaling
{
    public string? Name { get; init; }              // e.g. "Metric", when a table has more than one
    public string? Units { get; init; }
    public string? Expression { get; init; }        // stored number (x) to value
    public string? ToByte { get; init; }            // to_byte: value (x) back to stored number
    public string? Format { get; init; }            // e.g. "0.00"
    public decimal? FineIncrement { get; init; }
    public decimal? CoarseIncrement { get; init; }
}

/// <summary>
/// &lt;state&gt;: one setting of a switch, and the bytes the ROM has for it.
/// </summary>
public sealed record State
{
    public string? Name { get; init; }              // e.g. "on"
    public string? Data { get; init; }              // hex bytes, e.g. "42 C8 00 00"
}
