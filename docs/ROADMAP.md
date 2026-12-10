# Roadmap

What's planned for RomTrace, what's being built, and what's done. The product manager keeps
this file; the architect adds the **Design** part of each entry. See AGENTS.md.

It starts from ROM editing: logging, profiles and plugins came before it, and aren't listed.

Each entry looks like this:

```
### Name of the feature

**The problem.** What the user is trying to do, and why.

**Done means.**
- Something the user can do or see, that a tester could check.

**Left out.** What waits for a later step.

**Questions.** Only the user's to answer, each with a recommendation, and the answer once given.

**Design.** (The architect's.) Which projects and files change, new messages, settings or
file formats, threads, and risks.
```

## In progress

### Check saving against real ROMs

Started 2026-12-07. It comes before "Compare and copy combined tables": there are release
packages now, combined tables add more ways to write the base table, and the check needs the
user's ROMs and almost no code.

**Progress (2026-12-10).** The opt-in test was run on 16 of the user's ROMs, with their
converted definitions. All 14 that had a definition are 32-bit, across several ECU families:
each opened with its checksums all good and, saved unchanged, matched the original byte for
byte. Two had no definition with their ID and were skipped. Still to do: a 16-bit ROM, and
changes made in RomRaider with a `.change.json` beside each, to compare with RomTrace's.

**The problem.** ROM saving has only been tested with a made-up ROM. Before anyone flashes a
ROM saved by RomTrace, it must be shown not to change a single byte it shouldn't, or break a
checksum, on real ROMs: a wrong ROM can hurt an engine.

**Done means.**
- At least one ROM from a 16-bit ECU and one from a 32-bit ECU are checked.
- For at least one real ROM of each 32-bit ECU family the user has, opening it says the
  checksums are all good.
- (Built.) A 16-bit ROM's checksums are never checked or fixed, as in RomRaider. Opening and
  saving one says: "Like RomRaider, RomTrace doesn't check or fix a 16-bit ECU's checksum.
  Your flashing tool must." It never says "no checksum table" or "its checksums couldn't be
  fixed".
- (Built.) A "Checksum Fix" table in a 16-bit definition is ignored (not fixed, and still
  shown read only, as today), and the message when the ROM is opened says so.
- Saved unchanged, each one's bytes match the original exactly (on a 32-bit ROM, when its
  checksums were good when it was opened).
- For each, a ROM saved with a change has only that table's bytes (and, on a 32-bit ROM, the
  checksum table's) different from the original.
- For each, the same one-cell change made in RomRaider and in RomTrace gives saved files that
  match byte for byte. (Only the right bytes differing doesn't catch a wrong value written
  into them: a wrong scaling, byte order or storage type.)
- A test, off unless switched on, reads the real ROMs from a folder outside the repository
  and checks that each one saved unchanged matches the original, and that each change
  matches the file RomRaider saved with it. It skips itself when the folder isn't set, and is
  run again after any change to saving.
- On the 16-bit ROM, what RomTrace says about its checksums when it's opened and saved is
  true, and the flashing tool accepts the saved file without saying a checksum is wrong.
- No real ROMs go in the repository. Real ROMs, their definitions and the results of the check
  (byte comparisons, notes, screenshots) stay outside the repository and the test data.
- This is done before anyone flashes a ROM saved by RomTrace.

**Questions.**
1. *Should RomTrace check or fix a 16-bit ECU's checksum?*
   **Answer:** "Yes, same as RomRaider": RomTrace never checks or fixes a 16-bit ECU's
   checksum, and never runs the 32-bit sum on one. A "Checksum Fix" table in a 16-bit
   definition is ignored, and RomTrace says so. The flashing tool must fix it.

The next ones must be answered before the opt-in test can be written. Every path and name in
them is made up: the user's real ones stay out of this file.

