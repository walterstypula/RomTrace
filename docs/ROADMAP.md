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

### A tool that drafts a patch data file

Done 2026-12-19. Tried on real ROMs, never on a car.

**The problem.** A live tuning patch needs a patch data file: where each table, its pointers, two of the
program's functions and some unused ROM and RAM are. RomTrace comes with none, and working one out by hand
is slow work with a disassembler. Without one, live tuning is out of reach for nearly everyone.

**What it does.** `Tools/PatchDataFinder`, a command-line tool with its own solution, looks through a ROM with its
definition and writes a draft. It's not in the app: the draft has to be checked by hand, so it shouldn't feel
like a button that makes a patch safe.

**Design.**
- *Nothing uncertain is written.* Each function must be found exactly once, by how it starts. If one of them, the
  free ROM or the free RAM isn't found, or no table is, there's no file, and it says what's missing.
- *Tables come from a fixed list of names*, so no fuel cut, limit, knock detection or throttle table can get in.
  A table is found by the address of its values: first the program's description of it, checked as the patch
  maker does, then every pointer to that. If its address is also somewhere else, it's left out.
- *Free RAM* is what the start-up function clears (run on the pretend processor), that no address in the
  program points into. That can't prove nothing uses it, so it always says to log it on the car. It stays
  away from the stack, so a ROM that doesn't say where the stack starts is refused.
- *Addresses kept in 2 bytes count too*, but other numbers can look like the instruction that loads one. So
  that only counts near a function, and not inside a 4-byte number the program loads.
- *The patch maker's own reader reads the draft back*, so it never leaves one RomTrace refuses without saying so.
- It changes nothing in RomTrace, and knows ROMs only by the instructions two functions start with.

**Done means.** On a ROM whose file was made by hand, the draft has the same tables, pointers and functions, and
RomTrace makes a patch from it. On other ROMs it writes a draft RomTrace accepts, or says what it can't find.

**What was checked.**
- Tests on a made-up ROM, with one thing changed at a time.
- The one real ROM whose file was made by hand: all 20 tables, their pointers and both functions are the
  same. The draft also has 7 tables for cruising that the file by hand didn't. The free RAM it picked is
  inside the part picked by hand; the free ROM is another empty part.
- 18 more real 32-bit ROMs. 6 from 2005 to 2007 gave a draft. The other 12 gave a reason: 4 from 2004 have no
  empty ROM, 6 from 2008 on have a block write function the patch can't change, and 2 files don't have the
  ECU's boot program, which says where the stack starts.
- RomTrace made a patch from all 7 drafts (not saved, not flashed). In 4 of them the free RAM is too small
  for every picked table: the fewest that fit, taken in order, was 2 of 17. The tool says to pick fewer.

**Not checked.** Nothing was logged or flashed on a car, so no free RAM it picked is proven.

### A cable driver that hangs stops every logger command

Done 2026-12-19. Tested with pretend drivers and a pretend device that hang. Never seen on a real cable.

**The problem.** Each logger command waits for the one before it. If a cable's driver never came back
from a call, every later command waited until RomTrace was restarted, Quit too. Found by reading the code.

**What it does.** RomTrace waits at most 20 seconds for a driver, then says it stopped answering, and
disconnects. Other cables and everything else still work. Quit doesn't wait its turn, though
RomTrace can take about 20 seconds to finish closing while a driver is stuck.

**Design**
- Each connection through a real cable does its calls on a thread of its own (`TimeLimitedEcuConnection`
  in `RomTrace.Core`), and the caller stops waiting after the limit. The kinds of cable know nothing of it.
- A connection can't safely be closed while its driver is busy. So after giving up, nothing more is sent,
  and the thread closes the connection when the driver comes back. If it never does, the thread stays
  until RomTrace closes.
- Until then the same cable isn't opened again, as a second connection in a stuck driver might hang too.
- A write that was given up may still reach the car. Live tuning already treats a write with no answer
  as unknown, and reads the car's table again after connecting.
- A device's plugin has the same limit for connecting and closing.

### See an AI agent's changes live in the ROM tab

Done 2026-12-16. Checked against "Done means", the README and the tests. The page was tried in Edge
with made-up messages. Not yet tried with a real agent app, or on Linux or Mac (see "Try the
finished pages in the real app").

**The problem.** The AI agent worked on its own copy of a ROM, so a tuner couldn't watch it work,
only read its list of changes afterwards. The agent proposes and the tuner decides, so everything it
does must be visible, marked as its own, and easy to undo. A shop must also be certain it's working on
the ROM they mean.

**What it does.** With the switch "Let an AI agent work on this ROM" on, the agent's ROM tools work on
the ROM open in the page. The table it changes comes to the front with its cells marked, and its
changes are undone like the user's own. The switch is off for every new ROM, page load and start. The
agent reaches that ROM's tables and nothing else of RomTrace, and still saves only with `--allow-save`.

**Design.**
- *The link* is a named pipe (a socket file on macOS and Linux), there only while the switch is on,
  for the same user and one agent at a time. Not a localhost address, which any web page could call.
  It takes only the requests it knows. `link` goes up whenever its messages change.
- *The agent chooses out loud*: a copy by path, or the ROM open in RomTrace. If it can't have that one
  it's told why, and never gets a copy instead. When the link ends, so does its hold on that ROM.
- *One set of rules*: `RomTrace.AgentRom` holds the checks, answers, switch and link, for a copy and
  for the page's ROM. The ROM editor doesn't know there's an agent
  (see [the design rules](DESIGN-RULES.md)): it has one general way for other code to edit the open ROM.
- *The last change to a cell decides its mark*, also after undo and redo.
- *Any page going away turns the switch off*, also when another page stays open.
- *While the user types*, a change that would close what's being typed is shown once they've finished.

**Risks.**
- Another program run by the same user can act as the page and turn the switch on. `--allow-save` is
  checked only in the agent's own program, so it doesn't hold such a program back. The README says so.
- A program that connects and then says nothing keeps other agents out until the switch is turned off.
- On macOS and Linux, a leftover `agent.sock` and its longest path (about 104 characters) are still to
  be tried. If the path is too long, the switch stays off and says why.
- If the agent changes one byte of a value the user changed, through a table that shares it, the
  whole value is marked as the agent's.

**Left out.** More than one ROM at once; the agent opening a ROM or definitions in the page; combined
tables; remembering the switch or the marks; naming which agent it is; the agent undoing or redoing;
asking the user to approve each change.

### Let the agent see a log by table cell (MCP)

Done 2026-12-16. Checked against "Done means", the README and the tests. Not yet tried with a
Simulator log (see "Try the finished pages in the real app").

**The problem.** A tuner wants the agent to change a table because of what's in the logs, so it must
know which cells the car used, where it knocked, and what was logged there. The agent only got rows
and had to work out the cells itself.

**What it does.** The tool `log_on_table`: for a log and an open ROM's table (the agent's copy or
the ROM open in RomTrace), and if wanted a time range and up to 5 columns, each cell the car used,
with its rows, knocks, worst knock, and the min, average and max of each column. Rows and knocks
are placed as the page does. It says which logged value each axis was matched to, or why not (then
no cells). Cells with few rows are marked, and every answer says nothing checks the log is from
this ROM's car. It changes nothing. For the page's ROM, only the table's shape goes over the link;
the log never does.

**Left out.** Several logs at once; combined tables; switches and checksum tables; suggesting a
change.

### Let an AI agent read logs and edit ROMs (MCP)

Done 2026-12-13. Tested with made-up files, and by hand on 12 real ROMs with
saving off (all opened; a change in every table worked, or was refused where it should be; the
files were unchanged). Not yet tried with a real agent app, or on Linux or Mac.

**The problem.** Tuners ask AI assistants about their tune, but had to copy numbers in and out by
hand. Now the agent they already use can look at the real logs and ROMs, over MCP. Underneath: the
agent proposes and the tuner decides, a wrong value can damage an engine, and a shop's customer
files must never be mixed up or wander off.

