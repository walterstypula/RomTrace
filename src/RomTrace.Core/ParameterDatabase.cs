using System.Text.Json;

namespace RomTrace.Core;

/// <summary>
/// Reads logger.json (the parameter definitions, converted from RomRaider's logger.xml) and
/// returns the parameters a given ECU supports.
/// </summary>
/// <remarks>
/// The file describes every protocol and much more than RomTrace needs. The records at the
/// bottom pick out just the parts used here; System.Text.Json skips everything else.
/// </remarks>
public static class ParameterDatabase
{
    // The layout of logger.json this code understands. A higher number means a change that could break this code.
    private const int SupportedFormatVersion = 1;

    // logger.json gives a switch no units, so these are shown.
    private const string SwitchUnits = "on/off";

    // camelCase property names ("ecuByteIndex"), matched without caring about case.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static List<Parameter> Load(string definitionsPath, EcuInfo ecu)
    {
        ProtocolEntry ssm = ReadSsmProtocol(definitionsPath);
        var parameters = new List<Parameter>();

        // 1. Standard parameters. The ECU's init data says which of these it supports.
        foreach (ParameterEntry parameter in ssm.Parameters ?? [])
        {
            if (parameter.Addresses is not [string address, ..])
            {
                continue; // Calculated from other parameters (it has "depends" instead). Not supported here.
            }

            if (parameter.EcuByteIndex is int byteIndex && parameter.EcuBit is int bit && ecu.Supports(byteIndex, bit))
            {
                parameters.AddRange(CreateParameters(parameter.Id, parameter.Name, address, parameter.Length, parameter.Conversions));
            }
        }

        // 2. Extended parameters. These live at a different address on each ROM, so look ours up.
        foreach (EcuParamEntry parameter in ssm.EcuParams ?? [])
        {
            EcuEntry? ours = parameter.Ecus?.FirstOrDefault(e => e.RomIds?.Contains(ecu.RomId) == true);
            if (ours?.Addresses is [string address, ..])
            {
                parameters.AddRange(CreateParameters(parameter.Id, parameter.Name, address, ours.Length, parameter.Conversions));
            }
        }

        // 3. Switches: single on/off bits, like "Clutch Switch".
        foreach (SwitchEntry s in ssm.Switches ?? [])
        {
            if (s.Byte is null || s.Bit is null)
            {
                continue;
            }

            parameters.Add(new Parameter(
                Id: s.Id,
                Name: s.Name ?? s.Id,
                Units: SwitchUnits,
                Address: ParseHex(s.Byte),
                Length: 1,
                IsFloat: false,
                Bit: s.Bit,
                Expression: "x",
                Format: "0"));
        }

        return parameters
            .DistinctBy(p => (p.Id, p.Units)) // the definitions have a few duplicates
            .OrderBy(p => p.DisplayName)
            .ToList();
    }

    /// <summary>
    /// Every parameter's ID by its name, e.g. "Engine Speed" to "P8", whatever the ECU. A log
    /// file names its columns, so this tells which parameter each one is. Capitals don't
    /// matter. If two parameters have the same name, the first one counts.
    /// </summary>
    public static Dictionary<string, string> LoadIdsByName(string definitionsPath)
    {
        ProtocolEntry ssm = ReadSsmProtocol(definitionsPath);
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (ParameterEntry parameter in ssm.Parameters ?? [])
        {
            ids.TryAdd(parameter.Name ?? parameter.Id, parameter.Id);
        }
        foreach (EcuParamEntry parameter in ssm.EcuParams ?? [])
        {
            ids.TryAdd(parameter.Name ?? parameter.Id, parameter.Id);
        }
        foreach (SwitchEntry s in ssm.Switches ?? [])
        {
            ids.TryAdd(s.Name ?? s.Id, s.Id);
        }
        return ids;
    }