2. *Which folder holds the real ROMs and the files RomRaider saved?* It must be outside the
   repository, so nothing real can be committed by accident, for example
   `C:\repos\ExampleRoms`. Its path isn't written in this file: the test gets it from the
   variable in question 3. Recommendation: one folder with the original ROMs and the
   RomRaider-saved files together (named as in question 5), in subfolders by ECU family if
   wanted. The test only reads it, and writes only to a temporary folder.
   **Answer:** "As recommended": one folder outside the repository holds the original ROMs and
   the RomRaider-saved files together. The test only reads it.
3. *What is the environment variable called?* Recommendation: `ROMTRACE_REAL_ROMS`, holding
   the folder from question 2. The test skips itself when it isn't set or the folder isn't
   there.
   **Answer:** "As recommended": `ROMTRACE_REAL_ROMS`.
4. *How does the test find the ECU definitions for those ROMs?* RomTrace finds a definition by
   looking through one folder and its subfolders for `.json` files that have the ROM's ID
   (`RomDefinitionFinder.Find`), and the existing tests point it at a temporary folder. The
   test can call the same thing on a folder of the user's converted definitions, so nothing
   new is needed to find them. Recommendation: a second variable, `ROMTRACE_REAL_DEFS`, for
   that folder (outside the repository too; it may be the same folder as the ROMs'). The test
   never uses the ECU definitions folder from the user's Settings, as that would read their
   own `.romtrace` folder; if the variable isn't set it skips.
   **Answer:** "As recommended": a second variable, `ROMTRACE_REAL_DEFS`, names the folder of
   converted definitions. The test skips itself unless both are set, and never reads the
   `.romtrace` folder.
5. *What does the small file beside each RomRaider-saved file look like?* It names the
   original ROM, the table, the cell and the value typed. Recommendation: a JSON file with the
   same name as the RomRaider-saved file plus `.change.json`, which a person can write by hand
   and the code can read with the JSON reading it already has. One change per file: the user
   makes one file per one-cell change, as Done means asks. For example, beside
   `example-tune.bin` (saved by RomRaider) is `example-tune.bin.change.json`:
   ```json
   {
     "original": "example-original.bin",
     "table": "Example Base Timing",
     "part": "cells",
     "x": 3,
     "y": 5,
     "value": 14.5
   }
   ```
   `original` is the ROM RomRaider started from, in the same folder. `x` and `y` count from 1,
   from the top left as the grid shows them (x across, y down), and are how the code numbers
   cells too. A 2D table is one row, so it has `x` only. An axis cell has `"part": "xAxis"`
   (the one across the top) or `"part": "yAxis"` (the one down the side), with `x` or `y`
   counting along that axis. `value` is what was typed in RomRaider.
   **Answer:** "As recommended": JSON, one change per file, named after the RomRaider-saved
   file plus `.change.json`, as in the example (original, table, part of cells / xAxis / yAxis,
   x and y counting from 1 at the top left, a 2D table with x only, value as typed).
6. *Which checks go in the same opt-in test?* The 32-bit "checksums are all good on opening"
   check and the "only that table's bytes (and the checksum table's) differ" check need only
   the ROM and its definition, no RomRaider file. Recommendation: yes, one opt-in test that
   runs these on every ROM it finds, and the RomRaider comparison on each ROM that has a
   `.change.json`. A ROM without one still gets the others.
   **Answer:** "Yes": one opt-in test does every check.
7. *What should the test do with a ROM that has no definition, or a 32-bit one whose checksums
   weren't good when opened?* Recommendation: list it as skipped, with the file's name and the
   reason, and don't fail: Done means counts "saved unchanged matches" only for 32-bit ROMs
   whose checksums were good. The test never prints the car's details.
   **Answer:** "As recommended": a ROM with no definition, or a 32-bit ROM whose checksums
   were bad when opened, is listed as skipped with its file name and the reason, and doesn't
   fail the test.

**Design.** No new code is needed for the check itself, apart from the opt-in test in Done
means.

The 16-bit checksum rule is built (2026-11-24): a 16-bit ROM's checksums are never checked or
fixed, and it says so. The check confirms that's true: the flashing tool takes the saved
16-bit file. (Why not go by `checksumModule`: it's an EcuFlash field that RomRaider doesn't
use and most definitions leave out, so its absence doesn't mean "no checksum". The "Checksum
Fix" table is what RomRaider goes by, and the ECU's kind is the safety check on top.)

*The opt-in test.*
- It runs only when two environment variables name the folders of real ROMs
  (`ROMTRACE_REAL_ROMS`) and of their definitions (`ROMTRACE_REAL_DEFS`), both outside the
  repository, and skips itself otherwise.
- Beside each file saved by RomRaider is a small file the user writes, kept outside the
  repository too, naming the table, the cell and the value typed. The test makes the same
  change in RomTrace and compares the two saved files byte for byte.
- It writes its own saved files to a temporary folder, never into the ROM folder.
- RomRaider may round a typed value to a different stored value than RomTrace does, so a
  mismatch is looked into first, not taken as a RomTrace bug straight away.
- It's the one exception to "tests run without the user's own files". As it's skipped unless
  switched on, `dotnet test` still runs with no user files.

## Planned

### Try the file windows on a real Mac and a real Linux desktop

**The problem.** The macOS and Linux Open, Save and folder windows were built and committed
(2026-11-14), but have only been tested in code, never on a real Mac or a real Linux desktop.
Someone opening or saving a ROM there must get the computer's own window, or a plain way to
type the path.

**Done means.**
- On a real Mac, from a release package: **Open ROM...**, **Save as...**, **Compare with...**
  and **Browse...** in Settings each show the Mac's own window, and what's picked is used.
- On Ubuntu with GNOME, from the Linux release package: the same, through the desktop's own
  windows.
- Cancelling a window leaves everything as it was, with no error.
- Saving over a file that's there: if the window asks to replace it, RomTrace still doesn't
  overwrite it, and says so.
- Started over SSH, or on Linux with no desktop or no file chooser portal, RomTrace asks for
  the path to be typed, and its application log says why.
- What was found (which systems and versions were tried) is noted in this entry; anything
  that doesn't work becomes a fix.

**Left out.** Other Linux desktops, like KDE; the other kind of Mac (Intel or Apple Silicon)
from the one the user has.

**Questions.**
1. *Which Mac and which Linux desktop can you try it on?* Recommendation: one Mac (whichever
   you have) and one Linux desktop, Ubuntu with GNOME being the most common.
   **Answer:** One Mac, whichever the user has, and Ubuntu with GNOME.

## Done

### Log files: never overwrite, always close

Done 2026-12-10 (commit 3d6ec63). From the auditor's check of the CSV logging. Checked against
the diff and tests: full suite 1236 passed, 1 skipped (the opt-in real-ROM one), no warnings;
the auditor's two findings are fixed on Windows, Linux and macOS; senior review ready.

**The problem.** Two small risks in how a log file is created. (a) Between checking that a log
file name is free and creating it, another program could create a file with that name, and
`StreamWriter` would empty it. (b) If `CsvLogWriter`'s constructor fails after the file is
open (for example, writing the header fails), the file stays open.

**Done means** (all checked against the code and tests).
- A log file is opened with `FileMode.CreateNew`, so it can never replace a file that's there;
  if the name was taken in the meantime, the next number is tried. A test makes the name
  appear between the check and the creation, and the other file is untouched.
- If the constructor fails after the file is open, the file is closed, so it can be deleted or
  opened at once. A test with a stream whose header write fails checks it's disposed.
- Logging works as before otherwise: same names, messages and file contents.

**Beyond what was asked.** If setting up fails, the empty file is deleted, and if closing fails
too, the first error is the one shown. After 10 names taken in a row, logging stops with a
plain message instead of looping.

### Simplifications from a fresh architecture review

Done 2026-12-10 (started 2026-12-10). Built in the order 1 and 5, 2, 3, 4, 6, one commit
each (the repeats of item 5 went in with the split of item 1). Checked against the commits;
the senior developer reviewed each, the auditor item 3. Tests: 1229 passed, 1 skipped (the
opt-in real-ROM one), no warnings. The typed-value boxes (item 6) have not been tried in a
browser yet, so that is still to be tried by hand with the simulator.

**The problem.** Some files have grown too big and one thing has three names, so a new
developer struggles to follow the code. The architect's fresh review found six small
simplifications, listed in the Design below.

**Done means.**
- Each of the six changes in the Design is made, one commit each.
- No change in behaviour, messages (word for word) or file formats, including
  `table-stacks.json`, which still reads and writes as before.
- All tests pass with no build warnings; renames in the tests are the only test changes
  (plus the one test for reading the old file format, if none exists).
- On the page, typing a value in a combined table's box, Enter, Use, and tabbing past Use
  still behave as before (tried with the simulator).
- The README is still right, or updated if a name it uses changed.

**Questions.**
1. *Should the rename (item 2, recipes) be done?* Recommendation: yes.
   **Answer:** Yes. Decided by the lead on the user's standing instruction not to be asked
   questions.

**Design.** A fresh review of `src/` for simplicity (2026-12-10). On the whole the code is in
good shape: no dead code (every method and page function is used), no needless layers or
interfaces, comments explain why and stay about their own code, and the page has no
duplicated helpers. What a junior developer would struggle with is mostly a few files that
have grown too big, and one confusing name. Each change below moves or renames code only,
with no change in behaviour, messages or file formats; each is one developer pass and one
commit, and the existing tests must pass unchanged (apart from renames). Most valuable first.
Items 1 and 5 both change `RomSession.cs`, so they go one after the other.

1. **Split `RomSession.cs` (1,500 lines) into three files by topic.** C#. As a `partial`
   class: `RomSession.cs` keeps the state, `RunAsync`/`RunCommand`, open, save as, edits,
   undo and sending; `RomSession.CombinedTables.cs` takes the recipes (`WorkOutRecipes` to
   `CloseOpenTableIfItCantBeShown`), check/save/remove and typed values (`SetTypedValue` to
   `FindBoxIn`); `RomSession.Compare.cs` takes `OpenCompare`, `CopyFromCompare`,
   `CompareToCopyFrom` and `CopyCombinedFromCompare`. Simpler: each file is one subject a
   junior can read end to end, while the state and the one lock stay in one place (pulling
   them out into classes of their own would mean passing `_status`, `_openTable` and the
   ROM around, which is harder to follow). Methods are moved, not changed. Risk: low.
2. **Call recipes what they are.** C#. `TableStack` → `Recipe`, `TablePart` → `RecipePart`,
   `TableStacks` → `Recipes`, and `stack`/`stacks` variables → `recipe`/`recipes`
   (`RomTrace.RomEditor`, `Program.cs`, the tests). Today one thing has three names (stack,
   recipe, combined table), and `RomSession` keeps `List<TableStack> _recipes`. The file
   name `table-stacks.json` and its JSON fields (`stacks`, `advance`, ...) must **not**
   change: the private records that read and write it (`StacksFile`, `StackInFile`,
   `StacksFileToWrite`, ...) keep their names, and add a test first if none reads a file in
   the old format with `advance`, so the rename can't break reading it. Risk: low (the
   compiler finds every use).
3. **Move CSV logging out of `LoggerSession.cs` (1,700 lines).** C#. A small class in
   `RomTrace.Session` (e.g. `CsvLogging`) owns `_logLock`, the open `CsvLogWriter`, its path
   and row count, the file naming (`romtrace-<stamp>[-n].csv`) and the `CreateLogFile` test
   hook: `Start(folder, parameters)` returns the path, `Write(row)` returns the
   `IOException` if one happened (and closes the file), `Stop()` says how many rows went
   where and whether it closed cleanly. `LoggerSession` keeps `_logWanted`, the status
   sentences, `SendError` and `LoggingFailedAsync`. Simpler: the one lock shared with the
   reader's thread is then inside one short class, with nothing else touching it (today the
   row count and path are also read outside the lock in `StopLogFile`, which only a careful
   reader notices). Threads: `Write` runs on the reader's thread, `Start`/`Stop` under the
   gate, exactly as now. Risk: medium (threads); `LoggerSessionTests`' logging tests must
   pass unchanged apart from where the hook lives.
