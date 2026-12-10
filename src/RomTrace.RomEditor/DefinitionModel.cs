namespace RomTrace.RomEditor;

// The parts of a definition that the ROM editor uses, whichever format of file it was read
// from. Properties it doesn't use are left out, and reading skips them. A definition JSON file
// has these same names, so a change to them changes what's read from users' files.

/// <summary>
/// One ROM, or a base that other ROMs build on. A ROM that builds on a base only has the
/// tables it adds or changes.
/// </summary>
public sealed record DefinitionRom
{
    public string? Base { get; init; }
    public DefinitionRomId? RomId { get; init; }
    public List<DefinitionTable> Tables { get; init; } = [];
}

/// <summary>
/// Which ROM this is, and how to recognise it: <see cref="InternalIdString"/> is written at
/// <see cref="InternalIdAddress"/> (hex) in the .bin file.
/// </summary>
public sealed record DefinitionRomId
{
    public string? XmlId { get; init; }
    public string? InternalIdAddress { get; init; }
    public string? InternalIdString { get; init; }
    public string? Year { get; init; }
    public string? Market { get; init; }
    public string? Make { get; init; }
    public string? Model { get; init; }
    public string? SubModel { get; init; }
    public string? Transmission { get; init; }
    public string? FileSize { get; init; }
    public string? MemModel { get; init; }  // the ECU's processor, like "SH7058"

    // The name of the code that fixes this ROM's checksums in the flashing tool, like
    // "subarudbw". Some definitions give this instead of saying where the checksum table is.
    public string? ChecksumModule { get; init; }
}

/// <summary>
/// A table, one of its axes, or a switch, as the definition file has it.
/// </summary>
public sealed record DefinitionTable
{
    public string? Type { get; init; }
    public string? Name { get; init; }
    public string? Category { get; init; }
    public string? StorageType { get; init; }
    public string? Endian { get; init; }
    public int? SizeX { get; init; }
    public int? SizeY { get; init; }
    public int? Elements { get; init; }     // an axis's count of values
    public string? LogParam { get; init; }
    public string? StorageAddress { get; init; }
    public List<DefinitionScaling>? Scalings { get; init; }
    public string? Description { get; init; }
    public List<DefinitionTable>? Tables { get; init; }
    public List<string>? Data { get; init; }
    public List<DefinitionState>? States { get; init; }
}

public sealed record DefinitionScaling
{
    public string? Units { get; init; }
    public string? Expression { get; init; }
    public string? ToByte { get; init; }
    public string? Format { get; init; }
    public double? FineIncrement { get; init; }
    public double? CoarseIncrement { get; init; }

    // The smallest and largest value the definition allows, in the scaling's units. Either can
    // be left out. Older definition files have neither, and are read as before.
    public double? Min { get; init; }
    public double? Max { get; init; }
}

public sealed record DefinitionState
{
    public string? Name { get; init; }
    public string? Data { get; init; }
}
