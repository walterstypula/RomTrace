# PracticeRom

A command-line tool that writes a made-up ROM with a RomTrace patch in it, its definition and
its patch data file, for trying RomTrace without a car or a real ROM. Built on .NET 10.

It's a supporting tool, kept apart from the app: it has its own solution, `PracticeRom.slnx`,
and isn't part of `RomTrace.slnx`.

**Never flash it to a car.** There's no working engine program in it.

## Running it

From this folder:

```
dotnet run --project PracticeRom -- path\to\folder
```

It makes the folder if it isn't there, and writes three files in it:

- `practice-rom.bin`: the ROM, 64 KB.
- `practice-rom.json`: its definition, in RomTrace's JSON format.
- `2F12785206.json`: its patch data file, which RomTrace needs to make a new patch for it.

It never writes over a file: if one of them is there already, it says so and writes nothing.

To open the ROM in RomTrace, put `practice-rom.json` in your ECU definitions folder, or pick the
folder you gave as the ECU definitions folder in Settings. To make a patch, put `2F12785206.json` in
`.romtrace/patch-data` in your home folder.

Connect to the Simulator after making a patch, or disconnect and connect again: it's filled from the
open ROM when it connects.

## What's in it

Everything is made up, except the ROM ID: that's the one RomTrace's Simulator gives on connecting,
so the Simulator can stand in for a car with this ROM.

| Table             | Values             | In the patch |
|-------------------|--------------------|--------------|
| `Practice Timing` | 15, one byte each  | Yes          |
| `Practice Fuel`   | 12, two bytes each | Yes          |
| `Practice Boost`  | 8 floats           | Yes          |
| `Practice Idle`   | 4, one byte each   | No           |

The patch is only its record, which says where the three tables' copies would be in the ECU's
RAM, and the three pointers it changed. One that RomTrace makes has its machine code too, and can
cover `Practice Idle`. The ROM has what RomTrace looks for to make it: a pointer to a description of
each table, and the two functions a patch changes. They're short, but whole: RomTrace runs them to check
a patch before it makes one. A practice ROM made before RomTrace did that has only their first bytes, and no
patch can be made for it: delete the three files and run the tool again.

Each time the tool runs, the patch gets a new random number, so two practice ROMs are two different
patches.

The ROM has no checksums, and its definition has no checksum table, so RomTrace says it didn't
check or fix them.

## Projects

| Project             | What it is                                                         |
|---------------------|--------------------------------------------------------------------|
| `PracticeRom`       | The command-line tool. Uses RomTrace.PatchRecord and RomTrace.Profiles. |
| `PracticeRom.Tests` | xUnit tests. They open the ROM with RomTrace's own ROM editor.     |

| File                | What it does                                                       |
|---------------------|--------------------------------------------------------------------|
| `Program.cs`        | The command line.                                                  |
| `RomLayout.cs`      | Where everything is in the ROM.                                    |
| `RomBuilder.cs`     | Makes the ROM's bytes: the tables, the pointers and the record.    |
| `PatchDataText.cs`  | The patch data file's text.                                        |
| `DefinitionText.cs` | The definition's text.                                             |

From this folder:

```
dotnet build PracticeRom.slnx
dotnet test PracticeRom.slnx
```
