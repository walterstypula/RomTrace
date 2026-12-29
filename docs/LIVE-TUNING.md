# Live tuning guide

Live tuning lets you change a table while the engine runs, and see the result at once. This guide says
what it is, how it works, and how to use it, step by step. For everything else, see the
[user guide](USER-GUIDE.md).

> **Live tuning has never been tried on a real car or ECU**, only on RomTrace's Simulator and a pretend
> processor. A bad patch can stop the engine, or leave a car that won't start until it's flashed again.
> Read [the risks](#the-risks) before you flash anything.

The pictures are of the Simulator and a made-up ROM. **Don't copy values from them.**

## Contents

- [The short version](#the-short-version)
- [How it works](#how-it-works)
  - [Why a patch is needed](#why-a-patch-is-needed)
  - [What happens when the key is turned on](#what-happens-when-the-key-is-turned-on)
  - [What happens when you change a cell](#what-happens-when-you-change-a-cell)
  - [How RomTrace knows it's the right car](#how-romtrace-knows-its-the-right-car)
  - [What the patch changes in the ROM](#what-the-patch-changes-in-the-rom)
- [What you need](#what-you-need)
- [Try it without a car first](#try-it-without-a-car-first)
- [Step 1: get a patch data file](#step-1-get-a-patch-data-file)
- [Step 2: make the patch](#step-2-make-the-patch)
- [Step 3: check by hand before the first flash](#step-3-check-by-hand-before-the-first-flash)
- [Step 4: flash it](#step-4-flash-it)
- [Step 5: tune](#step-5-tune)
- [Step 6: keep your changes](#step-6-keep-your-changes)
- [Change the patch or take it out](#change-the-patch-or-take-it-out)
- [What the table's line means](#what-the-tables-line-means)
- [When something goes wrong](#when-something-goes-wrong)
- [Good to know](#good-to-know)
- [The risks](#the-risks)
- [The patch data file](#the-patch-data-file)

## The short version

1. RomTrace puts a small **patch** in your ROM. You flash that ROM once.
2. From then on, the ECU uses copies of the tables you picked, kept in its RAM.
3. With the engine running, you change a cell in RomTrace, and RomTrace changes that copy in the car.
4. Switching the car off throws the copies away. To keep a change, save the ROM and flash it.

## How it works

### Why a patch is needed

An ECU has two kinds of memory:

| | Flash (the ROM) | RAM |
|---|---|---|
| Holds | The program and the tables | What the ECU is working with now |
| Can be changed while the engine runs | No | Yes |
| When the car is switched off | Stays | Is lost |

The ECU reads its tables straight from flash, so they can't be changed while it runs. The patch makes it
read the tables you picked from RAM instead, and RAM can be changed over the diagnostic cable (SSM).

```mermaid
flowchart LR
    subgraph Without the patch
        A[Table in flash] --> B[Engine program]
    end
    subgraph With the patch
        C[Table in flash] -- "copied when the ECU starts" --> D[Copy in RAM]
        D --> E[Engine program]
        F[RomTrace] -- "your changes, over the cable" --> D
    end
```

### What happens when the key is turned on

1. The ECU starts, and runs its own function that clears the RAM.
2. The patch then copies each table you picked from flash to RAM.
3. Last, it puts a **marker** in RAM: 16 bytes that say which ROM and which patch this is.

So the car always starts with the values that were flashed.

### What happens when you change a cell

1. RomTrace gathers quick changes for a moment, so they go together.
2. It checks that it's still the same car, and that it hasn't been restarted.
3. It sends the new bytes to the table's copy in RAM. It never writes outside the patch's own RAM.
4. It reads them back. Only when they're right does the table say **In step**.

The ECU writes a value of 2 or 4 bytes one byte at a time. The patch holds off interrupts while it does, so
the engine shouldn't get a half-written value.

### How RomTrace knows it's the right car

Each patch has a random number, which is in the ROM and in the marker. RomTrace compares the two, so it
won't send one ROM's changes to a car with another ROM or another patch.

When you turn on sending, RomTrace also writes a number of its own to the marker, for this session. The ECU
clears it when it starts. If the number is gone, the car was restarted or it's another car, and sending goes off.

### What the patch changes in the ROM

| What | Why |
|---|---|
| The pointers to the tables you picked | So the program finds the copies in RAM |
| The pointer to the function that clears the RAM | So the patch's copying runs right after it |
| The first bytes of the function that writes to RAM | So interrupts are held off while it writes |
| A part of the ROM that was empty | The patch's own code, and a record of everything it changed |

The tables' values aren't changed. The record is how RomTrace finds the patch again, and how it can
take it out and put every changed byte back.

## What you need

- A **32-bit ECU** with an SH-2E processor. No other processor works yet.
- A ROM file from **your** car, whose checksums are right, and its definition (see
  [ROMs and definitions](USER-GUIDE.md#what-you-need)).
- A **patch data file** for exactly that ROM. RomTrace comes with none: see step 1.
- A flashing tool you trust, and a sure way to flash the old ROM back if the car won't start.
- A cable that RomTrace can [connect with](USER-GUIDE.md#cables).

## Try it without a car first

You need the Simulator (off in a release package: see [Try it without a car](USER-GUIDE.md#try-it-without-a-car)), and
RomTrace's source code and the .NET 10 SDK, as the PracticeRom tool isn't in the package.

1. Make a practice ROM, its definition and its patch data file with the PracticeRom tool
   ([its README](https://github.com/walterstypula/RomTrace/blob/main/Tools/PracticeRom/README.md)). **Never flash it to a car.**
2. Put the definition (`practice-rom.json`) in your ECU definitions folder, and open the ROM. It has a
   patch already. To make one too, put the other JSON file in `.romtrace/patch-data`.
3. Connect to one of the **Simulator** drives. Open the ROM first: the Simulator is filled from the
   open ROM when it connects. After opening another ROM, disconnect and connect again.
4. Open `Practice Timing` and wait for **In step**. Change a cell, and it says **Differs**.
5. Click **Send changes to the car**, and say yes. The table is read again. Once it says **Differs**, click
   **Start from this table**, and say yes. The table is soon **In step**.
6. Change another cell: it says **Not in the car yet**, then **In step**. Click **Stop sending** when done.

Two more Simulators go wrong on purpose, so you can see what that looks like. For each: undo your changes,
disconnect, connect to it, wait for **In step**, turn on sending and wait for **In step** again. Then change one
cell at a time, waiting after each.

- **refuses every fifth write**: the fourth change is put back in the table.
- **stops answering at the tenth write**: the ninth change gets no answer. Sending goes off, the line at
  the top says why, and your change stays in the ROM.

## Step 1: get a patch data file

The patch data file says where things are in your ROM. RomTrace can draft one from the open ROM and its
definition. What it makes is **only a draft**: a guess, to be [checked by hand](#step-3-check-by-hand-before-the-first-flash).

It needs the ROM ID the car's ECU gives on connecting: 10 hex digits. RomTrace fills it in from the connected
car or the definition, but never from the Simulator. If those two disagree, the car may not be the one this
ROM is from, so you type the right one.

1. Open the ROM. On the **ROM** tab in the side bar, click **Live tuning patch...**. The window says there's no
   patch data file. No cable is needed.
2. Check the **ROM ID**. The line under it says where it's from. You can type another.
3. Click **Draft one from this ROM**. It can take some seconds. You can close the window meanwhile.
4. The window shows where the file is, the tables it found, those it left out and why, and the free RAM and
   free ROM it chose. You can go on to [step 2](#step-2-make-the-patch) in the same window.

The window then says **Draft, not checked** for every ROM that uses this file, and lists what to check. Once
you've done all of it, click **I've done these checks**. That counts for every ROM with the same
ID text, also one that was modified, so check again if its program was changed. Until then, **Save as...** of a
ROM with its patch warns you first.

It looks for:

- **The tables** that can be tuned live, from a fixed list of names: timing, AVCS, MAF, injectors, fueling,
  boost and wastegate. It never offers fuel cuts, rev or boost limits, knock detection or throttle. A table
  is left out, with the reason, if the program also seems to get to it another way.
- **The two functions** the patch changes: the one that clears the RAM at start-up, and the one that writes a
  block to RAM over SSM. It knows them by the instructions they start with.
- **Free ROM**: the longest part that's all `FF`.
- **Free RAM**: the longest part that the start-up function clears and that it finds no address of in the
  program. It takes the last half of that, and stays away from the stack.

If one of these isn't found for certain, the window says what's missing and nothing is written. That's so for:

- ECUs from 2008 on, which have another block write function. The patch can't change it yet.
- Some of the oldest ROMs (2004), which have no empty ROM left.
- A ROM file that leaves out the ECU's boot program. Use a full read of the ECU.

It also can't draft from a 16-bit ROM, one that has a patch already, or one whose checksums were wrong when it
was opened.

The file goes in `.romtrace/patch-data` in your home folder. It's named after the ID text in the ROM, like
`MADEUP01.json`. RomTrace never writes over one: to draft it again, delete or move the file first. You can also
write one by hand: [the patch data file](#the-patch-data-file) says what's in it.

## Step 2: make the patch

1. Open the ROM. On the **ROM** tab in the side bar, click **Live tuning patch...**. The window shows which
   ROM and car it's about. If no patch can be made for this ROM, it says why.
2. Tick the tables to change while the engine runs. Each shows the RAM it needs, and the RAM left is at
   the bottom. Tables that belong together are ticked together. One that can't be picked says why.
3. Click **Make the patch**. RomTrace checks the data file against the ROM, then tries the patch on a
   pretend processor, which can take some seconds. The window then lists everything it changed.
4. Click **Save as...** there. It's always a new file, so keep the old one.

If you edit the ROM while it's being checked, the patch is refused: click **Make the patch** again.

**What the pretend processor checks:** it runs the ROM's start-up and block write functions with and without
the patch. The patched ones must do the same as the ECU's own, fill the patch's RAM, and hold off
interrupts. If not, nothing is changed and RomTrace says why.

**What it can't check:**

- Timing, or what real interrupts do.
- Every path through the block write function: it's tried many times, but some paths may never be taken.
- That the start-up function's answer is lost: the patch doesn't keep it.
- That the engine really uses the tables in RAM. The engine's own program isn't run.
- A data file that's wrong but fits the ROM.

## Step 3: check by hand before the first flash

RomTrace can't check these. If one is wrong, the car may not start, or the engine could be damaged. For a
drafted file, RomTrace lists them with that draft's own addresses, until you say you've done them.

- The file has no fuel cut, rev limit, boost limit, knock detection or throttle table.
- Each table is the one its name says: a draft trusts the definition. The program doesn't use its values in
  another way, or read anything else through the same pointers. That matters most for a single value, like the
  injector flow scaling.
- If the table that goes with another, like the failsafe fueling table, isn't in the file, the other one isn't
  ticked. The engine may use the missing one at times, with the ROM's values.
- The two functions are what they should be. How they start doesn't prove it, so read the code of both.
- The ROM ID is the one your car's ECU gives.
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

## Step 4: flash it

**Don't flash a ROM saved by RomTrace yet**, patched or not. Saving isn't fully proven: see
[Before you flash](USER-GUIDE.md#before-you-flash). These steps are for when it is.

RomTrace doesn't flash. Flash the new file with your own tool, and start the car. Until it's flashed, the
patch does nothing.

## Step 5: tune

1. **Open the patched ROM** in RomTrace, the same file you flashed, and **connect** to the car.
2. **Open a table** the patch covers, and wait. The line above it says **In step** when the car and the ROM
   have the same values.
3. **Click Send changes to the car**, above the table, and say yes. This writes to the running engine. A line
   at the top of the ROM page says that it's on.
4. **If the table says Differs**, pick which values to start from. Nothing is sent for it until you do:
   - **Start from the car** copies the car's values into the ROM, as one step to undo.
   - **Start from this table** sends the ROM's values to the car. It first says how many cells will change.
5. **Change cells as usual.** Wait for **In step** after each change. Undo and redo go to the car too.
6. **Click Stop sending**, at the top, when you're done. A change that's already on its way can still
   reach the car.

What the car has stays in it until it's switched off.

RomTrace asks once, when you turn sending on. After that, each change goes to the car as you make it.

![The question before sending changes to the car](images/send-changes.png)

While it's on, the line at the top stays there. Here one cell was changed, and the car has it:

![A changed cell, in step with the car](images/live-tuning.png)

## Step 6: keep your changes

Your changes are in the open ROM, but not in the file yet, and the car forgets them when it's switched off.

1. Save the ROM with **Save as...**.
2. Flash the new file, once [saving is proven](USER-GUIDE.md#before-you-flash).

## Change the patch or take it out

**Live tuning patch...** opens the same window for a ROM that has a patch:

- **Change the patch** makes it again for the tables ticked now.
- **Take the patch out** puts back every byte the patch changed. Your changes to the tables' values stay.

![The Live tuning patch window, for a ROM that has a patch](images/patch-window.png)

Each is one step to undo. Stop sending first. The car changes only once you save the ROM and flash it, as in
[step 4](#step-4-flash-it).

## What the table's line means

| It says | It means |
|---|---|
| **In step** | The same in the car and in the ROM. |
| **Differs** | Not the same, with how many cells. |
| **Not in the car yet** | You changed it, and the car doesn't have all of it. The line says why. |
| **Not checked** | Not read yet, or the car gave no good answer. The line says which. |
| **Only in the ROM** | The patch doesn't cover this table. Changes need a flash. |

A table that differs, or has changes the car doesn't have yet, has a **≠ car** mark in the list and on its tab. A combined table shows how its base
table compares.

## When something goes wrong

| What you see | What it means, and what to do |
|---|---|
| The car has no RomTrace patch marker | The ROM in the car isn't patched. Flash the patched one. |
| The car has another patch of this ROM | The patch was made again after flashing. Open the file you flashed, or flash this one. |
| A change is put back in the table | The car refused it. Bring it back (with undo, say) and it's sent once more. Refused again, it stays in the table, which says **Differs**, until you change that cell. |
| Cells weren't sent, as they're past the table's limits | They stay in the ROM only, even with **Ignore the definition's min and max** on. |
| Nothing of a table is sent, because of its axes | The axes in the car aren't the ROM's. |
| A table stays **Not checked** while logging | While a log file is being written, only the table on screen and those you change are read. |
| **Make the patch** is refused | The line says which thing in the data file doesn't match the ROM, or that the ROM's checksums were wrong when it was opened. Saving doesn't change that. If you're sure it's a good read, open the saved file. |

Sending goes off by itself when the car is disconnected or restarted, another ROM is opened, or **any** RomTrace
page is closed or reloaded. The line at the top says why.

## Good to know

- **Axes can't be changed** on a patched table while sending is on: the car goes on using its own.
- **Disconnect and connect again** after switching the car off and on, and before moving the cable to another
  car. RomTrace can miss a very quick restart of the ECU. And with every table read, nothing ticked and sending
  off, it asks the ECU nothing, so it notices no restart, unplugged cable or other car.
- **Each table is read once.** It's read again after a lost connection, when you turn on sending, or when you
  click **Read again**.
- **There are small gaps in the log**, up to about 1.2 seconds each, while tables are read or changes sent.
- **While sending is on**, RomTrace checks that it's the same car before everything it sends, and about every
  10 seconds (every 30 while a log file is being written).
- **An AI agent** can't change a patched table while sending is on. A change it made before does go to the car
  if you undo or redo back to it.

## The risks

- None of this has been tried on a real car or ECU.
- No patch that RomTrace made has been run by a real ECU, only on RomTrace's pretend processor.
- The ECU writes a value of 2 or 4 bytes one byte at a time. The patch holds off interrupts meanwhile, so
  the engine can't use a half-written one. That it does hasn't been seen on a car.
- The ECU answers a write with the bytes it has written. Whether a real one truly reads them back from its
  memory, or just repeats what it was sent, isn't known.
- The free RAM in a patch data file is a guess until you've logged it on your own car.
- A wrong value in a table can damage an engine, live or flashed. Make small changes, and watch for knock.

## The patch data file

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
- `toCheck`: only in a draft you haven't checked yet. It's the list of what to check by hand, which RomTrace
  shows. It's taken out once you say you've done the checks. If you change the free RAM or free ROM by hand,
  change its address here too.

RomTrace checks all of it against the ROM first. If one thing is different, or the ROM's checksums were
wrong when you opened it, it says why and changes nothing.