**What it does.** `RomTrace.Mcp`, a program of its own in the release package, started by the
agent app over standard input and output (nothing on the network; RomTrace needn't be running). The
README has the steps for Claude Desktop, Claude Code and any other app. 11 tools: list and analyze
logs, read a log part (`list_logs`, `analyze_log`, `read_log`); list, open, list tables of and read
ROMs (`list_roms`, `open_rom`, `list_tables`, `read_table`); `change_table`, `list_changes`,
`close_rom`; `save_rom`.

**Left out.** The car (no cable, no connecting or flashing), editing definitions, combined tables,
comparing ROMs, matching a knock to cells, undo within a draft (close and start again), the page
or network.

**Design facts to keep.**
- Uses Settings, Profiles, Replay, RomEditor and the three definition formats; never Web, Session or
  a cable project. Written-here MCP protocol (versions 2024-11-05, 2025-06-18, 2025-11-25; one JSON
  message per line, up to 1 MB), no package. One thread, one request at a time. stdout carries only
  protocol; logging goes to stderr.
- Folders: only the log folder and ECU definitions folder from Settings (read again each call;
  an unreadable settings file is an error, never the defaults), and `--rom-folder` ones; none by
  default. Full paths only, no `..`, `:`, device names or network paths (unless the allowed folder
  is one), only `.bin` or `.hex`, and links below an allowed folder are refused. Hard links and a
  link swapped during a call can't be caught.
- Drafts are in memory, up to 4 ROMs, IDs `rom-1`, `rom-2`, never reused. Limits are always on
  (`ignoreLimits: false` in code, not from Settings), also for other tables in the same bytes
  (`SharedValues`); a change that makes a number into a non-number, or touches a switch or checksum
  table, is refused whole. Up to 500 cells a change; answers kept to about 60 KB, so lists are paged.
- Saving needs `--allow-save`. New file next to the original (`-changed.bin` by default) plus
  `<name>.changes.txt`; never overwrites. 32-bit checksums fixed as **Save as...** does; 16-bit
  saved with a note that they're not fixed; a ROM whose checksums were wrong on opening isn't saved. Every answer
  carries the "don't flash it yet" sentence, while the README does.
- `RomTrace.Settings` and `LogFolder` were split out, `RomFiles` made public, and
  `SafeFile.WriteNewBytes` added, so any ROM save (page too) is whole or isn't there after a power
  cut. On macOS and Linux a tiny gap remains between checking a name is free and taking it.
- Top boost, peak rpm and worst knock are worked out as the Analyze page does, with a test holding
  the rules. A log doesn't say whose car it is, so nothing checks a log goes with a ROM.

**Known limits.** What the agent reads (values, names, paths) goes to the AI company: the README
says so. Text in a log or definition could try to steer the agent; the folders, limits and
`--allow-save` still hold, but the tuner must read the change list. "Read only" and "destructive"
are hints for the agent app: only the options truly hold.

### Open more than 12 tables

Done 2026-12-13.

**The problem.** Only 12 tables could be open at once, and opening one more was refused. Someone
working through many tables had to close some first.

**Done means.**
- Any number of tables can be open. After four rows (two in a narrow window) the tabs scroll.
- Saving a new combined table always opens it.

### Switch to an open table from the keyboard

Done 2026-12-13.

**The problem.** Going to another open table means the mouse, or Tab to the tabs and the arrows
along them. With many open, someone changing values with the keyboard wants to get to
another table without their hands leaving it.

**Done means.**
- On the ROM page with a table open, **Ctrl+P** opens a small window listing the open tables, with
  a search box that has the keyboard. It works from the table and from the boxes around it.
- Typing filters the list by name. The up and down arrows move along it, round from one end to
  the other. Enter brings the marked table to the front; a click on one does too.
- It starts on the table that was in front before this one, so Ctrl+P then Enter goes back and
  forth between two tables.
- After picking one, the keyboard is in its cells, so the arrows and typing work at once. A switch
  has no cells, so there it's on the table's tab: an arrow pressed by habit can't change the switch.
  Escape closes the window, with the keyboard back where it was.
- Nothing matching says so. Changed tables have the same dot as on their tabs.
- With no table open, on another page or with another window open, Ctrl+P is the browser's own.

**Left out.** Opening a table that isn't open yet, or closing one, from this window; choosing
another key.

### Say when typing a value makes no difference

Done 2026-12-13.

Changing a typed value (like a temperature) above a combined table can change nothing, when the
part it looks up has the same values all the way along. That looked broken. Now the line saying
what the table is shown at also says the value makes no difference to it, and why.

### Open tables' tabs: wrapped, and all one size

Done 2026-12-13.

With many tables open, their tabs go on to more rows instead of scrolling sideways. They're all
one size, as large as they can be until two rows are full, then narrower. "Several tables open
at once, in tabs" below has the details.

### Say which table an undo changed

Done 2026-12-13.

Undo is the ROM's, so with several tables open it can change one whose tab is behind. The status
only said "Undone." Now it names the table, like "Undid the change to Sample Timing.", and the
same for redo. A combined table's change names its base table, as that's where the change is. A
switch is named as a switch.

### Two logged values with one name and units, as knock values

Done 2026-12-13.

When a log had two columns with the same name and units, and both were knock values, each was
compared with the other, which could show knocks that didn't happen. Now each is compared only
with itself: two the same are told apart by their order in the row.

Live, two devices' values can be the same in this way too. Unticking or ticking one while logging
could show a knock that didn't happen, as the other was then compared with it. Now each is compared
afresh when the number of them in a row changes. Unticking one and ticking the other before another
row is read would still mix them up, which is too unlikely to be worth more code.

### Several tables open at once, in tabs

Done 2026-12-12. The C# side has tests; the page was read through, but not yet tried in a browser.
Renaming an open combined table starts its heat map again and loses the place in it. A value two
tabs follow in different units is ticked as the last one opened wants.

**The problem.** Today one table is open at a time. Tuning means moving between fuel, timing
and boost tables, and each move loses where you were. The user asks to open several at once;
tabs are the plain answer. Underneath: keep your place in each table, and never get confused
about which ROM a tab belongs to.

**Done means.**
- A row of tabs above the table, one per open table, each showing the table's name. The tab in
  front is marked. All tabs are the open ROM's, as RomTrace has one ROM open at a time.
- Clicking a table in the list opens it in a new tab and brings it to the front. Clicking one
  that's already open just brings its tab to the front: never two tabs for one table of one ROM.
- Each tab has a close button (and middle-click closes it). Closing the front tab brings
  forward the tab the user had in front before it. Closing the last one shows the empty state
  as today.
- Going back to a tab shows it as it was left: scroll position, picked cells, graphs on or
  off, and a value typed in the box above the table but not yet applied. A cell being typed in
  closes without changing anything, as it does today when left.
- Undo and redo are the ROM's, as now (one history per ROM), and work from any of its tabs. A
  change in one table updates every open tab of that ROM at once, including the tab behind.
- Tabs behind keep following the car, and keep collecting their heat map and knock marks, so
  the picture is complete when the user comes back. Tabs of the same ROM that can't follow
  say why, as the front table does today.
- Compare, combined tables and switches work in a tab as they do in the front table today.
  Compare and Replay stay one setting for the whole ROM editor, not per tab.
- Opening another ROM closes all the tabs, after the usual "unsaved changes" question. If the
  user cancels, or the new ROM can't be opened, the tabs stay.
- The tabs are all the same width. They stay at their largest until two rows are full, then narrow
  to keep to two rows, down to a smallest size. While the mouse is closing them they keep their
  widths until half a second after the last close, or until it leaves the tabs, so several can be
  closed without moving it.
- Many tabs or a narrow window: at their smallest, the tabs wrap on to more rows (at first the row
  scrolled sideways). After four rows (two in a narrow window) they scroll, and the front tab is
  always scrolled into view. A tab's name is shortened with the full name shown on hover.
- Any number of tabs (at first 12 at most).
- After a page reload or a dropped connection the tabs come back, with the same one in front,
  as the open table does today. Only the scroll position, picked cells, graphs on or off, and
  a typed value not yet applied are lost.
- No ROM open, or a table that can't be shown: as today, nothing in the tab row breaks.

**Left out.** Side by side windows or split views; dragging tabs to reorder or out into new
windows; pinned tabs; remembering tabs when RomTrace restarts; a tab count setting; a per-tab
Compare or Replay; having several ROMs open at once, which would be a feature of its own.

**Questions.** The user asked not to be prompted, so each recommendation below was taken as
the answer.
1. *Tabs or side by side windows?* Recommendation: tabs. A laptop in the car has no room for
   two tables, and tabs keep the side bar and the table big. **Answer:** Tabs (recommendation
   taken).
2. *Open from the list: new tab or replace?* Recommendation: new tab; closing is one click.
   **Answer:** New tab (recommendation taken).
3. *Do tabs behind keep following the car and collecting heat map and knock marks?*
   Recommendation: yes, or the picture is wrong on return. **Answer:** Yes (recommendation
   taken).
4. *Undo per tab or per ROM?* Recommendation: per ROM, as it is: one history, simplest, and
   matches the saved file. **Answer:** Per ROM (recommendation taken).
5. *A limit?* Recommendation: 12, so the page stays quick and the row readable.
   **Answer:** 12 (recommendation taken).
6. *Remember tabs after a reload?* **Answer:** Yes after a page reload, as the open table
   already comes back today; no when RomTrace restarts (corrected while designing).

**Design.** RomTrace keeps the list of tabs, the page keeps the user's place in each. No new
project, setting or file format. The C# side comes first.

*The list (RomEditor).* A small plain class `OpenTables` in a new file replaces
`RomSession._openTable`. It holds the names in tab order, and the same names in the order they
were last in front (the last one is in front). It can open or bring forward, close, rename and
clear. Every tab was in front once, so closing the front one always finds the one before it.

*Messages.*
- `romState` gains `openTables`: the names in tab order. `openTable` stays the one in front.
- `rom.openTable` (Table) opens a tab or brings it forward. New `rom.closeTable` (Table);
  closing one that isn't open does nothing, as another page may have closed it. The page sends
  `romNumber` with both, so a late click never opens a table in another ROM.
- `romTable`, `romTrace` and `romKnocks` don't change, and are only sent for the front table.
  Bringing a tab forward builds its table afresh, so it always shows the ROM as it is.

*Rules in `RomSession`* (all under its one-command-at-a-time lock, as now):
- Opening a table that is already open brings it forward; if there's no such table, the error
  is as today.
- Opening a ROM clears the tabs where `_openTable` is cleared now, so only when it worked. A
  changed definition only counts when a ROM is opened, so needs nothing more.
- If the front table can't be built, close its tab, say why, and try the next one in front.
- Combined tables: saving a new one opens it. Renaming one renames its tab in place and brings it forward; if
  the new name has a tab already, the old tab goes. Removing one, or a change that leaves
  others unable to be worked out, closes their tabs, in front or behind, and the status names
  each one (except the one just removed).
- **An edit must only land in the table the user saw.** Edits already name their table and
  `romNumber` (and `combinedNumber`) and are done to that table, never to "the front one".
  Keep it so: a late edit for a tab now behind goes to that tab's table.

*The trace (`OpenTableTrace`).* One `TracedTable` per tab instead of one in all.
- After each command `RomSession` gives it the whole list in one call: each table with its axes
  and notes, and which is in front. It updates the axes of those it has, adds new ones and drops
  the rest. So an edit, an undo or a shared axis reaches tabs behind without working out which
  changed. Read the ROM before taking the trace's lock. Keep a trace only while the ROM number,
  the name and the table's definition are the same, or a combined table rebuilt at another size
  would keep hits that don't fit. Switches have no trace.
- A live row is added to every trace (12 cell look-ups: nothing), but only the front one's
  message is built and sent, outside the lock. A replayed row only places the car in the front.
- A replay's rows are counted for the front tab when the logs open. Tabs behind are marked "not
  counted", and counted when they come forward: counting a big log 12 times under the lock
  would hold up reading the ECU. Opening or closing a replay resets every trace.
- When another tab comes forward, or a page connects, send its heat map (a `romTrace` without a
  row) **after** its `romTable`, as the page ignores a trace for a table it isn't showing.
- **Reset heat map and knocks** resets every tab, as the knocks are already shared.

*Ticking what the axes follow (`LoggerSession`).* It remembers only the last table, so with two
tabs opened before connecting, only the second's values get ticked, and going back would tick
again what the user has unticked. Keep them per table: a table already there is ignored; on
connecting, the values waiting for every table are ticked once. An empty list with a table
forgets that table, and without one forgets them all. The page sends that when a tab goes.

*The page.* A new `romTabs.js` has the tab row (in `#romTablePane`, above the toolbar; hidden
with no tabs) and the places, by ROM number and name.
- A place is the scroll position, picked cells, graphs on or off, and the text in `#editValue`.
  `renderRomTable` saves it before drawing another table and puts it back after the grids are
  drawn. It's dropped when the tab goes. Cells that no longer fit aren't picked, and the typed
  text goes with them. A new tab has an empty box, and graphs as they are now.
- Heat map, knock marks and **Their table** stay one choice for all tabs. The car's fading line
  starts again on going back.
- When the front table changes, even from another page, close the cell editor and quick boxes
  and take the focus out of `#editValue` and the typed-value boxes first, so keys being typed
  can't change the new table. "The same table" also needs the same size.
- Two pages on one RomTrace share the tabs and the front one, as they share the open table
  today. Each keeps its own places.
- Opening or closing a tab asks nothing: changes are in the ROM, not the tab. A table with
  unsaved changes has the same mark on its tab as in the list.
- Keyboard: `role="tablist"` holding `role="tab"` buttons with `aria-selected`; the table is the
  `tabpanel`. Left, Right, Home and End move the focus, Enter or Space brings forward, Delete
  closes. The close button is beside the tab, not inside it, labelled "Close" and the name.
  Leave Ctrl+Tab and Ctrl+W to the browser. Redraw the tabs only when they change, to keep the
  focus, and scroll the front tab into view only when it's a different one.

*Tests.* `OpenTables`: order, no doubles, closing in front and behind, rename, the limit.
`RomSession`: every rule above, an edit for a tab behind, a wrong `romNumber`, undo reaching a
tab behind, a page connecting again. `OpenTableTrace`: tabs behind counting, changed axes and
size, only the front sent, a replay counted late, reset, rows arriving while tabs change.
`LoggerSession`: two tables waiting, unticked stays unticked, closed and opened again. The page:
a list to try by hand (places, typing while the other page changes tab, a narrow window).

*Commits.* 1. `OpenTables`. 2. `OpenTableTrace` for several tables, once the work going on in
that file is committed. 3. Ticking per table. 4. `RomSession`, the messages and the README's
list of them. 5. The tab row. 6. The places. Each has its tests, and 5 and 6 the README for
users. Don't release between 4 and 5: tabs would pile up with no way to close them.

### Small gaps in saying why a table can't follow the car

Done 2026-12-12. A log's column is matched by name and units. If it could still be more than one
value, the table follows it and says so. Not yet tried in a browser.

- A device value with the axis's name but no number yet: the table still says no logged value
  has that name, though its tile is there. It should say the value has no number.
- A log's column gets the ID of the first value in logger.json with its name. When the axis is
  a second value of that name, the replay can't place the car, and the table says the value
  isn't in the log when it is.
- Opening a log fails when logger.json has an entry with neither an ID nor a name
  (`ParameterDatabase.LoadIdsByName`). The entry should be left out, as it is for the notes.

### Say why a table can't follow the car, on the table itself

Done 2026-12-12 (started 2026-12-12). Checked against "Done means", the README and the tests.
Not yet tried in a browser.

**The problem.** When an EcuFlash table's axis names no logged value that matches, the reason
shows only in the Logger tab's status while an ECU is connected. During replay, or with no ECU,
the table just doesn't follow the car and says nothing.

**Done means.**
- The table says plainly why it can't follow the car, also during replay and with no ECU
  connected.

**Left out.** Letting the user pick which logged value an axis is.

**Design.**

*Where it's decided today.*
- `TableTrace` (`RomTrace.Trace`) places the car along each axis from a row of values:
  `IsAxisValue` takes the axis's logger ID when the definition gives one, else the value whose
  name `NameMatch` matches, in units `UnitsMatch` accepts. An axis one cell long always has the
  car; one with fixed labels, or with fewer values than cells, never does. When it can't
  place the car, `Locate` returns null and says nothing about why.
- `OpenTableTrace` (`RomTrace.RomEditor`) makes the `TableTrace` for the table shown, and
  sends a `romTrace` message for each live or replayed row, whose `position` is then null.
- `LoggerSession.TickTableValues` (`RomTrace.Session`) is the only place a reason is put into
  words: on `tickForTable`, and only with an ECU connected, it checks the axes against the
  ECU's parameters and adds "This ECU can't log ..." or "... doesn't say which logged value its
  axis ... is, and this ECU logs nothing of that name" to the Logger tab's status.
- On the page (`romTrace.js`), following shows only while rows come in: a ring on the car's
  cell, a fading line, the heat map, knock marks, and a coloured edge on the tiles of the
  values the axes follow. Nothing on the table says it isn't following, or why.

*Where the reason is worked out.* In `RomTrace.RomEditor`, from the definition and the
values logger.json lists (for any ECU), whenever the table is shown, so it's there with no
ECU and no replay. Then each row checks it again, so a value that's known but not being read
(or not in the log) is said too, and a device value of the axis's name, which logger.json
doesn't know, clears it.
- `RomTrace.Core`: `ParameterDatabase.LoadLoggableValues(string definitionsPath)` returns
  `List<LoggableValue>`, a new `record LoggableValue(string Id, string Name, string Units)`:
  one for each conversion of each standard and extended parameter that has an address (as
  `Load` keeps), and each switch in `on/off`, whatever the ECU. Distinct by ID and units.
- `RomTrace.RomEditor`, new `KnownLoggedValues.cs`: keeps that list, read again only when
  logger.json's path, length or last write time has changed (one look at the file per table
  shown). No logger.json, or one it can't read: null, and the warning goes to the application
  log once for that file and time. `RomSession` gets one more optional argument,
  `Func<string?>? loggerDefinitionsPath` (null = no list, so tests and other callers are
  unchanged); `Program.cs` passes `() => session.Settings.FindDefinitionsFile()`, as the
  replay does.