    /// <summary>
    /// Every value that can be logged from some ECU, in each of its units, whatever the ECU.
    /// Values worked out from others aren't in it, as they can't be logged. Entries with no ID,
    /// which only a file with a mistake in it has, are left out too.
    /// </summary>
    public static List<LoggableValue> LoadLoggableValues(string definitionsPath)
    {
        ProtocolEntry ssm = ReadSsmProtocol(definitionsPath);
        var values = new List<LoggableValue>();

        foreach (ParameterEntry parameter in ssm.Parameters ?? [])
        {
            // Without a byte and bit in the init data, no ECU can say it supports the value.
            if (parameter.Addresses is [_, ..] && parameter.EcuByteIndex is not null && parameter.EcuBit is not null)
            {
                AddLoggableValues(values, parameter.Id, parameter.Name, parameter.Conversions);
            }
        }

        foreach (EcuParamEntry parameter in ssm.EcuParams ?? [])
        {
            if (HasAnAddress(parameter))
            {
                AddLoggableValues(values, parameter.Id, parameter.Name, parameter.Conversions);
            }
        }

        foreach (SwitchEntry s in ssm.Switches ?? [])
        {
            if (!string.IsNullOrWhiteSpace(s.Id) && s.Byte is not null && s.Bit is not null)
            {
                values.Add(new LoggableValue(s.Id, s.Name ?? s.Id, SwitchUnits));
            }
        }

        // The definitions have a few duplicates.
        return values.DistinctBy(value => (value.Id, value.Units)).ToList();
    }

    // One value for each conversion (set of units) the definition offers, or none without an ID.
    private static void AddLoggableValues(List<LoggableValue> values, string? id, string? name, List<ConversionEntry>? conversions)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }
        foreach (ConversionEntry conversion in conversions ?? [])
        {
            values.Add(new LoggableValue(id, name ?? id, conversion.Units ?? ""));
        }
    }

    // Whether the parameter has an address on at least one ROM.
    private static bool HasAnAddress(EcuParamEntry parameter)
    {
        foreach (EcuEntry ecu in parameter.Ecus ?? [])
        {
            if (ecu.Addresses is [_, ..])
            {
                return true;
            }
        }
        return false;
    }

    // The SSM part of logger.json, the only protocol RomTrace speaks.
    private static ProtocolEntry ReadSsmProtocol(string definitionsPath)
    {
        DefinitionsFile file;
        using (FileStream stream = File.OpenRead(definitionsPath))
        {
            file = JsonSerializer.Deserialize<DefinitionsFile>(stream, JsonOptions)
                ?? throw new InvalidDataException($"{definitionsPath} is empty.");
        }

        if (file.FormatVersion != SupportedFormatVersion)
        {
            throw new InvalidDataException(
                $"{definitionsPath} uses format version {file.FormatVersion}, but this app reads version {SupportedFormatVersion}.");
        }

        return file.Protocols?.FirstOrDefault(protocol => protocol.Id == "SSM")
            ?? throw new InvalidDataException($"{definitionsPath} has no SSM protocol.");
    }

    /// <summary>
    /// One Parameter for each conversion (set of units) the definition offers.
    /// </summary>
    private static IEnumerable<Parameter> CreateParameters(
        string id, string? name, string address, int? length, List<ConversionEntry>? conversions)
    {
        foreach (ConversionEntry conversion in conversions ?? [])
        {
            // Only a range that makes sense is kept: a gauge can't go from 100 down to 0.
            bool hasGaugeRange = conversion.GaugeMin is double low && conversion.GaugeMax is double high && high > low;

            yield return new Parameter(
                Id: id,
                Name: name ?? id,
                Units: conversion.Units ?? "",
                Address: ParseHex(address),
                Length: length ?? 1,
                IsFloat: conversion.StorageType == "float",
                Bit: null,
                Expression: conversion.Expression ?? "x",
                Format: conversion.Format ?? "0.00")
            {
                GaugeMin = hasGaugeRange ? conversion.GaugeMin : null,
                GaugeMax = hasGaugeRange ? conversion.GaugeMax : null,
            };
        }
    }

    // "0x00000E" -> 14
    private static int ParseHex(string text) => Convert.ToInt32(text.Trim(), 16);

    // The parts of logger.json used above. Property names match the JSON (camelCased).
    private sealed record DefinitionsFile(int FormatVersion, List<ProtocolEntry>? Protocols);

    private sealed record ProtocolEntry(
        string Id, List<ParameterEntry>? Parameters, List<EcuParamEntry>? EcuParams, List<SwitchEntry>? Switches);

    private sealed record ParameterEntry(
        string Id, string? Name, int? EcuByteIndex, int? EcuBit, List<string>? Addresses, int? Length,
        List<ConversionEntry>? Conversions);

    private sealed record EcuParamEntry(string Id, string? Name, List<EcuEntry>? Ecus, List<ConversionEntry>? Conversions);

    private sealed record EcuEntry(List<string>? RomIds, List<string>? Addresses, int? Length);

    private sealed record SwitchEntry(string Id, string? Name, string? Byte, int? Bit);

    private sealed record ConversionEntry(
        string? Units, string? Expression, string? Format, string? StorageType, double? GaugeMin, double? GaugeMax);
}