4. **Split `CombinedTable.cs` (830 lines).** C#. Move the static finding and lining up
   (`FindAll`, `Make`, `WhyTheBaseIsMissing`, `WhyTheNameIsTaken`, `LineUpParts` and the
   checks after it, down to `AxisWords`) into a static class `CombinedTableFinder` in its own
   file. `CombinedTable` keeps what a combined table is and how its values are worked out
   (`ShownAs`, `Totals`, `NumbersAlong`, ...). Simpler: half the file is "can this recipe be
   made on this ROM, and if not why", which has nothing to do with the instance below it.
   Risk: low (a move; callers in `ComparedRom`, `CombinedTableBuilder`, `RomSession`,
   `TypedValues.cs` and the tests change name only).
5. **Small repeats in `RomSession`.** C#. (a) `Open` and `OpenCompare` start with the same
   six lines (pick the path, read, show busy, find the definition): one method returning the
   path and the `LoadedRom`, or null if cancelled. (b) The `combinedNumber` check is written
   twice (`TargetOf`, `CopyCombinedFromCompare`) and "pick the cells first" three times: one
   helper each, taking the end of the sentence ("nothing was changed"/"nothing was copied")
   so every message stays word for word. (c) `ReadRecipesAgainAsync` is only called by
   tests, but its comment reads as if RomTrace calls it when the recipes change: say "For
   tests" as `LoggerSession`'s test hooks do. Risk: low.