- `RomTrace.RomEditor`, new `AxisFollowing.cs`, `internal static`:
  the note for each axis, or null when there's nothing to say. Uses `NameMatch` and
  `UnitsMatch`, so it agrees with the trace. A note is
  `record FollowNote(string Text, bool CanFollow)`: `CanFollow` is true only for reason 6,
  which isn't a failure. Both axes' notes travel as `record FollowNotes(FollowNote? X, FollowNote? Y)`.
- `RomSession.ShowOpenTable` works out the notes once (for a combined table, from its base)
  and passes them to `OpenTableTrace.Follow`, which keeps them with the table, and to
  `TableMessages.ForTable` / `ForCombinedTable` (an optional argument; the builder's preview
  passes none).
- `TableTrace` gets `bool CanPlaceAlongX(row)` and `CanPlaceAlongY(row)`, from
  `TryFindPosition`. In `ShowLiveRow` and `ShowReplayedRow`, `OpenTableTrace` gives each axis:
  null when it can place the car; else the kept note; else "isn't being read" (live) or "isn't
  in this log, or has no value here" (replay). The message `UseReplayedLogs` sends with no row
  carries the kept notes.

*The reasons, in plain words.* Each is one sentence naming the axis as the grid does, e.g.
"Engine Load (g/rev)", or as "the axis across the top" or "the axis down the side" when it has
no name. The first that applies is used. An axis one cell long gets none. When the definition
gives no axis but the table is longer than one cell that way: "The definition doesn't give the
axis across the top, so the car can't be placed along it."
1. Fixed labels, or fewer values than cells: "The Gear axis has labels, not numbers, so the car
   can't be placed along it."
2. No logger ID and no name: the definition doesn't say which logged value the axis across the
   top (or down the side) is, and gives it no name.
3. No logger ID, and no logged value of that name: "The definition doesn't say which logged
   value the Engine Load axis is, and no logged value is called "Engine Load"."
4. A logged value of that name or ID, but none in the axis's units: "Engine Load is logged in
   g/rev and %, not in the table's units (kg/rev)."
5. A logger ID logger.json doesn't have: "The definition says the Engine Load axis is logged
   value P999, but logger.json has no value with that ID that RomTrace can log."
6. More than one logged value (different IDs) with that name and units. This one isn't a
   failure, so it's a note: "Two logged values are called "Engine Load" in g/rev; the table
   follows the first one read."
7. From a row only: "Engine Load (g/rev) isn't being read, or has no value right now."
   (live) / "Engine Load (g/rev) isn't in this log, or has no value here." (replay).
Without a logger.json list, only 1, 2 and 7 can be said.

*Messages.* No new type; two fields, both optional, so an older page ignores them:
- `RomTableMessage.XFollowNote` and `YFollowNote` (`FollowNote?`) in `romTable`.
- `RomTraceMessage.XFollowNote` and `YFollowNote` (`FollowNote?`) in `romTrace`.
The page shows the table's notes until a row comes, then each row's. While rows come, an edit
that draws the table again leaves the row's notes there, so the line doesn't flicker. When rows stop (the ECU disconnected, the replay paused), the last
row's notes stay, which were true when read.

