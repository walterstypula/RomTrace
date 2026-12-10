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

### Compare and copy combined tables

**The problem.** Combined tables (like total timing) are what the ECU really uses, so they're
what a tuner most wants to compare with another ROM, such as a known good one or a customer's
earlier tune. Today **Compare with...** skips them: they're never marked as different and
can't be copied from the other ROM.

**Done means.**
- With another ROM open in **Compare with...**, its combined tables are worked out the same
  way (its own tables, with every part, at the same typed values as this ROM: IAM, coolant
  and so on), and matched by name.
- A combined table that differs has a purple dot in the list, its values that differ have the
  purple mark, and hovering shows the other ROM's value, as for any table. **Different only**
  and the count of tables that differ include them.
- **Their table** shows the other ROM's combined table beside or below, scrolling together.
- Changing a typed value (IAM, coolant and so on) changes both ROMs' combined tables, and the
  marks follow.
- A 16-bit ROM can be compared with a 32-bit one, and copied from. A line above the table
  always says the kinds differ, for every table ("<file> is for a 32-bit ECU; this ROM is for
  a 16-bit one."), and also when RomTrace can't tell one's kind. The IAM is the same share on
  both, each on its own scale: 16 on the 16-bit ROM is 1 on the 32-bit one.
- When the other ROM's combined table is made from other tables (another name from the
  recipe's list), the line above the table says which.
- Copying a selection or the whole combined table changes only this ROM's base (the first
  table) so the total is the other ROM's total at the typed values shown, as one step for
  Undo. This ROM's other parts stay as they are, and the copy message says so: "Only <base
  table> was changed; the totals match at <typed values>." **Onto this table's axes** and
  **Exactly** work as for other tables; axes go to the base table.
- A combined table the other ROM can't work out (it hasn't got the tables, or the axes don't
  line up) is shown faded, like a table it hasn't got, with "<file> can't work this out" and
  the reason on hover and above the table, and can't be copied from. This looks different from
  a combined table this ROM can't work out.
- Copying a selection of the axes is refused: "These axes are <base>'s. Copy them there."
- A value the base table can't store becomes the nearest one it can, as with any edit. A cell
  where the parts multiply by less than 0.1 is left as it is, and the status says so: "<n>
  values couldn't be changed: the parts multiply them by less than 0.1 there."

**Left out.**
- Copying the other parts through the combined table: they can still be copied on their own.
  So where the two ROMs' other parts differ, the totals match only at the typed values shown.

**Questions.**
1. *When you copy total timing from the other ROM, should it change only your base table (so
   your total matches theirs, at the IAM shown), or copy both their base and their advance?*
   Only the base keeps it like typing into a combined table, and the total matches at that
   IAM; but if the two ROMs' advance tables differ, the totals will drift apart at other IAMs.
   Copying both parts gives the same timing at every IAM, but changes two tables at once.
   Recommendation: only the base, as it works like the rest of the combined table, and say in
   the copy message that the advance stays as it is; the advance can be copied on its own.
   **Answer:** Only your base. Your other parts stay as they are, and the copy message says
   so. With many parts, the totals match at the typed values shown.
2. *Can a 16-bit ROM be compared with, and copied from, a 32-bit one?*
   **Answer:** Yes. A line always says the kinds differ, and typed values match as the same
   share (16 there is 1 here).

**Design.** Built on the finished "Combine tables to see them work together" (under Done), on
its `(Factor, Added)` editing and typed values.

*What changes.* RomTrace.RomEditor: `ComparedRom.cs`, `TableCopier.cs`, `RomSession.cs`,
`TableMessages.cs`, `RomMessages.cs`. The page: `romCompare.js` (no longer skips combined
tables), `romTable.js` (the copy message). The README's compare paragraph.

*Their combined tables.* When a ROM is opened to compare with, and whenever the recipes
change, its combined tables are worked out from the same recipes with the same code, and kept
in `ComparedRom`. Matched by name. They use RomSession's one list of typed values, so the two
ROMs are always worked out at the same values; a box only the other ROM needs (its part has a
typed axis this ROM's hasn't) gets a box too. Their totals are worked out again with each
state, like any compare status.

*Marks and messages.* No new message types.
- `RomTableInfo.Compare` for a combined table: `same`, `differs` or `missing`, as for tables:
  `missing` when the other ROM can't work it out. Same means the same shape, the base axes the
  same (`SameAxis`), and every total shown the same in this ROM's base scaling.
- `RomTableMessage.Compare` for a combined table is a `CompareTableInfo` of their totals on
  their base's axes, with `Different` cell by cell, so the purple marks, hover, **Their table**
  and **Different only** work unchanged. It gets one new field, `CombinedFrom`: the tables they
  used, when they aren't the ones this ROM uses (a recipe can pick another name from its list),
  shown in the compare line.