6. **Move a combined table's typed-value boxes out of `romTable.js` (880 lines).** Page.
   `showTypedValues`, `makeTypedBoxes`, `describeRange`, `sendTypedValue`,
   `putBackValueInUse` and their two variables go to `romTypedValues.js`, exporting one
   function that takes the table message and the function that sends a change.
   `romTable.js` is then only the grid: drawing, selecting and changing values. Name the
   export apart from `romCombinedBuilder.js`'s own `showTypedValues` (a read-only list),
   e.g. `showTypedValueBoxes`. Risk: low; try by hand with the simulator that typing an IAM,
   Enter, Use, and tabbing past Use still behave as before.

Left as they are, on purpose: `TableCopier.cs` (250 lines, already one job and plain),
`romCombinedBuilder.js` (long, but in clear sections and only DOM building), `ComparedRom.cs`,
`ClientHub.cs` and `Program.cs`.

### Compare and copy combined tables

Done 2026-12-10 (started 2026-12-10, in two steps: comparing, then copying). Checked against
the code and the tests; the page has never been run in a browser, so it is still to be tried
by hand (QA wrote the steps).

**The problem.** Combined tables (like total timing) are what the ECU really uses, so they're
what a tuner most wants to compare with another ROM, such as a known good one or a customer's
earlier tune. Before, **Compare with...** skipped them: they were never marked as different
and couldn't be copied from the other ROM.