*On the page.* One muted line under the table's tools, beside **Shown at**:
`<p id="followNote" class="follow-note" hidden>`, starting "Can't follow the car:" then the
sentences (or just the sentence for the note in 6). Hidden for a switch, with no table open,
and when both notes are null. It shows with no ECU and no replay too: a tuner opening a table
sees straight away that it won't follow. The Logger tab's status stays as it is: it's about
what was ticked.

*Threads.* The notes and the logger.json list are worked out on the ROM command's thread,
inside `_gate`; `KnownLoggedValues` is only used there. A slow disk or a big logger.json holds
up only that command (logger.json is read only when it changes). Rows come on the logger's
reader thread or the replay's tick; the notes are kept with the traced table and read under
`OpenTableTrace`'s lock, as the rest of it is. `CanPlaceAlong` runs on the same row
`Locate` does, so the cost per row is small.

*Files people keep.* logger.json is only read, shared with other readers. No format changes.

*Risks.*
- *Saying it can't follow when it can.* A device value of the axis's name isn't in
  logger.json, so with no rows the note says 3; the first row with that value clears it. The
  README says so.
- *A wrong logger.json for the car.* The list is for any ECU, so 3 to 5 say what no ECU can
  log; what this ECU can't is said by 7, once rows come.
- *Agreeing with the trace.* Both use `NameMatch` and `UnitsMatch`; the tests check a table
  with each note against `TableTrace` on a row of the known values.

*Tests.*
- `RomTrace.Tests` (Core): `LoadLoggableValues` on `sample-logger.json` has every conversion,
  extended parameters and switches, whatever the ECU, and leaves out ones with no address.
- `RomTrace.RomEditor.Tests`: `AxisFollowing.Note` for each reason 1 to 6, for an axis one
  cell long (none), and with no list (only 1 and 2). `KnownLoggedValues` reads again after the
  file changes, gives null for a missing or broken file, and doesn't throw.
- `RomSessionTests`, with a made-up logger.json in a temporary folder: a table's message has
  the note with no ECU; a combined table has its base's; a live row without the axis's value
  gives "isn't being read", a replayed one "isn't in this log"; a row with a device value of
  the axis's name gives no note; `UseReplayedLogs`'s message has the kept notes.
- `RomTrace.Trace.Tests`: `CanPlaceAlongX/Y` agree with `Locate`.
- By hand, with an EcuFlash table and the simulator: notes with no ECU, while connected, and
  while replaying a log.

*Steps for the back end.*
1. `LoggableValue` and `ParameterDatabase.LoadLoggableValues`, with tests.
2. `TableTrace.CanPlaceAlongX` and `CanPlaceAlongY`, with tests.
3. `KnownLoggedValues` and `AxisFollowing`, with tests.
4. `XFollowNote` / `YFollowNote` on `RomTableMessage` and `RomTraceMessage`; `RomSession`'s new
   argument; the notes through `ShowOpenTable`, `TableMessages` and `OpenTableTrace`; tests.
5. `Program.cs`: pass `FindDefinitionsFile`.
6. README: the paragraph on following by name says the table itself now says why it can't.

*Steps for the page* (after the back end).
1. `index.html` and `app.css`: the `followNote` line, styled like `shown-at`.
2. `romTable.js`: fill it from `xFollowNote` and `yFollowNote` when a table is drawn; hide it for a
   switch and in `clearRomTable`.
3. `romTrace.js`: in `showTrace`, for the table shown, fill it from `xFollowNote` and
   `yFollowNote`.
4. README: where the note shows.

### Two small gaps in following the car

Done 2026-12-12. The tiles now need the axis's units too, and the knock list has only the value
each axis follows.

- With a table whose axis has a logged-value ID, the page marks every tile with that ID,
  whatever its units.
- The heat map's knock list can include a device value that has the axis's name.

### A setting to ignore a definition's limits when they're clearly wrong

Done 2026-12-12 (started 2026-12-12). Checked against "Done means", the README and the tests.
Not yet tried in a browser: the Settings dialog's fifth tab in a narrow window.

**The problem.** A check against real ROMs found that EcuFlash definitions often give min and
max limits that the stock values fall outside, and a few tables have min equal to max.
RomTrace never changes those values by itself, and an edit can only move one back inside the
limits, so a tuner can't enter the value they want.

**Done means.**
- A setting (off by default) makes RomTrace ignore a definition's min and max limits.
- With it on, a value is still kept inside what the table's storage type can hold.
- The ROM's details say when limits are being ignored.

**Left out.** Deciding automatically which limits are wrong, or fixing them per table. Tables
whose min is more than their max stay left out of the list, with the reason, as today: which
tables a ROM has never depends on a setting.

**Questions.** One setting for all tables, or a choice per ROM? Recommendation: one setting
for all, first.
**Answer:** One setting for all tables, to start with. It's off by default.

**Design.**

*Where limits are kept to today.* Only in `ValueEditor.Plan` (`RomTrace.RomEditor`), through
`KeepInsideLimits`, for set, add, multiply, step and paste, on plain and combined tables.
`Plan` already has `applyLimits`, which copying from another ROM sets to false. Separately,
and always, `StorageType.Fit` rounds and clamps to what the type can hold (whole-number range,
or the float range), and `Plan` refuses a value whose stored number isn't a number. So keeping
to the storage type needs nothing new. `TableResolver.CheckLimits` only refuses limits that
can't be used (min above max, not a number) when the ROM is opened; it doesn't change. The page
never gets a table's min and max and makes no check of them (the From/To in `romTypedValues.js`
is RomTrace's own range for typed values like IAM, not a definition's), so the page has no
check to drop.

*The setting.* `AppSettings.IgnoreDefinitionLimits` (`bool`, default `false`), in
`settings.json` as `"ignoreDefinitionLimits": false`. A file without it (every one today)
reads as off; an older RomTrace ignores it. It's in the Settings window, so the page sends it
with the others in `saveSettings`, and it reaches the page in `state.settings` as every setting
does. No new message type.

*How the ROM editor learns of it.* `RomSession` gets one more optional constructor argument,
`Func<bool>? ignoreDefinitionLimits` (null = limits always kept to, so tests and other callers
are unchanged), and `Program.cs` passes `() => session.Settings.IgnoreDefinitionLimits`, as it
does for the definition folder and knock settings. It's asked each time it's needed, so a change
counts from the next edit, with the ROM open:
- `EditValues` asks once per command and passes it to `ValueEditor.Set`, `Add`, `MultiplyBy`,
  `Step` and `Paste` as a new optional `bool ignoreLimits = false`, which `Change` hands to
  `Plan` as `applyLimits: !ignoreLimits`. Switches and copies are unchanged.
- `BuildState` asks for `OpenRomInfo`'s new `bool LimitsIgnored = false`.
- So the details change straight away when Settings are saved, `RomSession` gets
  `public Task SettingsChangedAsync()`: it waits for `_gate`, then `SendState()`. `Program.cs`
  calls it from `SettingsSaved` without waiting (`_ = romSession.SettingsChangedAsync();`), beside
  the knock line. It never throws (`SendState` doesn't), and while an Open or Save window holds
  the gate, it just sends once that's closed.

*What the user sees.*
- ROM details (`romInfo` in `rom.js`): when `rom.limitsIgnored`, a last sentence: "The
  definition's min and max are being ignored (Settings)." It's on every ROM opened while the
  setting is on, so a tuner moving to the next customer's ROM sees it is still on.
- The status after opening adds the same sentence, and the application log says it on opening
  and when it changes.
- After an edit with limits ignored, the status adds "1 value is past the definition's min or
  max." / "N values are ...": `Plan` counts, when `applyLimits` is false, the cells it changes
  whose new value `Scaling.IsPastLimits`, into a new `PastLimits` on `PlannedChange` and
  `EditResult`, and `Describe` adds the sentence. `TableCopier` builds its own `EditResult` and
  doesn't pass the count on, so copy statuses don't change.
- The clamp sentence ("went as far as the ROM can store or the definition allows") stays; with
  limits ignored only the storage reason can apply, and it's still true.
- Settings window: a fifth section, **ROM editing**, with a switch "Ignore the definition's min
  and max" and the line "For definitions whose limits are wrong. Values are still kept to what
  the ROM can store, but nothing stops one the ECU can't use."

*Threads.* Edits run on the command's thread inside `_gate`, and read the setting once there.
Settings are saved on the logger's command thread, which swaps the whole `AppSettings` object,
so a read sees the old or the new one, never half of each. `SettingsChangedAsync` only queues
on `_gate`; it doesn't hold up the logger's thread. A save landing between an edit and its
state means the state shows the new setting for an edit made with the old; the state that
`SettingsChangedAsync` sends next is right, and both were true when read.

*Files people keep.* Only `settings.json` gains a field, read with today's defaults rule. No
definition, ROM, recipe or log format changes. Definitions are never written; **Save as
JSON...** writes the limits as the definition has them.

*Risks.*
- *A tuner enters a value the ECU can't use.* Only the storage type is kept to then. Guarded by:
  off by default, the warning in Settings, the sentence on every ROM's details, the count in
  the status after each edit, and Undo. Turning it off again doesn't move anything: a cell past
  a limit can stay or move back in, as for a ROM that came that way.
- *The default staying off.* `AppSettings` defaults to `false`, a missing key is `false`, and
  the page must send `ignoreDefinitionLimits` with the others, or every save would turn it off
  (the safe way to fail, but annoying). A test checks each.
- *Many cars.* One setting for every ROM: hence the sentence on each ROM's details, not only in
  Settings.

*Tests.*
- `AppSettingsTests`: default off; a file without the key reads off; on round-trips.
- `LoggerSessionTests`: `saveSettings` with it on saves it and the state's settings have it.
- `ValueEditorTests` with `ignoreLimits: true`: set above max and below min store what's typed;
  past the storage type's range clamps to it and counts as clamped; a float table keeps to the
  float range; a min-equals-max table can be changed; step goes past max; `NotKeptInsideLimits`
  stays 0; `PastLimits` counts only changed cells past a limit. The existing tests (default)
  are unchanged.
- `RomSessionTests`: with a `Func` returning true, `rom.set` past max works and the status says
  so; a combined table's edit does the same on its base; `LimitsIgnored` follows the `Func`; after
  the `Func` changes, `SettingsChangedAsync` sends a state with the new value; with no `Func`,
  limits are kept to; a copy from a compare ROM has the same status as before.
- By hand: turn it on with a ROM open, the details change without reopening; restart, still on.

*Steps for the back end.*
1. `AppSettings.IgnoreDefinitionLimits` and its tests.
2. `ValueEditor`: `ignoreLimits` on the five edits; `PastLimits` on `PlannedChange` and
   `EditResult`; tests.
3. `RomSession`: the `Func<bool>` argument, passed on in `EditValues`; `OpenRomInfo.LimitsIgnored`;
   the open status sentence and log line; `Describe`'s new sentence; `SettingsChangedAsync`;
   tests.
4. `Program.cs`: pass the setting and call `SettingsChangedAsync` on `SettingsSaved`.
5. README: the setting in the Settings table and `settings.json` example, and the ROM editor
   paragraph about the definition's limits.

*Steps for the page* (after the back end).
1. `index.html`: the **ROM editing** section in the Settings dialog, with its switch and line.
2. `settings.js`: fill the switch from `settings.ignoreDefinitionLimits` and send it in
   `saveSettings`.
3. `rom.js`: the sentence at the end of `romInfo` when `rom.limitsIgnored`.
4. README: "four sections" becomes five.

### Find the checksum table in the ROM itself when an EcuFlash definition gives none

Done 2026-12-12 (started 2026-12-12). Checked against "Done means", the README and the tests.
Real-ROM check (opt-in, run outside the repository): with RomRaider's definitions, every one
of the 8 RomRaider checksum tables was found at its address, none wrong; with EcuFlash's two
definition sets, exactly one table was found in every 32-bit ROM (7 of 7 and 8 of 8), none
missed and none ambiguous; every unchanged save was byte for byte the same.

**The problem.** EcuFlash's definitions of 32-bit ROMs don't say where the checksum table is
or how big it is, as EcuFlash finds it itself. So a ROM opened with one says its checksums
weren't checked or fixed, and the flashing tool must fix them.

**Done means.**
- A 32-bit ROM opened with an EcuFlash definition has its checksums checked on opening and
  fixed on saving, as with a RomRaider definition.
- If RomTrace can't find the table with certainty, it says so and does what it does today. It
  never guesses.

**Left out.** 16-bit ROMs: their checksums are never checked or fixed. Writing the found table
into **Save as JSON...**'s file. A ROM whose checksums are wrong or turned off when opened (no
table can be proved right, so none is found).

