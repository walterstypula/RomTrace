# RomTrace user guide

RomTrace shows and records live values from a Subaru's ECU, and edits the tables in its ROM. It runs on
Windows, macOS and Linux. Its window is a page in your browser, which only your own computer can reach.

Two parts have their own guide: [live tuning](LIVE-TUNING.md) (changing tables while the engine runs) and
[using an AI agent](AI-AGENT.md).

## Contents

**Getting started**
- [Install it](#install-it)
- [What you need](#what-you-need)
- [Your first five minutes](#your-first-five-minutes)
- [Try it without a car](#try-it-without-a-car)
- [Finding your way around](#finding-your-way-around)

**Logging**
- [Connect to the car](#connect-to-the-car)
- [Pick what to show](#pick-what-to-show)
- [Record a log](#record-a-log)
- [Profiles: save your ticks](#profiles-save-your-ticks)
- [Look through a log](#look-through-a-log)

**ROMs**
- [Before you flash](#before-you-flash)
- [Open a ROM](#open-a-rom)
- [Open tables](#open-tables)
- [Change values](#change-values)
- [Save a ROM](#save-a-rom)
- [See where the car is in a table](#see-where-the-car-is-in-a-table)
- [Replay a log on a table](#replay-a-log-on-a-table)
- [Compare two ROMs, and copy between them](#compare-two-roms-and-copy-between-them)
- [Combined tables](#combined-tables)
- [Make your own combined table](#make-your-own-combined-table)

**Reference**
- [Keyboard shortcuts](#keyboard-shortcuts)
- [Marks and colours](#marks-and-colours)
- [Settings](#settings)
- [Cables](#cables)
- [Other devices, like a wideband](#other-devices-like-a-wideband)
- [Where RomTrace keeps its files](#where-romtrace-keeps-its-files)
- [Writing combined tables by hand](#writing-combined-tables-by-hand)
- [When something goes wrong](#when-something-goes-wrong)

---

# Getting started

## Install it

1. Unpack the release package for your computer. It carries everything it needs, .NET too.
2. Run `RomTrace` (`RomTrace.exe` on Windows). It opens `http://localhost:5280/` in your browser.
3. To stop it, click **Off** at the bottom of the bar on the left.

The packages aren't signed by a known publisher, so the first time:

- **Windows** may say it protected your PC. Click **More info**, then **Run anyway**.
- **macOS** may refuse it. Clear the download mark from the unpacked folder:
  `xattr -dr com.apple.quarantine RomTrace-<version>-osx-arm64`
- **Linux** may say it can't find ICU. Install it with `sudo apt install libicu-dev`, or your
  distribution's ICU package.

To run it from the source code instead, see the [README](../README.md#running-it).

## What you need

RomTrace comes with no data about any ECU. You add it once:

| For | You need | Where it goes |
|---|---|---|
| Logging | `logger.json`, made from RomRaider's logger definitions | `.romtrace` in your home folder |
| Editing ROMs | RomRaider's or EcuFlash's ECU definitions, as they are | `.romtrace/ecu` in your home folder |
| The car | A [cable](#cables) | |

Your home folder is `C:\Users\<you>` on Windows and `~` on macOS and Linux. Both folders can be changed in
[Settings](#settings).

**To make `logger.json`**, run the LoggerXmlToJson tool in the release package on RomRaider's `logger.xml`:

- Windows: `.\LoggerXmlToJson.exe convert logger.xml C:\Users\<you>\.romtrace\logger.json`
- macOS and Linux: `./LoggerXmlToJson convert logger.xml ~/.romtrace/logger.json`

RomRaider's definitions are kept by its community: see [Credits](../README.md#credits).

## Your first five minutes

1. Click the connection button on the left (**Not connected**), pick your cable and click **Connect**. The
   panel shows the ECU's ID.
2. Click **Parameters** and tick what you want to see. The values show at once.
3. Turn on **Log to CSV file** to record them, and off to stop.
4. Click **Analyze** on the left and pick the log, to see its pulls and knocks.
5. Click **ROM** on the left, then **Open ROM...**, and pick a table.

No car nearby? Use the Simulator, next.

The pictures in these guides are of the Simulator and a made-up ROM. **Don't copy values from them.**

## Try it without a car

The Simulator pretends to be an ECU on a drive, round and round. In a release package it's off. To turn it
on, add `"showSimulator": true` to [settings.json](#settings) (if there's no such file, make one with just
`{ "showSimulator": true }` in it), then click the refresh button by the Cable list. It needs `logger.json` too.

| Simulator drive | What it does |
|---|---|
| around town | Idle, pulling away, one full-throttle pull with a little knock, cruising, stopping |
| 4th gear pulls | Full throttle from 2500 to 6700 rpm, no knock |
| 4th gear pulls with knock | The same, with knock around 3700 rpm and more above 5000 |
| 4th gear part-throttle pulls | Two-thirds throttle, about half the boost |
| 3rd gear pulls, lean at the top | Boost creeps up, and it goes lean and knocks near the top |
| 5th gear pulls from low rpm | A slow pull that knocks as the turbo spools |

Two more go wrong on purpose, for trying [live tuning](LIVE-TUNING.md#try-it-without-a-car-first).

## Finding your way around

The bar on the left has:

| Button | What it's for |
|---|---|
| Connection | Connect to the car and to other devices |
| **Logger** | Live values, and recording them |
| **Analyze** | Look back through a log |
| **ROM** | Open, change and save a ROM |
| **Settings** | Folders, colours, knock and so on |
| **Off** | Stop RomTrace |

You can have the page open in more than one browser tab. They all show the same thing.

---

# Logging

## Connect to the car

1. Plug the cable in, and turn the car's key on.
2. Click the connection button, pick the cable and click **Connect**. See [Cables](#cables) for which is which.

If the ECU stops answering, RomTrace disconnects. Click **Connect** to carry on: your ticks are kept.

![Picking a cable and connecting](images/connect.png)

## Pick what to show

- **Parameters** opens and closes the list. Tick and untick at any time.
- A value with more than one unit, like a temperature in C and F, is one row: pick the unit in its list.
- **Ticked only** hides the rest.
- Show the values as **Tiles** (big numbers with a trend line), **Table** or **Gauges**.
- Each value shows its lowest and highest. **Reset min/max** starts them again, and so does reloading the page.

![Live values as tiles, with the parameter list open](images/live-values.png)

The same values as gauges, while recording a log:

![Live values as gauges](images/gauges.png)

Fewer ticks means faster updates.

## Record a log

1. Tick what you want in the log. For [knock marks](#see-where-the-car-is-in-a-table), tick the knock values too.
2. Turn on **Log to CSV file**. **● REC** shows while it records.
3. Turn it off to stop. The status line says where the file is.

Each time starts a new file, `romtrace-<date>.csv`, in the log folder. Changing the ticks while recording starts
a new file too, as a CSV file's columns can't change.

## Profiles: save your ticks

A profile is a saved list of ticks, like "Track day".

- **Save to profile...** saves what's ticked now.
- Pick one in the **Profile** list to tick what it has. **Delete** deletes the one shown.
- RomTrace starts with the profile you used last.
- Ticking things afterwards doesn't change the profile. Save again under the same name to change it.
- A profile works on any car. What a car doesn't have is left unticked, and stays in the profile.

## Look through a log

Click **Analyze**, and pick a log on the left (up to 10 MB). RomTrace lists the pulls, knocks and boost spikes it
finds, and shows the top boost, peak rpm and worst knock correction. Click any of them to go there.

![A log on the timeline, with its pulls and knocks](images/analyze.png)

| View | What it's for |
|---|---|
| **Timeline** | Values over time. Hover to read, scroll to zoom, drag to move. Click a place for a button to play the log from there on the ROM table. |
| **Grid** | Every row sorted into cells by two values, like engine speed and load, showing the average, lowest, highest or number of samples of a third. Faded cells have fewer than 5 samples. |
| **Compare pulls** | Two pulls over each other, lined up by engine speed. |

How it decides:

- A **pull** is the throttle at 80% or more while the revs climb at least 1,000 rpm, for 2 seconds or more.
- A **knock** follows the [knock settings](#knock).
- A **boost spike** is 2 psi or more above where the boost settles just after.

---

# ROMs

## Before you flash

**Don't flash a ROM saved by RomTrace yet.** Saving has only been tested in full on made-up ROMs. Two checks are
still to be done: comparing a save with RomRaider's, and opening a saved 16-bit ROM in a flashing tool.

RomTrace never flashes the car. When you do flash, with your own tool:

- Keep the ROM file that's in the car now, and be sure you can flash it back.
- Read what RomTrace said about the checksums when you saved. Where it didn't fix them, your flashing tool must.

## Open a ROM

1. Click **ROM** on the left, then **Open ROM...**, and pick the file (`.bin` or `.hex`).
2. RomTrace finds the definition by the ID in the ROM, and shows the car, whether its ECU is 16-bit or 32-bit, and
   whether its checksums are good.

The status says which definition it used, and how many tables it had to leave out because it can't show them.
The [application log](#where-romtrace-keeps-its-files) says which, and why.

**Save definition as JSON**, on the **ROM** tab, writes this ROM's definition as one file in the ECU definitions
folder, for you to change. RomTrace uses it from then on. Delete it to go back to the original.

Opening another ROM asks first if this one has changes that aren't saved.

If one ROM is in several definition files, RomTrace's JSON is used first, then RomRaider's, then EcuFlash's.

## Open tables

The side bar has four tabs: **Tables**, **Compare**, **Replay** and **ROM**. The arrow at its top folds it away.

- **Search tables** finds a table by name. **Modified only** shows those you've changed.
- Each table opens in its own tab above the grid, as many as you like. **×** or a middle-click closes one. Your
  changes stay in the ROM.
- **Ctrl+P** goes to another open table: type part of its name and press Enter. Ctrl+P, Enter goes back and
  forth between two.
- The **i** by the table's name says what the table is for.
- **View** has the graphs, the heat map, the knock marks and the other ROM's table.

Opening a table ticks the logger values its axes follow, so it can show where the car is.

## Change values

1. **Pick cells:** click or drag. Shift+click or Shift+arrows stretch the selection. Axes can be picked too.
2. **Change them:**

| To | Do this |
|---|---|
| Set them all | Type a number, press Enter. For a minus number, press F2 or Ctrl+F first: **-** on its own steps them down |
| Change one | Double-click it, or press F2 |
| Step them up or down | **+** or **-** |
| Add to them | Ctrl+U. A minus number takes away |
| Multiply them | Ctrl+M. 1.1 makes them 10% bigger, 0.9 makes them 10% smaller |
| Do it with the mouse | Type a number in the box above the table, then click **=** (set), **+** (add) or **×** (multiply) |
| Copy and paste | Ctrl+C and Ctrl+V, to and from Excel too |
| Undo and redo | Ctrl+Z and Ctrl+Y |

Undo takes back the last change to the ROM, whichever table it was in. The status says which.

**What you type may be rounded.** The ROM can only store certain values, so it becomes the nearest one. It also
never goes past the definition's min and max, unless you copy it from another ROM or from the car. If those are wrong for your ROM, **Ignore the definition's min and
max** in [Settings](#settings) turns them off. Use it with care: nothing then stops a value the ECU can't use.

A switch (on or off, or a few choices) shows as buttons.

## Save a ROM

Click **Save as...**. It's always a new file: RomTrace never writes over one. After saving, undo starts again.
On macOS and Linux the Save window may ask whether to replace a file. RomTrace still won't, and says so.

What happens to the checksums:

| ROM | Checksums |
|---|---|
| 32-bit, and the definition says where they are | RomTrace fixes them |
| 32-bit, with an EcuFlash definition that uses `subarudbw` | RomTrace looks for them in the ROM, and fixes them if it finds exactly one table that fits. Only that table is checked, not every checksum the ROM might have |
| 32-bit, anything else | Not fixed: your flashing tool must |
| 16-bit | Not fixed: your flashing tool must |
| Checksums turned off in the ROM | Left as they are |

Opening and saving both say which it was.

## See where the car is in a table

While live values come in, the open table shows:

- **a ring** around the cell the car is in, and a fading line where it's been
- **Heat map**: cells tinted by how often the car has been there
- **Knock marks**: a mark in each cell where the ECU heard knock. Hover for how often, and the values at the time

Tabs behind keep counting too. **Reset heat map and knocks**, in **View**, starts again for every table.

![A table with a ring, a line, the heat map and knock marks](images/table-following-car.png)

If a table can't follow the car, a line above it says why. Most often an axis isn't ticked, or your ECU can't log it.

## Replay a log on a table

1. On the **Replay** tab, tick one or more logs and click **Replay**. The first one ticked plays.
2. Use play, pause, the speed and the slider along the bottom.
3. Click **Back to live values** when done.

The heat map and knock marks then show all the logs you ticked, up to 10 MB together (about 45 minutes).

![Replaying a log on a table](images/replay.png)

## Compare two ROMs, and copy between them

1. On the **Compare** tab, click **Compare with...** and pick the other ROM. It's only read, never changed.
2. Tables that differ have a purple dot. **Different only** shows just those.
3. In the grid, values that differ have a purple mark. Hover to see the other ROM's value.
4. To see both tables, pick **Their table** in **View**: **Beside** or **Below**.

A line above the table warns you when the two ROMs are for different kinds of ECU: the same table can then be stored
and scaled differently.

![Two ROMs' tables, one below the other, with purple marks where they differ](images/compare.png)

**To copy** from the other ROM into yours, use the two purple copy buttons, or right-click: the picked cells, or the
whole table. If the axes differ, it asks how:

- **Onto this table's axes** keeps your axes, and works out the values at your engine speeds, loads and so on.
- **Exactly** copies each value to the same place, and with the whole table the axes too. Only for tables of the
  same size.

Copied values can be past the definition's min and max.

## Combined tables

A combined table shows what the ECU really uses: a base table with others put together with it, like
total timing = base timing + knock correction advance × IAM. They're in the **Combined** category, at the top of the
list. Subaru's total timing is built in.

- **Change its cells like any other.** The base table changes, so that the total is what you typed. The other
  tables stay as they are.
- **Set the values it's worked out at** in the boxes above the grid, like IAM or coolant temperature. The line under
  them says what the table is shown at. They're only typed in, never taken from the car.
- **Hover over a cell** to see how its total is made.
- Its axes are the base table's: change them there.
- The definition's min and max hold for each table's own values, not for the total shown.
- **IAM** goes from 0 to 16 on a 16-bit ECU, and from 0 to 1 on a 32-bit one. The top is all of the advance.
- A cell that another table multiplies by less than 0.1 can't be changed here.
- One that's faded can't be worked out on this ROM. Hover to see why.

When you copy cells from another ROM's combined table, only your base table changes. So the totals match at the
values shown in the boxes, and may differ at others.

## Make your own combined table

1. Click **New combined table...** at the top of the list. Give it a name.
2. Pick the first table, the base. Its axes are used, and it's the one that changes when you type.
3. Click **Add a table** for each of the others, and pick how it's used. They're applied top to bottom.

   | Way | For |
   |---|---|
   | **Add** | A compensation in the same units, like degrees |
   | **Add × a value** | One that's scaled by something, like IAM |
   | **Add as a percentage** | Most fuel compensations |
   | **Multiply by** | A table that's a factor already, like 1.05 |

4. The window shows what the table will look like, and anything that needs putting right. Click **Save**.

It's kept for every ROM with those tables. **Change...** and **Remove...** are above the open table. Removing a combined
table never changes the ROM.

---

# Reference

## Keyboard shortcuts

| Keys | What they do |
|---|---|
| Arrows, Shift+arrows | Move, or stretch the selection |
| A number, then Enter | Set the picked cells |
| F2, Enter or double-click | Change one cell. Start here for a minus number |
| Escape | Leave it as it was |
| **+** and **-** | Small step |
| Ctrl with the number pad's **+** and **-** | Big step |
| Ctrl+F, Ctrl+U, Ctrl+M | Fill with, add, or multiply by a number |
| Ctrl+C, Ctrl+V | Copy, paste |
| Ctrl+Z, Ctrl+Y | Undo, redo |
| Ctrl+P (Cmd+P on a Mac) | Go to another open table |
| Left, Right, Home, End on the tabs | Move along the tabs. Enter opens one, Delete closes it |

The **?** button above a table lists them too.

## Marks and colours

| You see | It means |
|---|---|
| Blue to red numbers | The table's lowest to its highest |
| Bold, with a mark in the top right corner | You changed it. Hover to see what it was |
| Purple mark, top left | It differs from the ROM you compare with |
| Mark, bottom left | The ECU heard knock here |
| Two green stripes, bottom right | An AI agent changed it |
| **≠ car** | It differs from the table in the car, or has changes the car doesn't have yet ([live tuning](LIVE-TUNING.md)) |
| A dot by a table's name | It has changes. A purple one: it differs from the other ROM |

## Settings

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
Cable list, in the connection panel, to use the change (**OK** in the Settings window does
too, and keeps them as the file has them).

| Setting         | Default                          | Notes                                        |
|-----------------|----------------------------------|----------------------------------------------|
| `showSimulator` | On in a Debug build, off in a Release build | Offer the simulator in the Cable list. |
| `logRawPackets` | Off                              | Write the packets to and from the ECU to the [application log](#where-romtrace-keeps-its-files), in hex, bad answers too. While you send changes to the car, that includes the values written to it. It writes a lot, so turn it on only while chasing a cable or ECU problem. Used from the next Connect. |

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

## Other devices, like a wideband

RomTrace can show and log values from other devices next to the ECU's. Each kind needs a plugin; **none are
included, and none are written yet**. To write one, see [its README](https://github.com/walterstypula/RomTrace/blob/main/src/RomTrace.PluginApi/README.md).

1. Put the plugin in a folder of its own in the plugin folder, like
   `C:\Users\<you>\.romtrace\plugins\MyWideband\MyWideband.dll`, and start RomTrace again.
2. In the connection panel, under **Other devices**, pick the device and its COM port, and click **Connect device**.
3. Tick its values in the parameter list, after the ECU's. It works without the car too.

A value the device hasn't sent lately is blank, and left empty in the log.

## Where RomTrace keeps its files

All in `.romtrace` in your home folder, unless you change it in Settings:

| File or folder | What it is |
|---|---|
| `logger.json` | What the ECU can log |
| `ecu` | ECU definitions |
| `romtrace-<date>.csv` | Your logs |
| `profiles` | Your profiles |
| `settings.json` | Your settings |
| `table-stacks.json` | Your own combined tables |
| `patch-data` | [Patch data files](LIVE-TUNING.md#the-patch-data-file), for live tuning |
| `plugins` | Plugins for other devices |
| `applicationlogs` | What RomTrace did and what went wrong, one file a day, kept for two weeks |

## Writing combined tables by hand

Your own combined tables are in `.romtrace/table-stacks.json`. It's read when a ROM is opened. Each has a base and
its parts, each a list of table names: the first one the ROM has is used. The parts are applied in order.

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

## When something goes wrong

| Problem | What to do |
|---|---|
| It says there's no `logger.json` | Make it, and put it in the right folder: see [What you need](#what-you-need) |
| No cable in the list | Plug it in, install its driver, then click the refresh button by the list |
| A J2534 cable isn't in the list | It needs a 32-bit driver, version 04.04 or later, on Windows |
| "The driver is still stuck" | Unplug the cable and plug it in again. If that doesn't help, restart RomTrace |
| It connects, but reading fails | Turn off **Fast polling** in Settings |
| A parameter is missing | Your ECU doesn't have it, or RomTrace can't use its formula: the status says how many. Those worked out from others, like Injector Duty Cycle, aren't supported yet |
| No definition for my ROM | Put one in the ECU definitions folder. If it's there, the application log says why it wasn't used |
| A RomRaider ROM isn't opened | Its definition moves every address (a `ramoffset` other than 0), which RomTrace can't use |
| A table is missing | RomTrace can't show it: the application log says why |
| I have to type a file's path | RomTrace can't show your computer's windows, like over SSH or on Linux with no desktop |
| "Lost touch with RomTrace" | It has stopped. Start it again: the page reconnects by itself |
| Anything else | Look in the newest file in `.romtrace/applicationlogs` |
