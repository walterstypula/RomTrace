# RomDefsXmlToJson

A command-line tool that turns RomRaider ECU definition files (the XML files that say where
each table is in a ROM) into JSON. RomTrace's ROM editor reads the JSON. Built on .NET 10.

The JSON keeps everything that's in the XML: every ROM, table, axis, scaling, switch state
and note. It's a supporting tool, kept apart from the app: it has its own solution,
`RomDefsXmlToJson.slnx`, and isn't part of `RomTrace.slnx`.

## Running it

From this folder, to convert a whole folder of definitions straight into the folder where
RomTrace looks for them by default:

```
dotnet run --project RomDefsXmlToJson -- convert-folder path\to\ecu %USERPROFILE%\.romtrace\ecu
```

Subfolders are converted too, into the same place in the JSON folder
(`metric\ecu_defs.xml` becomes `metric\ecu_defs.json`). To convert just one file:

```
dotnet run --project RomDefsXmlToJson -- convert path\to\file.xml [output.json]
```

Without `output.json`, the JSON goes next to the XML file with a `.json` extension.

If a file has an element or attribute the tool doesn't know about, it stops on that file
with the line number, instead of quietly leaving it out, and writes nothing for it. The
other files in the folder are still converted. Add the new item to `RomDefinition.cs` and
`RomXmlReader.cs` (and to this README), then run it again.

## Where the data comes from