**Questions.** How should RomTrace be sure it found the right table?
**Answer:** Only accept a table whose checksums come out right on the unchanged ROM. If none is
found, or more than one, do as today and say so. Search on each opening; never change a
definition file.

**Design.**

*What the table looks like* (from `SubaruChecksum`): a run of 12-byte entries, each three
big-endian 32-bit words: start, end (just past the last byte), stored. An entry is right when
the 32-bit words from start to end, added with wrap-round, plus stored, come to `0x5AA5A55A`.
Unused entries are `0, 0, 0x5AA5A55A` (right, covering nothing). File offsets are ECU addresses
(the ROM starts at 0), as `SubaruChecksum` already assumes.

*Where it goes.* A new `SubaruChecksumFinder` (static) in `RomTrace.RomEditor`, beside
`SubaruChecksum`, using its entry layout. No interface and no new project: the AGENTS.md rule
is for outside *file* formats, and this is a fact about Subaru ROM bytes, not about EcuFlash's
XML. The EcuFlash reader doesn't change. `SubaruChecksum`'s private helpers (`IsInside`,
`ReadWord`, the constants) become `internal` so the finder shares them, rather than copying.

*The search*, `IReadOnlyList<TableDefinition> SubaruChecksumFinder.Find(byte[] bytes)`, returns
every candidate (the caller decides what 0, 1 or more mean):
1. One pass makes running totals of the ROM's 32-bit words (`total[i]` = words 0..i-1, with
   wrap-round), so any 4-aligned range's sum is one subtraction. Without this, ROMs full of
   in-ROM addresses (pointer tables) make thousands of candidates each summing up to 1 MB.
2. At every 4-aligned offset, an entry is a *real entry* when: start is 4-aligned, start < end,
   the range is inside the ROM (`IsInside`'s rule), and sum + stored = `0x5AA5A55A`.
3. A candidate table starts at a real entry whose previous 12 bytes aren't a right entry (the
   start of a run), and is: at least **2** real entries one after another, or exactly 1 real
   entry followed straight away by at least **4** unused entries (some real ROMs use only one
   checksum); then any more real or unused entries, up to the first entry that's neither. Its
   size is all of those.
4. Refused if any entry's range covers the table's own bytes: such a table can never be fixed
   (its stored numbers are in its own sum). Also refused if the 12 bytes just before or just
   after it look like an entry (start < end, inside the ROM, 4-aligned or not) but aren't right:
   it's most likely part of a table whose checksums are wrong. And refused if the 12 bytes just
   after it are right in any shape (`SubaruChecksum.IsRight`), as they may be the rest of the
   table, cut short. Searching and `WhyNoTableAt` go through the same rule list, so they agree.
5. It's a `TableDefinition` like a definition's: `Kind = Switch`, name `"Checksum Fix (found in
   the ROM)"` (so `IsChecksum` is true), `SwitchAddress`, `SwitchSize` = entries x 12, no states.
The ROM's length must be a multiple of 4, or nothing is found. No size limit (later ROMs are
bigger than 1 MB). It's O(ROM size), a few milliseconds and one extra MB for the totals.

*When it runs.* In `RomSession.MakeLoadedRom` (so opening and opening to compare both get it),
only when all three hold: the ECU kind isn't 16-bit, the resolved tables have no checksum table,
and `found.ChecksumModule` is `subarudbw` (ignoring capitals). Going by the module, not the
format, means a JSON definition saved from an EcuFlash one (it keeps `checksumModule` and has
no table) gets the search too, and a RomRaider definition without a table doesn't (nothing says
its ROM uses this checksum). Other module names keep today's text.

