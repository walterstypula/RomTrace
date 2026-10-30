# LoggerXmlToJson

A command-line tool that turns a RomRaider logger definition file (`logger.xml`) into JSON
that's easier to read and edit by hand. Built on .NET 10.

The JSON keeps everything that's in the XML: every protocol, parameter, conversion, switch,
extended parameter and per-ROM address. Its format is described below and is meant to stay
stable: SsmLogger reads it as `logger.json`, and other programs can too.

It's a supporting tool, kept apart from the app: it has its own solution,
`LoggerXmlToJson.slnx`, and isn't part of `SsmLogger.slnx`.

## Running it

From this folder:

```
dotnet run --project LoggerXmlToJson -- convert path\to\logger.xml [output.json]
```

Without `output.json`, the JSON goes next to the XML file with a `.json` extension. To make
it straight into the folder where SsmLogger looks for it by default (the folder must already
exist):

```
dotnet run --project LoggerXmlToJson -- convert path\to\logger.xml %USERPROFILE%\.ssmlogger\logger.json
```

The tool prints what it found:

```
Wrote logger.json
  SSM: 238 parameters (8 calculated), 172 switches, 171 extended parameters (21217 ROM addresses)
```

If the file has an element or attribute the tool doesn't know about, it stops with the line
number instead of quietly leaving it out, and writes nothing. Add the new item to
`LoggerDefinition.cs` and `LoggerXmlReader.cs` (and to this README), then run it again.

## Where the data comes from

