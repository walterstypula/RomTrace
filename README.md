# RomTrace

A small app that shows live data from a Subaru ECU over SSM (Subaru Select Monitor), and can
save it to CSV. It runs on Windows, macOS and Linux. Built on .NET 10.

RomTrace is a small web server on your own computer, and its window is a page in your
browser. Only your computer can reach it.

## Running it

Open `RomTrace.slnx` in Visual Studio and run **RomTrace.Web**, or:

```
dotnet run --project src/RomTrace.Web
```

It opens `http://localhost:5280/` in your browser (`dotnet run --project src/RomTrace.Web -- --no-browser` stops that). Running it
again while it's running just opens the page. The **Off** button at the bottom of the rail on the left of the page, or
Ctrl+C, stops it.

On Windows it's 32-bit (see [Cables](#cables)), so it needs the **x86** .NET 10 Runtime
(ASP.NET Core). On macOS and Linux it runs as usual. Or use a
[release package](#release-packages), which needs no .NET installed.

It also needs `logger.json`, the list of everything the ECU can log, which isn't included
here. Make it from RomRaider's logger definitions (see [Credits](#credits)) with the
LoggerXmlToJson tool, and put it in `.romtrace` in your home folder, or in another folder
you add in [Settings](#settings).

No car? Pick one of the **Simulator** drives in the Cable list. It pretends to be an ECU on
that drive, round and round:

- **around town**: idle, pulling away, a full-throttle pull in third (with a little knock),
  cruising, coasting and stopping, about a minute.
- **4th gear pulls**: full throttle in fourth from 2500 to 6700 rpm, with no knock.
- **4th gear pulls with knock**: the same, with knock around 3700 rpm and more above 5000.
- **4th gear part-throttle pulls**: two-thirds throttle, about half the boost.
- **3rd gear pulls, lean at the top**: the boost creeps up and the A/F goes lean past 5000 rpm,
  and it knocks near the top (7000 rpm).
- **5th gear pulls from low rpm**: a slow pull from 1800 rpm that knocks as the turbo spools.

Each pull goes like a real one: a moment rolling along, the throttle opened all at once, the
pull, then lift off, clutch in and brake back to the start for the next one. Boost comes in by about 4000 rpm and tapers off near the top.

Each pull is a little different from the one before: the knock comes a little higher or lower
in the rpm, and the boost peaks a little higher or lower. The ECU takes timing for knock in
steps of 0.35°, and gives it back over the next few hundred rpm. Engine speed, throttle, road
speed, boost, temperatures, airflow, load, timing, knock correction, A/F, injector duty,
battery and gear follow the drive, each in its own units; anything else just drifts up and
down. The simulator is there in a Debug build; in a Release build, turn it on with
`"showSimulator": true` in [settings.json](#settings).

Two more Simulators drive around town too, but go wrong when something is written to them:
**refuses every fifth write**, and **stops answering at the tenth write** (connect again to start
it afresh). They're for trying [live tuning](#live-tuning), the only thing that writes to the car.

1. Click the connection button on the left (it says **Not connected**), pick your cable and
   click **Connect**. The button's dot then fills in, on every page, and its panel shows the ECU's ID.
2. Click **Parameters** to open the list, and tick the ones you want. Their values update live
   on screen straight away. You can tick and untick parameters at any time. A value that comes
   in more than one units, like a temperature in C and F, is one row: pick the units from its
   list, even while it's ticked. **Ticked only** hides the rest. Click **Parameters** again to
   give the values the whole window. **Tiles** shows each value as a big number over a line of
   how it has moved lately, sized to fill the window without scrolling. **Table** shows them
   as rows, and **Gauges** as round dials, with evenly spaced ticks to read them against. A dial's scale
   comes from logger.json when it gives one; otherwise it runs from the lowest to the highest
   value seen. Each value shows its lowest and highest since the ticks or units last changed;
   **Reset min/max** starts them again. The page keeps them, so reloading it starts them
   again too, and each browser tab has its own.
3. Turn on **Log to CSV file** whenever you want to save them, and turn it off to stop. Each
   time you turn it on, a new file starts in the log folder, named `romtrace-<date>.csv`, and
   **● REC** shows while it's written. A CSV file's columns can't change, so changing the
   ticks while logging also starts a new file. The status line says where each file was saved.

The colours are a theme you pick in [Settings](#settings). The browser remembers whether you
picked Table, Tiles or Gauges.

If the ECU stops answering, RomTrace stops reading and disconnects from it. Click **Connect**
to carry on: the same parameters are still ticked.

If the cable's driver itself hangs, RomTrace gives up on it after 20 seconds and says so. Unplug the
cable, plug it in again, and connect. If it says the driver is still stuck, restart RomTrace.

When it connects, RomTrace leaves out any parameter whose formula or format in `logger.json`
it can't use. The status says how many, and the application log says which.
If a value can't be worked out while reading, reading stops, but everything stays connected.

## Release packages

A release package carries its own .NET, so .NET doesn't have to be installed. Unpack it
and run `RomTrace` (`RomTrace.exe` on Windows). The package also has the two converter
tools, run the same way: `./LoggerXmlToJson convert logger.xml ~/.romtrace/logger.json` on
macOS and Linux, `.\LoggerXmlToJson.exe convert ...` on Windows. `RomTrace.Mcp` is in it too, for
[using RomTrace with an AI agent](#using-romtrace-with-an-ai-agent); the agent's app starts it.

On Linux, .NET needs the ICU library (for text in different languages). Most desktops have
it; a minimal system, like Raspberry Pi OS Lite, may not, and RomTrace then stops at start-up
saying it couldn't find ICU. Install it with `sudo apt install libicu-dev`, or your
distribution's ICU package.

The packages aren't signed by a known publisher, so the first time:

- **Windows** may say it protected your PC. Click **More info**, then **Run anyway**.
- **macOS** may refuse a program from the internet. Clear the download mark from the
  unpacked folder: `xattr -dr com.apple.quarantine RomTrace-<version>-osx-arm64`.

### Making a release

On Windows:

```
.\build.ps1 -Version 1.2.0
```

On macOS or Linux, with PowerShell 7 installed:

```
pwsh ./build.ps1 -Version 1.2.0
```

It runs the tests, then makes these in `artifacts/1.2.0`:

- a package for each system: `win-x86` (a .zip), and `osx-x64`, `osx-arm64`, `linux-x64` and
  `linux-arm64` (each a .tar.gz, so the programs stay runnable);
- `RomTrace-1.2.0-source.zip`, the source code of the commit it was built from;
- `SHA256SUMS.txt`, each file's checksum. It's written last, so a folder without it isn't a
  finished release.

It needs the .NET 10 SDK and git. It stops if anything is uncommitted, so the source always
matches the programs. `Get-Help .\build.ps1` lists the other options, like building for one
system only.

If Windows says running scripts is disabled, allow your own scripts once with
`Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`. If the script came in a downloaded
source zip, clear its download mark too: `Unblock-File .\build.ps1`.

## Profiles

A profile is a list of ticked parameters you save, like "Track day", so you don't tick it all
again:

- **Save to profile...** saves what's ticked now. Picking one in the **Profile** list ticks
  what it has. Saving and deleting are the only ways a profile changes: ticking things
  afterwards doesn't. **Delete** deletes the one shown in the list. Names ignore capitals:
  "track day" is the same profile as "Track day".
- **RomTrace starts with the profile you used last** (loaded or saved last). After that, what
  you tick stays ticked while RomTrace runs, through disconnects and reconnects, until you
  pick a profile. Ticks you didn't save to a profile are gone when RomTrace closes.
- **A profile works on any car.** Parameters are matched by their logger.json ID, not their
  address, so one that's at a different address on another car's ROM is still ticked, and read
  from the right address. Connecting to an ECU unticks any ECU parameter it doesn't have, and
  loading a profile leaves those unticked; the profile keeps them, for a car that has them.
  With no ECU connected, ECU ticks are kept for when one is.
- **Device values stay ticked** when the device's adapter comes back on a different COM port.

They're JSON files in `.romtrace/profiles` in your home folder, one per profile, and
`last-used.txt`, which names the profile RomTrace starts with.

## ROM editor

The **ROM** button on the left opens a ROM file, changes its tables, and saves it as a new
file. It doesn't flash the car. Only [live tuning](#live-tuning) sends changes to the car, once you turn
it on. Live values keep coming in while it's showing.

Beside the table is a side bar with four tabs: **Tables**, **Compare**, **Replay** and **ROM**.
A dot on Compare or Replay says it's running. The arrow at the top folds the whole bar away to
give the table more room. The table's name and one row of tools are above the table, with **View** for what's drawn. The
**i** button next to the table's name shows what the table is for, when its definition says.

It needs the ECU definitions, which aren't included here. Put RomRaider's or EcuFlash's ECU
definitions (RomRaider's `ecu_defs.xml` and the like, or EcuFlash's folder of a file per ROM
and the bases they include, see [Credits](#credits)) in the ECU definitions folder
(`~\.romtrace\ecu` unless you change it in [Settings](#settings)): RomTrace reads them as they
are. It also reads RomTrace JSON, made from them with the RomDefsXmlToJson tool
([Tools/RomDefsXmlToJson/README.md](Tools/RomDefsXmlToJson/README.md)) or, one ROM at a time,
with **Save definition as JSON** (below). When a ROM is in more than one format, the JSON is
used first, then RomRaider's.

**Save definition as JSON** (in the **ROM** tab, for a ROM whose definition isn't RomTrace JSON
already) writes the open ROM's definition, with its bases folded in, as `<ROM ID>.json` in the
ECU definitions folder. It never overwrites a file. From then on RomTrace uses it for that ROM;
delete it to go back to the original. Tables RomTrace can't use are left out, and the status
says how many. If RomTrace stops in the middle of a save, a file whose name starts with `.` and
ends in `.tmp` may be left in the folder: it can be deleted.

1. **Open ROM...** opens a ROM file (`.bin` or `.hex`) from anywhere, in the computer's usual
   Open window (see [File windows](#file-windows)). RomTrace finds its definition by the ID in
   the ROM, and shows the car, whether its ECU is 16-bit or 32-bit (when its definition says),
   and whether its checksums are good. The status says which definition file it used, in
   which format, and which other files have the ROM too. A definition file that can't be read
   is passed over and named in the status (RomTrace's own log says why). A ROM's base is taken
   from the definition files nearest the ROM's own, so two sets of definitions (metric and US
   units, say) in subfolders each use their own bases. A table RomTrace can't use (a number in
   its definition it can't read, a swapped, flipped or inverted layout it can't show, or a 1D
   table with more than one value) is left out, the status says how many (the log says which
   and why), and the rest of the ROM opens. A RomRaider ROM whose definition moves every
   address (a `ramoffset` other than 0) isn't opened.
2. Pick a table from the list. Tables are in their categories; **Search tables** finds them
   by name, and **Modified only** shows only the ones you've changed (they have a dot).
   Each table opens in a tab of its own above the grid, as many as you like, all from the open
   ROM. Picking one that's already open brings its tab to the front. The **×** on a tab, or a
   middle-click, closes it; the changes you made stay in the ROM. The tabs get narrower
   once two rows are full, and keep their size while you close several one after another. With
   the keyboard, the left and right arrows (or Home and End) move along the tabs, Enter brings
   one to the front and Delete closes it. **Ctrl+P** (Cmd+P on a Mac) goes to another open table
   without leaving the keyboard: type part of its name or move with the up and down arrows, and
   press Enter. It starts on the table you were on before, so Ctrl+P and Enter go back and forth
   between two. It brings the picked cell into view. Otherwise a tab is as you left it: where it was
   scrolled to, the picked cells, graphs on or off, and a number typed in the box above the
   table. Loading the page again keeps the tabs but not those. Opening another ROM closes every
   tab.
   Opening a table ticks the logger values its axes follow (like engine speed), in the units
   the table uses, so it can show where the car is; the Logger tab's status says what it ticked.
   It does this once for each table, so a value you untick stays unticked until you open another
   table that follows it.
3. Change values in the grid:
   - Click or drag to pick cells (Shift+click or Shift+arrows to stretch the selection). The
     axes can be picked and changed the same way, when the definition allows it.
   - Type a number and press Enter to set them all. Double-click, Enter or F2 changes the
     one you're on. Escape leaves it as it was.
   - **+** and **-** step them by the definition's small step. With Ctrl, the number
     pad's keys step them by the big one (Ctrl with the other + and - zooms, as usual).
     To type a minus number, press F2 or Ctrl+F first.
   - Ctrl+F fills them with a number, Ctrl+U adds one (a minus number takes it off), and
     Ctrl+M multiplies them by a number: 1.1 makes them 10% bigger, 0.9 10% smaller. Each
     opens a small box: type the number and press Enter, or Escape to leave them as they were.
   - The **=**, **+** and **×** buttons above the table set, add or multiply by the number in
     the box next to them: multiplying by 1.1 makes them 10% bigger.
   - Ctrl+C and Ctrl+V copy and paste, also to and from Excel.
   - Ctrl+Z and Ctrl+Y undo and redo, as do the arrows above the table. They undo the last
     change to the ROM, whichever table it was in, and the status says which.
   - Right-click the picked cells for a menu of the most used of these. The **?** button above
     the table lists the keys.

   A value is stored as a whole number of steps, so it becomes the nearest one the ROM can
   hold, and never goes beyond what it can store, or past the smallest or largest value the
   definition allows when it gives them. A value the ROM already has past those is left as
   it is until you move it, and never moved further out. Some definitions give limits that
   are wrong; for those, **Ignore the definition's min and max** in Settings lets a value go
   past them (still never past what the ROM can store). While it's on, the ROM's details say
   so, and the status after each change says how many values ended up past a limit.

   Each number is drawn in a colour from blue (the table's lowest) to red (its highest), and
   each axis the same way. Changed values are bold, with a mark in the top right corner; hover
   over one to see what it was. One an AI agent changed has two green stripes in the bottom right
   corner too (see [The ROM open in RomTrace](#the-rom-open-in-romtrace)). Picked values are
   shown in plain text, on a coloured background. Each axis has its name and units above it, or
   beside it for the one down the side. A 2D table is one row, with its axis across the top.
   A switch (on or off, or a few choices) is a set of buttons.

   **Graphs**, in the **View** menu above the table, draws a line for each row above the
   table, and one for each column to its left, each point next to its cell, in a colour of
   its own (red for the first row or column, through to blue for the last). A bump in a line
   points at the cell that makes it. The lines through the selection are drawn thicker, and
   the others faded: for a value on an axis, the line of its column or row.
4. **Save as...** saves it as a new file, with its checksums fixed, in the usual Save
   window. It suggests a name next to the ROM you opened. It never overwrites a file, so the
   one you opened stays as it was. After saving, Undo starts again from the saved file.
   Like RomRaider, RomTrace doesn't check or fix a 16-bit ECU's checksum (the definition's
   memModel says which kind it is), so your flashing tool must. Nor does it when a ROM's
   definition doesn't say where the checksum table is (it never guesses): opening and saving
   the ROM say so, and your flashing tool must fix them. EcuFlash's definitions never say,
   as EcuFlash fixes the checksums itself: opening names the checksum module they give it.
   When that module is `subarudbw`, RomTrace looks for the table in the ROM itself, and uses
   it only if exactly one table there has every checksum right. Opening says where it found
   it, and saving fixes that table's checksums: only that one table is checked, not every
   checksum the ROM might have. If it finds none, or more than one, or an edit changed the
   table's own ranges, it says so and leaves the checksums to your flashing tool. Checksums
   turned off in the ROM aren't fixed either, and opening and saving say that too.
   Saving has only been tested on a made-up ROM so far, so don't flash a ROM saved by
   RomTrace yet.

While live values are coming in (from the Logger tab), the open table shows where the car is:
a ring around the nearest cell, and a line through where it's been, which fades over half a
minute. **Heat map** tints each cell by how often the car has been in it, and
**Knock marks** puts a mark in the bottom left corner of each cell where the ECU heard
knock. Knock is kept from when RomTrace starts, not just while a table is open (or even while
logs are being replayed), and shows on any table whose axes were logged: timing, fuel, MAF
scaling, whatever is open. Hover over a mark for how many times, and the values at the latest
knocks (engine speed, load, boost, A/F and so on). Which values tell of knock, and which are
shown with it, are in [Settings](#knock). The heat map counts from opening the table, also while
its tab is behind another; **Reset heat map and knocks** (in the **View** menu, like the two
switches) starts both again for every tab. The latest values are in tiles along the bottom, the
ones the axes follow first, with a coloured edge.
They take two rows at most; any more scroll inside those two. When the definition doesn't say
which logged value an axis is (EcuFlash's never do), the value with the axis's name is followed
(capitals and spaces at the ends don't matter), if its units match. When the ECU logs no value
of that name, the Logger tab's status says so.

When the table can't follow the car, a line above it says why, with or without an ECU or a
replay: the definition doesn't give the axis, say, or no logged value has its name, or it's only
logged in other units, or it isn't being read, or has no value right now (or isn't in the log being
replayed). What can be logged comes from `logger.json`, which doesn't list the values of
[external devices](#external-devices-plugins). So a table whose axis has the name of a device's
value may say there's no such value, until the first values come in.

The **Replay** tab, in the side bar, plays logs from the log folder on the open table instead.
The logs are listed newest first, with when each was written, how long it runs and how big it
is; one too big to replay is greyed out. Tick one or more and click **Replay**: the first one ticked plays, and the heat map and knock
marks have all of them. Along the bottom are play and pause, the speed (half speed to 8
times), and a slider to jump to any place in the log. **Back to live values** stops
replaying. Old logs work too: RomTrace finds each column's parameter by its name and units in
logger.json. When logger.json has more than one that fits, the log can't say which it was. The
table then takes the column as the one it follows, and a line above it says so. Up to 10 MB of
logs (about 45 minutes) can be replayed at once. While replaying, the heat map and knock marks
are just the logs, so there's no **Reset heat map and knocks**. A knock in a replayed log says
which log and how far in.

**Compare with...** opens a second ROM beside the open one. It's only read, never changed.
It shows whether its ECU is 16-bit or 32-bit too.
Tables are matched by name. In the list, a table that differs has a purple dot after its name,
and so does its category; one the other ROM hasn't got is faded. The ROM's details say how many
tables differ, and **Different only** shows just those. In the grid, a value that differs has
a purple mark in its top left corner; hover over it to see the other ROM's value.
**Their table**, in the **View** menu, shows the other ROM's table **Beside** this one (the
rows line up) or **Below** it, with its colours and graphs. The two scroll together, up and
down and across, the cells you pick are marked in both, and their graphs share one scale, so
the lines can be compared by eye. (The colours are each table's own: blue for its lowest
value, red for its highest.)
Combined tables are compared too, each worked out on the other ROM from its own tables. One it
can't work out is faded, and hovering over it says why. A line above the table says when the two
ROMs are for different kinds of ECU, or when it can't tell for one of them (the same table can be
stored and scaled differently), and which tables the other ROM's combined table was made from
when they aren't this ROM's.

The two purple copy buttons above the table, or the right-click menu, copy the selected values
or the whole table into the open ROM, as one step for Undo. A switch is put in the other ROM's
state, and picked axis values are always copied as they are. When the axes differ, it asks how
to copy cells:

- **Onto this table's axes** works out each cell from the other table at this table's own
  axis values (between the four cells around that place), so the values still go with the same
  engine speed, load and so on. This table's axes stay as they are. Past the end of the other
  table's axes, it takes the value at the end.
- **Exactly** copies each value to the same place, and a whole table takes the other axes too.
  Only for tables of the same size.

Copied values are the other ROM's exactly, even past the smallest or largest value the
definition allows.

Tables in the **Combined** category, at the top of the list, are what the ECU really uses,
worked out from a base table and other tables put together with it. Built in are Subaru's total
timing, cruise and non-cruise: base timing + the knock correction advance × IAM. Each other
table is worked out at the base table's axis values, so they needn't have the same axes: each
of its axes is matched with the base axis that follows the same logged value (or, when either
follows none, has the same name), and their units must match. Change a combined table's cells
like any other: the base table changes so the total is what you typed, and the other tables
stay as they are. The status says which table changed, and the typed values it was worked out
at. A cell where another table multiplies by less than 0.1 can't be changed that way, as it
would take a huge base value; the status says how many. A definition's smallest and largest
values apply to each of its tables' own values, not to the total shown. Tables stored in the same place in the
ROM can't be combined. Its axes are the base table's, changed there. It's compared with the
other ROM's combined table of the same name, worked out at the same typed values. Copying its
cells from the other ROM changes only this ROM's base table, so each total is theirs at the
typed values shown; the other tables stay as they are, so at other values the totals can
differ, and the status says so. With **Exactly**, the whole table also takes the other base
table's axes, and a part that shares an axis with the base table changes with it. Its axes
can't be copied on their own here: copy them in the base table. A combined table the other
ROM can't work out can't be copied from. A cell is marked changed when its total
differs from the file's, so a change to any of its tables, or to the base table's axes, marks
it.

Some values are typed in, in boxes above the grid, and the line under them says what the table
is shown at, like "Shown at IAM 16 and Coolant 90 C.":

- **IAM**, for a part times the IAM, starts at all of the advance. A 16-bit ECU counts it from
  0 to 16, and a 32-bit one (or one whose definition doesn't say) from 0 to 1: 8 or 0.5 shows
  the timing with half the advance. It's kept as that share, so opening a ROM of the other kind
  shows the same share on its own scale.
- Any other value a part is times, which starts at 1.
- An axis of another table that the base table hasn't got, like coolant temperature or gear.
  It starts where that table does least (on a tie, the highest value, so a warm engine).
  Past either end of the axis, the end's value is used, and the status says so.

When a table's cells are the same all along such an axis, typing another value makes no
difference to that table, so the line says that too, like "Fuel Temp Comp is 0 at every Coolant,
so changing that makes no difference to it."

Parts that follow the same thing share one box. The values are only typed in, never taken from
the log, and they're kept for every ROM opened until RomTrace stops. Hovering a cell shows how
its total is made, like "Base Timing 12.1 + Advance 4.20 × IAM 16 = 16.3", and the **i** says
how the table is worked out and what each box is at.

A combined table whose base table this ROM has, but which it can't work out (a table it hasn't
got, units that differ, and so on), is listed faded after the others, marked "can't be worked
out"; hover over it to see why, or click it to change or remove it.

**New combined table...**, at the top of the list, just above the Combined category, makes your
own. It's always there while a ROM is open, whatever the filters show. In the window it opens:

- Give it a name, and pick the first table (the base), searching by name as in the table list.
  Its axes are the combined table's, and typing into the combined table changes it.
- **Add a table** for each one to put together with it, and pick how it's used: **Add**,
  **Add × a value** (with the value's name, like IAM), **Add as a percentage** or **Multiply
  by**. They're applied in order, top to bottom; the arrows move them.
- Under each table it says what it follows ("like the base", or "typed in"), and its units.
  It lists the values it's worked out at, anything that needs putting right, and what the
  table will look like.
- **Save** keeps it, for every ROM with those tables, and opens it. If it's refused, nothing
  typed is lost.

**Change...** and **Remove...**, above an open combined table, change it in the same window or
remove it (it asks first). A built-in one can't be removed. Changing one under its own name
saves your own copy, used instead of it; removing that copy brings the built-in one back.
Under a new name, it's a new one, and the built-in one stays too. Combined tables for tables
this ROM hasn't got are listed at the bottom of the window, with why; they can only be removed
there. Removing a combined table never changes the ROM.

They're kept in `~\.romtrace\table-stacks.json`, which can also be written by hand; it's read
when a ROM is opened. Each has a base and its parts, each a list of table names: the first one
the ROM has is used. The parts are applied in the order listed, left to right, each in one of
four ways:

- `add` adds its value, like a timing compensation in degrees.
- `addTimes` adds its value times a value named in `times`, like `IAM`, typed in above the grid.
- `percent` multiplies by 1 + its value ÷ 100, like most fuel compensations.
- `multiply` multiplies by its value, for a table that is already a factor, like 1.05.

One with the same name as a built-in one (ignoring capitals) replaces it. One whose base table
the open ROM hasn't got isn't listed. An older file, with no `formatVersion` and `advance`
instead of `parts`, still works: base + advance × IAM. A file from a newer RomTrace isn't read:
only the built-in ones are shown, and the status says so. The names here are made up:

```json
{
  "formatVersion": 2,
  "stacks": [
    {
      "name": "Example Total Timing",
      "base": ["Example Base Timing"],
      "parts": [
        { "tables": ["Example Advance A", "Example Advance B"], "way": "addTimes", "times": "IAM" },
        { "tables": ["Example Timing Comp"], "way": "add" }
      ]
    },
    { "name": "Example Fuel Total", "base": ["Example Fuel Base"],
      "parts": [ { "tables": ["Example Fuel Comp"], "way": "percent" } ] }
  ]
}
```

When RomTrace saves or removes a combined table itself, it reads the file again first, so
changes made by hand meanwhile are kept, then writes the whole file as version 2, every one
with `parts`. Anything else in the file is not kept, and it's laid out afresh. Before it
writes over an older file (one with no `formatVersion`), it keeps a copy of it as
`table-stacks.json.bak`, or, if that's there already, as `table-stacks.json.2.bak`, `.3.bak`
and so on. It never saves over a file it can't read: it says why and leaves it as it is.

Opening another ROM or quitting asks first if there are changes that aren't saved.

### Live tuning

Live tuning is for changing a table while the engine runs. RomTrace reads the car's tables, compares
them with the open ROM's, and, once you turn it on, sends your changes to the car as you make them.

**It has never been tried on a real car**, only on the Simulator. See
[what isn't proven yet](#what-isnt-proven-yet).

It needs a patched ROM, flashed to the car and open in RomTrace. The patch makes the ECU use copies
of some tables in its RAM. RomTrace can [make it](#making-the-patch), if it has the data for your ECU. It
can also be tried with the Simulator (below). The **ROM** tab in the side bar says whether the open ROM has a patch.

With a patched ROM open and its car connected, RomTrace reads each table the patch covers. The line
above the table says how it compares:

- **In step**: the same in the car and in the ROM.
- **Differs**: not the same, with how many cells.
- **Not in the car yet**: you changed it, and the car doesn't have all of the changes. The line says why.
- **Not checked**: not read yet, or the car gave no good answer. The line says which.
- **Only in the ROM**: the patch doesn't cover this table.

A table that differs, or has changes that aren't in the car yet, has a **≠ car** mark in the list and on
its tab. A combined table shows how its base table compares.

When a table differs, you pick which values to start from:

- **Start from the car** copies the car's values into the open ROM, as one step to undo.
- **Start from this table** sends the ROM's values to the car. It first says how many cells in the car
  will change. Values past the table's limits aren't sent, and don't count. It's only there while changes
  go to the car, and only if at least one cell can be sent.

#### Sending changes to the car

Click **Send changes to the car**, above the table. It asks first, with the ROM's ID, as this writes
to the running engine. While it's on, a line at the top of the ROM page says so, whichever table is open.

- Changes to a patched table go to the car as you make them, undo and redo too. Quick changes are
  gathered for a moment and sent together.
- A table that already differed isn't sent until you pick which values to start from.
- A change counts only once the car has read it back. Until then the table isn't **In step**.
- A change the car refuses is put back in the table, and the line under the table says so. If you bring
  the same value back, with undo say, it's sent once more. If it's refused again, it stays in the table,
  which then says **Differs**, and it isn't sent again until you change that cell.
- A value past the table's limits isn't sent, even with **Ignore the definition's min and max** on. It
  stays in the ROM, and the line says how many cells weren't sent.
- The axes of a patched table can't be changed meanwhile, as the car goes on using its own. A table
  whose axes in the car aren't the ROM's isn't sent at all.
- An AI agent can't change a patched table meanwhile. But a change it made before does go to the car if
  you undo or redo back to it.
- The ROM file isn't changed. To keep your changes, save the ROM with **Save as...** as usual.

**Stop sending**, on the line at the top, turns it off at once, also while it's still being turned on. A
change that's already on its way can still reach the car.

It also goes off by itself when the car is disconnected, the car is restarted, another ROM is opened, or
any RomTrace page is closed or reloaded. The line then says why. What the car has already stays in it
until it's switched off: that puts its tables back to what was flashed.

#### When tables are read

Each table is read once, then kept. It's read again after a lost connection, when you turn on sending
changes to the car, or when you click **Read again**. RomTrace can miss a very quick restart of the ECU.
And once every table has been read, with no ECU values ticked and changes not going to the car, it asks
the ECU nothing, so it doesn't notice a restart, an unplugged cable or another car at all. So disconnect
and connect again after switching the car off and on, and disconnect before moving the cable to another
car.

While changes go to the car, RomTrace checks that it's still the same car, and not restarted, before
everything it sends, and about every 10 seconds (every 30 while a log file is being written).

Tables are read and changes sent in small pieces between the rows of live values. Each piece leaves a
gap of up to about 1.2 seconds in the rows, and in the log file. While a log file is being written, only
the table on screen and the ones you change are read.

#### Making the patch

RomTrace can put the patch in the open ROM, for the tables you pick, and take it out again. Each is one
step to undo. Only the open ROM changes: save it as a new file, and flash it with a tool you trust. Your
changes to the tables' values stay as they are. While changes are being sent to the car, the patch can't
be made, changed or taken out.

1. Open the ROM. On the **ROM** tab in the side bar, click **Live tuning patch...**. The window shows which
   ROM and car it's about. If no patch can be made for this ROM, it says why.
2. Tick the tables to change while the engine runs. Each shows the RAM it needs, and the RAM left is at the
   bottom. Tables that go together are ticked together. One that can't be picked says why.
3. Click **Make the patch**. RomTrace first [tries it on a pretend processor](#the-check-before-a-patch-goes-in),
   which can take some seconds. The window then lists everything it changed.
4. Click **Save as...** there, and flash the new file to the car. Until then the patch does nothing.

For a ROM that has a patch, the same window changes it (**Change the patch**) or takes it out (**Take the
patch out**). Save and flash the ROM after that too.

**A bad patch can stop the engine, or leave a car that won't start until it's flashed again.** It isn't proven
until it's been tried on that car. Do [the checks by hand](#check-by-hand-before-the-first-flash) first.

It works only for a ROM it has a **patch data file** for, which says where things are in that ROM.
RomTrace comes with none. The PatchDataFinder tool drafts one from your ROM and its definition
([Tools/PatchDataFinder/README.md](Tools/PatchDataFinder/README.md)), and you check the draft by hand. The file goes
in `.romtrace/patch-data` in your home folder, named after the ID text in the ROM (the definition's
`internalIdString`), like `MADEUP01.json`. The processor can only be the `SH-2E` for now.
Everything in this example is made up:

```json
{
  "formatVersion": 1,
  "internalId": "MADEUP01",
  "romId": "0102030405",
  "processor": "SH-2E",
  "startUpPointer": { "address": "1000", "holds": "00002000" },
  "blockWrite": { "address": "3002", "holds": "2FE62FD62FC6E500E601" },
  "freeRam": { "start": "FFFF8000", "length": "1000" },
  "freeRom": { "start": "8000", "length": "4000" },
  "tables": [
    {
      "name": "Test Timing", "group": "Timing", "picked": true, "goesWith": ["Test Timing B"],
      "cells": "5000", "across": 5, "down": 3, "valueSize": 1,
      "pointers": [{ "address": "1100", "holds": "00004000", "kind": "twoAxis" }]
    },
    {
      "name": "Test Timing B", "group": "Timing", "picked": true,
      "cells": "5010", "across": 5, "down": 3, "valueSize": 1,
      "pointers": [{ "address": "1104", "holds": "0000401C", "kind": "twoAxis" }]
    }
  ]
}
```

Addresses, lengths and bytes are hex text.

- `romId`: the ID the ECU gives on connecting. If it's wrong, live tuning won't work with your car.
- `startUpPointer`: a pointer to the function that clears the RAM at start-up, and that function's address.
- `blockWrite`: the function that writes a block to RAM over SSM, and its first bytes, which a jump
  replaces: 10 bytes, or 12 if its address is a multiple of 4.
- `freeRam` and `freeRom`: memory the ECU doesn't use. The free ROM has to be all `FF`.
- `tables`: the tables you can pick. `picked` ones are suggested, and those in `goesWith` go in or out
  together. `cells` is where the values are, and `valueSize` how many bytes each has. The definition needs
  a table with the same cells.
- `pointers`: each place the program finds the table through, and what it holds. The `kind` is `oneAxis` or
  `twoAxis` for the address of the table's description, or `value` for the address of the cells.

RomTrace checks all of it against the ROM first. If one thing is different, or the ROM's checksums were
wrong when you opened it, it says why and changes nothing.

##### The check before a patch goes in

RomTrace runs the ROM's start-up and block write functions on a pretend SH-2E processor, without and with
the patch, from RAM full of made-up values. The patched ones have to do the same as the ECU's own, and also
fill the patch's RAM and hold off interrupts. If they don't, or the functions can't be run, it makes nothing
and says why.

You can go on editing the ROM meanwhile. The patch is then refused, as it was checked with the old values:
click **Make the patch** again.

The checks below are still needed, as this one can't show:

- Timing, or what real interrupts do.
- Every path through the block write function: it's tried many times, but some paths may never be taken.
- That the start-up function's answer is lost: the patch doesn't keep it.
- That the engine uses the tables in RAM. Only the engine's own program reads the copied table descriptions,
  and that isn't run.
- A data file that's wrong but fits the ROM.

##### Check by hand before the first flash

RomTrace can't check these. If one is wrong, the car may not start, or the engine could be damaged:

- The file has no fuel cut, rev limit, boost limit, knock detection or throttle table.
- The start-up function clears all of the free RAM, and nothing clears it again later. The stack isn't in
  what it clears, or the way back is lost and the car won't start.
- The start-up function is given nothing when it's called, and nothing uses what it returns.
- Nothing else uses the free ROM: not your flash tool, and no checksum you don't know about.
- The block write function takes nothing from the stack, and nothing jumps into the bytes that are replaced.
  It's short, and never waits for an interrupt: the patch holds them off while it runs.
  Between bytes it puts back the interrupt mask it found, not a fixed one.
- No code that reads a live 4-byte value runs on a level 15 interrupt, which the patch can't hold off.
- You've logged the free RAM on the unpatched car, in all kinds of driving, and it never changed.

Also have a sure way to flash the old ROM back if the car won't start, and try it first.

#### What isn't proven yet

- None of this has been tried on a real car or ECU.
- No patch that RomTrace made has been run by a real ECU, only on RomTrace's pretend processor.
- The ECU writes a value of 2 or 4 bytes one byte at a time. The patch holds off interrupts meanwhile, so
  the engine can't use a half-written one. That it does hasn't been seen on a car.
- The ECU answers a write with the bytes it has written. Whether a real one truly reads them back from its
  memory, or just repeats what it was sent, isn't known.

#### Trying it without a car

1. Make a practice ROM, its definition and its patch data file with the PracticeRom tool
   ([Tools/PracticeRom/README.md](Tools/PracticeRom/README.md)). Never flash it to a car.
2. Put the definition (`practice-rom.json`) in your ECU definitions folder, and open the ROM. It has a
   patch already. To also make one, put the other JSON file in `.romtrace/patch-data`. A practice ROM from
   before RomTrace checked patches has no whole functions to run, and is refused: make it again.
3. Then connect to one of the **Simulator** drives (see [Running it](#running-it)). Open the ROM first:
   the Simulator is filled from the open ROM when it connects. After opening another ROM,
   disconnect and connect again.
4. Open `Practice Timing` and wait for **In step**. Change a cell, and it says **Differs**.
5. Click **Send changes to the car**, and say yes. The table is read again. Once it says **Differs**, click
   **Start from this table**, and say yes. The table is soon **In step**.
6. Change another cell: it says **Not in the car yet**, then **In step**. Click **Stop sending** when done.

Then try the two Simulators that go wrong. For each, undo your changes, disconnect, connect to it, wait
for **In step** and turn on sending. Turning it on is the first write. Wait for **In step** again. Then
change one cell at a time, waiting for **In step** after each:

- **refuses every fifth write**: the fourth change is put back in the table.
- **stops answering at the tenth write**: the ninth change gets no answer. Sending goes off, with the
  reason at the top, and your change stays in the ROM.

## Analyzing logs

The **Analyze** page, on the rail, looks back through a log from the log folder. The logs are
listed newest first, with when each was written, how long it runs and how big it is; one too
big to read is greyed out. Pick one on the left. RomTrace reads the whole log (up to 10 MB) and lists what it found: pulls, knocks
and boost spikes. Across the top are the log's top boost, peak rpm, worst knock correction,
and how many knocks and pulls it has. Click the top boost, peak rpm or worst knock correction
to see where it happened.

There are three ways to look at it:

- **Timeline**: the values stacked on one time axis. Hover to read them, scroll to zoom in
  and out, and drag to move along. Click a place for a button to play the log from there on
  the ROM table. Add or remove values at the top.
- **Grid**: every row sorted into cells by two values (engine speed and load to begin with,
  which can be changed), showing the average, lowest or highest of a third, or how many
  samples there were. It can count only the rows above a throttle opening, or with a warm
  engine. Faded cells have fewer than 5 samples. Click a cell to mark on the timeline when
  the log was in it.
- **Compare pulls**: two pulls drawn over each other, lined up by engine speed.

Clicking a pull, knock or spike in the list shows it in every view: zoomed to on the timeline,
its cells outlined on the grid, and its pull compared with the one before (or for the first
pull, the one after).

A **pull** is the throttle at 80% or more (if the log has a throttle column) while the revs
climb at least 1,000 rpm over 2 seconds or more, at 150 rpm a second or faster. A **knock**
uses the same rules as the knock marks on the table (see Settings). A **boost spike** is the
highest boost of a pull, if it's 2 psi or more above where boost settles in the next second
and a half. Spikes are only looked for in boost logged in psi, kPa, hPa or bar.

Analyzing doesn't need `logger.json`, but playing from a place on the timeline does, as any
replay does. A replay that's open stays open, though it can stutter while a log is read.

## Using RomTrace with an AI agent

`RomTrace.Mcp` lets an AI agent you already use, like Claude, work with your logs and ROMs: ask
it what's in a log, or to take 1 degree of timing out of some cells. It's in each
[release package](#release-packages). The agent's app starts it, through MCP (the Model Context
Protocol, the common way agents use programs). RomTrace itself doesn't have to be running, unless
you want the agent to work on [the ROM open in it](#the-rom-open-in-romtrace). The agent's app
talks to RomTrace only through this program.

**What the agent can do:**

- List and analyze the logs in your log folder, and read values from them.
- See a log on a table (`log_on_table`): for each cell the car was in, how long it was there (in rows
  of the log), the knocks, and the lowest, average and highest of up to 5 columns. Rows and knocks
  go in the same cells as on the page's table when you replay the log. It needs `logger.json`. If
  the log doesn't have one of the table's axes, or has it in other units, the agent gets the reason
  and no cells. Nothing checks that the log is from that ROM's car, so check that yourself.
- Open ROMs in the folders you name with `--rom-folder`, and their subfolders, and read their tables.
- Change table cells and axes, or a range of them, only in memory, up to 500 at once. Each change
  shows the old and new values. No change can take a value past the definition's min or max, even
  with **Ignore the definition's min and max** on. That goes for other tables in the same bytes of
  the ROM too: if one would go past its limits, the change is refused. A value the ROM already had
  past a limit can stay or move back, and is marked in the list of changes. Where the definition
  gives no limits, the agent is told so. A change is also refused if it would change a switch or a
  checksum table in the same bytes, or turn a value into something that isn't a number.
- Save a changed ROM, only if you start it with `--allow-save`. It's always a new file beside the
  original, with the checksums fixed as **Save as...** does, and a text file listing every
  change (`<name>.changes.txt`). Bytes changed outside the tables and switches are only counted
  there, and together count as one change. A ROM whose checksums were wrong when it was opened
  isn't saved.

Agent apps can't take very long answers, so the agent gets big tables, logs and lists of changes
a part at a time.

**What it can't do:** reach the car or a cable, flash anything, write over a file, or open a ROM
in any other folder, except the one open in RomTrace while you let it. It can read switches and
checksum tables but not change them.

An agent can be wrong, and a wrong value can damage an engine. When its app asks whether it may
use `change_table` or `save_rom`, read what it wants to do, and don't pick **Always allow**: then
you wouldn't be asked again. Read the list of changes too, and open the new ROM in RomTrace to
check it. **Don't flash it yet:** saving has only been tested on a made-up ROM so far.

**What the agent reads is sent to the company that runs it** (Anthropic, for Claude):

- log values and column names
- ROM values, the ROM's ID and the car it's for
- the definitions' text, like table names and descriptions, and their file names
- file names and full paths, of ROMs and of the folders in Settings, which can have a customer's
  name in them

If you work on customers' cars, check that's allowed first.

### The ROM open in RomTrace

Normally the agent works on a copy of its own, and RomTrace doesn't show what it does. To let it
work on the ROM open in RomTrace instead, and see each change at once:

1. Open the ROM, and in the side bar's **ROM** tab turn on **Let an AI agent work on this ROM**.
   It's off for every ROM you open. While it's on, a line above the table says which ROM the agent
   can change, with a **Turn off** button.
2. Ask the agent to open "the ROM open in RomTrace": it uses `open_rom` with `openInRomTrace`. This
   needs no `--rom-folder`.

Each table the agent changes comes to the front, and the line under the table says so. The values it
changed have two green stripes in the bottom right corner; hover over one and it says "Changed by the
AI agent". The stripes stay after saving, until the ROM is closed or you change the value yourself.
If you're typing a value when a change comes, the page only says what the agent changed, and shows it
once you've finished. What you typed goes to the table you typed it for.

**What the agent can do there:** list and read the tables, change them, list the changes (yours
too), see a log on one, and save, if it was started with `--allow-save`. For a log, RomTrace only
gives the table's size and axes: the agent's program reads the log itself. The same limits and
checks hold as for a copy, and you can undo its changes as your own. Saving makes a new file beside
the ROM, with your own changes in it too. That file is then the one open in RomTrace, and undo
starts again from there.

**What it can't do there:** open another ROM, save over a file, change a setting, or reach the car or
your logs through RomTrace.

- While you [send changes to the car](#sending-changes-to-the-car), the agent can't change the tables that
  go there. What it changed before can reach the car only if you then click **Start from this table**, or
  undo or redo back to it.
- The switch goes off when you open another ROM, close or reload RomTrace's page (any of its tabs),
  or close RomTrace. What the agent changed stays, and it's told why it can't go on. The line above
  the table tells you why too.
- While the switch is on, the agent can't open another copy, even if RomTrace is busy or
  another agent has its ROM. It never works on a copy when you asked for the ROM in RomTrace:
  every answer says which of the two it is.
- If RomTrace doesn't answer in time, the agent says it isn't known whether a change was made. Look
  in RomTrace.
- Only one agent at a time can work there, and only one RomTrace can have its switch on.
- Run RomTrace and the agent's app as the same user, and on Windows both as administrator or neither.
  Use the two programs from the same release.
- It's for programs on this computer: on Windows, RomTrace refuses sign-ins over the network.
- While the switch is on, any other program you run here could use it too. It would reach only that
  ROM's tables, never the car. `--allow-save` is checked by `RomTrace.Mcp` only, so another
  program could save new files beside the ROM without it, but never over a file.
- Another program on this computer could also act as RomTrace's page. It could then do all the page
  can: turn this switch on, connect to the car, and send changes to it too. That includes an AI
  agent that can run commands. So only run programs and agents you trust.
- What the agent reads there is sent to the company that runs it too, as above.

### Options

| Option | What it does |
|--------|--------------|
| `--rom-folder <full path>` | Lets the agent open the ROMs in this folder and its subfolders. Give it once for each folder. Without it, the agent can't open any ROM file, only the ROM open in RomTrace while you let it. |
| `--allow-save` | Lets the agent save a changed ROM as a new file, the one open in RomTrace too. Off by default: leave it out, and the agent can't write any file. |

The log folder and the ECU definitions folder are the ones in RomTrace's [Settings](#settings).
The paths below are examples: use the folder you unpacked RomTrace to, and your own ROM folder.
On macOS and Linux the program is `RomTrace.Mcp`, without `.exe`.

### Claude Desktop

1. In Claude Desktop's settings, open **Developer** and click **Edit Config**. It shows you a file
   called `claude_desktop_config.json`. Open it in a text editor.
2. Add RomTrace to it. Each `\` in a path is written twice. If the file has an `mcpServers`
   part already, add only the `romtrace` part to that.

   ```json
   {
     "mcpServers": {
       "romtrace": {
         "command": "C:\\RomTrace\\RomTrace.Mcp.exe",
         "args": [ "--rom-folder", "D:\\ROMs\\My car" ]
       }
     }
   }
   ```

   To let it save ROMs too, add `"--allow-save"` to the end of `args`, after a comma.
3. Save the file, quit Claude Desktop fully and start it again.
4. Ask it something like "List my RomTrace logs". It asks you before it uses a tool: read what it
   wants to do, and don't pick **Always allow** for `change_table` or `save_rom`.

### Claude Code

In a terminal (on Windows, use Command Prompt: PowerShell can leave out the `--`):

```
claude mcp add --scope user romtrace -- "C:\RomTrace\RomTrace.Mcp.exe" --rom-folder "D:\ROMs\My car"
```

`--scope user` makes it work in whichever folder you start Claude Code. `/mcp` in Claude Code
shows whether it started.

To let it save ROMs too, take it out first, then add it again with `--allow-save` at the end:

```
claude mcp remove --scope user romtrace
claude mcp add --scope user romtrace -- "C:\RomTrace\RomTrace.Mcp.exe" --rom-folder "D:\ROMs\My car" --allow-save
```

### Another agent app

Any app that can start a local MCP server over standard input and output (stdio) will do. Its
settings ask for:

- the command: `C:\RomTrace\RomTrace.Mcp.exe`
- the arguments, each on its own: `--rom-folder`, `D:\ROMs\My car`, and `--allow-save` if it may save

If it doesn't start, the app's log for the server says why.

## File windows

Opening and saving a ROM, and **Browse...** for folders, use the computer's own windows:

- **Windows:** the usual Open, Save As and folder windows.
- **macOS:** the usual Open, Save and folder windows, shown through `osascript`, which every
  Mac has. The Open window lists every file, not only ROMs.
- **Linux:** the desktop's own windows, through its file chooser portal. GNOME, KDE and most
  other desktops have one. Only in a copy of RomTrace built for Linux.

Where RomTrace can't show them, you type the full path instead: when it was started over
SSH, on Linux with no desktop or no portal, or on Linux in a copy built for Windows or macOS.
Its application log says why.

On macOS and Linux, the Save window may ask whether to replace a file that's there already.
RomTrace still won't overwrite it, and says so.

## Settings

The **Settings** button on the left has five sections: Look, Logging, Knock, Folders and
ROM editing.
**Browse...** picks a folder in the computer's usual window; you can also type one.
RomTrace saves the settings in
`.romtrace/settings.json` in your home folder (`C:\Users\<you>` on Windows, `~` on macOS and
Linux), which you can also edit by hand. If RomTrace can't read the file, it uses the
defaults, and keeps a copy of the file as `settings.json.bad` so you can fix it by hand.

| Setting                 | Default                               | Notes                                    |
|-------------------------|---------------------------------------|------------------------------------------|
| Theme                   | Amber gauge                           | The colours of the page, the same in every browser. In the file: `amber`, `rally`, `gunmetal`, `cherry`, `green`, `purple`, `oxblood`, `scope`, `contrast`, `light`, `powder`, `sand` or `original`. |
| Log folder              | `C:\Users\<you>\.romtrace`            | **Open log folder** opens it.            |
| logger.json folders     | `C:\Users\<you>\.romtrace`            | Looked at in order. The first folder that has `logger.json` is used. |
| Device plugin folders   | `C:\Users\<you>\.romtrace\plugins`    | The plugins in all of them are loaded, when RomTrace starts. If two folders have a plugin with the same name, the earlier folder's is used. |
| ECU definitions folder  | `C:\Users\<you>\.romtrace\ecu`        | The ECU definitions, as RomTrace JSON, RomRaider XML or EcuFlash XML. Its subfolders are looked in too, after it (those you can't read are skipped). At most 5,000 `.json` and `.xml` files. |
| Fast polling            | On                                    | One request, then the ECU keeps sending fresh values by itself: several times faster than asking for each row. Turn it off if your ECU has trouble with it. |
| Ignore the definition's min and max | Off                    | For definitions whose limits are wrong: changes on the ROM tab can go past them, but never past what the ROM can store. Nothing stops a value the ECU can't use, so leave it off unless you need it. It stays on until you turn it off, for every ROM. It's read when RomTrace starts and when you save the settings on the page; a change made to `settings.json` by hand while RomTrace runs isn't picked up. |

In `settings.json`, a path can start with `~` for your home folder, or use environment
variables like `%USERPROFILE%`:

```json
{
  "theme": "amber",
  "logFolder": "D:\\Logs",
  "definitionFolders": [ "~\\.romtrace", "D:\\Definitions" ],
  "pluginFolders": [ "~\\.romtrace\\plugins" ],
  "romDefinitionFolder": "~\\.romtrace\\ecu",
  "fastPolling": true,
  "ignoreDefinitionLimits": false,
  "showSimulator": false,
  "logRawPackets": false,
  "knock": {
    "fallingValues": [ "Feedback Knock Correction" ],
    "risingValues": [ "Knock Sum", "Knock Count" ],
    "detailValues": [ "Engine Speed", "Engine Load", "IAM" ]
  }
}
```

A setting the file leaves out keeps its default. Two are only in the file, not in the Settings
window. You can edit them while RomTrace is running: click the refresh button next to the
Cable list, in the connection panel, to use the change (**Save** in the Settings window does
too, and keeps them as the file has them).

| Setting         | Default                          | Notes                                        |
|-----------------|----------------------------------|----------------------------------------------|
| `showSimulator` | On in a Debug build, off in a Release build | Offer the simulator in the Cable list. |
| `logRawPackets` | Off                              | Write the packets to and from the ECU to the [application log](#application-log), in hex, bad answers too. While you send changes to the car, that includes the values written to it. It writes a lot, so turn it on only while chasing a cable or ECU problem. Used from the next Connect. |

### Knock

The **Knock** section of Settings says which logged values tell that the ECU heard knock.
Pick **Subaru** for a Subaru: Feedback Knock Correction falls, a knock sum or count rises, and
engine speed, load, boost, A/F, timing, throttle and IAM are shown. It's also what you get until
you change it.

Or pick **My own values** and open **Choose my own values**, one name per line. A value counts
when its name has the text in it, ignoring capitals.

- **A knock when one of these falls** (`fallingValues` in settings.json): like a knock
  correction pulling timing.
- **A knock when one of these goes up** (`risingValues`): like a knock count.
- **Show these with each knock** (`detailValues`): shown when you hover over a knock mark,
  after the open table's own axes and value.

Tick the knock values in the Logger tab, so they're logged.

## Application log

RomTrace keeps a log of what it did and what went wrong, to help work out problems:
`.romtrace/applicationlogs` in your home folder, one file a day (`romtrace-<date>.log`), kept
for two weeks. Every error the page shows is in it, with the details behind it. (These aren't
the CSV log files of live values: those go in the log folder.)

RomTrace.Core, RomTrace.Session, RomTrace.RomEditor and RomTrace.Replay write to the
standard .NET `ILogger`. RomTrace.Web sends that to the file with [Serilog](https://serilog.net).

## Cables

The Cable list shows:

- **Serial ports**, for serial cables: a Tactrix OpenPort 1.3, or a generic KKL / VAG-COM
  cable. `COM3` on Windows, `/dev/ttyUSB0` and the like on Linux and macOS.
- **J2534 devices** (Windows only), for pass-thru cables like the Tactrix OpenPort 2.0.
  These are found through the registry entries their driver installers create
  (`PassThruSupport.04.04`).
- **The simulator**, one entry for each of its drives, and two that go wrong when written to.

Most J2534 drivers are 32-bit DLLs, and a 64-bit program can't load a 32-bit DLL. That's
why RomTrace is built as x86 on Windows. Windows also shows a 32-bit program only the
32-bit drivers, so the list only offers drivers RomTrace can actually load.

## External devices (plugins)

Values from other devices, like a wideband O2 controller on its own USB or serial adapter,
can be shown and logged next to the ECU's. RomTrace has no devices built in: each one is a
plugin DLL, installed in a folder of its own in a plugin folder (see [Settings](#settings)):

```
C:\Users\<you>\.romtrace\plugins\MyWideband\MyWideband.dll
```

Then, in the connection panel (the connection button on the left), under **Other devices**:

1. Pick the device and the COM port its adapter is on, and click **Connect device**.
2. Its values appear in the parameter list, after the ECU's. Tick them like any other. A
   value with no recent reading from the device shows blank, and is left empty in the CSV file.

A device works without the ECU too: connect just the device and tick its values.

To write a plugin, see [src/RomTrace.PluginApi/README.md](src/RomTrace.PluginApi/README.md).

## Projects

Before adding a project or a feature, read [the design rules](docs/DESIGN-RULES.md): how the projects
are kept apart.

The app's projects are in `src`. The test projects, and the pretend plugin they use, are in
`tests`. `RomTrace.slnx` has them all, in solution folders by what they do
(AiAgent, Patching, RomEditor and so on), each with its tests. Put a new project in the folder it fits.

| Project           | What it is                                                             |
|-------------------|------------------------------------------------------------------------|
| `RomTrace.Core`   | Talks to the ECU and devices: connects, sends requests, reads values. No UI code. |
| `RomTrace.Cables.J2534` | Finds J2534 cables and talks to the ECU through them (Windows only). Any other kind of cable that isn't for every computer gets a project of its own too. Uses Core and J2534. |
| `RomTrace.Session` | What the app does (connect, tick, read, log to CSV, settings, profiles), without the UI. Uses Core, Settings, Profiles and Trace. |
| `RomTrace.Settings` | Reads and saves the settings (`settings.json`): where logger.json, plugins, ECU definitions and log files are, the knock values, the colour theme and so on. In a project of its own, so a part can use the settings without everything else the app does. Uses Profiles and Trace. |
| `RomTrace.RomEditor` | The ROM editor: finds a ROM's definition, reads and changes its tables, fixes the checksums and saves it, and can save the open ROM's definition as RomTrace JSON. Knows no format of definition file: each format is a project of its own that it's given. No UI code. Uses Core, Profiles and Trace. |
| `RomTrace.Definitions.Json` | Reads and writes RomTrace's own JSON definition files. Uses RomEditor. |
| `RomTrace.Definitions.RomRaider` | Reads RomRaider's XML definition files. Uses RomEditor. |
| `RomTrace.Definitions.EcuFlash` | Reads EcuFlash's XML definition files. Uses RomEditor. |
| `RomTrace.Definitions.Tests` | Tests for reading each format of definition file, with made-up files. |
| `RomTrace.Trace` | Follows the car across a ROM table from live values: where it is, the heat map, and where knock was heard. Also whether two ways of writing units match. Uses nothing else. |
| `RomTrace.Dialogs.Windows` | The Windows Open, Save and folder windows, through Windows' own functions. Uses RomEditor and Settings. |
| `RomTrace.Dialogs.Mac` | The macOS Open, Save and folder windows, through `osascript`. Uses RomEditor and Settings. |
| `RomTrace.Dialogs.Linux` | The Linux desktop's Open, Save and folder windows, through its file chooser portal over D-Bus. Its own project, as it's the only one that needs the Tmds.DBus.Protocol package. Web uses it only in a build for Linux, so the package isn't copied into the Windows and macOS builds. Uses RomEditor and Settings. |
| `RomTrace.Dialogs.Tests` | Tests for the macOS and Linux ones, that run on any computer. |
| `RomTrace.Trace.Tests` | Tests for the trace. |
| `RomTrace.Replay` | Replays and analyzes logs: reads a CSV log, plays it like a video, and finds pulls and knocks in it. No UI code. Uses Core and Trace. |
| `RomTrace.Replay.Tests` | Tests for the replay, with made-up logs. |
| `RomTrace.RomEditor.Tests` | Tests for the ROM editor, with a made-up ROM and definitions.  |
| `RomTrace.AgentRom` | What an AI agent can do with an open ROM: read its tables, change them, list the changes and save a copy, with the checks each change must pass. Also the switch that lets an agent work on the ROM open in RomTrace, and both ends of the link it does that through: a named pipe, or a socket file on macOS and Linux, for this user only. It can't reach the car: it uses no cable project. No UI code. Uses Profiles and RomEditor. |
| `RomTrace.AgentRom.Tests` | Tests for that switch and link, and for an agent's changes to the open ROM, with the ROM editor's made-up ROM. |
| `RomTrace.Mcp` | A program an AI agent's app starts, to let the agent read logs, see one on a ROM table, and read and change ROM tables (MCP, over standard input and output). It opens ROMs only from the folders named with `--rom-folder`, and the one open in RomTrace while the user lets it, and saves them only with `--allow-save`. It can't reach the car: it uses no cable project. Uses AgentRom, Settings, Profiles, Replay, RomEditor, Definitions.Json, Definitions.RomRaider and Definitions.EcuFlash. |
| `RomTrace.Mcp.Tests` | Tests for it, and for AgentRom on the agent's own copies, with made-up logs, ROMs and settings, and no agent. |
| `RomTrace.Web`    | The web server and the page (`wwwroot`: plain HTML, CSS and JavaScript). Uses Session, Settings, RomEditor, AgentRom, LiveTuning, PatchMaker, PatchMaker.Sh, PatchMaker.ShRunner, Cables.J2534, Definitions.Json, Definitions.RomRaider, Definitions.EcuFlash, Replay, Dialogs.Windows and Dialogs.Mac, and Dialogs.Linux in a build for Linux. |
| `RomTrace.Tests` | xUnit tests for Core, Session, Settings and Cables.J2534. They run without a car or a cable. |
| `RomTrace.Web.Tests` | Tests for the web server's WebSocket hub, and for the AI agent's switch, live tuning and its patch on the page. 32-bit on Windows, like RomTrace.Web. |
| `RomTrace.Profiles` | Saves and loads profiles: lists of ticked parameters. Also saves files so a power cut can't leave one half-written, which the settings, saved ROMs, the combined tables and definitions saved as JSON use too. |
| `RomTrace.Profiles.Tests` | Tests for the profiles.                                       |
| `RomTrace.PatchRecord` | Reads, writes and checks what a patch for live tuning leaves behind: its record in the ROM, and its marker in the ECU's RAM. Uses nothing else. |
| `RomTrace.PatchRecord.Tests` | Tests for it, with made-up bytes. |
| `RomTrace.LiveTuning` | Reads the copies of its tables that a patched ECU keeps in RAM, says which differ from the open ROM, and copies the car's values into the ROM when the user asks. Once the user turns writing on, it sends their changes to the car and checks that each was taken. Uses Core, PatchRecord and RomEditor. |
| `RomTrace.LiveTuning.Tests` | Tests for it, with a made-up patched ROM, and a pretend ECU or the simulator. |
| `RomTrace.PatchMaker` | Puts a live tuning patch in the open ROM and takes it out, from a file with what's known about the ECU. Tries the patch before it goes in. Knows no processor: making a patch for one and running one are projects of their own that it's given. It can't reach the car: it uses no cable project. No UI code. Uses PatchRecord and RomEditor. |
| `RomTrace.PatchMaker.Sh` | The part of the patch that's for the SH-2E processor: its machine code and how the ECU describes a table. Uses PatchMaker. |
| `RomTrace.PatchMaker.ShRunner` | The pretend SH-2E processor that runs a ROM's functions, to check a patch. Uses only PatchMaker, and shares nothing with PatchMaker.Sh: a mistake in one can't hide in the other. |
| `RomTrace.PatchMaker.Tests` | Tests for making the patch, with a made-up ROM and data file. |
| `RomTrace.PatchMaker.Sh.Tests` | Tests for the machine code: against bytes worked out by hand, and by running it on the pretend processor. |
| `RomTrace.PatchMaker.ShRunner.Tests` | Tests for the pretend processor: each instruction, against results worked out by hand. |
| `RomTrace.PluginApi` | What an external device plugin builds against: `IExternalDataSource`. See [src/RomTrace.PluginApi/README.md](src/RomTrace.PluginApi/README.md). |
| `RomTrace.TestPlugin` | A pretend device plugin for the tests. Not shipped with the app.  |
| `J2534`           | Talks to J2534 cable drivers. Knows nothing about SSM, so it can be copied into other projects. See [src/J2534/README.md](src/J2534/README.md). |
| `J2534.Tests`     | Tests for the J2534 library.                                           |

### Checking saving against real ROMs

Two tests in `RomTrace.RomEditor.Tests` check RomTrace against real ROMs. No real ROM is in this
repository, so the tests skip themselves unless two environment variables name folders that are
there, both outside the repository (it refuses a folder inside it, so real ROMs can't be
committed by accident):

- `ROMTRACE_REAL_ROMS`: a folder of ROM files (`.bin` or `.hex`). Subfolders are looked in too.
- `ROMTRACE_REAL_DEFS`: a folder of their ECU definitions, as RomTrace JSON, RomRaider XML or
  EcuFlash XML.

It never reads your settings or your `.romtrace` folder, and never changes anything in the two
folders: what it saves goes in a temporary folder, which it deletes.

In PowerShell, with made-up folders, for this one window only:

```
$env:ROMTRACE_REAL_ROMS = "D:\ExampleRoms"
$env:ROMTRACE_REAL_DEFS = "D:\ExampleDefs"
dotnet test tests/RomTrace.RomEditor.Tests -c Release --filter "FullyQualifiedName~RealRomTests" --logger "console;verbosity=detailed"
```

The detailed logger shows what was checked and what was skipped, by file name. As the report
names each file, first rename any file whose name says whose car it is (a customer's name, a
VIN).

For each original ROM, it checks that it opens, and that saved unchanged it's the same file byte
for byte. To check a change too, make one change to one value in RomRaider, save it as a new
file in the same folder, and write a file beside it named after it, with `.change.json` on the
end. Beside `example-tune.bin`, `example-tune.bin.change.json` (the names here are made up):

```json
{ "original": "example-original.bin", "table": "Example Base Timing", "part": "cells", "x": 3, "y": 5, "value": 14.5 }
```

- `original` is the ROM RomRaider started from, in the same folder.
- `table` is the table's name, exactly as written.
- `part` is `cells`, `xAxis` (the axis across the top) or `yAxis` (the one down the side). A
  2D table's axis is `xAxis`, though RomRaider's definitions call it the Y axis.
- `x` and `y` count from 1 at the top left, as RomTrace's grid shows the table (RomRaider can
  show a table turned round). A 2D table is one row, so it has `x` only, and a table of one
  value needs neither. An axis has only the one that counts along it.
- `value` is what was typed in RomRaider.

A ROM file with a `.change.json` beside it is one RomRaider saved; every other ROM file is an
original. The test makes the same change to the original in RomTrace, saves it, and checks
that only that value (and, on a 32-bit ECU with its checksums on, the checksums) changed, and
that the file is the same as RomRaider's byte for byte.

A ROM with no definition, a 32-bit one whose checksums were wrong when opened, or a file too
big to be a ROM is listed as skipped, with why. A ROM whose checksums are turned off, or whose
definition has no checksum table, is checked like any other. A ROM's line names its tables
whose min is the same as their max, and those with a value already outside their min and max,
if any: a definition may not mean those as limits, while RomTrace keeps values inside them.
The test fails if a change file
can't be used or its original was skipped, or if nothing at all was checked. With no change
file at all it can pass, but says that nothing was compared with RomRaider's. When the files
differ, the message says how many bytes, the first few, and whether they're inside the table.
Before blaming RomTrace, check the change file (the cell counted as RomTrace shows the table)
and whether RomRaider rounded the typed value to another stored value.

The second test checks finding the checksum table in the ROM itself. For each 32-bit ROM whose
RomRaider definition gives its checksum table, with good checksums, the table RomTrace finds
must be that one, with the same checksums. It also counts the ROMs with an EcuFlash definition
for which it found one table, none or more than one. It names ROMs only by their number in the
list, never by file name.

## Where to look in RomTrace.Core

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `SsmPacket.cs`              | Builds request packets and reads the ECU's responses.                |
| `IEcuConnection.cs`         | What every kind of cable can do: identify the ECU, read addresses.   |
| `SerialEcuConnection.cs`    | Sends packets through a COM port at 4800 baud.                       |
| `ICableFinder.cs`           | Finds one kind of cable. A kind that isn't for every computer implements it in its own project. |
| `Cable.cs`                  | One entry in the Cable list: its name, and how to connect through it. |
| `TimeLimitedEcuConnection.cs` | Gives up on a cable's driver that never comes back, so it can't stop everything else. |
| `SimulatedEcuConnection.cs` | A fake ECU for testing at your desk.                                 |
| `SimulatedDrive.cs`         | The fake ECU's pretend drives, second by second.                     |
| `SimulatedValues.cs`        | Matches a parameter to the pretend drive by its name, in its units.  |
| `ParameterDatabase.cs`      | Reads `logger.json` to find out what can be logged and where it is.  |
| `LoggableValue.cs`         | A value logger.json has, in one set of units, whatever the ECU.      |
| `ILogParameter.cs`          | Anything you can tick and log: an ECU parameter or a device value.   |
| `Parameter.cs`              | One value from the ECU, and how to turn raw bytes into a real number. |
| `DeviceParameter.cs`        | One value from an external device plugin.                           |
| `PluginLoader.cs`           | Loads device plugins from the plugin folders.                       |
| `ExpressionEvaluator.cs`    | Works out formulas from logger.json, like `32+9*(x-40)/5`.           |
| `LiveDataReader.cs`         | The background read loop. **Read this one first.**                   |

## Where to look in RomTrace.Session

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `LoggerSession.cs`          | Everything the app does (connect, tick, read, log), without the UI. |
| `UiMessages.cs`             | The commands the page sends, and the messages it gets back.          |
| `CsvLogging.cs`             | The open log file: starting and naming it, the rows written, closing it. |
| `CsvLogWriter.cs`           | Writes the CSV file while logging is on.                             |

## Where to look in RomTrace.RomEditor

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `RomSession.cs`             | What each ROM tab command does, without the UI. **Read this one first.** |
| `RomSession.CombinedTables.cs` | The same class: combined tables' recipes, checking, saving and removing them, and the typed values. |
| `RomSession.Compare.cs`     | The same class: opening a ROM to compare with, and copying from it.  |
| `RomSession.OtherCode.cs`   | The same class: the way for other code to edit and save the open ROM, and to hear when another is opened. |
| `RomToEdit.cs`              | What that other code gets, and what it gives back.                   |
| `RomEditRefusedException.cs` | Why the open ROM couldn't be edited or saved now.                   |
| `OpenTables.cs`             | The open tables, in the order of their tabs, and which is in front.  |
| `OpenTableTrace.cs`         | Follows the car across every open table, on the reader's thread.     |
| `AxisFollowing.cs`          | Says why the car can't be followed along a table's axis.             |
| `KnownLoggedValues.cs`      | Every value logger.json says can be logged, read again when it changes. |
| `TableMessages.cs`          | Builds the message for the table in front.                           |
| `RomMessages.cs`            | The ROM tab's commands, and the messages it gets back.               |
| `DefinitionModel.cs`        | A definition, from any format, as records.                           |
| `IRomDefinitionFormat.cs`   | What each format of definition file can do: say which files are its own, list their ROMs, read one. |
| `DefinitionChain.cs`        | Follows a ROM's definition to the ones it's based on.                |
| `RomDefinitionFinder.cs`    | Finds the definition whose ID is in the ROM, in any of the formats, and the ones it's based on. |
| `TableResolver.cs`          | Joins a ROM's tables with the ones they're based on.                 |
| `TableDefinition.cs`        | One table: where its cells and axes are, and how they're stored.     |
| `StorageType.cs`            | How a number is stored: uint8, int16, float and so on.               |
| `Scaling.cs`                | Turns stored numbers into values, and back, with the definition's formulas. |
| `RomImage.cs`               | The ROM's bytes, as opened and as changed, with undo and redo, and the name of who changed each value last. |
| `SixteenBitRom.cs`          | A 16-bit ECU's ROM: its checksums are never checked or fixed.        |
| `ThirtyTwoBitRom.cs`        | A 32-bit ECU's ROM: its checksums are checked, and fixed on saving.  |
| `RomFiles.cs`               | Reading ROM files, the paths typed for them, and where to save.      |
| `ValueEditor.cs`            | Sets, adds, multiplies, steps and pastes values.                     |
| `ComparedRom.cs`            | A second ROM to compare with: which tables and values differ.        |
| `TableCopier.cs`            | Copies a table from that ROM, exactly or onto this table's axes.     |
| `TableInterpolation.cs`     | Works out a table's value between its cells.                         |
| `Recipes.cs`                | The recipes for combined tables, and reading and saving `table-stacks.json`. |
| `CombinedTableBuilder.cs`   | Checks a recipe made in the builder, and saves or removes one.       |
| `CombinedTable.cs`          | A combined table: a base table with its parts put together, worked out from the ROM. |
| `CombinedTableFinder.cs`    | Finds the combined tables a ROM has, lining up their parts, or why a recipe can't be made on it. |
| `TypedValues.cs`            | The values typed in above a combined table: their keys, and where each starts. |
| `CombinedTableText.cs`      | A combined table's boxes, "Shown at" line, hover text and description, for the page. |
| `ValueColours.cs`           | The colours of a table's values, blue (lowest) to red (highest).     |
| `SubaruChecksum.cs`         | Checks and fixes the checksums.                                      |
| `SubaruChecksumFinder.cs`   | Finds the checksum table in the ROM, when its definition doesn't say where it is. |
| `EcuKind.cs`                | Whether the ECU is 16-bit or 32-bit, from the definition's memModel. |
| `IFileDialogs.cs`           | The computer's Open, Save As and folder windows, where it has them. |

## Where to look in RomTrace.Trace

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `TableTrace.cs`             | Where live values put the car in a table, and the heat map.          |
| `KnockSettings.cs`          | Which values tell of knock and which are shown with it; the presets. |
| `KnockWatcher.cs`           | Tells from the knock values when the ECU has just heard knock.       |
| `KnockCollector.cs`         | Keeps each knock heard, with the values at the time.                 |
| `ValueKeys.cs`              | Tells a row's values apart, even two with the same name and units.   |
| `KnockEvent.cs`             | One knock: when, and the values at the time.                         |
| `LogRows.cs`                | The rows of one log, kept apart from the next log's.                 |
| `AxisPosition.cs`           | Where a value falls along an axis, between two of its labels.        |
| `UnitsMatch.cs`             | Whether a logged value's units are the ones a table uses.          |
| `LiveValue.cs`              | One live value: its parameter, units, and value.                     |

## Where to look in RomTrace.Replay

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `ReplaySession.cs`          | Everything replaying does, without the UI. **Read this one first.**  |
| `ReplayMessages.cs`         | The replay's commands, and the messages it sends back.               |
| `LogFolder.cs`              | The log folder: lists its logs, and reads one by its name, up to 10 MB at once. |
| `CsvLogReader.cs`           | Reads a CSV log, and finds which parameter each column is.           |
| `Replayer.cs`               | Plays a log: play, pause, speed and seek, with no clock of its own.  |
| `LogAnalyzer.cs`            | Finds the pulls, knocks and boost spikes in a whole log.             |
| `LogColumnRoles.cs`         | Works out which column of a log is engine speed, boost and so on.    |
| `LoggedRun.cs`              | One log, read: each row's time and values.                           |

## Where to look in RomTrace.Mcp

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `Program.cs`                | Reads the options and starts the server. **Read this one first.**    |
| `StartOptions.cs`           | The options it's started with.                                       |
| `Protocol/`                 | Reads the agent's messages, runs the tool asked for, and answers. Knows nothing of logs or ROMs. |
| `Tools/LogTools.cs`         | The tools for logs.                                                  |
| `Tools/LogOnTableTool.cs`   | The tool that shows a log on a ROM's table, cell by cell.            |
| `Tools/CellsUsed.cs`        | Adds up the rows, knocks and values in each cell of the table.       |
| `Tools/LogFiles.cs`         | Lists and reads the logs in the log folder, for the tools.           |
| `Tools/LogParts.cs`         | Finds the rows and columns of a log the agent asked for.             |
| `Tools/RomTools.cs`         | The tools that find, open and read ROMs.                             |
| `Tools/RomChangeTools.cs`   | The tools that change a ROM in memory, list the changes and close it. |
| `Tools/RomSaveTool.cs`      | The tool that saves a ROM, if the user allows it.                    |
| `AllowedFolders.cs`         | Says which paths the agent may use.                                  |
| `RomDrafts.cs`              | The copies that are open, with their changes.                        |
| `RomInRomTrace.cs`          | The ROM open in RomTrace, for as long as the user lets the agent work on it. |

## Where to look in RomTrace.AgentRom

| File                        | What it does                                                         |
|-----------------------------|----------------------------------------------------------------------|
| `TableChanger.cs`           | Changes a table, with every check a change must pass, and lists the changes. **Read this one first.** |
| `TableReader.cs`            | Lists a ROM's tables, and reads one.                                 |
| `TableShape.cs`             | A table's size and the full values of its axes, to place a log's rows on it. Only reads. |
| `RomSaver.cs`               | Saves a ROM as a new file, with the list of its changes beside it: the only one that writes files. |
| `AgentAccess.cs`            | The switch that lets an agent work on the ROM open in RomTrace, and the agent's only way to that ROM. |
| `AgentMessages.cs`          | That switch's command and message.                                   |
| `AgentLink.cs`              | RomTrace's end of the link, there only while the switch is on. It takes six requests and nothing else: five of the agent's tools, and one that only reads a table's shape, for seeing a log on it. |
| `AgentLinkClient.cs`        | The agent's end of it.                                               |
| `AgentLinkName.cs`, `LinkMessages.cs`, `LinkLines.cs` | Where the two ends meet, what they say, and how it's sent: one JSON object a line. |
| `NewFileName.cs`            | The rules for a new file's name.                                     |
| `RomDraft.cs`               | An open ROM, with its definition and its changes.                    |
| `RomAnswer.cs`              | What the answers about a ROM have in common.                         |
| `SharedValues.cs`           | Finds other tables in the same bytes as a change, and any that mean it must be refused. |
| `ChangeList.cs`             | Every change in a ROM, for the answer and the text file.             |
| `TablePart.cs`              | A table's cells or one of its axes, by the name the agent uses.      |
| `CellRange.cs`              | Which cells the agent asked for.                                     |
| `ToolArguments.cs`          | Reads what the agent sent with a tool.                               |
| `ToolException.cs`          | Why a tool was refused, in words for the agent.                      |
| `Answer.cs`                 | Puts together the answers, a part of a long list at a time.          |

## How the page and RomTrace talk

The page (`src/RomTrace.Web/wwwroot`) does nothing itself. `app.js` starts it, and each part of the
page has a JavaScript module of its own, like `parameters.js` and `gauges.js`. It sends what the user does to
RomTrace as JSON over a WebSocket, like `{ "type": "connect", "cable": "COM3" }`, and draws
whatever RomTrace sends back:

- a **state** message with everything on screen, whenever any of it changes,
- a **row** message for each row of live values,
- an **error** message when something goes wrong,
- a **romState** message for the ROM tab, with the open tables and which is in front, and a
  **romTable** message with the one in front (`rom.js` and `romTable.js`, with `romTabs.js`
  for the tabs and the user's place in each, `romTableSwitcher.js` for going to another one from
  the keyboard,
  `romGridDrawing.js` drawing the grid, `romValueBoxes.js` the boxes for typing values,
  `romTypedValues.js` the boxes for a combined table's typed values, `romGraph.js` its graphs,
  `romCompare.js` for comparing with another ROM, and `romCombinedBuilder.js` for making and
  changing combined tables). While the user is typing a value, `waitForTyping.js` holds back
  somebody else's change to the ROM, and draws it once the typing ends,
- a **romCombinedCheck** message answering the combined-table builder's check, for the page
  that asked (`romCombinedBuilder.js`),
- a **romCombinedDone** message saying whether saving or removing a combined table worked, for
  the page that asked (`romCombinedBuilder.js`),
- a **romTrace** message for each row of live (or replayed) values, showing where the car is
  in the table in front, and its heat map. One with no place and no values comes when another
  table comes to the front, a page connects, or a replay opens or closes (`romTrace.js`),
- a **romKnocks** message with the knock marks for the table in front, each time a table is drawn and
  when they change (`romTrace.js`),
- a **folderPicked** message with the answer from the folder window (`settings.js`),
- **replayState** messages for replaying logs (`replay.js`),
- a **logAnalysis** message with a whole log for the Analyze page (`analyze.js`),
- an **agentState** message saying whether an AI agent may work on the open ROM, and why if it
  stopped by itself (`agentSwitch.js`, with the switch and the line above the table),
- a **liveState** message saying how the open ROM's tables compare with a patched car's, and whether
  changes go to it (`romLive.js`, with `romLiveWriting.js` for sending changes and `romCarMark.js` for
  the mark on a table that differs),
- a **patchState** message with the patch the open ROM has, and the tables one can be made for
  (`romPatch.js`).

`LoggerSession` handles the commands, one at a time. Commands whose type starts with `rom.`
go to `RomSession` instead, and those starting with `replay.` go to `ReplaySession`.
`agent.allow` goes to `AgentAccess`, through `AgentOnPages`, without waiting for any other command.
Those starting with `live.` go to `LiveTuner` or `StartFromCar`, through `LiveOnPages`.
Those starting with `patch.` go to `OpenRomPatch`, through `PatchOnPages`.
`ClientHub` passes messages between them and every open page, so two tabs show the same thing.
`Program.cs` joins the three: live rows and replayed rows both go to `RomSession`.

Talking to the ECU is slow: each request takes 50-200 ms at 4800 baud. Fast polling (on by
default) sends the request once, and then the ECU keeps sending fresh answers by itself, so
only the answers use the wire. Even so:

- `LiveDataReader.RunAsync` runs the read loop on a background thread with `Task.Run`.
- Each row goes to `LoggerSession` on that thread. It writes the row to the CSV file, if
  logging is on, and sends it to the page and to `RomSession` for the trace. The log file has a lock, because commands can
  switch logging on and off while rows arrive.
- RomTrace reads whenever something is connected and ticked. When the ticks change, or the
  connection it reads from is closed, the session cancels a `CancellationToken`. The loop
  sees it and finishes after the current row, and the session closes the CSV file if one is
  open. Then, if anything is still ticked, it starts a new loop for the new ticks.
- Connecting does the same thing on a smaller scale: `await Task.Run(...)` for each slow step.

## Not supported (yet)

- Calculated parameters (the ones in logger.json with `depends`, like Injector Duty Cycle).
- J2534 drivers older than version 04.04 (the ones without `PassThruOpen`).
- Any particular external device (PLX, LM-1...). The plugin interface is there, but no
  plugins are written yet.

## Credits

### Inspiration: Lumberjack, by Nate Waddoups

RomTrace is inspired by Lumberjack, the SSM data logger in Nate Waddoups' C# SSM library
and utilities: [natewaddoups/SSM](https://github.com/natewaddoups/SSM) (also at
[LegacyNsfw/SSM](https://github.com/LegacyNsfw/SSM)). RomTrace is a new program, written
from scratch for .NET 10 with its own design, but Lumberjack's source was open for reference
while it was written. To be specific:

- No code from the SSM project is used here.
- The J2534 settings in `J2534EcuConnection.cs` (`P1Max` 2, `P3Min` 0, `P4Min` 0 and
  `Loopback` 1) are the ones the SSM project's J2534 library uses (in its
  `J2534/PassThruChannel.cs`).

The SSM project doesn't include a license.

### Parameter definitions: RomRaider

What RomTrace can log, and how, comes from [RomRaider](https://www.romraider.com)
([source](https://github.com/RomRaider/RomRaider)), the open-source Subaru tuning and logging
suite, licensed under the GPL, version 2 or later. Its logger definitions list each
parameter's address and formula, and which bit of the ECU's init data says the ECU supports
it. Newer definitions are maintained by the community in
[Merp/SubaruDefs](https://github.com/Merp/SubaruDefs).

None of that data is in this repo. You convert the definitions to `logger.json` yourself with
the LoggerXmlToJson tool, and the tests use `tests\RomTrace.Tests\TestData\sample-logger.json`, a
tiny hand-written file in the same format.

The ROM editor uses RomRaider's ECU definitions (`ecu_defs.xml` and the like): it reads them
straight from your folder, or you convert them with the RomDefsXmlToJson tool. Only the file
format is read from RomRaider (its element and attribute names); none of RomRaider's data
ships with RomTrace. The tests use a made-up ROM,
`tests\RomTrace.RomEditor.Tests\TestData\sample-rom-defs.json`, and made-up XML written inline
in `tests\RomTrace.Definitions.Tests\RomRaiderDefinitionFormatTests.cs`. How the checksums work,
and how the definitions are read, was checked against RomRaider's source; none of its code is
copied here.

Thanks to both projects, and to the RomRaider community, for the years of reverse-engineering
that made the SSM protocol and these definitions public.

### ECU definitions: EcuFlash

The ROM editor also reads EcuFlash's ECU definitions (EcuFlash is
[Tactrix](https://www.tactrix.com)'s flashing tool), straight from your folder. Only the file
format is read (its element and attribute names), learned from how definition files are
written; no code is copied from EcuFlash. No EcuFlash definitions or data are in this repo or
ship with RomTrace: the tests use made-up XML written inline in
`tests\RomTrace.Definitions.Tests\EcuFlashDefinitionFormatTests.cs`.

## Trademarks

RomTrace is an independent project. It isn't affiliated with or endorsed by Subaru
Corporation, RomRaider, EcuFlash or Tactrix. Their names are used only to say what RomTrace
works with, and any trademarks belong to their owners.

## Licence

Copyright (C) 2026 Waclaw Stypula.

RomTrace is free software, under the same licence as RomRaider: the GNU General Public
License, version 2 or (at your option) any later version. See [LICENSE](LICENSE). It comes
with no warranty.

The release packages also carry code from others (.NET, Serilog, and on Linux
Tmds.DBus.Protocol), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Serilog's licence, Apache 2.0, works
with version 3 of the GPL but not version 2, so a release package as a whole is under
version 3 or later. Each package carries that version's text too: `LICENSE-GPL-3.0.txt`,
kept in `packaging`.

.NET's own notices are in `packaging`, for the .NET version the packages carry (10.0.12).
When the .NET SDK is updated, replace them with the new version's, from the
`THIRD-PARTY-NOTICES` files in the dotnet/runtime and dotnet/aspnetcore repositories, and
change the version in THIRD-PARTY-NOTICES.txt.