- New `RomTableMessage.CompareProblem`: the reason the other ROM can't work it out, for the
  compare line ("<file> can't work this out: <reason>"). The reason is one of the sentences
  under *Reasons* in "Combine tables to see them work together", said of the other ROM.
- In the table list, a combined table the other ROM can't work out has today's `missing` look,
  not the "can't be worked out" look this ROM's own faded entries have, and its hover says
  "<file> can't work this out". A combined table can be both: faded here is what shows.
- In a cell's hover, the other ROM's total comes after the breakdown and "Was ...", before the
  knocks, as that entry's *Messages* say.

*Copying.* `rom.copyFromCompare` and `rom.copyTableFromCompare` work on a combined table:
- The values wanted are their totals: exactly, index by index (same shape only); onto this
  table's axes, interpolated at this base's axis labels from their totals on their base's axes.
  `TableCopier.PlanCells` takes their values as a list rather than reading their table, so both
  kinds of table share it.
- Then this ROM's base is planned through its `(Factor, Added)`, as for typing. A part that
  multiplies by less than 0.1 there leaves the cell as it is, and counts as unreachable.
- **Exactly** with the whole table takes their base's axes into this base, as for a table.
  This ROM's parts are looked up at the base's axis values, so the cells must be planned for
  the new axes. Without touching the ROM: plan the axis edits, turn them into the axis labels
  they'll write (as stored, so rounded and clamped), and work this ROM's `(Factor, Added)` out
  at those labels (`CombinedTable` takes the base's axis labels as a parameter). Then plan the
  cells through them, and make one `rom.Apply` with the axes and cells together: one Undo
  step, and nothing applied and undone on the way.
- Copying a selection of axis values is refused, as typing into them is: "These axes are
  <base>'s. Copy them there."
- `CompareNumber` and `CombinedNumber` are both checked.
- Status: "From <file>: Changed <n> values. Only <base> was changed; the totals match at
  <typed values>." With no typed values, "...; the totals match theirs." Then clamped and
  unreachable counts, as for any edit.

*Threads.* All on RomSession's command thread, under `_gate`. Working out every combined table
on both ROMs after each command is a few small tables and is quick; work each one out once
per state, not once per use.

*Order.* Back end first, then the page; two commits:
1. Marks, **Their table** and the compare line (read only).
2. Copying, with the copy message.

*Risks.*
- **A total that matches only at the values shown.** Where the two ROMs' parts differ, the
  base takes the difference, and the totals part again at any other IAM, coolant and so on.
  The copy message says so every time; the base table's changed marks show what was written.
- **Their recipe picking other tables.** On a ROM from another definition, a recipe can pick
  another name from its list. `CombinedFrom` says so, so the user isn't comparing two different
  things without knowing.
- **Units.** Their values are shown and compared in this ROM's base scaling, as for tables.
  Their parts' axes are lined up with their own base, in their own units.
- **A 16-bit ROM against a 32-bit one.** Allowed, copying too. The IAM is kept as the share, so
  both ROMs are worked out at the same share, each on its own scale (16 here is 1 there).
  Their combined tables use the other ROM's own kind, worked out when it's opened. When the two
  kinds differ (or one can't be told), the compare line always says so, for every table, not
  only combined ones ("<file> is for a 32-bit ECU; this ROM is for a 16-bit one."), as tables
  of the same name can be stored and scaled differently on the two. `CompareRomInfo` gets
  `EcuKind`, as `OpenRomInfo` does. This line isn't only for combined tables, so it can be
  built first, with the IAM fix.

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

### Simplifications from a fresh architecture review

**The problem.** An architecture review suggested small simplifications to the code, to keep
it easy to read. They were never made, and aren't written down in the repository or the
commit history, so they can't be planned yet. After "Check saving against real ROMs", the
architect does a fresh review for simplicity, and this entry is planned from that.

**Done means.**
- Each simplification is made with no change in behaviour, and all the tests pass.
- (The list is filled in from the architect's fresh review.)

**Questions.**
1. *Do you still want the six simplifications, and what were they?* I couldn't find them in
   the repository or in `git log`. Recommendation: if you have the review's list, add it here
   and do them as one small change each, after "Check saving against real ROMs"; if not, ask
   the architect for a fresh review of the code and plan from that.
   **Answer:** Keep this entry as a placeholder. After the real-ROM check, the architect does
   a fresh review for simplicity, and the plan comes from that.

## Done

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
- Comparing and copying combined tables. Now planned: see "Compare and copy combined tables"
  under Planned.
- The check against real ROMs hasn't been done yet: see "Check saving against real ROMs"
  under In progress. Tested only with a made-up ROM so far.