**Done means** (all checked against the code and tests).
- With another ROM open in **Compare with...**, its combined tables are worked out the same
  way, at the same typed values as this ROM, and matched by name.
- A combined table that differs has the purple dot, mark and hover; **Different only** and the
  count include them. **Their table** shows the other ROM's, scrolling together. Changing a
  typed value changes both, and the marks follow.
- A 16-bit ROM can be compared with a 32-bit one, and copied from. A line above every table
  says the kinds differ, or that one's kind can't be told. The IAM is the same share on both.
- When the other ROM's combined table is made from other tables, the line says which.
- Copying a selection or the whole combined table changes only this ROM's base table, as one
  step for Undo, and the message says "Only <base> was changed; the totals match at <typed
  values>." **Onto this table's axes** and **Exactly** work as for other tables; axes go to the
  base table, and a selection of axes is refused, naming the base.
- A combined table the other ROM can't work out is faded, with the reason on hover and above
  the table, and can't be copied from.
- A value the base can't store becomes the nearest it can; a cell where the parts multiply by
  less than 0.1 is left, and the status counts them.

**Left out.**
- Copying the other parts through the combined table: they can still be copied on their own,
  so the totals match only at the typed values shown.

**Known small gaps.**
- Boxes only the other ROM's table needs (typed values this ROM's table hasn't got) aren't
  labelled as the other ROM's.