*What it's given to.* `RomImage` gets one more optional constructor argument,
`IReadOnlyList<TableDefinition>? foundChecksumTables` (null = not searched), kept and passed on
by `CopyAsItIsNow`. It is **not** added to `Tables`: the table list, compare, copy, combined
tables and **Save as JSON...** (which folds the chain, not `Tables`) never see it.
`ChecksumTables()` returns the definition's tables as now; when there are none and exactly one
table was found, it returns that one, so `Check`, `Fix` and `SaveAs`'s check-after-fixing work
unchanged. `CheckChecksumsOf` picks the text:
- *Found one:* status `Good`, text "This ROM's definition doesn't say where the checksum table
  is, so RomTrace looked in the ROM and found one (at 0xNNNNN, N checksums). The checksums in
  that table are good, and RomTrace fixes them on saving." The open status adds one sentence:
  "RomTrace found its checksum table in the ROM itself." (a tuner flashing it should know it
  wasn't from the definition). After a save, the last sentence is "RomTrace fixed the checksums
  in that table." instead.
- *Found one, but an edit changed its ranges:* the table's bytes as opened are kept. If any
  start or end word now differs from them, the table isn't used: `NoTable`, "An edit changed
  the checksum table RomTrace found in the ROM (at 0x...), so RomTrace didn't check or fix the
  checksums. Your flashing tool must fix them." An edit to only its stored numbers is fine, as
  those are put right on saving.
- *None found:* `NoTable`, today's module sentence with "and RomTrace couldn't find its checksum
  table in the ROM (it can't when they're wrong or turned off)" before "so RomTrace didn't
  check or fix them".
- *More than one:* `NoTable`, "... and RomTrace found N tables in the ROM that could be its
  checksum table (at 0x..., 0x...; the first five), so it didn't check or fix them rather than
  guess." The log lists all of them.
`NoTable` keeps the "checksums were NOT fixed" save status and the opening sentence, as today.
Opening logs which case it was, with the addresses.

*Messages, settings, files.* None new. Only `OpenRomInfo.Checksums`' text and the status
change. **The page needs no change.** No file format changes; nothing is written to a definition.

*Threads.* The search runs on the command's thread, inside the session's one-at-a-time lock,
on the bytes just read; nothing shared. Opening is a few ms slower.

*Risks.*
- A wrong table would make saving rewrite bytes that aren't checksums. Guarded by: every entry
  right on the unchanged ROM, at least 2 real entries (or 1 with at least 4 unused after it), no
  wrong-looking neighbour, nothing that adds up just after it, no self-covering, exactly one candidate, and `SaveAs`'s check after
  fixing. The opt-in real-ROM test below must pass before this is done: it's the proof the rules
  match real ROMs (the minimum entries and the 4-aligned start are the assumptions it checks).
- Fixing a found table only rewrites stored words of entries already proved right, so an extra
  unused entry at the end is harmless (its stored word stays `0x5AA5A55A`). If an edit changes
  the table's own ranges, they were never proved right, so nothing is fixed (see above).
- Two ROMs with the same ID but different tables: each opening searches its own bytes, nothing
  is cached, so one customer's ROM never gets another's table.

*Tests (made-up bytes only)*, `SubaruChecksumFinderTests`: a seeded-random 512 KB and 1 MB ROM
with a made-up table (3 real entries and 2 unused, stored numbers worked out by the test):
found once, right address and size, also at a 4- but not 12-aligned offset and at the ROM's
end. Nothing found for: no table; one stored number off by one; a single real entry; the first
entry unused (turned off); a range covering the table; end past the ROM or start > end (and no
exception); a length not a multiple of 4; a right entry of another shape just after; a wrong
entry, 4-aligned or not, just before or after. Two tables: two found. Find and `WhyNoTableAt`
agree. An edit to the table's ranges: nothing fixed, and the message says why. A ROM dense with in-ROM
address pairs finishes within 5 s. `RomSession`/`SaveAs` tests with a made-up EcuFlash
definition (`checksummodule` subarudbw, no Checksum Fix): found, the details and status say so,
an edit then **Save as...** gives a file whose checksums are right and which differs from the
original only in the edited bytes and the table's stored words; none and more-than-one give
today's behaviour with the new text and save writes the bytes untouched; a definition with a
Checksum Fix table, a 16-bit ROM, or another module name never searches; **Save as JSON...**
after a found table writes no Checksum Fix. Opt-in `RealRomTests` (`ROMTRACE_REAL_ROMS`): for
every 32-bit ROM with a RomRaider "Checksum Fix", the finder finds exactly one table, at that
address, whose real entries are RomRaider's; and the summary counts EcuFlash-defined ROMs found,
none and more-than-one, without naming cars.

*Steps for the back end.*
1. `SubaruChecksumFinder` and its tests; share `SubaruChecksum`'s helpers.
2. `RomImage`: the found tables argument, `ChecksumTables()` and the three texts.
3. `RomSession.MakeLoadedRom`: when to search; the open status sentence and the log line.
4. Session and save tests; the opt-in real-ROM check; README (the ROM editing part's checksum
   paragraph).
5. The real-ROM check was run; its result is above.

### Open EcuFlash and RomRaider definitions directly

Done 2026-12-12 (started 2026-12-10). Built in ten commits, from 1bffe13 to 50fb7ff, and
checked against "Done means", the README and the tests. Questions A and B are answered (below).
What was left for later is in the Later section: checksums for EcuFlash's 32-bit ROMs, saying
why a table can't follow the car on the table itself, a setting for wrong limits, and two small
gaps.

**The problem.** To open a ROM, a user must first convert their definitions to RomTrace's JSON
with a separate command-line tool, and that tool reads only RomRaider's. Most people tuning
Subarus have EcuFlash or RomRaider definitions already and want to point RomTrace at them and
open a ROM, with nothing to install or convert. Underneath: the real need is "my definitions
just work", and the JSON is then only something to keep if they want it.

**Done means.**
- The ECU definitions folder (Settings) can hold RomTrace JSON, RomRaider definitions (the one
  big XML file, with ROMs based on others) and EcuFlash definitions (one XML file per ROM ID,
  with the shared base files they include), in any mix, in subfolders too.
- **Open ROM...** finds the definition by the ROM's ID in any of the three formats and opens it
  the same way: tables by category, editing, saving, compare and replay all work as they do
  with JSON.
- Tables from an EcuFlash definition get the units, scalings, axes, byte order, storage type
  and limits the file gives, and a RomRaider one the same. Where a definition can't be read or
  a table is missing something RomTrace needs, that table is left out or shown read only, the
  ROM still opens, and a plain message says how many and why. A whole file that can't be read
  is named in the message and the other definitions are still searched.
- Where the same ROM ID is found in more than one format or more than one file, RomTrace says
  which file it used and that others were found, and never picks silently.
- The checksum rule works for definitions from any format: a 16-bit ROM's checksums are never
  checked or fixed, a 32-bit ROM's are checked and fixed when the definition gives the checksum table, and the ROM says what it relied on.
  If the kind can't be told, it says so.
- A ROM opened with an EcuFlash definition that gives no checksum table says plainly, on
  opening and again on saving, that its checksums weren't checked or fixed and that the
  flashing tool must fix them. It never guesses where the table is.
- Following the car (table trace and replay) works on EcuFlash tables when an axis name matches
  a live value's name exactly (capitals and spaces at the ends ignored, units checked); when
  none does, the Logger tab's status says so while an ECU is connected. (Replay, or no ECU,
  shows no reason: see "Say why a table can't follow the car, on the table itself".)
- Combined tables (such as total timing) are found in an EcuFlash definition even if its tables
  are named differently; where they can't be matched, they are listed faded with the reason,
  as today.
- **Save as JSON...** (in the ROM editor) writes the open ROM's definition, with the ones it is
  based on folded in, as RomTrace JSON, into the ECU definitions folder. It never overwrites a
  file that's there.
- A folder with no readable definitions, a ROM with no definition, and a very large definitions
  folder (about 1,000 files, as with EcuFlash) get a plain message or a short wait, never a
  hang. Opening a ROM after the first time is quick.
- Reading definitions never changes or writes into the user's definition files.
- The saved ROM is the same bytes whichever format its definition came from (shown by a test
  with the same made-up ROM described in each format). No real definitions or names go in the
  repository: test files are made up.
- The README says which formats are read and how to convert.

**Left out.**
- Reading RomRaider's logger definitions in this feature (logger.xml is a separate thing; see
  the README's note on logger.json).
- Writing definitions back as EcuFlash or RomRaider XML.
- Editing definitions inside RomTrace.
- Every rare option of the two XML formats: what RomTrace doesn't need to show or save
  safely is skipped.
- A list of all ROMs found in the folder.

**Questions.**
1. *EcuFlash has the same ROM in a "metric" and a "standard" (US units) folder. Which one does
   RomTrace use?* Recommendation: the user picks by pointing the ECU definitions folder at the
   one they want (or leaving the other out). If both are inside the folder for the same ROM ID,
   RomTrace uses the first found, says "Also found a second definition for this ROM in
   <file>; used <file>", and doesn't merge them. A choice of units inside the ROM editor
   could come later.
   **Answer:** As recommended (taken as the default; the user can change it).
2. *Where does "convert to RomTrace JSON" live?* Recommendation: in the app, as the **Save as
   JSON...** button in the ROM editor for the open ROM, writing into the ECU definitions
   folder, so the user never needs a command-line tool. (A button that converts a whole
   folder can wait.)
   **Answer:** As recommended (taken as the default; the user can change it).
3. *When the same ROM ID is in more than one format, which wins?* Recommendation: RomTrace
   JSON first, then RomRaider, then EcuFlash, as the JSON is what the user made on purpose;
   the message says which file was used and which others exist, as in question 1.
   **Answer:** As recommended (taken as the default; the user can change it).
4. *Does the RomDefsXmlToJson tool stay?* Recommendation: yes for now, unchanged, so nothing
   breaks, and remove it in a later step once the app's own reading and **Save as JSON...** are
   proven on the user's real definitions.
   **Answer:** As recommended (taken as the default; the user can change it).
5. *Should converted JSON be kept as a cache so opening is quick?* Recommendation: no
   separate cache in the first step; reading is done in memory and kept for the session, and
   only **Save as JSON...** writes a file, so no hidden copy of the user's definitions is
   made.
   **Answer:** As recommended (taken as the default; the user can change it).

**Design.**

*The idea.* Each format turns its files into the model the editor already uses
(`DefinitionRom`, `DefinitionTable`, `DefinitionScaling`...), and everything after that
(`TableResolver`, `RomImage`, checksums, combined tables, compare, replay) stays as it is. Each
format lives in its own project; `RomTrace.RomEditor` has the interface and the format-neutral
search, and knows no format.

*The interface* goes in `RomTrace.RomEditor` (new file `IRomDefinitionFormat.cs`), not a new
abstractions project: AGENTS.md puts it in the main project, the formats need the model that
is already there, and nothing else reads definitions (a second reader would be the reason to
split it out later). A format project references only `RomTrace.RomEditor`.

```csharp
public interface IRomDefinitionFormat
{
    string Name { get; }                       // "RomTrace JSON", "RomRaider", "EcuFlash": shown to the user
    bool IsThisFormat(string file);            // looks only at the extension and the first element
    FileRoms ReadRomIds(string file);          // every ROM's ID in the file, no tables
    IReadOnlyList<DefinitionRom> LoadChain(string file, string xmlId, Func<string, string?> fileWithRom);
}
public sealed record FileRoms(IReadOnlyList<DefinitionRomId> RomIds, string? Problem);
```

- `ReadRomIds` never throws for a bad file: it gives `Problem` ("line 12: ..."), with no IDs
  for a file it can't read at all, or with IDs for one it can read but not use (a JSON file in
  a newer `formatVersion`: today's "passed over unless nothing else has it" rule, now generic).
- `LoadChain` returns the ROM first, then its bases, as `FoundDefinition.Chain` does today.
  `fileWithRom(baseId)` is given by the finder: the nearest file *of the same format* with
  that ID (see below), measured from the ROM's own file for every base in the chain. The base-walking loop (the ten-long loop guard and its messages) moves
  out of the finder into a small public static helper in `RomTrace.RomEditor`
  (`DefinitionChain.Walk`), which every format calls, so it's written once.