The definition format, and the definition files themselves, come from
[RomRaider](https://www.romraider.com), which is licensed under the GPL v2, and from the
people who write definitions for it.

This tool contains none of that data, and should stay that way:

- Don't commit a real definition file, or JSON converted from one.
- The tests use `RomDefsXmlToJson.Tests/TestData/sample-ecu-defs.xml`, a small file
  written by hand for them. Its ROMs, tables and addresses are made up.

## The JSON format

A shortened example, converted from the test file:

```json
{
  "formatVersion": 1,
  "roms": [
    {
      "base": "TESTBASE",
      "romId": { "xmlId": "TEST0001", "internalIdAddress": "2000", "internalIdString": "TEST0001", "fileSize": "1kb", "checksumModule": "subarudbw" },
      "notes": ["DONE"],
      "tables": [
        {
          "name": "Sample Timing",
          "sizeX": 3,
          "sizeY": 2,
          "storageAddress": "100",
          "tables": [
            { "type": "X Axis", "storageAddress": "0xe0", "elements": 3 },
            { "type": "Y Axis", "storageAddress": "F0" }
          ]
        }
      ]
    },
    {
      "romId": { "xmlId": "TESTBASE" },
      "tables": [
        {
          "type": "3D",
          "name": "Sample Timing",
          "category": "Ignition Timing",
          "storageType": "uint8",
          "endian": "big",
          "sizeX": 3,
          "sizeY": 2,
          "userLevel": 1,
          "logParam": "E1",
          "scalings": [
            { "units": "degrees", "expression": "(x*.3515625)-20", "toByte": "(x+20)/.3515625", "format": "0.00", "fineIncrement": 0.35, "coarseIncrement": 1 }
          ],
          "description": "Made-up timing.",
          "tables": [ ... the axes ... ]
        },
        {
          "type": "Switch",
          "name": "Sample Switch",
          "sizeY": 2,
          "states": [
            { "name": "on", "data": "00 01" },
            { "name": "off", "data": "00 00" }
          ]
        }
      ]
    }
  ]
}
```

### Rules

- **Names** are the XML names in camelCase, with the word breaks put back:
  `storageaddress` becomes `storageAddress`, `to_byte` becomes `toByte`.
- **Missing means missing.** If the XML doesn't have an attribute or element, the JSON leaves
  the property out (there's never a `null`). An attribute that's there but empty, like
  `units=""`, stays `""`.
- **Text stays text,** exactly as written: addresses (`"56A98"` and `"0xe0"` both happen),
  formulas, formats and table names. Table names keep their spaces, because
  `"Target Boost"` and `"Target Boost "` are two different tables.
- **Numbers become numbers**: sizes, `userLevel`, `elements`, `level` and the increments
  (`fineincrement=".5"` becomes `0.5`). `beforeRam` is true or false.
- **Order is kept**, and nothing is merged: a ROM that builds on a base (`base`) only has
  what it changes, as in the XML.
- **Always a list of ROMs.** A file with a single `<rom>` and no `<roms>` around it still
  gives `"roms": [ ... ]`.
- **Comments** (`<!-- -->`) are left out. Text written straight inside a `<rom>`, like
  `DONE`, isn't a comment, so it's kept in `notes`.
- **One misspelling is read as meant:** one file has `<scalin>` for `<scaling>`. It's read
  as a scaling, in its place among the others.

### Every object and property

**ROM** (`<rom>`): `base` (string), `romId`, `notes` (list of strings), `tables` (always there).

**ROM ID** (`<romid>`), all strings, from its child elements: `xmlId`, `internalIdAddress`
(hex address of the ID in the .bin), `internalIdString` (the ID found there), `ecuId`,
`year`, `market`, `make`, `model`, `subModel`, `transmission`, `memModel`, `flashMethod`,
`fileSize` (e.g. `"512kb"`), `checksumModule` (e.g. `"subarudbw"`).

**Table** (`<table>`), which is also used for a table's axes, inside its `tables`:

| JSON              | XML                       | Type            | Notes |
|-------------------|---------------------------|-----------------|-------|
| `type`            | `type`                    | string          | `3D`, `2D`, `1D` (one value), `X Axis`, `Y Axis`, `Static X Axis`, `Static Y Axis` or `Switch`. |
| `name`, `category` | `name`, `category`       | string          | |
| `storageType`     | `storagetype`             | string          | `float`, `uint8`, `uint16`, `int8`, `int16`... |
| `endian`          | `endian`                  | string          | `big` or `little`. |
| `sizeX`, `sizeY`  | `sizex`, `sizey`          | number          | For a switch, `sizeY` is the number of bytes. |
| `userLevel`       | `userlevel`               | number          | 1 (everyone) to 5 (experts). |
| `logParam`        | `logparam`                | string          | The logger parameter with the same value, e.g. `"P8"`. |
| `storageAddress`  | `storageaddress`          | string          | Hex. |
| `beforeRam`       | `beforeram`               | true or false   | |
| `elements`, `level` | `elements`, `level`     | number          | |
| `address`, `units` | `address`, `units`       | string          | |
| `scalings`        | `<scaling>`               | list            | Usually one. |
| `description`     | `<description>`           | string          | |
| `tables`          | `<table>`                 | list of tables  | The axes. |
| `data`            | `<data>`                  | list of strings | A static axis's labels. |
| `states`          | `<state>`                 | list            | A switch's settings: `{ "name": "on", "data": "00 01" }`, data in hex bytes. |

**Scaling** (`<scaling>`): `name`, `units`, `expression` (stored number `x` to value),
`toByte` (`to_byte`: value `x` back to the stored number), `format` (e.g. `"0.00"`), all
strings; `fineIncrement` and `coarseIncrement`, numbers. A scaling may also have `min` and
`max`, numbers: the smallest and largest value RomTrace lets a value be set to. This tool
doesn't write them.

### Changes to the format

`formatVersion` goes up only for a change that could break a program reading the JSON: a
property renamed, removed or given a different type. Adding a new property doesn't change it,
so programs reading the JSON should ignore properties they don't know.

## Projects

| Project                   | What it is                                                |
|---------------------------|-----------------------------------------------------------|
| `RomDefsXmlToJson`        | The command-line tool.                                    |
| `RomDefsXmlToJson.Tests`  | xUnit tests, using the hand-written sample file.          |

| File                    | What it does                                                    |
|-------------------------|-----------------------------------------------------------------|
| `Program.cs`            | The command line.                                               |
| `RomDefinition.cs`      | The JSON format: one record per JSON object.                    |
| `RomXmlReader.cs`       | Reads a definition file into those records.                     |
| `ElementReader.cs`      | Keeps track of what was read, so nothing gets left out unnoticed. |
| `RomJson.cs`            | Writes the records as JSON, and reads them back.                |
| `JsonFormatter.cs`      | Indents the JSON, keeping short objects and lists on one line.  |

`ElementReader.cs` and `JsonFormatter.cs` are the same as in LoggerXmlToJson, apart from the
namespace and the exception type (each tool is kept self-contained). A fix to one should go
into the other too.

From this folder:

```
dotnet build RomDefsXmlToJson.slnx
dotnet test RomDefsXmlToJson.slnx
```