- A typed value past both ROMs' axis ends names the axis twice, without saying which ROM.
- Not tried in a browser yet.

**Key facts.** Questions answered: copying changes only this ROM's base table (the other
parts stay, and the message says so); a 16-bit ROM can be compared with a 32-bit one. Built
in two commits: comparing (marks, **Their table**, the compare line), then copying.

### Combine tables to see them work together

Done 2026-12-10 (started 2026-11-24).

**The problem.** The user wants to see what the ECU really uses, not one stored table: base
timing with the knock advance × IAM, but also fuel, MAF and others with the compensations the
ECU applies on top. Before, combined tables could only be made by hand-writing
`table-stacks.json`, only as base + advance × IAM, and often didn't show at all.

**Done means** (all checked against the code).
- The **Combined** category is at the top of the table list whenever a ROM is open, with
  **New combined table...**, whatever the filters hide.
- The builder, on the page, makes a combined table from a base and any number of parts, each
  **Add**, **Add × a value**, **Add as a percentage** or **Multiply by**, applied in order. It
  previews the result and says what each part follows. Saving keeps it for all ROMs on this
  computer, in `table-stacks.json` (written safely, a `.bak` kept of a hand-written file, never
  over one that can't be read). **Change...** and **Remove...** work on open or faded ones;
  built-in ones can't be removed, and the user's copy of one can.
- A combined table this ROM can't work out is listed faded, with the reason, if its base is here.
- An axis a part has that the base hasn't gets a typed box (coolant, gear and so on), and the
  IAM box takes 0 to 16 on a 16-bit ECU and 0 to 1 otherwise, kept as one share across ROMs. A
  "Shown at" line, the hover (each part's share), the **i** text and the changed marks work from
  all parts.
- Typing into a combined table changes the base, in one Undo step; a cell where the parts
  multiply by less than 0.1 is left and counted in the status.
- Problems in the builder (same table twice, switch, shared place in the ROM, no values to work
  with, no folder to save to) get plain messages. The README covers it.

**Left out.**
- Formulas typed in; built-in recipes beyond Subaru's two timing ones, and a 16-bit one.
- Taking the box values from the log; choosing which table typing changes; showing one part
  alone; keeping combined tables with each ROM; saving them into the ROM.
- Comparing and copying combined tables: see "Compare and copy combined tables".
- Joining a part's IAM axis with the IAM box.

**Key facts.** The file is `table-stacks.json`, `formatVersion` 2, with parts in the `way`s
`add`, `addTimes`, `percent` and `multiply`, applied left to right; version 1 files are still
read. The ECU's kind comes from the definition's `memModel` only. Each cell's total is
`base × Factor + Added`, which is what editing works back through. Built in steps: IAM and ECU
kind, parts, typed values on the page, the back end for the builder, the builder page, and a
change from "percentage" to "factor" for multiply.

### The Analyze page

Done 2026-11-15 (built 2026-11-09; fixes and made easier to use up to 2026-11-15).

**The problem.** After a drive or a day of pulls, the user wants to look back through a log:
find the pulls, the knocks and the boost spikes, and see where in the rpm and load they
happened, without scrolling through a CSV file.

**Done means.**
- The **Analyze** page lists the logs in the log folder, newest first, with when each was
  written, how long it runs and how big it is. One too big to read (over 10 MB) is greyed out.
- Picking one lists its pulls, knocks and boost spikes, and shows its top boost, peak rpm,
  worst knock correction, and how many knocks and pulls it has. Clicking the top boost, peak
  rpm or worst knock correction shows where it happened.
- **Timeline**: the values on one time axis; hover to read, scroll to zoom, drag to move,
  values added or removed at the top. Clicking a place offers to play the log from there on
  the ROM table.
- **Grid**: rows sorted into cells by two values (engine speed and load to begin with),
  showing the average, lowest or highest of a third, or the number of samples; only above a
  throttle opening, or with a warm engine, if wanted. Cells with fewer than 5 samples are
  faded. Clicking a cell marks on the timeline when the log was in it.
- **Compare pulls**: two pulls drawn over each other, lined up by engine speed.
- Clicking a pull, knock or spike shows it in every view.
- It works without `logger.json`; only playing from the timeline needs it.

**Left out.**
- It hasn't been tried with the user's own real logs yet, only with made-up ones and the
  simulator. Whether the pull, knock and spike rules find what the user would call a pull,
  a knock or a spike is still to be checked.
- Logs over 10 MB.

### ROM editing

Done 2026-10-30 (built 2026-10-29 and 2026-10-30; fixes up to 2026-11-14).

**The problem.** The user wants to tune the car's ROM in RomTrace, not only log it: open a ROM,
change its tables, save a new ROM to flash with another tool, and see on the table where the
car is, live or from logs, so they know which cells to change.

**Done means.**
- The RomDefsXmlToJson tool converts RomRaider's ECU definitions to JSON, in the ECU
  definitions folder (set in Settings). No real definitions are in the repository.
- **Open ROM...** opens a `.bin` or `.hex` from anywhere, finds its definition by the ID in
  the ROM (with the definitions it's based on), and shows the car and whether its checksums
  are good. A definition in a newer format than RomTrace reads is refused.
- A ROM with no matching definition says "None of the definitions in <folder> has this ROM's
  ID." (It can't name the ID, as where the ID is depends on the definition.) A missing
  definitions folder, or one with no .json files, gets a plain message too.
- Tables are listed by category, with **Search tables** and **Modified only**; 3D tables are
  a grid, 2D tables a row, switches a set of buttons. The **i** button says what a table is for.
- Values can be typed, stepped by the small or big step, set, added to or multiplied
  (keys, buttons or the right-click menu), and copied and pasted, also to and from Excel.
  Axes too, when the definition allows it. Undo and redo. A value never goes beyond what the
  ROM can store.
- Changed values are bold with a mark; hovering shows what they were.
- **Save as...** fixes the Subaru checksums and always writes a new file; the opened ROM is
  never overwritten, and the saved file is on the disk before RomTrace says it's saved.
  Opening another ROM or quitting asks first if changes aren't saved.
- Opening a table ticks the logger values its axes follow, in the table's units, once.
- With live values coming in, the table shows where the car is (a ring on the nearest cell
  and a fading line), a heat map, knock marks with the values at each knock, and the latest
  values in tiles below the table. **Reset heat map and knocks** starts them again.
- The **Replay** tab plays logs on the open table: play and pause, half speed to 8 times, a
  slider; several logs add up in the heat map and knock marks. Up to 10 MB of logs.
- **Compare with...** opens a second ROM, read only. Tables are matched by name, the ones
  that differ are marked, and the other table can be shown beside or below. A selection or a
  whole table can be copied across exactly, or onto this table's axes.
- **Graphs** draws a line for each row and column beside the grid.
- **Combined** tables show total timing (base + advance × IAM), built in for Subaru and
  addable in `table-stacks.json`. Changing the total changes the base table.

**Left out.**
- Flashing a ROM to the car. RomTrace only saves a file.
- A list of ROMs from a ROM folder set in Settings, as first planned. **Open ROM...** opens
  one from anywhere in the computer's file window instead. The user agreed to leave it out.
- Comparing and copying combined tables. Done since: see "Compare and copy combined tables".
- The check against real ROMs hasn't been done yet: see "Check saving against real ROMs"
  under In progress. Tested only with a made-up ROM so far.
