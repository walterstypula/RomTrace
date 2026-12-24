# PatchDataFinder

A command-line tool that looks through a 32-bit ECU's ROM and drafts its **patch data file**, which
RomTrace needs to make a live tuning patch for that ROM. Built on .NET 10.

It's a supporting tool, kept apart from the app: it has its own solution, `PatchDataFinder.slnx`,
and isn't part of `RomTrace.slnx`.

**What it makes is a draft.** A patch with one wrong thing in it can stop the engine, or leave a car that
won't start. Do everything under [What to check](#what-to-check) before you flash anything.

## Running it

You need the ROM, a folder with definitions (RomTrace's JSON, EcuFlash's or RomRaider's), and the ROM ID the
ECU gives on connecting: 10 hex digits. From this folder:

```
dotnet run --project PatchDataFinder -- path\to\rom.bin path\to\definitions 0102030405 path\to\output
```

It writes one file in the output folder, named after the ID text in the ROM, like `MADEUP01.json`. To use it,
put it in `.romtrace/patch-data` in your home folder.

It only reads the ROM, and never writes over a file. If it doesn't find exactly one match
for each function, or no free ROM, free RAM or table at all, it says what's missing and writes nothing.

## What it looks for

- **The tables** that are safe to tune live, from a fixed list of names: timing, AVCS, MAF, injectors,
  fueling, boost and wastegate. It never offers fuel cuts, rev or boost limits, knock detection or throttle.
  For each it finds every place the program gets the table's address from. It leaves one out, and says why,
  if the program also seems to get to it another way.
- **The two functions** a patch changes: the one that clears the RAM at start-up, and the one that writes a
  block to RAM over SSM. It knows them by the instructions they start with.
- **Free ROM**: the longest part that's all `FF`.
- **Free RAM**: the longest part that the start-up function clears and that the tool finds no address of in
  the program. It takes the last half of that, and stays away from the stack. Where the stack is comes from the
  ECU's boot program, so it needs a full read of the ECU: some ROM files leave that part out.

It doesn't work for every 32-bit ROM:

- The oldest ones (2004) can have no empty ROM left.
- ECUs from 2008 on have another block write function, which the patch can't change yet.

## What to check

- **Free RAM is a guess.** The program can work out an address in ways the tool doesn't see. Log it on
  the unpatched car, in all kinds of driving. If it ever changes, pick another part.
- **The two functions.** How a function starts doesn't prove what it does. Read the code of both.
- **Tables left out.** If one goes with another, like the failsafe fueling table, the engine may use that one at
  times, with the ROM's values. The other isn't picked then.
- **The tables.** Check that each is the one its name says. The tool trusts the definition. It also can't see a
  program that gets to a table by counting on from another table's description, or reads something else by
  counting on from this one. That matters most for a single value, like the injector flow scaling.
- The list "Check by hand before the first flash" in [RomTrace's live tuning guide](../../docs/LIVE-TUNING.md#step-3-check-by-hand-before-the-first-flash).

## Projects

| Project                 | What it is                                                             |
|-------------------------|------------------------------------------------------------------------|
| `PatchDataFinder`       | The command-line tool. Uses RomTrace's definition readers and patch maker. |
| `PatchDataFinder.Tests` | xUnit tests, on a made-up ROM. One makes a patch from the draft.       |

| File                 | What it does                                                     |
|----------------------|------------------------------------------------------------------|
| `Program.cs`         | The command line, and what it says.                              |
| `Draft.cs`           | Puts together what was found, and what's missing.                |
| `DraftText.cs`       | The patch data file's text.                                      |
| `KnownTables.cs`     | The only tables that can be in a draft.                          |
| `TableFinder.cs`     | Finds where the program gets each table's address from.          |
| `FunctionFinder.cs`  | Finds the two functions.                                         |
| `FreeSpaceFinder.cs` | Finds the free ROM and RAM.                                      |
| `Rom.cs`             | The ROM's bytes, and the ways they're looked through.            |

From this folder:

```
dotnet build PatchDataFinder.slnx
dotnet test PatchDataFinder.slnx
```
