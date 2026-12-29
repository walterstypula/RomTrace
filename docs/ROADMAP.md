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

## Status

One row for each entry below, what's next first. Change the row whenever an entry moves.

- **In progress**: being built now.
- **Planned**: written up, not started.
- **Waiting for the user**: only the user can do the next step, as the last column says.
- **Later**: an idea, not started.
- **Done**: built, tested and committed. Anything in the last column is still worth doing.

| Item | Status | Date | What's left |
|------|--------|------|-------------|
| [Draft the patch data file in the app](#draft-the-patch-data-file-in-the-app) | In progress | | Being built |
| [Finish checking saving against real ROMs](#finish-checking-saving-against-real-roms) | Waiting for the user | | A save from RomRaider to compare with, and a saved 16-bit ROM opened in a flashing tool. **Don't flash a ROM saved by RomTrace until then.** |
| [Try the file windows on a real Mac and a real Linux desktop](#try-the-file-windows-on-a-real-mac-and-a-real-linux-desktop) | Waiting for the user | | Try them on one Mac, and on Ubuntu with GNOME |
| [Try the finished pages in the real app](#try-the-finished-pages-in-the-real-app) | Waiting for the user | | Go through the list in the entry |
| [Live tuning: one table, kept the same in the ROM and on the car](#live-tuning-one-table-kept-the-same-in-the-rom-and-on-the-car) | In progress | | Steps 1 (read only) and 2 (writing) built 2026-12-18, steps 3 (making the patch) and 4 (the processor check) built 2026-12-19. Checked only with made-up ROMs, the Simulator, the machine code on a pretend processor, and one trial on one real 32-bit ROM (patch made, then taken out, giving back the identical file; not flashed). Nothing has run on a real ECU. Left: the steps by hand, and the list under "Before a first real flash" |
| [A tool that drafts a patch data file](#a-tool-that-drafts-a-patch-data-file) | Done | 2026-12-19 | Log the free RAM on a car, and check a draft by hand |
| [A cable driver that hangs stops every logger command](#a-cable-driver-that-hangs-stops-every-logger-command) | Done | 2026-12-19 | Never seen on a real cable: tested only with pretend drivers that hang |
| [See an AI agent's changes live in the ROM tab](#see-an-ai-agents-changes-live-in-the-rom-tab) | Done | 2026-12-16 | Try it in the real app with a real agent, and on Linux and Mac |
| [Let the agent see a log by table cell (MCP)](#let-the-agent-see-a-log-by-table-cell-mcp) | Done | 2026-12-16 | Try it with a Simulator log, in "Try the finished pages in the real app" |
| [Let an AI agent read logs and edit ROMs (MCP)](#let-an-ai-agent-read-logs-and-edit-roms-mcp) | Done | 2026-12-13 | Try it with a real agent app (Claude Desktop or Claude Code), and on Linux and Mac |
| [Open more than 12 tables](#open-more-than-12-tables) | Done | 2026-12-13 | Try it in the real app |
| [Switch to an open table from the keyboard](#switch-to-an-open-table-from-the-keyboard) | Done | 2026-12-13 | Try it in the real app |
| [Say when typing a value makes no difference](#say-when-typing-a-value-makes-no-difference) | Done | 2026-12-13 | Try it in the real app |
| [Open tables' tabs: wrapped, and all one size](#open-tables-tabs-wrapped-and-all-one-size) | Done | 2026-12-13 | |
| [Say which table an undo changed](#say-which-table-an-undo-changed) | Done | 2026-12-13 | |
| [Two logged values with one name and units, as knock values](#two-logged-values-with-one-name-and-units-as-knock-values) | Done | 2026-12-13 | |
| [Several tables open at once, in tabs](#several-tables-open-at-once-in-tabs) | Done | 2026-12-12 | Try it in the real app |
| [Small gaps in saying why a table can't follow the car](#small-gaps-in-saying-why-a-table-cant-follow-the-car) | Done | 2026-12-12 | Try it in the real app |
| [Say why a table can't follow the car, on the table itself](#say-why-a-table-cant-follow-the-car-on-the-table-itself) | Done | 2026-12-12 | Try it in the real app |
| [Two small gaps in following the car](#two-small-gaps-in-following-the-car) | Done | 2026-12-12 | |
| [A setting to ignore a definition's limits when they're clearly wrong](#a-setting-to-ignore-a-definitions-limits-when-theyre-clearly-wrong) | Done | 2026-12-12 | Try it in the real app |
| [Find the checksum table in the ROM itself when an EcuFlash definition gives none](#find-the-checksum-table-in-the-rom-itself-when-an-ecuflash-definition-gives-none) | Done | 2026-12-12 | |
| [Open EcuFlash and RomRaider definitions directly](#open-ecuflash-and-romraider-definitions-directly) | Done | 2026-12-12 | |
| [Check saving against real ROMs](#check-saving-against-real-roms) | Done | 2026-12-12 | "Finish checking" above |
| [Log files: never overwrite, always close](#log-files-never-overwrite-always-close) | Done | 2026-12-10 | |
| [Simplifications from a fresh architecture review](#simplifications-from-a-fresh-architecture-review) | Done | 2026-12-10 | Try the typed-value boxes in the real app |
| [Compare and copy combined tables](#compare-and-copy-combined-tables) | Done | 2026-12-10 | Try it in the real app |
| [Combine tables to see them work together](#combine-tables-to-see-them-work-together) | Done | 2026-12-10 | |
| [The Analyze page](#the-analyze-page) | Done | 2026-11-15 | |
| [ROM editing](#rom-editing) | Done | 2026-10-30 | |

## In progress

### Live tuning: one table, kept the same in the ROM and on the car

**The problem.** A tuner wants to change a table while the engine runs and feel or log the
result at once, not edit, save, flash and drive again. A Subaru ECU reads its tables from flash,
which can't be changed while it runs, and writing to its RAM changes nothing the engine uses. So
live tuning needs a patch in the ROM: it makes the ECU read chosen tables from a copy in RAM, and
RomTrace then writes that copy over SSM. RomTrace makes the patch itself. Underneath, the need is
a short loop that can be trusted: the table on screen and the table in the car must always be
the same, and RomTrace must never think they differ because of a bad read.

**Where it is (2026-12-19).** All four steps are built: 1 (read only), 2 (writing, with
read-back), 3 (making the patch) and 4 (the processor check, question 4), with tests, audits and
reviews. The entry stays In progress until the user has tried it all by hand and agrees.
- *Step 3, what was checked:* tests with made-up ROMs; the patch's machine code run on a pretend
  processor; and one trial on one real 32-bit ROM, where the patch was made and then taken out,
  giving back the identical file. That ROM was not flashed.
- *Step 3, how it differs from the design:* RomTrace comes with no knowledge of any ECU. The list
  of tables, their groups, which are picked at first, and where things are in the ROM all come
  from a patch data file the user supplies (question 6). So the list of safe tables, and that
  fuel cuts, limits and knock detection are left out, is only as good as that file. The README
  says to check this by hand.
- *Step 4, what was checked:* on the same real ROM, the check accepts a correct patch, with all 20
  tables and with 1, in under half a second. Each copied description was compared with its original
  too: only the address of the values differs. Then the patch was broken one bit at a time: every
  accepted break was in bytes the two functions don't read, or gave the same result.
- *Step 4, what it can't see:* wrong copied descriptions or pointers to them, as only the engine's own
  program reads those. Nor timing, real interrupts, or every path through the ECU's functions.
- *Not checked:* anything on a real car or ECU. No patch RomTrace made has been run by a real ECU
  or flashed. The steps to try by hand (docs/LIVE-TUNING.md, "Step 3" and "Try it without a car first") have
  not been done by the user.
- *Not checked:* the finished page in the real app with the Simulator. It was tried in a browser
  with pretend messages. To do under "Try the finished pages in the real app".
- *To prove on a car:* that the write's answer is a real read of the memory written. The session
  number, read separately at each check, gives some proof.
- *Half-written values (question 7) are a risk*, so step 3's patch must prevent them.
- *Known limit, as before:* with every table read, no ECU values ticked and sending off, a
  restart or another car isn't noticed. The README says so. While sending is on it's checked.
- *How step 2 ended up, and where it differs from the design:*
  - After the car takes the session number, everything is read from it again, so another car
    with the same patch can't be given the first one's bytes.
  - The marker is checked every 10 seconds, or every 30 while a log file is open (the design
    said not while logging).
  - A value the car refuses twice stays in the table, marked as differing, so undo doesn't get
    stuck (the design only said it isn't sent again).
  - A table is covered only if the patch's value size equals the definition's. The patch's RAM
    is at most 64 KB.

This is the first feature that writes to the car, and a wrong write goes straight into a running
engine. A shop must be certain which customer's car and ROM it is writing to, and never leave one
customer's values in another's car. Home tuners want the quick loop with the laptop on the seat.

**How it works.**
- **One table, not two side by side.** The table in the ROM tab and the car's live copy share a
  starting point, and every change after that goes to both. Nothing is written to the ROM file
  until the user saves, as today.
- **The patch describes itself.** The patched ROM holds a small record of what the patch did:
  its version, the ROM ID it was made for, and for each table its RAM address. At key-on the patch
  copies the tables into RAM and puts a marker in RAM with the version and ROM ID. RomTrace reads
  that record from the ROM and the marker from the car, so there is no separate file to supply.
  The Simulator pretends with the same record and marker.
- **One check, before every batch of reads or writes:** the marker is there, its version is one
  RomTrace knows, and its ROM ID is the open ROM's. If not, RomTrace does nothing and says which
  part failed. The marker is a few bytes, so the check is cheap enough to repeat every time, and
  it catches a cable moved to a car with a different patch without a disconnect. Two cars flashed
  with the same file look the same until step 2 gives each connection its own number.
- **Each table is in one of three states:** *in step* (a good reply from the car matched the
  table), *differs* (a good reply didn't match), or *not checked* (no good reply yet, including a
  change waiting for the car). A reply that fails its checksum is thrown away, never taken as a
  difference, so "couldn't read" is only ever shown as *not checked*.
- **Builds on what's there.** The ROM ID from connecting and the definition's ROM ID; Compare's
  differences and its copying of a table as one undo step; undo, redo and limits; saving with
  checksums fixed, as a new file; the logger's one connection; the Simulator.

**Done means.**

*Step 1: read only (nothing is written to the car).*
- With a patched ECU connected and its ROM open, RomTrace reads the car's copy of each patched
  table once per connection and keeps it, reading again only when the marker shows the ECU has
  restarted, after a lost connection, or when the user asks.
- If a table *differs*, RomTrace says so, with how many cells, and asks which to start from.
  In step 1 only "start from the car" is offered: it copies the car's values into the open table
  as one undo step. The message says that switching the car off puts its tables back to
  what was flashed. RomTrace reads again after any failed answer, but in step 1 it can miss a
  very quick restart. Once every table has been read, with no ECU values ticked, it asks the ECU
  nothing, so it doesn't notice a restart, an unplugged cable or another car at all. The README
  says so, and says to disconnect before moving the cable to another car, and to disconnect and
  connect again after switching the car off and on.
- A table the patch doesn't cover says it's ROM-only. A ROM without the patch says live tuning
  needs it.
- A reply that fails its checksum is read once more after a short pause. A timeout, or failing
  again, makes the table *not checked* with a plain message; the page and logging carry on.
- Reads go in small batches, between the logger's rows, over its one connection, and never start
  a new log file. Each batch leaves a gap of up to about 1.2 seconds in the rows, which the page
  says. So while a log file is being written, only the table on screen is read. Otherwise it's
  read first, then the rest.
- The Simulator pretends to have a patched ECU, so this can be tried without a car. The README
  says what it does and that nothing is written to the car.

*Step 2: writing, with read-back.* (Built 2026-12-18; see "Where it is".)
- A change counts only once it's correct both in the table and on the car. A changed cell is *not
  checked* ("waiting for the car") until it is written and read back. If the car has the new
  value, it's *in step*; if it still has the old one, the table goes back too and says the car
  didn't take it.
- Quick changes are gathered for a moment, and only each cell's last value is sent. Neighbouring
  cells go as one block write, whose reply holds what the ECU read back. A value the car already
  holds isn't sent. Undo and redo are changes like any other.
- "Start from the table" sends only the cells that differ, after a warning that says how many.
- If the car can't be reached, RomTrace stops sending, the table is *not checked*, and on
  reconnect it reads the table again and asks the start-from question if anything differs.
- A value past the table's limits is never sent, wherever it came from (typed, undone, or already
  in the ROM), and the page says which cells weren't sent and why.
- RomTrace writes only inside the patch's own RAM. The ECU would accept writes elsewhere.
- While writing is on, a live table's axes can't be changed, as the car would go on using its own.
  Writing is allowed only for tables whose axes in the car match the open ROM's.
- The first write in a session asks: "This writes
  to the running engine, ROM <ID>".
- The Simulator fakes the writes, including a car that refuses one and one that drops out.

*Step 3: RomTrace makes the patch.* (Built 2026-12-19; see "Where it is".)
- For a ROM of an ECU RomTrace has been taught, it makes the patch for the tables the user picks.
  For any other ROM it says so and makes nothing.
- The user picks from a list of tables, grouped by what they do, and sees the RAM each needs and
  how much is left. As many go in as the ROM has room for. The list starts with these picked:
  AVCS, ignition timing, the most timing knock learning can add, MAF scaling, injector scaling
  and latency, open loop fueling, tip-in fuel, target boost, the wastegate tables (initial and
  maximum duty, and the corrections for boost error), and the intake temperature corrections for
  timing and boost. If they don't all fit, RomTrace says so and the user chooses; it never
  leaves one out quietly.
- Fuel cuts, rev and boost limits, and knock detection are never in the list: they protect the
  engine, so a live change mustn't be able to switch them off. The throttle tables are left out
  at first, since they change how the pedal responds. All can still be edited in the ROM.
- Where the ECU has several versions of a table and switches between them, they go in or out
  together, so a change isn't made to one the engine isn't using.
- A patched ROM can be opened again to take tables out and put others in. RomTrace reads the
  patch's record, and makes the patch again with the new choice. The tables' values are kept.
  The new ROM has to be flashed for the choice to take effect, and RomTrace says so.
- Only a table's values are live, not its axes.
- The patch is the smallest that works: for each table, a copy of the ECU's description of it
  pointing at RAM; a short start-up routine that copies the tables into RAM and sets the marker;
  and the record described above. It uses only RAM and ROM space RomTrace has found unused.
- The patch is a list of byte changes made like any other change, so it can be undone before
  saving. Before saving, RomTrace shows the list (tables, space used, what was changed where)
  and warns once, plainly, that a bad patch can stop the engine or leave a car that won't start
  until reflashed, and that it isn't proven until tried on a car.
- It saves a new file with the checksums fixed, never over the original.

*Step 4: the processor check.* (Built 2026-12-19; see "Where it is".)
- Before a patch goes in the open ROM, RomTrace runs the start-up and block write functions of the
  ROM without and with it, on a pretend processor. If the patched ones don't do what they should, or
  can't be run, it makes nothing and says why.
- The ROM can still be edited meanwhile. The window says that it's checking.

**What the ROM showed.** The first ECU is one 32-bit ECU the user owns. Its ROM was read, and
nothing has been tried on a car yet:
- The ECU finds each of the 20 tables checked through one description of it, and one 4-byte
  pointer leads to each description. So a table goes live by changing 4 bytes and adding a small
  copy of its description. Injector scaling is a single number the code reads directly, also
  through one 4-byte pointer.
- All the tables in the starting list need about 3 KB of RAM. About 17 KB in one piece looks
  unused, and there are hundreds of KB of empty ROM. "Looks unused" means no code points at it.
  It has to be logged on the car before the patch uses it.
- The ECU clears that RAM when it starts, so an old marker can't be left behind by a restart.
  The start-up code calls the clearing through one pointer, which is where the patch's copying
  can go in: change the pointer, clear as before, then copy.
- Over SSM the ECU accepts block writes to that RAM, and replies with each byte read back after
  it was written. It has no block read: each byte read needs its address sent. Reading all 3 KB
  would take about half a minute on a quiet line (worked out, not timed), longer while logging.
- It writes a block 4 bytes at a time, pausing between. A block that starts on a multiple of 4
  never has a value split across a pause. Within the 4, the bytes still go one by one. The ECU
  blocks interrupts during each byte but not between them, so code that runs on an interrupt could
  use half a value for a moment (question 7).
- It lets its tables in flash, axes included, be read over SSM too.

**Design.** The times are worked out at about 2 ms a byte, not measured.

*Projects.* Each is made in the step that first needs it. Web joins them, with a `LiveOnPages`
like `AgentOnPages`.

| Project | Made in | Uses | Its job |
|---|---|---|---|
| `RomTrace.PatchRecord` | first | nothing | Reads, writes and checks the record and the marker |
| `RomTrace.LiveTuning` | step 1 | Core, RomEditor, PatchRecord | `LiveTuner`: the car's copies, the states, what to read and write next |
| `RomTrace.PatchMaker` | step 3 | RomEditor, PatchRecord | Makes a list of `ByteEdit`s; has the interface for a processor |
| `RomTrace.PatchMaker.Sh` | step 3 | PatchMaker | The 32-bit processor's start-up routine and table descriptions |
| `RomTrace.PatchMaker.ShRunner` | step 4 | PatchMaker | Runs the 32-bit processor's code, to check a patch |

Tests check the compiled references: RomEditor, Core, Session and AgentRom use none of these five;
LiveTuning never uses Session, Web, a cable project or PatchMaker; PatchMaker never uses Session,
Web, a cable project or LiveTuning; PatchRecord uses no RomTrace project.

*The record.* Big-endian, on a multiple of 4, anywhere in the ROM. Offset, then size in bytes:
- 0: the text `RomTrace patch` and two zeros (16). 16: version, now 1 (2). 18: number of tables
  (2). 20: length of the whole record (4). 24: the ROM ID the ECU gives on connecting (5), then
  three zeros. 32: patch number (4), random, new each time a patch is made.
- 36: the patch's RAM, start and length (4 + 4). 44: the ROM space it filled, start and length
  (4 + 4). 52: number of changed pointers (2), then two zeros.
- 56: for each table, 16 bytes: its cells' ROM address, RAM address and length in bytes (4 each),
  the size of one value (1), three zeros. In RAM it takes up whole groups of 4 bytes,
  filled out with zeros.
- For each changed pointer, 12 bytes: its address, what it held before (to take the patch out) and
  what it holds now.
- Last: the first 8 bytes of the SHA-256 of everything before.

RomTrace looks for the text at every multiple of 4. The length must fit the counts and the ROM,
and the SHA-256 must be right. Also:
- The patch's RAM starts at 0xFF000000 or higher, as only 3 address bytes go over SSM.
- Each table is inside the ROM, and its copy inside the patch's RAM, after the marker, on a multiple
  of 4. No two tables overlap, in the ROM or in RAM (filling zeros included). If the ECU reaches the
  same cells two ways, it's one table with two changed pointers.
- Each changed pointer holds what the record says it holds now, and overlaps no table or other
  pointer.
- The filled ROM space holds the whole record, and no table's cells or changed pointer.

Otherwise the record is "damaged"; two records are refused too. The text, version, length and SHA-256
keep their places in every version, so a newer version can be told from damage. A table is matched to
the definition's by its cells' address and length, never its name.

*The marker* is the first 16 bytes of the patch's RAM: version (2), ROM ID (5), a zero, patch
number (4), session number (4). The start-up routine writes it last. Two patches of the same ROM
have different patch numbers, so the marker ties the car to the ROM as patched. The session number
is zero at key-on. In step 2 RomTrace writes a random one, so any other number
later means the ECU restarted or it's another car: writing stops and the tables are read again.

*The ROM editor's way in* (`RomSession.OtherCode.cs`, `RomImage.cs`). It never mentions a car.
- `event Action<int, RomImage> RomMayHaveChanged` (step 1): raised inside `_gate` at the end of
  each command or other code's edit. Handlers only read, and are quick: `LiveTuner` copies its
  tables' bytes.
- `Func<IReadOnlyList<ByteEdit>, string?, string?>? CheckChange` (step 2): given the edits and who
  makes them, returns null, or why not. `RomImage` asks it before `Apply`, `Undo` and `Redo` touch
  anything, so a "no" leaves undo and redo as they were.
- A change the car refuses later is put back with `EditOpenRomAsync`, which is there already, as
  one ordinary undo step that says the car didn't take it. Cells changed since are left alone.

A change made while another waits shows in the table at once. `LiveTuner` keeps no queue: it
compares the table with what the car holds, so the next turn sends the newest value. It
remembers a value the car refused, and doesn't send it again until that cell changes.

*Turns on the connection.* Core gets `IEcuWork`, given to `LoggerSession` at the start: `HasWork`,
`DoOneTurn(IEcuConnection)`, `AnswerFailed()` and `Disconnected()`.
- After each row, `LiveDataReader` asks `HasWork`. If yes, it stops fast polling, does one turn and
  goes on, with the same log file. Turns are at least 1 second apart while ECU values are read.
- With no ECU values ticked, `LiveDataReader` isn't using the connection, so `LoggerSession` runs a
  small thread that only does turns. Logging from other devices carries on beside it, untouched.
  It's stopped before ECU values start being read and before the connection closes, so there's
  never more than one thread on the connection. If it fails, the ECU is disconnected, not the
  other devices.
- A read turn is one request: the 16 marker bytes, then up to 32 of a table's (about 0.4 s). Fast
  polling takes up to 0.25 s to stop and 0.5 s to start again, so the gap is up to about 1.2 s,
  and reading all 3 KB between rows takes a few minutes.
- A bad answer is asked for once more, then the table is *not checked*. The SSM checksum is only
  one byte, so a difference counts only when a second read agrees.
- Step 2 adds `byte[] WriteBlock(int address, byte[] bytes)` to `IEcuConnection`: command 0xB0,
  3 address bytes, the data. The answer is 0xF0 and the bytes read back. A write turn reads the
  marker, then writes up to 32 bytes, in whole groups of 4, filled out with bytes the car holds
  (or a table's zeros). Every value is checked against the table's limits just before it's sent.
  After a failed write the car's bytes aren't known, so they're read before anything else is sent.

*States and messages.* `LiveTuner` keeps each table's bytes in the ROM and in the car (none until
read). The same: *in step*. No good reply, or a change waiting for the car: *not checked*. Any
other difference: *differs*, and nothing is sent until the start-from question is answered.
- To the page: `liveState`, with RomNumber, PatchNumber, Patch (`none`, `ok`, `damaged`), Problem,
  Writing (`off`, `ask`, `on`) and Tables (Name, State, Text, CellsDiffering, WaitingCells). An
  open table not in it is ROM-only.
- From the page: `live.readAgain` (Table), `live.startFrom` (Table, From: `car` or `table`, Cells)
  and `live.allowWriting` (On), each with RomNumber and PatchNumber; an old number is refused, and
  so is `table` if more cells differ than the user was warned of.
- Starting from the car is one `EditOpenRomAsync` step. Writing goes off on disconnect, when
  another ROM is opened, and when a page closes. While it's on, `CheckChange` refuses a change to a
  live table's axes, and an AI agent's change to a live table. Limits aren't its job: they're
  checked when sending, even with limits ignored in Settings, so undo is never stuck.
- Before writing goes on, `LiveTuner` reads each live table's axes from the car's flash and compares
  them with the open ROM's. A table whose axes differ stays read-only.
- `LiveTuner` has one lock, never held while asking the ECU, calling the ROM editor or sending. The
  reader never waits for the ROM editor, whose Open window can be up for minutes.

*What's known about an ECU* (step 3) is a file the user supplies, one for each ROM ID, in
`.romtrace/patch-data`. It's named after the ID text in the ROM that the definition gives
(`internalIdString`), like `MADEUP01.json`. That text must be only letters and digits before it's
used as a file name. With no file, RomTrace says it doesn't know this ROM's ECU and makes nothing.
A broken or newer file is named, with why. Addresses and bytes are hex text (values made up):

```json
{ "formatVersion": 1, "internalId": "MADEUP01", "romId": "0102030405", "processor": "SH-2E",
  "startUpPointer": { "address": "1000", "holds": "00002000" },
  "blockWrite": { "address": "3002", "holds": "2FE62FD62FC6E500E601" },
  "freeRam": { "start": "FFFF8000", "length": "1000" },
  "freeRom": { "start": "8000", "length": "4000" },
  "tables": [
    { "name": "Test Timing", "group": "Timing", "picked": true, "goesWith": ["Test Timing B"],
      "cells": "5000", "across": 5, "down": 3, "valueSize": 1,
      "pointers": [{ "address": "1100", "holds": "00004000", "kind": "twoAxis" }] } ] }
```

- `kind` is `oneAxis`, `twoAxis` or `value` (the pointer goes straight to the cells, with no
  description). Cells reached two ways are one table with two pointers.
- `romId` is the one the ECU gives on connecting, for the record and marker. `picked` is the
  starting choice. Tables in `goesWith` go in or out together.
- A table can be picked only if the definition has one with the same cells, length and value size.
  Otherwise it's listed with the reason, and so are those it goes with.

*Making a patch* (`PatchMaker`) works on a copy of the open ROM's bytes:
1. Take out a patch that's there: put back what the changed pointers held, and fill its ROM space
   with 0xFF. A damaged, newer or doubled record is refused, as it can't be trusted for this.
2. Check the data file against the bytes: every `holds` is there, each description has the
   right counts and cells pointer, and the free ROM is all 0xFF. Anything else is refused by name.
   A ROM whose checksums were wrong when opened is refused too, as it may be a bad read.
3. Lay it out. ROM: the two routines, the marker's 16 bytes, the description copies, the record.
   RAM: the marker, then the tables in the file's order. Each starts on a multiple of 4. Nothing
   picked, or too much for the RAM or ROM, is refused, and says so.
4. Build it, find its record with `PatchRecordFinder`, and compare that with what was meant.

The runs of bytes that differ become one `RomImage.Apply`, called "the live tuning patch", through
`EditOpenRomAsync`: one undo step, or nothing at all. Taking the patch out is step 1 alone. The
cells in the ROM never move, so their values stay. Save As needs no change: it never overwrites a
file, and fixes the checksums, or says it can't.

*The processor's part* (`PatchMaker.Sh`, behind the one interface `PatchMaker` has) makes the
machine code, from a few small methods named after the instructions. `PatchRecord` gets a public
way to say where the record's table list starts. All code here is big-endian.
- *Start-up routine.* The start-up pointer is changed to it. It calls what the pointer held before,
  then copies each table in the record's list to RAM, then the marker, last. It copies byte by
  byte, as a 4-byte read at an odd address crashes the processor. The filling zeros are there
  already, as the RAM was just cleared.
- *Description copies.* The first 20 bytes (one axis, cells pointer at +8) or 28 (two axes, at +12),
  with the cells pointer changed to RAM. The type in them isn't reliable, so it isn't used.
- *Block-write routine* (the answer to question 7). The start of the ECU's block-write function,
  which writes up to 4 bytes a call, becomes a jump to this. It saves the interrupt mask and raises
  it (`or #0xE0`, so never lowers it), runs the instructions the jump replaced and the rest of the
  function, then puts the mask back. The function's answer in R0 is kept. It runs only when
  something writes a block over SSM.
- The jump is `mov.l @(disp,PC),R0`, `jmp @R0`, `nop`, the address: 10 bytes at 2 past a multiple
  of 4. At a multiple of 4 it needs one more `nop`: 12. `holds` gives exactly those bytes. Only
  `mov #n,Rn` and `mov.l Rm,@-R15` can be moved, and none using R0, which the jump uses.
  Anything else is refused. The bytes fall in 3 whole groups of 4, recorded as three changed
  pointers, so the record stays at version 1.

*Checked by hand* by whoever writes a data file, as code can't. The README lists these, and the
user goes through them before the first flash:
- It has no fuel cut, rev or boost limit, knock detection or throttle table.
- The start-up function is given nothing, and nothing uses what it returns.
- Nothing else uses the free ROM: no flash tool, and no checksum that isn't known.
- The start-up clearing covers all the free RAM, nothing clears it again later, and the stack isn't
  in what it clears (or the routine's way back is lost and the car won't start).
- The block-write function takes nothing from the stack, nothing jumps into the bytes replaced, and
  between bytes it puts back the interrupt mask it found, not a fixed one. It's short, and never
  waits for an interrupt.
- No code that reads a live 4-byte value runs on a level 15 interrupt, which the mask doesn't stop.
- The free RAM has been logged on the unpatched car, and never changed.

*`LiveTuner` and a patch made in the open ROM.* Today it looks for the record only when a ROM is
opened. It must look after every change, and when the record isn't the same one (made, taken out,
undone), start again as for a new ROM, with writing off. While writing is on, `CheckChange` also
refuses any change to the patch's ROM space or changed pointers. That covers making, taking out,
undo and redo.

*Messages.* `PatchOnPages` in Web, like `LiveOnPages`. A command's work isn't waited for, so the
page's next command isn't held up, and the file is read before the ROM editor is asked for anything.
- From the page, each with RomNumber: `patch.look`, `patch.make` (Tables, by name) and
  `patch.takeOut`. An old number is refused.
- To every page: `patchState`, with RomNumber, Problem, HasPatch, RamFree, Tables (Name, Group,
  Picked, Bytes, GoesWith, Problem), Changes (a line each: what was changed where) and Checksums.
  With a patch in the ROM, Picked is what it covers. It's sent again when the ROM changes.

*The page.* A "Live tuning patch..." button in the ROM tab opens a window: the tables by group with
checkboxes, those that go together ticked together, and the RAM left. Make or Take out, then the
list of changes, the one warning, that it has to be flashed to take effect, and Save as.

*The Simulator.* `SimulatedEcuConnection` gets memory: bytes put at an address are read back, and
block writes change them. Web fills it on connecting from the open ROM as opened, as if just
flashed; Core never hears of a patch. Step 2 adds two choices to the Cable list: a Simulator that
refuses every fifth block, and one that stops answering after the tenth. Before step 3 there's no
patched ROM, so `Tools/PracticeRom` writes a made-up one with its definition.

*The processor check* (step 4). No new message, setting or file format.
- *Projects.* `PatchMaker` gets `IRomRunner`, and a `PatchRunCheck` that does the comparing and knows no
  processor. The new `RomTrace.PatchMaker.ShRunner` uses only PatchMaker and runs SH-2E code. It and
  `PatchMaker.Sh` never use each other (a test checks), so a mistake in one isn't repeated in the other.
  Web gives `RomPatcher` both lists. With no runner for the processor, the patch is refused.
- *`IRomRunner`:* `Processor` (its name), `RamStart`, `RamLength` and `Run(rom, function, ram, seed,
  mostSteps)`. The seed sets the registers a function is given. The result: `Problem` (null if it came back
  properly, with the stack and the registers a function must keep as they were), `UsedCallersStack`, `Ram`,
  `Answer` (null if left as it was), `InterruptLevel` at the end, `OtherRegisters` (GBR and VBR, compared
  too), and `Writes` in order (address, size, value, interrupts held off or not). Writes to the stack
  aren't in it.
- *The runner* is the tests' `PretendSh2e`, moved there and given the other SH-2 integer instructions, so
  there's only one. An unknown instruction, unaligned read, write to ROM or address with nothing there
  ends the run with a `Problem`. The stack is in made-up memory of its own. A chip register reads back
  what was last written, 0 before that.
- *The DMA unit* does only the one transfer seen: low 16 control bits 0x0129, 4 bytes at a time from one
  place to RAM going up. Any other ends the run. Its layout isn't confirmed by a manual, so a code
  comment says so, and no check depends on how much it cleared.
- *Start-up,* once for each ROM, from the same junk RAM. Both come back, at the same interrupt level. RAM
  is the same outside the patch's own, and so are the writes to chip registers. Each table in RAM equals
  the ROM's, the marker is right, and all of it is written after the last write to a table.
- *Block write,* in pairs from the same RAM and registers. Where the original comes back, the patched one
  must too, with the same RAM, chip register writes, interrupt level and answer (if the original gave
  one), and every RAM write with interrupts held off (a mask of at least 14). Where the original goes
  wrong, that RAM is skipped. Some fills are all random; in others most bytes are 0 to 15.
- *Enough runs.* A pair is useful if the original came back and wrote to RAM. Stop at 500 useful pairs, or
  4,000 in all; fewer than 50 useful is refused. Try these numbers on the real ROM first. Seeds are fixed,
  so a result repeats. The patched run gets twice the steps, as the patch adds some.
- *Threads.* 4,000 pairs took about 3 seconds, too long to hold the open ROM. So `MakeAsync` makes and
  checks the patch from its copy, then takes the ROM and applies it only if the bytes are still the
  same. Otherwise it's refused: "The ROM was changed while the patch was being checked. Try again."
- *Made-up ROMs.* The practice ROM and `MadeUpRom` have only the first bytes of a block write function.
  Both get a short whole one that writes to RAM outside the free RAM. A practice ROM made before this
  is refused: the README says to make it again.
- *The caller's stack.* The patch puts 8 bytes on the stack before the rest of the block write function
  runs. A function that reads or writes its caller's stack would go wrong, so it's refused.
- *What it can't show:* timing, real interrupts, the engine's own use of the tables, or a wrong data file
  that fits the ROM. The checks by hand stay.

*Order of work.* Each is a commit, with tests that show:
1. (Done) `PatchRecord`: what's written reads back; damaged, cut-off, doubled or newer ones are refused.
2. (Done) `Tools/PracticeRom`: its ROM opens with its definition, and its record is found.
3. (Done) Step 1. `RomMayHaveChanged`: raised for each kind of change, and for a failed edit put back.
4. (Done) `IEcuWork`: rows and log file carry on, with and without fast polling; nothing ticked, or
   only other devices' values, works too.
5. (Done) The Simulator's memory.
6. (Done) `LiveTuner` reading: the states, a bad reply never a difference, another car's marker, order.
7. (Done) Start from the car, as one undo step, and `LiveOnPages`; then the page and README.
8. (Done) Step 2. `WriteBlock` on each connection: the exact bytes sent, and bad answers.
9. (Done) `CheckChange`: a "no" leaves the ROM, undo and redo as they were.
10. (Done) `LiveTuner` writing: only the last value sent, limits, axes, nothing outside the patch's RAM, a
    refusal put back once and not sent again, a cell changed since, a restart, a lost car.
11. (Done) The two new Simulators and the messages; then the page and README.
12. (Done) Step 3. The ECU data file: a good one reads; missing, broken, newer and wrong-ID ones say why.
13. (Done) `LiveTuner` notices a patch made, taken out or undone in the open ROM, and refuses it while
    writing is on.
14. (Done) `PatchMaker.Sh`: the exact bytes, worked out by hand, for both routines, both jump lengths and
    each description; every instruction that can't be moved is refused.
15. (Done) `PatchMaker`, on a small made-up ROM in its tests: make, change the choice, take out (the same
    bytes as before), edited values kept, one undo step, and every refusal leaves the ROM alone.
16. (Done) `PatchOnPages` and its messages, and the README with the checks by hand.
17. (Done) The page.
18. (Done) `Tools/PracticeRom` also writes a data file, and puts what it needs in the ROM, so a patch can
    be taken out and made again with the Simulator.
19. (Done) Step 4. `PatchMaker.ShRunner`: each instruction against results worked out by hand, every reason to end
    a run, and the DMA transfer. The tests that ran `PretendSh2e` use it.
20. (Done) The made-up ROMs' whole block write function, in `MadeUpRom` and `Tools/PracticeRom`.
21. (Done) `PatchRunCheck`, in `RomPatcher.Make`. An `IPatchProcessor` that breaks one thing at a time is refused
    each time, with the right message: marker first, a byte not copied, the ECU's function not called, a
    write outside the patch's RAM, a register not kept, interrupts not held off or not put back, the
    answer lost. A fake runner shows too few useful runs, and an original that can't be run.
22. (Done) `MakeAsync` checking outside the open ROM: an edit isn't held up, and one made meanwhile refuses the
    patch and is kept. Then the window's waiting text and the README.

The auditor has checked steps 3 and 4. Still before any flash: the list under "Before a first real
flash".

**Before a first real flash.** None of this is done:
- A copy of the ROM the car has now, kept safe.
- A way to flash that ROM back, tried beforehand, and a way to recover if the car won't start.
- The free RAM logged on the unpatched car, in all kinds of driving, to see it stays unused.
- The checks by hand in the README.

**Follow-up: the AI agent's change list.** (Done.) The list of changes written when an AI agent saves
the open ROM now also says how many bytes changed outside the tables and switches, so a patch made or
taken out shows there.

**Order.** The record and marker are designed first, since every step uses them. Then steps 1
and 2 are built and tried on the Simulator, and step 3 last, most slowly. Steps 1 and 2 can only
be tried on a real car once step 3 has made a patch and it has been flashed.

**Left out.**
- Flashing the ROM to the car (question 1).
- Extra patch features, such as switching between maps.
- Anything new for following the car or the heat map. They work on the open table as now.
- Changing which tables are live without flashing again.

**Questions.**
1. *Does RomTrace flash the patched ROM too?* Taken as no, not at first, unless the user says
   otherwise. It saves a new file, and the user flashes it with a tool they already trust.
2. *Which ECU first, and is there an open patch to learn from?* Answered: one 32-bit ECU the
   user owns, nothing else until that works. Nothing is copied from RomRaider, SubaruDefs or
   another project; an open patch could be used only after the auditor checks its licence.
3. *Can you test a patched ROM on a car you can recover?* Partly answered: the user has another car
   to drive, so this one can be off the road for a while. Still to settle before the first flash: a
   sure way to flash the old ROM back if the car won't start, tried beforehand.
4. *Is the processor check worth building?* Taken as yes, as its own step after step 3, unless
   the user says otherwise. It's a fair amount of work, but it's the best check before anything is
   flashed. Built as step 4.
5. *May an AI agent's changes reach the car?* Taken as no: agents can't change a live table while
   writing is on, and the README goes on promising they can't reach the car.
6. *Where does what's known about the first ECU live (step 3)?* Settled: it's real data, so never in
   the repository. It's a file in the user's own `.romtrace/patch-data`, with made-up ones for the
   tests and the practice ROM.
7. *Is a half-written value a risk to the engine?* Answered from the ROM: yes. At least one table of
   4-byte values is read by code that can interrupt a write between two bytes, so one calculation
   could use a half old, half new value, which can be far off. The patch prevents it, with the
   block-write routine in the design. Still to be seen working on a car.

### Draft the patch data file in the app

**The problem.** Someone opens their ROM, clicks **Live tuning patch...** and is told there's no patch
data file for its ECU. Making one needs the source code, the .NET SDK and a command-line tool. They want
to draft it in the page. A draft is still only a guess to be checked by hand.

**Done means.**
- When a 32-bit ROM with no patch has no patch data file, the window's message comes with **Draft one
  from this ROM**. It uses the open ROM and its definition: no files are picked, and no cable is needed.
- The button isn't offered, and the window says why, when the file is there but broken or from a newer
  RomTrace, the ROM is 16-bit or has a patch already, its checksums were wrong when opened, or its ID
  text can't be a file name.
- The ROM ID (10 hex digits) is filled in from the connected car or the definition, and the window says
  which. It can be typed or changed, and nothing is drafted until it's 10 hex digits.
- The Simulator's ID is never filled in.
- If the car and the definition disagree, the window shows both, fills in neither, and says the car may
  not be the one this ROM is from. If the ID isn't found in the ROM, it warns, but still drafts.
- While it looks, the window says so, and the rest of the page works.
- A draft shows the tables found, those left out and why, and the free RAM and free ROM chosen.
- If no draft can be made, it says each thing that's missing (no free RAM, no free ROM, a function not
  found, no table, a ROM file without the boot program) and writes nothing.
- If the ROM is changed or another is opened while it looks, nothing is written, and the window says to
  try again.
- The file is saved in the `patch-data` folder, and the window says where. A file that's already there is
  never written over. If the folder can't be written, it says why.
- The patch can then be made straight away, without closing the window or restarting.
- If the picked tables don't all fit the free RAM, the draft is still made, and the window says how many
  bytes over they are. **Make the patch** waits until the user unticks some; none is unticked for them.
- Fuel cuts, rev and boost limits, knock detection and throttle tables are never offered.
- For every ROM that uses a drafted file, also after restarting RomTrace, the window says **Draft, not
  checked** and lists the hand checks, with this draft's own addresses and warnings (like a table whose
  partner is missing).
- **I've done these checks** asks once to confirm, and then the warning is gone for good.
- While it's unchecked, **Save as...** of a ROM with its patch warns first, from this window or the ROM
  tab, and still lets the user save, to look around or for the Simulator.
- A file made by hand, or by the old command-line tool, is never called an unchecked draft.
- The command-line tool is gone, and the guides say how to draft in the page, with no source code needed.

**Left out.**
- RomTrace logging the free RAM on the car and checking it by itself.
- ROMs from 2008 on, with another block write function, and anything else the old tool couldn't do.
- Deleting, redrafting or editing a data file from the page. To draft again, delete the file by hand.
- A warning when an AI agent saves a ROM patched from an unchecked draft.
- Showing the tables left out again after RomTrace is restarted.

**Decisions.**
- The command-line tool was kept out of the app so a draft wouldn't feel like a button that makes a patch
  safe. The answer to that now: it says "draft" on the button and "Draft, not checked" until the user
  says otherwise, lists what to check, warns on saving, and never says a draft is safe or that RomTrace
  has checked it.
- The finder's code moves into one new project the app uses (agreed by the user).
- A disagreeing ROM ID is left for the user to type, as a wrong one means live tuning won't work with the
  car. In a shop, the connected car may be another customer's.
- "Checked" is the user's word about the data file, so it counts for every ROM that uses that file.

**Questions.** None.

**Design.**

*The new project* is `src/RomTrace.PatchDataFinder`. It uses PatchMaker, PatchMaker.Sh,
PatchMaker.ShRunner, PatchRecord, RomEditor and Profiles, and never Session, a cable or Web.
- `Draft`, `DraftText`, `FreeSpaceFinder`, `FunctionFinder`, `KnownTables`, `Rom` and `TableFinder` move as
  they are, with a new namespace. `DraftText` also writes the new field below.
- `Program.cs` goes. What it checked and said moves into `HandChecks` (the sentences to check by hand)
  and `OpenRomDraft`, which does the three commands below for the open ROM. It's given the `RomSession` and
  the `patch-data` folder.
- Web has a small `DraftOnPages`, like `PatchOnPages`, and nothing else there knows the finder.

*The mark is in the data file:* one new optional field, `"toCheck": ["Free RAM, FFFF6810 to FFFF6FFF: ...", ...]`.
- PatchMaker's reader takes it as "what still has to be checked by hand", refuses an empty line in it, and
  passes it on as `toCheck` in `patchState` (`[]` without one). It knows nothing of drafts.
- A file without the field, or with an empty list, is never called a draft. So old files stay as they are.
- `formatVersion` stays 1. An older RomTrace refuses a field it doesn't know, so it can't use an unchecked
  draft without the warning. Once checked, the field is gone and it reads the file.
- Not a second file beside it: that would be lost when the data file is copied to another computer, and
  could be left behind to mark a file made by hand.
- The finder writes every sentence: the guide's "check by hand" list with this draft's addresses, the ROM ID
  (and that it isn't in the ROM, if so), and tables without their partner. Too little RAM isn't one, as the
  window already counts that from what's ticked.

*Commands and messages.* The commands start with `patchDraft.` and have the `romNumber`. The answers go to
every page, and none has a path or file name from the page in it.
- `patchDraft.look` gives `patchDraftOffer { romNumber, canDraft, whyNot, romId, romIdText }`. `whyNot` is for a
  16-bit ROM, a patch (also a damaged one) or wrong checksums. With a data file there, or an ID that can't be a
  file name, it's "", as `patchState.problem` says it already. `romId` is what to fill in, or "". `romIdText`
  says where it's from, or that the car and the definition disagree, with both.
- `patchDraft.make { romId }` gives `patchDraftResult { romNumber, problem, missing, file, tables, leftOut, freeRam,
  freeRom }`, always, whatever goes wrong, so the page never waits for ever. `problem` is "" and `file` the full
  path if it was written. `missing` has each thing not found. The rest is text to show. Then Web has
  `OpenRomPatch` look again, so `patchState` has the tables.
- `patchDraft.checked { toCheck }` sends back the list the user saw. If the file has another by now, it's
  refused. Then `OpenRomPatch` looks again, also after an error, which is shown as an `error` message.

*The ROM ID.*
- From the car: `StateMessage` gets `carRomId`, null when not connected or when the cable is a Simulator
  (`cable.IsSimulator`). `DraftOnPages` keeps the last one from `session.Send`, as `LiveOnPages` does for the log file.
- From the definition: `DefinitionRomId` gets `EcuId`. RomRaider's and EcuFlash's readers each read `<ecuid>`,
  just inside `<romid>`. RomTrace's JSON has it as `romId.ecuId`, which the converter tool already writes, so
  the new property is enough. Only the ROM's own counts, never a base's: that's another car's.
- Either is used only if it's 10 hex digits after trimming, and capitals don't matter. `make` checks it again.

*Drafting, step by step, all in `OpenRomDraft`:*
1. Copy the bytes, tables, definition and checksums with `EditOpenRomAsync`, as `patch.make` does.
2. Check again all that `whyNot` is about, the ID, and that there's no file.
3. Look through the copy, holding nothing.
4. In a second `EditOpenRomAsync`, compare the bytes with the copy, and refuse if they differ. It refuses by
   itself if another ROM is open. Still inside it, write the file with `SafeFile.WriteNewText`, which never writes
   over one. As now, a file PatchMaker's reader refuses is deleted again.

The file's name is the ID text from the definition, which matched the ROM. `PatchDataReader` gets a public
`FilePath(folder, internalId)` with the name checks it has now, so there's one set of them.

*Saving "checked"*: read the file with `PatchDataReader`, compare the list, take only `toCheck` out of the JSON
(`JsonNode`, so what the user changed by hand stays), and replace the file with `SafeFile.WriteAllText`, in one step.
A file with no `toCheck` any more is already done, not an error.

*Threads.* Each command runs with `Task.Run` and isn't waited for, so the page's next one isn't held up.
`OpenRomDraft` does one at a time (a `SemaphoreSlim`). Drafting should take up to a few seconds: the
start-up function runs for at most 5 million steps. That's not measured, so QA times it. The ROM is
held only for the copy, and for the compare and the small write, as when saving a ROM.

*Saving an unchecked ROM.* Both buttons end in `saveAs()` in `rom.js`. It gets one general way in: a
function that gives a warning to ask about first, or "". `romPatch.js` sets it, and gives one when the open ROM
has a patch and `toCheck` isn't empty. The server doesn't refuse the save.

*Build order: back end first.*
1. `EcuId` in the model and both XML readers; `carRomId` in the session.
2. `toCheck` in `PatchDataFile`, `PatchData` and `PatchStateMessage`; `FilePath` in `PatchDataReader`.
3. Move the finder and its tests, add `HandChecks`, `OpenRomDraft` and `DraftOnPages`, and join them in
   `Program.cs`. Both projects go in the Patching folder of `RomTrace.slnx`.
4. Delete `Tools/PatchDataFinder` and its line in `build.ps1`. In the README: the project table (the two
   projects, and Web's list) and "How the page and RomTrace talk". In `LIVE-TUNING.md`: step 1, the hand
   checks and `toCheck`. AGENTS.md, PracticeRom and the user guide don't mention the tool. Search again at the
   end: only this file's history may still name it.

*Then the front end:*
1. A new `romPatchDraft.js` and a part of `patchDialog`: the offer, the ROM ID box, **Draft one from this
   ROM**, the wait, and the result. Its wait is its own: a `patchState` that comes meanwhile doesn't end it.
2. Ask for the offer when the window opens, and while it's open when the ROM, the problem or `carRomId`
   changes, but only if there's a problem. Never replace an ID the user typed for this ROM.
3. Show a result with a problem also when another ROM is on show by now.
4. **Draft, not checked**, the list, and **I've done these checks** with its question.
5. The warning in `saveAs()`. Everything from RomTrace is shown as text, never as HTML.
6. The guide's steps for the page.

*Tests.* They move to `tests/RomTrace.PatchDataFinder.Tests`, with the made-up ROM beside them (`MadeUpRom.cs`).
`ProgramTests` becomes `OpenRomDraftTests`: only its helpers change, to open the ROM and run the command. Those
about arguments, a missing ROM file and a missing definition go. New ones:
- Each reason not to draft. An edit, and another ROM opened, between the copy and the write: no file.
- The ID: car only, definition only, both the same, both different, neither, one that isn't 10 hex digits.
  The Simulator gives none. Each definition format gives its `ecuid`, and a base's isn't used.
- A file that's there, a folder that can't be made, a broken file, and an ID like `CON`.
- `toCheck`: there after reading the file again, gone after **checked** with all else the same, refused when
  the list is another, and none for a file without it.
- Over the web socket: drafted, then made, then checked, with another command answered meanwhile.
- The finder uses only the projects above, as PatchMaker has a test for.

*Risks.*
- The page can't warn in the moment between opening or patching a ROM and its `patchState`.
- The mark is about the data file. A patched ROM opened where that file isn't there, or can't be read,
  has no warning.
- If the user changes the free RAM in the file by hand, its line in `toCheck` keeps the old address. The guide
  says to change both.
- A JSON definition with `ecuId` as a number, not text, was read before and now isn't. The converter always
  writes text.
- PracticeRom can't be drafted from: its tables aren't on the list. To try the page, QA writes the made-up
  test ROM and its definition to `.tmp`.

## Planned

### Finish checking saving against real ROMs

**The problem.** Saving was checked unchanged on real ROMs (see Done), but two things need the
user.

**Done means.**
- A table changed in RomRaider and saved, with a `.change.json` beside it, matches RomTrace's
  save of the same change byte for byte.
- A saved 16-bit ROM is opened in a flashing tool, which accepts it without saying a checksum
  is wrong; and what RomTrace says about its checksums is true.
- Until both are done, the guides keep saying not to flash a ROM saved by RomTrace.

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

### Try the finished pages in the real app

**The problem.** The page has no automated tests. These were read through, or tried on a copy of
the page, but not in RomTrace itself with the simulator or a car.

**Done means.** Each of these has been tried, and anything that doesn't work becomes a fix:
- Several tables open in tabs: going back to a tab, closing, more than 12, loading the page again.
- Switching to an open table from the keyboard.
- The note saying why a table can't follow the car, live and in a replay.
- Comparing a combined table with another ROM's, and copying from it.
- The typed-value boxes above a combined table, and the note when one makes no difference.
- The Settings window's fifth tab in a narrow window.
- An AI agent's changes shown live, in a dark and a light theme, wide and narrow:
  - The switch, the line above the table, **Turn off**, and the reason after opening another ROM or
    loading the page again. Also with the keyboard only, and with the side bar folded.
  - The stripes on the cells and axis values it changed, with the heat map and knock marks on, after
    a save, and while comparing with another ROM.
  - Typing in a cell, the Value box or a combined table's typed-value box while the agent changes
    another table: the value goes where it was typed, then the other table shows, with its heat map
    also while a replay is paused.
- The AI agent, step by step (RomTrace with the Simulator, an agent app started with
  `RomTrace.Mcp`):
  - Agent asked for the ROM open in RomTrace with the switch off: refused, and no copy opened.
  - Agent changes a cell: that table comes to the front within about a second.
  - You and the agent change cells in turn: Ctrl+Z and redo go back and forward in that order.
  - Switch turned off between two requests: the second is refused. A different ROM opened: the
    same, and the agent isn't moved to it.
  - Page open in two windows: both show the agent's change.
  - RomTrace closed midway: the agent's next request is refused, and doesn't carry on in a copy.
  - Save through the agent with and without `--allow-save` (on a copy of a ROM): saved as a new
    file, and refused.
  - `log_on_table` on a Simulator log: the same cells and knocks as the page shows on replay; an
    axis the log doesn't have gives a reason and no cells; change an axis value and the cells move.
  - Needs other machines: on Mac and Linux, the switch after RomTrace was killed, and a second
    RomTrace or second agent at once; on Windows, a second PC being refused.

## Later

Smaller steps and ideas that came out of finished work. Not started.

Nothing at the moment.

## Done

Newest first. Once a feature is done and its full entry is committed, the entry is cut to what it does,
what still isn't checked, and the limits and decisions worth knowing. How to use each one is in the
guides. The full entries up to 2026-12-26, with their designs, are in Git:
`git show 8f1fe8d:docs/ROADMAP.md`. Later ones are in this file's history.

### A tool that drafts a patch data file

Done 2026-12-19. Tried on real ROMs, never on a car.

**What it does.** `Tools/PatchDataFinder`, a command-line tool with its own solution, looks through a ROM
with its definition and writes a draft of the patch data file live tuning needs. It's not in the app,
as the draft has to be checked by hand and shouldn't feel like a button that makes a patch safe.

**Decisions.**
- Nothing uncertain is written: if a function, the free ROM, the free RAM or every table is missing,
  there's no file, and it says what's missing.
- Tables come from a fixed list of names, so no fuel cut, limit, knock detection or throttle table can
  get in.

**What was checked.** Tests on a made-up ROM. The one real ROM whose file was made by hand: the same 20
tables, pointers and functions, and 7 more tables. 18 more real 32-bit ROMs: 6 gave a draft and 12 a
reason why not. RomTrace made a patch from all 7 drafts (not saved, not flashed). In 4 of them the
free RAM is too small for every picked table.

**Not checked.** Nothing was logged or flashed on a car, so no free RAM it picked is proven. A draft
must be checked by hand.

### A cable driver that hangs stops every logger command

Done 2026-12-19.

**What it does.** RomTrace waits at most 20 seconds for a cable's driver, then says it stopped
answering, and disconnects. Before, every later command waited until RomTrace was restarted. Other
cables and everything else still work. A device's plugin has the same limit for connecting and closing.

**Limits.**
- The same cable isn't opened again until its driver comes back.
- Closing RomTrace can take about 20 seconds while a driver is stuck.
- A write that was given up may still reach the car, so live tuning reads the table again after
  connecting.

**Not checked.** Never seen on a real cable: tested only with pretend drivers and a pretend device that
hang.

### See an AI agent's changes live in the ROM tab

Done 2026-12-16.

**What it does.** With the switch "Let an AI agent work on this ROM" on, the agent's ROM tools work on
the ROM open in the page. The table it changes comes to the front with its cells marked, and its
changes are undone like the user's own. The switch is off for every new ROM, page load and start. The
agent reaches that ROM's tables and nothing else of RomTrace, and still saves only with `--allow-save`.

**Decisions.**
- The link is a named pipe (a socket file on macOS and Linux) for the same user and one agent at a
  time, there only while the switch is on. Not a localhost address, which any web page could call.
- An agent that can't have the page's ROM is told why, and never gets a copy instead.
- Any page going away turns the switch off, also when another page stays open.

**Limits.**
- Another program run by the same user can act as the page and turn the switch on. `--allow-save` is
  checked only in the agent's own program, so it doesn't hold such a program back.
- A program that connects and then says nothing keeps other agents out until the switch is turned off.
- If the agent changes one byte of a value the user changed, through a table that shares it, the
  whole value is marked as the agent's.

**Left out.** More than one ROM at once; the agent opening a ROM or definitions in the page; combined
tables; remembering the switch or the marks; naming which agent it is; the agent undoing or redoing;
asking the user to approve each change.

**Not checked.** The page was tried in Edge with made-up messages only: not with a real agent app, or on
Linux or Mac (see "Try the finished pages in the real app"). On Linux and Mac, a leftover
`agent.sock` and its longest path (about 104 characters) are still to be tried.

### Let the agent see a log by table cell (MCP)

Done 2026-12-16.

**What it does.** The tool `log_on_table`: for a log and an open ROM's table, each cell the car used,
with its rows, knocks, worst knock, and the min, average and max of up to 5 columns. Rows and knocks
are placed as the page does. It changes nothing.

**Limits.** Nothing checks that the log is from this ROM's car, and every answer says so.

**Left out.** Several logs at once; combined tables; switches and checksum tables; suggesting a
change.

**Not checked.** Not yet tried with a Simulator log (see "Try the finished pages in the real app").

### Let an AI agent read logs and edit ROMs (MCP)

Done 2026-12-13.

**What it does.** `RomTrace.Mcp`, a program of its own in the release package that an agent app starts,
lets the agent list and analyze logs, and read, change and save ROMs. Nothing is on the network, and
RomTrace needn't be running.

**Decisions.**
- It never uses the web server, the logger's session or a cable. The MCP protocol is written here, with
  no package.
- The agent can open files only in the log and ECU definitions folders from Settings and the
  `--rom-folder` ones. The ROM open in the page is separate: see "See an AI agent's changes live in the
  ROM tab".
- A definition's limits are always kept to, whatever Settings says. A change that touches a switch or
  checksum table, or makes a number into a non-number, is refused whole.
- Saving needs `--allow-save` and always writes a new file, with a list of the changes beside it. A ROM
  whose checksums were wrong on opening isn't saved.

**Limits.**
- What the agent reads (values, names, paths) goes to the AI company.
- Text in a log or definition could try to steer the agent. The folders, limits and `--allow-save`
  still hold, but the tuner must read the change list.
- Hard links, and a link swapped during a call, can't be caught. On macOS and Linux a tiny gap remains
  between checking a file name is free and taking it.

**Left out.** The car (no cable, no connecting or flashing), editing definitions, combined tables,
comparing ROMs, undo within a draft (close and start again).

**Not checked.** Tested with made-up files, and by hand on 12 real ROMs with saving off. Not yet tried
with a real agent app, or on Linux or Mac.

### Open more than 12 tables

Done 2026-12-13. Any number of tables can be open. After four rows (two in a narrow window) their tabs
scroll. Not yet tried in the real app.

### Switch to an open table from the keyboard

Done 2026-12-13. **Ctrl+P** on the ROM page lists the open tables, with a search box. It starts on the
table that was in front before, so Ctrl+P then Enter goes back and forth between two. Not yet tried in
the real app.

**Left out.** Opening a table that isn't open yet, or closing one, from this window; choosing
another key.

### Say when typing a value makes no difference

Done 2026-12-13. When a typed value above a combined table changes nothing, as the part it looks up has
the same values all the way along, the table says so. Not yet tried in the real app.

### Open tables' tabs: wrapped, and all one size

Done 2026-12-13. With many tables open, their tabs go on to more rows instead of scrolling sideways,
all one size.

### Say which table an undo changed

Done 2026-12-13. Undo and redo name the table they changed, as its tab may be behind. A combined
table's change names its base table, as that's where the change is.

### Two logged values with one name and units, as knock values

Done 2026-12-13. Two knock values with the same name and units are each compared only with themselves,
so they no longer show knocks that didn't happen.

**Limits.** Live, unticking one and ticking the other before another row is read would still mix them
up, which is too unlikely to be worth more code.

### Several tables open at once, in tabs

Done 2026-12-12.

**What it does.** Each table opens in a tab of its own above the table, and going back to one shows it
as it was left. Tabs behind keep following the car and collecting their heat map and knock marks.

**Decisions.**
- All tabs are the open ROM's, and undo is the ROM's, not the tab's.
- An edit goes to the table it was made in, never to "the one in front", as another page may have
  changed that.
- Tabs come back after the page is loaded again, but not after RomTrace restarts.

**Limits.** Renaming an open combined table starts its heat map again and loses the place in it. A value
two tabs follow in different units is ticked as the last one opened wants.

**Left out.** Side by side windows; dragging tabs; pinned tabs; a Compare or Replay for each tab; having
several ROMs open at once, which would be a feature of its own.

**Not checked.** The page was read through, but not yet tried in the real app.

### Small gaps in saying why a table can't follow the car

Done 2026-12-12. Not yet tried in a browser.

- A device value with the axis's name but no number yet is said to have no number.
- A log's column is matched by name and units. If it could still be more than one value, the table
  follows it and says so.
- A `logger.json` entry with neither an ID nor a name is left out, and no longer stops a log opening.

### Say why a table can't follow the car, on the table itself

Done 2026-12-12. Not yet tried in a browser.

**What it does.** A line under the table's tools says why the car can't be placed on it, also during
replay and with no ECU connected.

**Limits.** With no rows coming in, a table that follows a device's value says no logged value has that
name, as `logger.json` doesn't know it. The first row with that value clears it.

**Left out.** Letting the user pick which logged value an axis is.

### Two small gaps in following the car

Done 2026-12-12. The tiles marked for an axis must now have its units too, and the knock list has only
the value each axis follows.

### A setting to ignore a definition's limits when they're clearly wrong

Done 2026-12-12.

**What it does.** A setting, off by default, ignores a definition's min and max, as real EcuFlash
definitions often have limits the stock values fall outside. Values are still kept to what the ROM can
store. The ROM's details say when it's on, and the status counts the values past a limit.

**Decisions.** One setting for all ROMs. A table whose min is more than its max is left out of the list
either way: which tables a ROM has never depends on a setting.

**Limits.** With it on, nothing stops a value the ECU can't use.

**Not checked.** The Settings window's fifth tab in a narrow window.

### Find the checksum table in the ROM itself when an EcuFlash definition gives none

Done 2026-12-12.

**What it does.** EcuFlash's definitions of 32-bit ROMs don't say where the checksum table is. RomTrace
looks for it in the ROM, so its checksums are checked on opening and fixed on saving.

**Decisions.** It never guesses: a table counts only if its checksums come out right on the unchanged
ROM and it's the only one found. Otherwise nothing is fixed, and RomTrace says why. The same if an edit
changes where the table's checksums start or end.

**What was checked.** On real ROMs, all 8 tables RomRaider's definitions give were found at their
address. With EcuFlash's two definition sets, exactly one table was found in every 32-bit ROM (7 of 7
and 8 of 8).

**Left out.** 16-bit ROMs, and ROMs whose checksums are wrong or turned off when opened.

### Open EcuFlash and RomRaider definitions directly

Done 2026-12-12.

**What it does.** The ECU definitions folder can hold RomTrace JSON, RomRaider XML and EcuFlash XML in
any mix. **Save definition as JSON** writes the open ROM's definition as RomTrace JSON, never over a
file that's there.

**Decisions.**
- Each format is read by a project of its own, and the ROM editor knows none of them.
- The same ROM in more than one format: RomTrace JSON wins, then RomRaider, then EcuFlash, and RomTrace
  says what else it found.
- The definition a ROM is based on is looked for in the same format only, nearest folder first, so a
  ROM gets its own set's base (metric or standard) when that set has one.
- A table RomTrace can't use is left out, with the reason, and the ROM still opens.
- RomDefsXmlToJson stays until reading definitions directly is proven on the user's own.

**Limits.**
- A file in an encoding .NET doesn't have built in (like windows-1252) can't be read, and is named.
- A RomRaider file holding only a base, as a `<rom>` with no `base`, is taken for EcuFlash's. ROMs
  built on it then say their base wasn't found.
- A ROM can't clear a problem its base has: a base table with `swapxy="true"` stays left out.
- A layout option of either format that RomTrace doesn't know would be ignored, and the cells
  read against the wrong axes. Comparing with RomRaider's own saves would show
  it, and is still to be done: see "Finish checking saving against real ROMs".

**Left out.** Writing EcuFlash or RomRaider XML; editing definitions; a list of all ROMs in the folder.

**Not checked.** How many real ROMs are refused as their RomRaider definition moves every address (a
`ramoffset` other than 0).

### Check saving against real ROMs

Done 2026-12-12, as far as it can be without the user's own RomRaider saves and a flashing tool. What's
left is in "Finish checking saving against real ROMs". The README says how to run the check.

**What was checked.**
- 2026-12-10: 14 real 32-bit ROMs, across several ECU families, opened with their checksums all good
  and, saved unchanged, matched the original byte for byte. Two more had no definition.
- 2026-12-12: 12 real ROMs, each with RomRaider's definitions and EcuFlash's metric and standard ones.
  All came out byte for byte the same when saved unchanged. With RomRaider's, all 8 of the 32-bit ones
  had correct checksums.

**Not checked.** Nothing was compared with RomRaider's own saves, and the 16-bit ROMs' checksums
weren't checked.

**Decisions.** As in RomRaider, a 16-bit ROM's checksums are never checked or fixed, and RomTrace says
so: the flashing tool must. No real ROMs, or files made from them, go in the repository.

### Log files: never overwrite, always close

Done 2026-12-10. A log file can never replace one that's there, even one made at the same moment, and
is closed if setting it up fails.

### Simplifications from a fresh architecture review

Done 2026-12-10. Six changes that made big files smaller and names clearer, with no change in what
RomTrace does. The combined tables' file is still called `table-stacks.json`, with its old field names,
so users' files keep working.

**Not checked.** The typed-value boxes above a combined table haven't been tried in the real app.

### Compare and copy combined tables

Done 2026-12-10.

**What it does.** **Compare with...** works for combined tables too: they're marked when they differ,
can be shown beside each other and can be copied from.

**Decisions.** Copying changes only this ROM's base table, so the totals match only at the typed values
shown, and the message says so. A 16-bit ROM can be compared with a 32-bit one.

**Limits.**
- Boxes only the other ROM's table needs aren't labelled as the other ROM's.
- A typed value past both ROMs' axis ends names the axis twice, without saying which ROM.
- A cell where the parts multiply by less than 0.1 is left, and the status counts them.

**Not checked.** Not tried in the real app yet.

### Combine tables to see them work together

Done 2026-12-10.

**What it does.** Shows what the ECU really uses: a base table with any number of others added or
multiplied in. **New combined table...** makes one, kept for all ROMs on this computer in
`table-stacks.json`. Typing into it changes the base table.

**Limits.** A cell where the parts multiply by less than 0.1 can't be changed, and the status counts
them.

**Left out.** Typed formulas; built-in ones beyond Subaru's two timing ones, and one for 16-bit ECUs;
taking the box values from the log; choosing which table typing changes; showing one part alone; keeping
combined tables with each ROM; saving them into the ROM; joining a part's IAM axis with the IAM box.

### The Analyze page

Done 2026-11-15.

**What it does.** Lists the logs in the log folder and finds each one's pulls, knocks and boost spikes,
with a timeline, a grid by two values, and two pulls drawn over each other.

**Limits.** Logs over 10 MB can't be opened.

**Not checked.** Tried only with made-up logs and the simulator. Whether its rules find what the user
would call a pull, a knock or a spike is still to be checked on real logs.

### ROM editing

Done 2026-10-30.

**What it does.** Opens a ROM, changes its tables and saves a new ROM to flash with another tool. The
table shows where the car is, live or from logs, with a heat map and knock marks. Another ROM can be
compared and copied from.

**Decisions.** The opened ROM is never overwritten. A value never goes beyond what the ROM can store.
There's no list of ROMs from a folder, as first planned: the user agreed to leave it out.

**Left out.** Flashing a ROM to the car: RomTrace only saves a file.