The logger definition format, and the `logger.xml` files themselves, come from
[RomRaider](https://www.romraider.com), which is licensed under the GPL v2. Thanks to the
RomRaider team for working all of this out.

This tool contains none of RomRaider's data, and should stay that way:

- Don't commit a real `logger.xml`, or JSON converted from one.
- The tests use `LoggerXmlToJson.Tests/TestData/sample-logger.xml`, a small file written by
  hand for them. Its ROM IDs and addresses are made up.

## The JSON format

A shortened example, converted from the test file:

```json
{
  "formatVersion": 1,
  "version": "9.9.9",
  "comment": ["SAMPLE LOGGER DEFINITION FILE (VERSION 9.9.9)"],
  "protocols": [
    {
      "id": "SSM",
      "baud": 4800,
      "dataBits": 8,
      "stopBits": 1,
      "parity": 0,
      "connectTimeout": 2000,
      "sendTimeout": 55,
      "parameters": [
        {
          "id": "P901",
          "name": "Sample Temperature",
          "description": "P901",
          "ecuByteIndex": 40,
          "ecuBit": 2,
          "target": 1,
          "addresses": ["0x0003A7"],
          "conversions": [
            { "units": "F", "expression": "32+9*(x-37)/5", "format": "0", "gaugeMin": 0, "gaugeMax": 270, "gaugeStep": 45 },
            { "units": "°C", "expression": "x-37", "format": "0", "gaugeMin": -10, "gaugeMax": 130, "gaugeStep": 0.5 }
          ]
        },
        {
          "id": "P200",
          "name": "Air Per Revolution",
          "description": "Calculated from airflow and engine speed.",
          "target": 1,
          "depends": [
            { "parameter": "P902" },
            { "ecuParam": "E1" }
          ],
          "conversions": [
            { "units": "g/rev", "expression": "(E1*60)/P902", "format": "0.00" }
          ]
        }
      ],
      "switches": [
        { "id": "S1", "name": "Clutch Switch", "description": "", "ecuByteIndex": 12, "byte": "0x000061", "bit": 6, "target": 1 }
      ],
      "ecuParams": [
        {
          "id": "E1",
          "name": "Air Flow",
          "description": "E1",
          "target": 1,
          "ecus": [
            { "romIds": ["A1B2C3D4E5"], "addresses": ["0xFF6A30"], "length": 4 },
            { "romIds": ["F6G7H8I9J0", "K1L2M3N4O5"], "addresses": ["0xFF6B40"], "length": 4 }
          ],
          "conversions": [
            { "units": "g/s", "expression": "x", "format": "0.00", "storageType": "float" }
          ]
        }
      ]
    }
  ]
}
```

### Rules

- **Names** are the XML names in camelCase, with the word breaks put back:
  `ecubyteindex` becomes `ecuByteIndex`, `connect_timeout` becomes `connectTimeout`.
  A few are spelled out: `desc` is `description` and `expr` is `expression`.
- **Lists** get plural names. A list that has a wrapper element in the XML (`<conversions>`,
  `<depends>`, `<switches>`...) keeps the wrapper's name. A list of repeated elements with no
  wrapper is named after the element: `<address>` → `addresses`, `<ecu>` → `ecus`,
  `<module>` → `modules`, `<replace>` → `replacements`.
- **Missing means missing.** If the XML doesn't have an attribute or element, the JSON leaves
  the property out (there's never a `null`). An attribute that's there but empty, like
  `desc=""`, stays `""`.
- **Text stays text.** Addresses (`"0x0003A7"`), hex IDs, formulas, number formats, units
  and ROM IDs are strings, exactly as the XML has them (with surrounding spaces trimmed).
- **Numbers become numbers**: bits, byte indexes, lengths, `target`, the protocol's serial
  settings and timings, `groupSize`, and the gauge values (`gauge_step=".5"` becomes `0.5`).
- **Order is kept**, and nothing is merged or de-duplicated: if the XML lists something
  twice, so does the JSON.
- **Comments** (`<!-- -->`) are left out, except the one above `<logger>`, which becomes
  `comment`, one string per line. Older files put their version number there.
- **Several ROM IDs in one `<ecu>`**: newer files can write `<ecu id="A,B,C">` for ROMs that
  share an address. In the JSON that's `"romIds": ["A", "B", "C"]`. An `<ecu>` with one ID
  still gets a list: `"romIds": ["A"]`.
- **Address attributes move up.** `<address length="2">0x0003A8</address>` becomes
  `"addresses": ["0x0003A8"], "length": 2` on the parameter (or ecu). An element can have
  several `<address>` elements; they all share one length and bit, as in RomRaider.

### Every object and property

The file is one **logger definition**:

| JSON              | XML                       | Type            | Notes |
|-------------------|---------------------------|-----------------|-------|
| `formatVersion`   |                           | number          | Always there. `1` for the format described here. |
| `version`         | `<logger version>`        | string          | |
| `comment`         | `<!-- -->` above `<logger>` | list of strings | One per line. |
| `protocols`       | `<protocols><protocol>`   | list            | Always there. |

**Protocol** (`<protocol>`):

| JSON              | XML                       | Type            | Notes |
|-------------------|---------------------------|-----------------|-------|
| `id`              | `id`                      | string          | Always there. E.g. `"SSM"`. |
| `baud`, `dataBits`, `stopBits`, `parity` | `baud`, `databits`, `stopbits`, `parity` | number | |
| `connectTimeout`, `sendTimeout` | `connect_timeout`, `send_timeout` | number | Milliseconds. |
| `p1Max`, `p3Min`, `p4Min` | `p1_max`, `p3_min`, `p4_min` | number | KWP timing. Only on the `NCS` protocol. |
| `transports`      | `<transports><transport>` | list of transports | |
| `parametersMode`  | `<parameters mode>`       | string          | |
| `parameters`      | `<parameters><parameter>` | list of parameters | |
| `switches`        | `<switches><switch>`      | list of switches | |
| `dtCodes`         | `<dtcodes><dtcode>`       | list of trouble codes | |
| `ecuParams`       | `<ecuparams><ecuparam>`   | list of extended parameters | |
| `dyno`            | `<dyno><car>`             | list of cars    | Only in old files. |

**Parameter** (`<parameter>`). Either it's read from ECU memory (`addresses`), or it's
calculated from other parameters (`depends`):

| JSON              | XML                       | Type            | Notes |
|-------------------|---------------------------|-----------------|-------|
| `id`              | `id`                      | string          | Always there. E.g. `"P901"`. |
| `name`            | `name`                    | string          | |
| `description`     | `desc`                    | string          | |
| `ecuByteIndex`, `ecuBit` | `ecubyteindex`, `ecubit` | number    | The bit in the ECU's init data that says it supports this parameter. |
| `target`          | `target`                  | number          | 1 = engine (ECU), 2 = transmission (TCU), 3 = both. |
| `group`, `subgroup` | `group`, `subgroup`     | string          | |
| `groupSize`       | `groupsize`               | number          | |
| `addresses`       | `<address>`               | list of strings | Hex addresses. |
| `length`          | `<address length>`        | number          | Bytes to read. Missing means 1. |
| `bit`             | `<address bit>`           | number          | |
| `depends`         | `<depends><ref>`          | list of refs    | Calculated parameters only. |
| `conversions`     | `<conversions><conversion>` | list of conversions | |

**Ref** (`<ref>` inside `<depends>`): `parameter` (string, a parameter's id) or
`ecuParam` (string, an extended parameter's id, from `<ref ecuparam>`).

**Conversion** (`<conversion>`), one per set of units:

| JSON              | XML                       | Type            | Notes |
|-------------------|---------------------------|-----------------|-------|
| `units`           | `units`                   | string          | E.g. `"rpm"`. |
| `expression`      | `expr`                    | string          | The formula. `x` is the raw value; calculated parameters use the ids they depend on instead. |
| `format`          | `format`                  | string          | E.g. `"0.00"`. |
| `storageType`     | `storagetype`             | string          | E.g. `"float"`, `"uint16"`. Missing means an unsigned integer. |
| `endian`          | `endian`                  | string          | `"little"` or `"big"`. Missing means big. |
| `gaugeMin`, `gaugeMax`, `gaugeStep` | `gauge_min`, `gauge_max`, `gauge_step` | number | |
| `replacements`    | `<replace>`               | list            | Each is `{ "value": "1", "with": "On" }`: show this text instead of that value. |

**Switch** (`<switch>`), a single on/off bit:

| JSON              | XML                       | Type            | Notes |
|-------------------|---------------------------|-----------------|-------|
| `id`              | `id`                      | string          | Always there. E.g. `"S1"`. |
| `name`, `description` | `name`, `desc`        | string          | |
| `ecuByteIndex`    | `ecubyteindex`            | number          | |
| `byte`            | `byte`                    | string          | Hex address of the byte that holds the bit. |
| `bit`             | `bit`                     | number          | 0 to 7. |
| `target`          | `target`                  | number          | As for parameters. |
| `group`, `subgroup`, `groupSize` | `group`, `subgroup`, `groupsize` | string, string, number | |
| `storageType`, `units` | `storagetype`, `units` | string        | |

**Trouble code** (`<dtcode>`): `id` (always there), `name`, `description` (`desc`),
`tmpAddr` (`tmpaddr`, hex string), `memAddr` (`memaddr`, hex string), `bit` (number).

**Extended parameter** (`<ecuparam>`), which lives at a different address on each ROM:

| JSON              | XML                       | Type            | Notes |
|-------------------|---------------------------|-----------------|-------|
| `id`              | `id`                      | string          | Always there. E.g. `"E1"`. |
| `name`, `description` | `name`, `desc`        | string          | |
| `target`          | `target`                  | number          | |
| `group`, `subgroup`, `groupSize` | `group`, `subgroup`, `groupsize` | string, string, number | |
| `ecus`            | `<ecu>`                   | list of ecus    | |
| `conversions`     | `<conversions><conversion>` | list of conversions | |

**Ecu** (`<ecu>` inside `<ecuparam>`): `romIds` (list of strings, always there),
`addresses` (list of hex strings), `length` (number, missing means 1), `bit` (number).

**Transport** (`<transport>`): `id` (always there), `name`, `description` (`desc`),
`modules`. Each **module** (`<module>`) has `id` (always there), `address` (hex string),
`description` (`desc`), `tester` (hex string) and `fastPoll` (`fastpoll`, true or false).

**Car** (`<car>` inside `<dyno>`): `type`, `carMass`, `finalRatio`, `rollCoeff`,
`dragCoeff`, `frontalArea`, `transmission`, `gearRatio1` to `gearRatio6`, `tireWidth`,
`tireAspect`, `wheelSize`. All strings, as written in the XML.

### Changes to the format

`formatVersion` goes up only for a change that could break a program reading the JSON: a
property renamed, removed or given a different type. Adding a new property doesn't change it,
so programs reading the JSON should ignore properties they don't know.

### Reading it from C#

`LoggerDefinition.cs` has a record for each object above. With
`JsonSerializer.Deserialize<LoggerDefinition>(json, LoggerJson.Options)` (or any options with
`PropertyNamingPolicy = JsonNamingPolicy.CamelCase`) you get them back.

SsmLogger reads it in [`ParameterDatabase.cs`](../../src/SsmLogger.Core/ParameterDatabase.cs), from the
protocol with `"id": "SSM"`:

- **Standard parameters**: `parameters` that have `addresses` (the ones with `depends` are
  calculated). Use `addresses[0]`, `length` (missing means 1), `ecuByteIndex`, `ecuBit`, and
  each conversion's `units`, `expression`, `format` and `storageType`.
- **Extended parameters**: `ecuParams`. Find the entry in `ecus` whose `romIds` has the
  car's ROM ID, and use its `addresses[0]` and `length`.
- **Switches**: `switches`, with `byte` and `bit`.

## Projects

| Project                  | What it is                                                |
|--------------------------|-----------------------------------------------------------|
| `LoggerXmlToJson`        | The command-line tool.                                    |
| `LoggerXmlToJson.Tests`  | xUnit tests, using the hand-written sample file.          |

| File                    | What it does                                                    |
|-------------------------|-----------------------------------------------------------------|
| `Program.cs`            | The command line.                                               |
| `LoggerDefinition.cs`   | The JSON format: one record per JSON object.                    |
| `LoggerXmlReader.cs`    | Reads `logger.xml` into those records.                          |
| `ElementReader.cs`      | Keeps track of what was read, so nothing gets left out unnoticed. |
| `LoggerJson.cs`         | Writes the records as JSON, and reads them back.                |
| `JsonFormatter.cs`      | Indents the JSON, keeping short objects and lists on one line.  |

`ElementReader.cs` and `JsonFormatter.cs` are the same as in RomDefsXmlToJson, apart from the
namespace and the exception type (each tool is kept self-contained). A fix to one should go
into the other too.

From this folder:

```
dotnet build LoggerXmlToJson.slnx
dotnet test LoggerXmlToJson.slnx
```