- **Registration is a plain list, in priority order**, built in `RomTrace.Web/Program.cs` and
  passed to `RomSession`'s constructor: `[new JsonDefinitionFormat(), new
  RomRaiderDefinitionFormat(), new EcuFlashDefinitionFormat()]`. No reflection, no scanning.
  Web references the three format projects; `RomTrace.RomEditor` references none of them.

*Projects.*

| Project | What's in it |
|---|---|
| `RomTrace.Definitions.Json` | Today's JSON reading, moved out of `RomDefinitionFinder.cs` (the `DefinitionFile` record with `formatVersion`, the version check), and the JSON writer for **Save as JSON...**. |
| `RomTrace.Definitions.RomRaider` | Reads RomRaider XML into the model. The same mapping as `Tools/RomDefsXmlToJson` (whose README table is the reference), but lenient: what RomTrace doesn't use is skipped, not an error. The tool itself is untouched. |
| `RomTrace.Definitions.EcuFlash` | Reads EcuFlash XML into the model: includes, named scalings, `X`/`Y` axis overrides, bloblists. |
| `RomTrace.Definitions.Tests` | One test project for all three, a folder of made-up files per format, and the cross-format tests. |

`RomTrace.RomEditor.Tests` (and the real-ROM test) then reference `RomTrace.Definitions.Json`
to build a `RomSession`; the real-ROM test gets all three, so `ROMTRACE_REAL_DEFS` can point
at XML too.

*Model changes* (in `RomTrace.RomEditor`; `RomDefinitionFile.cs` becomes `DefinitionModel.cs`,
"a definition, from any format"):
- `DefinitionRomId.ChecksumModule` (the tool already writes `checksumModule` in JSON, so old
  files gain it for free).
- `DefinitionScaling.Min`, `Max` (double?), carried into `Scaling`, and `ValueEditor` keeps a
  value inside them the way it already keeps one inside its storage type's range (counted in
  `Clamped`). JSON gets optional `min` and `max` on a scaling: an added property, so
  `formatVersion` stays 1 (the tool README's rule). An older RomTrace ignores them.
- `FoundDefinition` gains `Format` (the format's `Name`) and `Unreadable` (files that couldn't
  be read, with why).
- `TableResolver.Fold(chain)` (public): today's `MergeChain`, giving one `DefinitionRom` with
  no base, only the tables that have an address, and the chain's first `memModel` and
  `checksumModule` copied into its ROM ID. Used by **Save as JSON...**.

*Tables a reader can't use* (build step 5). Today a reader can only stop the whole chain
(`RomDefinitionException`), so one unreadable number in one RomRaider table stops the ROM
opening. A reader needs to say "leave this table out, because ..." and let the rest open.
- **Field:** `DefinitionTable.Problem` (`string?`), in `DefinitionModel.cs`: why the table (or
  axis) can't be used, written like the other left-out reasons, a sentence starting in lower
  case ("line 812 of ecu_defs.xml: sizex=\"1O\" isn't a whole number.", "it has swapxy=\"true\", which RomTrace
  can't show yet."). Only format readers set it.
- **Not in JSON:** `[JsonIgnore]` on it (`System.Text.Json.Serialization`, already used in this
  project), so a JSON file's `"problem"` is never read and **Save as JSON...** never writes one.
  Its comment says it's never read from or written to a file, as the file's header says the JSON
  uses these names. JSON definitions never have a `Problem`.
- **Merging:** `Merge` gets `Problem = over.Problem ?? under.Problem`. So a problem anywhere in
  the chain sticks: a ROM table giving only an address over a base table with a problem keeps
  it, and a ROM can't clear a base's problem (there is no "no problem" value; see Risks).
  Axes go through the same `Merge` in `MergeAxes`, so an axis's problem is kept the same way.
- **Resolver:** in `Resolve`, after the "no address, not in this ROM" skip (so a base's
  unusable tables that this ROM doesn't have aren't listed), the first thing `Build` does is
  throw `FormatException(table.Problem)` if there is one, then the same for each axis in
  `table.Tables` ("its axis \"Engine Speed\": " + the problem). The existing catch turns it into
  a `LeftOut` entry, "Name: problem", so it reaches the "how many and why" message with no other
  change. A switch's problem is handled the same.
- **RomRaider switches to it** (`RomRaiderElements`):
  - `WholeNumber` and `Limit` no longer throw: a value that can't be read is left null and
    the table's `Problem` is set (the first one found, written as "line N of file.xml: ..."
    with the file's name only, starting in lower case). The two tests that expect an unreadable
    size or limit to stop the whole chain change to expect only that table left out. An unreadable number in an axis or a scaling sets the
    `Problem` of the axis it's in (a scaling's goes on its table or axis). `ReadRom` then only
    throws for a file that can't be read at all.
  - Layout attributes the editor doesn't support: `swapxy`, `flipx`, `flipy` and `inverted`, a
    fixed list in the reader. Present with any value but "false" (trimmed, any capitals) sets
    the `Problem`, so "1" or "yes" is left out, never taken as false. "false", or the
    attribute missing, changes nothing. Other attributes are still skipped as now.
- **EcuFlash (step 6)** uses the same field for `swapxy`/`flipx`/`flipy`, a scaling named twice
  in one file with different contents, and numbers it can't read.
- **Save as JSON (step 8):** `Fold` leaves out every table whose `Problem`, or an axis's, is set,
  and the status says how many. JSON can't carry the reason, so written without it the table
  would open from the JSON as if nothing were wrong (a swapped table against the wrong axes, a
  limit that couldn't be read gone).

*Finding the ROM* (`RomDefinitionFinder`, format-neutral):
1. List `*.json` and `*.xml` under the folder (today's order: the folder's own files, then
   subfolders, by name), with `EnumerationOptions { RecurseSubdirectories = true,
   IgnoreInaccessible = true }`, so an unreadable subfolder on macOS or Linux doesn't stop it.
   More than 5,000 such files: stop with "pick the folder that holds only your definitions"
   (someone pointing it at their home folder must not wait minutes).
2. For each file, the first format in the list whose `IsThisFormat` says yes owns it, and its
   `ReadRomIds` is kept, as now, until the file's time or size changes. A file no format owns
   (a logger definition, `cars_def.xml`) is skipped quietly. How the two XML formats tell
   themselves apart: root `<roms>`, or `<rom base="...">`, is RomRaider; any other root
   `<rom>` (no `base` attribute) is EcuFlash. Each format checks only its own half, and the
   two can't both say yes; JSON owns `.json`.
3. Match with today's `IsThisRom` (ID text at the ID address): the same for every format, as
   all three give `internalidaddress` and `internalidstring`. Bases have no ID string, so
   never match.
4. Sort the matches by format (list order: JSON, RomRaider, EcuFlash), then file order. Use the
   first; the rest are `AlsoMatching`, as today. The status names the format and file used.
5. **Bases are looked for in the same format only**, nearest first: the same file, then the
   same folder, then its subfolders, then each parent folder up to the definitions folder. So
   `subaru standard/Impreza WRX/X.xml` including `32BITBASE` gets `subaru standard/Bases`,
   never `subaru metric/Bases`, and a RomRaider ROM never gets EcuFlash's `32BITBASE` (same
   name, different contents). This also changes JSON slightly (today: same file, then any
   file), which matters only when two bases share an ID, where today's choice was arbitrary.
6. Files with a `Problem` are named in the message (the first three, and how many more; the
   log has all), and searching goes on.

*EcuFlash specifics* (all inside its project):
- `<include>` (one per file in real sets) becomes `Base`, walked with `DefinitionChain.Walk`.
- **Scalings** are named, at the top of a file, and used by name. A name is looked up in the
  ROM's file first, then its include, then that one's include, so a ROM's own scaling wins even
  for a base's table. Each table gets its scaling resolved into a `DefinitionScaling`:
  `toexpr` is `Expression`, `frexpr` is `ToByte`, `inc` is `FineIncrement` (coarse is ten
  times it), `min`/`max`, and the printf `format` ("%.2f") becomes .NET's ("0.00"). The
  scaling's `storagetype` and `endian` go on the table. A name defined twice in one file with
  different contents (real bases do this for some bloblists) leaves the tables using it out,
  with that reason as their `Problem`, rather than guess which one EcuFlash means.
- `type="1D"` is a one-value `2D`; with a `bloblist` scaling it's a `Switch`, its `<data
  name value>` becoming states (the hex run "41F00000" written as "41 F0 00 00").
- A table's size comes from its axes' `elements`, in whichever file gives them (a ROM's `X`
  child with `elements` sets the table's `SizeX` too), so `TableResolver`'s "axis count must
  match" check still protects it.
- A ROM's child `<table name="X" address=...>` is an override of the X axis: it's given type
  `X Axis` (or `Y Axis`) and **no name**, so the base's axis name ("Engine Speed") is kept for
  showing and for lining up combined tables.
- `address` or `storageaddress` (both are in real files). An attribute that changes the
  layout and isn't supported (`swapxy`, `flipx`, `flipy`) leaves the table out, with why (its
  `Problem`, set as in RomRaider: any value but "false").
- No `logparam` in EcuFlash: see question B below.

*The 16-bit rule and checksums* get their facts from the model, whatever the format:
- `memModel` comes from RomRaider's and EcuFlash's `<memmodel>` alike (68HC16..., SH...), so
  `EcuKinds.FromMemModel` and `FoundDefinition.EcuKind` don't change.
- The checksum table is still a `Switch` whose name starts "Checksum Fix", with a size.
  RomRaider gives one. **EcuFlash almost never does**: its 32-bit ROMs say
  `<checksummodule>subarudbw</checksummodule>` and EcuFlash finds the table itself; the base's
  "Checksum Fix" is a `1D` with no size. The EcuFlash reader leaves any "Checksum Fix" out (a
  table of unknown size must never be rewritten). A 32-bit ROM then opens as `NoTable`, and
  when `ChecksumModule` is given the status says the definition leaves the checksums to the
  flashing tool, so RomTrace didn't check or fix them. See question A.

*Combined tables* stay format-neutral: recipes list names to try, and no reader ever renames
a table (compare and copy match tables by name too). The real EcuFlash and RomRaider names are
the same for the built-in timing tables; where a real definition uses another name (the 16-bit
"Base Timing" and "Knock Correction Advance Max"), it's added to the built-in recipe's list in
`Recipes.cs`. EcuFlash axes have no `logparam`, so parts are lined up by axis name and units,
which `CombinedTableFinder` already falls back on.

*Save as JSON...*
- Command `{ "type": "rom.saveDefinitionAsJson" }`, no other fields: like the other `rom.*`
  commands, under the session's one-at-a-time lock. No path comes from the page.
- `RomSession` folds the open ROM's chain (`TableResolver.Fold`), and the JSON project's
  `JsonDefinitionFormat.Write(DefinitionRom)` makes the text (`formatVersion` 1, one ROM, no
  base; tables with a `Problem` left out, as above). `RomSession` gets the writer as a constructor argument (`Func<DefinitionRom, string>`,
  passed `json.Write` in `Program.cs`), so `RomTrace.RomEditor` still doesn't reference the
  JSON project.
- The file is `<definitions folder>/<xmlId>.json`. The ID is trimmed, and must be only
  letters, digits, `-` and `_`, or it's refused with a message. It's written to a temporary
  file in the same folder and moved with `File.Move(temp, target, overwrite: false)`, so it
  can never replace a file that's there and is never half-written (a new `SafeFile` method
  beside `WriteAllText`). If the name is taken, the status says so and nothing is written.
- From then on that JSON wins for this ROM (JSON comes first), and the status says the
  EcuFlash or RomRaider file was found too.
- Messages: `OpenRomInfo` gains `definitionFormat` ("RomTrace JSON", "RomRaider",
  "EcuFlash"), shown beside the definition file, and the page shows **Save as JSON...** only
  when it isn't already JSON. The result is in the status, as with saving a ROM.
- Settings: no new setting and no change to `settings.json`. `RomDefinitionFolder`'s comment,
  the Settings label ("ECU definitions folder: RomTrace JSON, RomRaider or EcuFlash") and the
  messages that point at the RomDefsXmlToJson tool change.

*Threads.* Nothing new: finding and reading run inside a ROM command, under `RomSession`'s
gate, on the page's command, as today, so the finder's index needs no lock of its own. The
first search of a big folder (about 1,000 files) reads only the start of each EcuFlash file and
each RomRaider file once (the biggest real one is about 8 MB, read whole with `XDocument`,
which is fine); `ShowBusy` already says "Opening...". Later opens read only the chain's files.
**Save as JSON...** writes one small file. Live reading and replay don't wait on any of it.

*Risks.*
- XML readers must set `DtdProcessing.Ignore` and `XmlResolver = null` (some files have a
  DOCTYPE; nothing may be fetched). For the auditor.
- A file declaring an encoding .NET doesn't have built in (windows-1252) fails to read: it's
  named as unreadable, never guessed at. Real files are UTF-8 or plain ASCII.
- `JsonDefinitionFormat` reads and writes the model records directly, so renaming a model
  property would rename it in users' JSON files. A test reads a fixed made-up JSON file, writes
  it, and compares the text, to catch that.
- A wrong EcuFlash mapping writes the wrong bytes. The cross-format test below, and the user's
  real-ROM check (with an EcuFlash definition) before anyone flashes, are the guard.
- Paths: relative paths are shown with the system's separator; the index keeps its
  ignore-case keys (two files differing only in capitals on Linux would share one entry:
  harmless, it's re-read when the other changes).
- A RomRaider file holding only a base, as a root `<rom>` with no `base` attribute, is taken
  by the EcuFlash reader (the rule in *Finding the ROM*, step 2). RomRaider ROMs built on it
  then say their base isn't in any definition file of the same format. Known choice for now:
  real RomRaider sets are one `<roms>` file. If the user's real definitions have such files,
  the message should say the base was found in an EcuFlash-looking file, or the formats need a
  better way to tell the two apart.
- `min="0" max="0"`, and `min == max` in general, may be a placeholder meaning "no limits" in
  real files; read as limits, every value would be clamped to one number. Check it against the
  user's real definitions with the opt-in real-ROM checker in the EcuFlash step (step 6),
  before deciding whether such a pair is read as no limits.
- A table's `Problem` can't be cleared by a ROM: a base with `swapxy="true"` and a ROM's table
  saying `swapxy="false"` stays left out. The safe side; change it only if real files need it.
- The layout attributes are a fixed list. One RomRaider or EcuFlash has that isn't on it would
  be ignored, and the cells read against the wrong axes. The real-ROM checker's comparison with
  RomRaider's own saves is the guard; if RomRaider has a ROM-wide address shift (such as a
  `ramoffset` in `<romid>`, which `beforeram` on a table suggests), a ROM giving a non-zero one
  must be refused whole, not table by table. Step 5 refuses a ROM (or any base in its chain)
  with a non-zero or unreadable `ramoffset`. Still to do, with the step 6 real-ROM run: count
  how many of the user's real ROMs that refuses.

*What to test.*
- The same made-up ROM described in JSON, RomRaider and EcuFlash: the same `TableDefinition`s,
  and a one-cell change saves the same bytes from each.
- `Resolve(chain)` and `Resolve([Fold(chain)])` give the same tables, for each format; and the
  saved JSON, read back, opens the ROM the same.
- Priority: the same ROM ID in all three formats uses JSON; in RomRaider and EcuFlash uses
  RomRaider; both say what else was found.
- Nearest base: `metric` and `standard` folders each with their own base of the same ID.
- EcuFlash: scaling found in the include; the ROM's own scaling of the same name wins; a
  twice-defined scaling leaves its tables out; `X`/`Y` overrides keep the base's axis names;
  a bloblist switch; `swapxy` left out; "Checksum Fix" left out and the 32-bit status says why.
- An unreadable XML file is named and the ROM is still found in another file; a logger XML in
  the folder is ignored; an unreadable subfolder doesn't stop the search.
- Save as JSON never overwrites, refuses an odd ID, and leaves no temporary file behind.
- Limits: a value above an EcuFlash `max` is kept at the max and counted as clamped.
- Table problems: an unreadable `sizex` (or `min`) in one RomRaider table, or in one axis,
  leaves just that table out, named with the line, and the ROM opens; `swapxy="true"`,
  `flipx="1"` and `inverted="yes"` are left out, `swapxy="false"` isn't; a problem on a base's
  table survives a ROM table giving only an address; a base table with a problem that the ROM
  gives no address for isn't listed; a JSON file with `"problem"` in a table reads it as null;
  Save as JSON leaves problem tables out and says how many.

*Build steps* (back end first; each one commit):
1. Interface, `FileRoms`, `DefinitionChain.Walk` and the format-neutral finder in
   `RomTrace.RomEditor`; today's JSON reading moved to `RomTrace.Definitions.Json`; Web and the
   tests wired with `[json]`. No change in behaviour.
2. Finder: same-format nearest-base search, unreadable files named, `IgnoreInaccessible`, the
   file cap, `Format` and the format's name in the status.
3. Model additions: `ChecksumModule`, scaling `Min`/`Max` (and JSON `min`/`max`), clamping in
   `ValueEditor`, the "left to the flashing tool" checksum sentence.
4. `RomTrace.Definitions.RomRaider` and its tests; added to Web's list after JSON.
5. Table problems: `DefinitionTable.Problem` (`[JsonIgnore]`), merged in `Merge`, turned into
   `LeftOut` by `TableResolver`; the RomRaider reader sets it for unreadable numbers and the
   layout attributes, instead of stopping the ROM. Tests in `RomTrace.RomEditor.Tests` (merge,
   resolver, JSON ignores it) and `RomTrace.Definitions.Tests` (RomRaider).
6. `RomTrace.Definitions.EcuFlash` and its tests; added last. Includes the `min == max` check
   on the user's real definitions.
7. Cross-format tests, and any recipe names the real EcuFlash definitions need.
8. Save as JSON back end: `TableResolver.Fold` (leaving out tables with a `Problem`),
   `JsonDefinitionFormat.Write`, the new `SafeFile` method, `rom.saveDefinitionAsJson`,
   `definitionFormat` in `OpenRomInfo`.
9. Page: the **Save as JSON...** button, the definition's format beside its file, the Settings
   label. README (formats read, how to convert, the project table).
10. Only if the user says yes to question B: following the car by axis name.

*Questions for the user* (the lead asks; the product manager adjusts "Done means"):
- **A. EcuFlash checksums.** Most EcuFlash definitions of 32-bit ROMs don't say where the
  checksum table is or how big (EcuFlash finds it itself), so "a 32-bit ROM's are checked and
  fixed" can't be met from those files alone. Recommendation: in this feature RomTrace doesn't
  search the ROM for the table. A ROM opened with such a definition says plainly, on opening
  and on saving, that its checksums weren't checked or fixed and that the flashing tool must
  fix them (EcuFlash does). A RomRaider or JSON definition of the same ROM in the folder wins
  anyway and gives the table. Finding the table in the ROM itself can be a later entry.
  **Answer (2026-12-10):** As recommended.
- **B. Following the car on EcuFlash tables.** EcuFlash axes don't say which logged value
  they are (no `logparam`), so the table trace and replay can't follow the car on them.
  Recommendation: when an axis has no logged-value ID, match it to a live value whose name is
  exactly the axis's name (ignoring capitals and spaces at the ends), with units checked as
  today, in `RomTrace.Trace`; otherwise the table says plainly that its definition doesn't say
  which logged value its axis is. As the last step, so it can be left out.
  **Answer (2026-12-10):** As recommended, built as the last step.

### Check saving against real ROMs

Done 2026-12-12 (started 2026-12-07), as far as it can be done without the user's own
RomRaider saves and a flashing tool. What's left is in the Planned section ("Finish checking
saving against real ROMs").

**Results (counts only).**
- 2026-12-10: the opt-in test ran on 16 of the user's ROMs with their converted definitions.
  All 14 that had a definition are 32-bit, across several ECU families: each opened with its
  checksums all good and, saved unchanged, matched the original byte for byte. Two had no
  definition and were skipped.
- 2026-12-12: 12 real ROMs were checked with each of RomRaider's definitions and EcuFlash's
  metric and standard definitions. Opened and saved unchanged, all came out byte for byte
  identical. With RomRaider's definitions, all 8 of the 32-bit ROMs had correct checksums. The
  16-bit ROMs' checksums weren't checked. No `.change.json` files were given, so nothing was
  compared with RomRaider's own saves.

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
- The check against real ROMs was done since: see "Check saving against real ROMs"
  under Done, and what is left of it under Later.
