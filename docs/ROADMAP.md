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

### Combine tables to see them work together

Started 2026-11-24. Under way: step 1 of the Design's *Order*: first the IAM fix with the
ECU's kind, then the recipe parts, listing only recipes whose axes all match the
base's and whose only typed value is the IAM.

**The problem.** The user wants to see what the ECU really uses, not just one stored table:
base timing with the knock advance scaled by IAM, but also fuel, MAF and many other tables with
the compensations the ECU applies on top. Today they can't find or make combined tables:
- There's no way to make one on the page. The only way is writing `table-stacks.json` by hand,
  and that file only allows two tables, put together as base + advance × IAM.
- The **Combined** category only appears when a recipe's table names match the ROM's
  definition exactly. Only the two Subaru timing tables are built in, so on a ROM whose
  definition names them differently there's no Combined category at all, and nothing on the
  page says why: the reason goes only to the application log. When it does appear, it's folded
  shut and sorted in with the definition's own categories, so it's easy to miss.
- Many compensations follow something that isn't one of the base table's axes, such as coolant
  temperature, intake temperature, gear or atmospheric pressure. Those can't be lined up with
  the base table's cells, so the user needs to pick a value for each, the way IAM is typed
  in today.

**Done means.**
- Whenever a ROM is open, the table list shows a **Combined** category at the top, with a
  **New combined table...** button, even when the ROM has no combined tables yet.
- **Modified only**, **Different only** and **Search tables** hide combined tables like any
  others, but the Combined heading and the **New combined table...** button stay at the top
  of the list whenever a ROM is open, even when every combined table is hidden.
- **New combined table...** opens a builder on the page, with no file to edit:
  - Give it a name.
  - Pick the first table from the ROM's tables (search works as in the table list). Its axes
    are the combined table's axes.
  - Add as many more tables as needed. For each, choose how it's used:
    - **Add** (like a timing compensation in degrees),
    - **Add × a value** (like the knock advance × IAM),
    - **Add as a percentage** (multiply by 1 + value/100, like most fuel compensations),
    - **Multiply by** (a table that is already a factor, like 1.05).
  - While building, it shows what the result will look like, says in plain words what each
    part follows, and says that typing into the combined table changes the first table.
- A combined table made this way is kept, and listed in the Combined category whenever a ROM
  with those tables is opened. Click it to open it, like any table.
- The Combined category also lists, faded and after the usable ones, combined tables whose
  first (base) table this ROM has but which it can't work out, with the reason on hover (for
  example "Fuel Temp Comp's Coolant axis is in F, but Fuel Base's is in C."). Clicking one opens
  the builder for it, with **Change...** and **Remove...**, so it can be fixed or removed
  without editing a file. Combined tables whose base this ROM hasn't got are listed only in the
  builder, with their reason.
- A combined table this ROM can't work out looks different from a table that's faded because
  the ROM being compared with hasn't got it (italics and a small "can't be worked out" mark),
  and both say why on hover.
- An open combined table can be changed in the builder (**Change...**) or removed
  (**Remove...**, which asks first). Removing a combined table never changes the ROM.
- Built-in combined tables:
  - **Remove...** isn't offered on a built-in one that hasn't been changed.
  - Changing one under its own name saves the user's own copy, used instead of it. Removing
    that copy is allowed, and the built-in one comes back; the question before removing says so.
  - Changing one under a new name makes a new combined table of the user's own and keeps the
    built-in one as it is, so both are listed; the builder says so before saving.
- If RomTrace has no folder to keep combined tables in, saving is refused with "RomTrace has
  no folder to keep combined tables in, so it couldn't be saved.", and what was typed in the
  builder isn't lost. A `table-stacks.json` that can't be read is never saved over: the builder
  says why.
- Each part's axes are matched with the first table's axes by what they follow (the same
  logged value, or the same name), as today. An axis that matches none of them, like coolant
  temperature or gear, gets a box above the grid with its name and units, where the user types
  the value it's worked out at, the way the IAM box works today. A table with two such axes
  gets two boxes; two parts following the same thing share one box.
- Each box starts at a value where the compensation does little: the IAM at all of the
  advance (16 on a 16-bit ECU, 1 on a 32-bit one), a warm engine, and so on. The values are
  typed only; they don't follow the log.
- The IAM box takes 0 to 16 on a 16-bit ECU and 0 to 1 on a 32-bit one; a number outside that
  is refused, with the range in the message. When RomTrace can't tell from the definition
  which kind of ECU it is, the box goes 0 to 1 and says it's a share of the advance (1 is all
  of it). An IAM typed on one ROM means the same share on the next, whichever kind it is.
- A combined table with no part that uses the IAM shows no IAM box.
- Above the grid it says which typed values the table is shown at (for example "Coolant
  90 °C"), so nobody takes it for the whole picture.
- A combined table works like the built-in ones: values, colours, graphs, where the car is,
  heat map, knock marks and Replay. It's marked changed when any of its tables is.
- The **i** button says in plain words how it's worked out: which tables, how each is used,
  and the value each box is at.
- Hovering a cell shows each part's share, for example "base 12.1 × coolant +4% × intake temp
  −1% = 12.5".
- Typing into a combined table changes its first table (the base) so the result is what was
  typed, as one step for Undo; the other parts stay as they are. A value the base can't store
  becomes the nearest it can. The status names the base table that changed. A cell where the
  parts multiply by less than 0.1 is left as it is (working back through so small a factor
  would write a huge base value the combined grid hides), and the status says so: "<n> values
  couldn't be changed: the parts multiply them by less than 0.1 there." (with "1 value" and
  "it" when there's one).
- Combined tables are kept for all ROMs on this computer, as today, and hold only table names,
  never a customer's details.
- Things that go wrong get a plain message in the builder, not a silent leave-out: a part
  whose axes can't be matched and have no value to type, a switch picked as a part, the same
  table picked twice, a name already used by a table in the ROM, or two of its tables (the
  base and a part, or two parts) that share their place in the ROM under different names:
  "<part> and <base> share their place in the ROM, so they can't be combined."
- On a ROM whose definition has no tables that can be used (only switches, say), the builder
  says there's nothing to combine.
- Recipes already in `table-stacks.json` keep working, and show in the builder like any other.
- The README says how to find, make, change and remove combined tables, and its
  `table-stacks.json` example uses table names that are plainly made up.

**Left out.**
- Formulas typed in by the user: add, add × a value, add as a percentage and multiply cover
  the timing, fuel and MAF cases the user named. Subtracting or dividing waits for a real case.
- Built-in recipes for fuel, MAF and so on: table names differ between definitions, so the
  user builds these; built-in ones can come later for the most common definitions.
- Taking the box values (coolant, gear, IAM and so on) from the log while logging or
  replaying, so the grid shows what the ECU uses right then. A possible later step.
- Choosing which table changes when typing into a combined table: it's always the first.
- Switching the grid to show one part on its own: the hover shows each part's share.
- Keeping combined tables with each ROM: they're kept for all ROMs on this computer.
- Saving combined tables into the ROM or the definition: they're only a view.
- Sharing combined tables with another computer, other than copying the file.
- Comparing and copying combined tables: see "Compare and copy combined tables".
- A built-in timing recipe for 16-bit ECUs: the user builds one in the builder for now.
- Joining a part's axis that follows the IAM with the IAM box: such an axis gets a box of its
  own. Waits for a real case.

**Questions.** The user's overall answer: "Yes, keep it simple".
1. *Where should the values for coolant temperature, gear, IAM and the like come from?* For
   example, a fuel table with a coolant compensation is shown at one coolant temperature.
   (a) Typed in only, as IAM is today: simple, and the grid stays still while you edit it.
   (b) Taken from the car while logging or replaying, so the grid shows what the ECU uses
   right then, with the typed value used when that value isn't being logged; the grid then
   changes as the engine warms up or you change gear.
   Recommendation: (b), with a small switch beside each box to hold it at a typed value.
   **Answer:** (a), typed in only for now, as IAM is today. Each box starts at a sensible value
   (the IAM at all of the advance: 16 on a 16-bit ECU, 1 on a 32-bit one; a warm engine).
   Following the log is left out, as a possible later step.
2. *When you type into a combined table, which table should change?* (a) Always the first
   table (the base), as today: the compensations stay as they are. (b) A table you pick in the
   builder. (c) None: combined tables are only for looking.
   Recommendation: (a), the first table; the builder says which table changes.
   **Answer:** (a). Always the first table; the other parts stay as they are, and the builder
   says which table changes.
3. *Do you want to see each part's share of a cell?* For example, hovering a cell of a fuel
   table shows "base 12.1 × coolant +4% × intake temp −1% = 12.5", or a way to switch the grid
   between the result and each part. Recommendation: the hover first.
   **Answer:** Yes, on hover.
4. *For a professional shop: should combined tables be kept for all ROMs on this computer
   (as today), or with each ROM?* Recommendation: for all ROMs, as today. A combined table
   only shows on a ROM that has its tables, and holds only table names.
   **Answer:** For all ROMs on this computer, as today.
5. *Which combined tables this ROM can't work out should the table list show, faded?*
   **Answer:** Only those whose base (first) table this ROM has. The others are listed only in
   the builder.
6. *Is a built-in timing recipe needed for 16-bit ECUs, and what IAM does a 16-bit ECU take?*
   **Answer:** No built-in 16-bit recipe for now; the user builds one in the builder. A 16-bit
   IAM takes any number from 0 to 16. Processor family names (like 68HC16 and SH) in the code
   and the made-up test data are fine.

**Design.**

*What changes.*
- RomTrace.RomEditor: `TableStacks.cs` (the recipes: reading both file shapes, saving),
  `CombinedTable.cs` (parts, lining up, typed values, totals, hover text, reasons; it takes the
  base's axis labels as a parameter, so totals can be worked out for axes not yet written),
  `ValueEditor.cs` (editing through the parts), `RomImage.cs` (a new `ReadAllOriginalValues`,
  the file's values as `ReadAllValues` gives the current ones, for the changed marks),
  `RomDefinitionFile.cs` (`MemModel`), `RomSession.cs`, `RomMessages.cs`, `TableMessages.cs`.
- The page: `rom.js` (Combined at the top, faded entries, **New combined table...**),
  `romTable.js` (typed-value boxes instead of the IAM box, the "Shown at" line, **Change...**
  and **Remove...**), `romGridDrawing.js` (`makeCell`: the hover), `romTrace.js` (knocks after
  the rest of the hover), a new `romCombinedBuilder.js` with a `<dialog>` in `index.html`,
  `app.js` (a `romCombinedCheck` case), `app.css` (faded entries, the "Shown at" line).
- Tests: `tests/RomTrace.RomEditor.Tests/CombinedTableSessionTests.cs` (it tests `rom.setIam`,
  which goes in step 2) and `CombinedTableTests.cs`.
- README: the ROM editor section (its `table-stacks.json` example, and the line "One whose axes
  can't be matched up isn't shown", which stops being true), the rows for `TableStacks.cs` and
  `CombinedTable.cs`, the ROM tab's list of page files (`romCombinedBuilder.js`), and the
  project table (RomEditor uses Profiles).
- No change to Web's C#: `rom.*` commands already go to RomSession, and the file's path is
  already handed in from `Program.cs`. Saving uses `SafeFile` from RomTrace.Profiles, so
  RomTrace.RomEditor gets a reference to Profiles.

*The recipe file* (`table-stacks.json`, in the config folder, as today). The names here are
made up:

```json
{
  "formatVersion": 2,
  "stacks": [
    {
      "name": "My Total Timing",
      "base": ["My Base Timing"],
      "parts": [
        { "tables": ["My Advance A", "My Advance B"], "way": "addTimes", "times": "IAM" },
        { "tables": ["My Timing Comp"], "way": "add" }
      ]
    },
    { "name": "My Fuel Total", "base": ["My Fuel Base"],
      "parts": [ { "tables": ["My Fuel Temp Comp"], "way": "percent" }, { "tables": ["My Fuel Mult"], "way": "multiply" } ] }
  ]
}
```

- `way` is `add`, `addTimes` (needs `times`: the typed value's name, like `IAM`), `percent`
  (× (1 + value/100)) or `multiply`. Each `tables` list is names to try in order, as today.
- Parts are applied **in the order listed**, left to right. For example, a base of 12, then
  an advance of 4 at all of the IAM (`addTimes`), then +4% (`percent`), then −1% (`percent`):
  ((12 + 4) × 1.04) × 0.99 = 16.47. So each cell's total is always `base × Factor + Added`
  (here Factor = 1.04 × 0.99 = 1.0296 and Added = 4 × 1.0296 = 4.12), which is what editing and
  copying undo (see below). The builder lists the parts in that order, with up and down
  buttons to change it.
- No `formatVersion` (today's files) is version 1: a stack with `advance` and no `parts` is
  read as one part `{ tables: advance, way: addTimes, times: "IAM" }`. Version 2 also reads
  `advance` (so a hand-edited file can mix them); a stack with both is an error. A version
  higher than 2 isn't read: only the built-ins are shown, and the status says so.
- Saving always writes version 2, every stack in the `parts` shape. Built-ins stay in code; a
  stack of the same name in the file replaces one, as today, but now ignoring capitals.
- **Names.** Recipe names are compared ignoring capitals everywhere (spaces count, as for
  tables): replacing a built-in in `TableStacks.Load` (today `s.Name == stack.Name`), finding an
  open combined table in `RomSession.FindCombined` (today exact), and checking a recipe against
  the ROM's own table names (`RomImage.FindTable` is exact, so that check needs its own
  comparison).
- Typed-value start values aren't in the file (see below). Saving keeps only the fields
  above and drops anything else, so adding a field later (like start values) needs a new
  `formatVersion`: an older RomTrace then refuses to read the file, and so never saves over it
  and loses the field.

*Saving the file.* `rom.saveCombined` and `rom.removeCombined` read the file again, change the
one stack, and write it with `SafeFile.WriteAllText` (temporary file, flushed to disk, then
replaces the real one). Read fresh each time, so a hand edit since the ROM was opened isn't
lost.
- **Never save over a file that couldn't be read** (bad JSON, a newer version, a stack
  missing its name): refuse, say why, and leave it as it is.
- **No file to save to.** When RomSession was given no recipe file path (`_tableStacksFile` is
  null), both commands are refused: "RomTrace has no folder to keep combined tables in, so it
  couldn't be saved." The builder shows that, and doesn't lose what was typed.
- **The `.bak`.** Before each save over a version 1 file, copy it to `table-stacks.json.bak`,
  or if that's there, to the first free one of `table-stacks.json.2.bak`, `.3.bak` and so on,
  never over a copy that's there. The copy is written as a new file and flushed to the disk
  before `SafeFile` writes anything. If the copy fails, the save stops and says so: the user
  wrote that file by hand.
- **Only the file's name** goes in messages and the log, never its folder (which holds the
  user's name). The file is read straight away, not asked about first: only "not there" counts
  as no recipes, and any other failure refuses the save.
- **Written as typed.** Names are written unescaped, so `°C` stays `°C` rather than becoming
  `\u00B0C`. Escaping is only needed for JSON put into a page as HTML, and the file stays on
  this computer and is only read as JSON.
- **One writer.** Every save runs on RomSession's command thread under `_gate`, so two tabs
  can't write at once, and a second RomTrace started on the same computer finds the port taken
  and only opens the first one's page. So `SafeFile`'s fixed `table-stacks.json.tmp` name has
  one writer. (If RomTrace ever allows two copies running, `SafeFile` needs a temporary name of
  its own each time; that also covers the settings file.)
- Names are only data, never part of a path. After saving, the recipes are loaded again and
  the open ROM's combined tables worked out again.

*Lining up a part.* Each part axis more than one cell long is, in turn:
1. **Matched** with a base axis that follows the same thing: the same logged value, or, when
   either axis names none, the same name (as today). Both need numbers along them.
   - If they follow the same thing but their **units differ**, the recipe can't be worked
     out on this ROM (the units reason below). It's never made a typed box instead: a box
     would hide that the two axes are the same thing.
   - **Units are compared both ways**, as `UnitsMatch.Matches(a, b) || UnitsMatch.Matches(b, a)`.
     `UnitsMatch` is one-way and takes anything when its first units are empty, which is
     right for the trace but not here, so the check is a small method in `CombinedTable`, not a
     change to `UnitsMatch`.
   - **When an axis has no units:** both without units match. One without and one with
     match only if both follow the same logged value; matched only by name, it can't be worked
     out ("<part>'s <axis> axis gives no units, so it can't be checked against <base>'s.").
   - Then the part is looked up at each base cell's axis values.
2. Otherwise **typed**: a box for it, labelled with the axis's name and units. It needs
   numbers along it: stored values, or fixed labels that are all numbers.
3. Otherwise the recipe can't be worked out on this ROM.

Two typed axes (of any parts) share a box when they have the same key (below). An `addTimes`
value is a box of its own, by its `times` name; parts with the same name share it. Past
either end of an axis, the end's value is used.

*Reasons* (one sentence each, shown in the builder and on hover over a faded entry; the
first one found is the one given):
- "This ROM hasn't got <name>." (with several names: "...any of <a>, <b>.")
- "The ROM has a table of its own called <name>."
- "Another combined table is called <name>." (builder only)
- "<table> is a switch, so it has no values to work with."
- "<table> is picked twice."
- "<part> and <base> share their place in the ROM, so they can't be combined." (also for two
  parts)
- "<part>'s <axis> and <axis> axes both go by <base>'s <axis> axis."
- "<part>'s <axis> axis is in <units>, but <base>'s is in <units>."
- "<part>'s <axis> axis gives no units, so it can't be checked against <base>'s."
- "<table>'s <axis> axis has labels that aren't numbers, so it can't be lined up or typed in."
- "<part>'s <axis> axis doesn't say what it follows, so it can't be lined up or typed in."
- Builder only: "Give it a name.", "Pick the first table.", "Add a table to combine with
  it.", "Add × a value needs the value's name.", "Pick a table for each part.", "Pick how each
  table is used: add, add × a value, add as a percentage or multiply by.", "There's nothing to
  combine: none of this ROM's tables has values to work with."
- Builder only, for names and limits: "The name has characters in it that can't be seen, like
  a tab or a line break. Take them out." (control and format characters; a name of nothing
  else gets "Give it a name."), "The value's name has characters in it that can't be seen, like
  a tab or a line break. Take them out.", "The name can be up to 100 characters long.", "Up to
  20 tables can be combined with the first one.", "Each table can have up to 20 names to try."
  (for the base and each part, counting only the names given, not ones left empty), "A
  table's name can be up to 100 characters long." (each name to try, of the base and each
  part), "The value's name can be up to 100 characters long."

*Typed values.* RomSession keeps one list of typed values (key → number), under `_gate`,
replacing `_iam`. RomTrace makes the keys; the page only sends them back:
- `value:<times name>` for an `addTimes` value, like `value:IAM` (names ignoring capitals).
- `axis:log:<logged value ID>:<units>` for an axis that follows a logged value, like
  `axis:log:P99:C`.
- `axis:name:<axis name>:<units>` for one that follows no logged value, by its name (ignoring
  capitals).

Where a box starts:
- **The IAM:** all of the advance: 16 on a 16-bit ECU, 1 on a 32-bit one or one RomTrace can't
  tell (see *16-bit and 32-bit ECUs*). Any other `addTimes` value: 1.
- **A typed axis:** where its part does least. Each part's "doing nothing" is 0 for add,
  percent and `addTimes`, and 1 for multiply. For each label of the typed axis, take the part's
  cells along that label, across its other axis whether that's matched or typed too, and
  their biggest distance from doing nothing. The start is the label where that's smallest; on
  a tie, the highest label (so a warm engine for coolant). A part with two typed axes picks
  the across axis first, then the down axis with the across one at its start.
- **A box shared by several parts:** the first part listed that has it decides.

Once typed, a value stays for the rest of the run, for every ROM, as the IAM does today. Any
finite number is taken, except the IAM, which keeps its range (see *16-bit and 32-bit ECUs*);
past an axis's end, the status says the end's value is used.

*16-bit and 32-bit ECUs.* The IAM means the same thing on both, the share of the advance the
ECU uses, but the ECU counts it differently: 0 to 16 on a 16-bit ECU, 0 to 1 on a 32-bit one.
So total = base + advance × IAM ÷ 16 on a 16-bit ECU, and base + advance × IAM on a 32-bit one.
- **How RomTrace tells.** From the definition only, never from the ROM's size or bytes: the
  `memModel` of the ROM's definition, or failing that of the first base in its chain that has
  one. Trimmed, and ignoring capitals:
  - starts with `68HC16`: 16-bit;
  - starts with `SH`: 32-bit;
  - anything else, empty, or no `memModel` anywhere in the chain: RomTrace can't tell.

  Every `memModel` in the current Subaru definitions fits: one 16-bit name, and three
  SH names. None is left over. A new enum `EcuKind` (`Unknown`, `SixteenBit`, `ThirtyTwoBit`)
  in a small `EcuKind.cs` in RomTrace.RomEditor, with one method from the `memModel` text.
  `DefinitionRomId` gets `MemModel` (the converter already writes it, so no format change).
  The kind is worked out once, when a ROM is opened (and when one is opened to compare with),
  and kept with it under `_gate`. It's never saved anywhere: the definition is the only place
  it comes from.

  Tests, with made-up definitions: a 16-bit name, in other capitals too; an SH name; an
  unknown name; an empty one; none anywhere in the chain; one found only in a base; and a ROM
  whose own `memModel` differs from its base's (the ROM's wins).
- **One number, kept as the share.** RomSession keeps the IAM as the share, 0 to 1 (`value:IAM`
  holds the share). The box, the "Shown at" line, the hover and the **i** text show it on the
  open ROM's own scale: share × 16 on a 16-bit ECU, the share itself otherwise. What's typed
  is turned back into the share with the open ROM's kind. So an IAM typed on one ROM means the
  same on the next, whichever kind it is: 8 on a 16-bit ROM is 0.5 on a 32-bit one, never 8.
  Only a value whose name is `IAM` (ignoring capitals) is scaled and given a range; recipes hold
  no scale, so one recipe works on both kinds.
- **The box.** 16-bit: 0 to 16, starts at 16. 32-bit: 0 to 1, starts at 1. Can't tell: 0 to 1,
  starts at 1, labelled as a share ("IAM, as a share of the advance: 1 is all of it"), and the
  "Shown at" line says "RomTrace can't tell from the definition whether this is a 16-bit or
  32-bit ECU". A number outside the range, NaN or infinity is refused with the range in the
  message ("The IAM goes from 0 to 16 on this ECU."). Numbers between the ECU's own steps are
  taken: it's a what-if, not a value written to the ROM.
- **Messages.** `TypedValues` entries get `min` and `max` (null when there's no range), so the
  page can say the range; the page does no scaling. `OpenRomInfo` gets `EcuKind` (`"16-bit"`,
  `"32-bit"` or null), shown with the car in the ROM details. `rom.setTypedValue` sends
  `RomNumber`, like every change: refused if another ROM was opened since, so a value typed for
  one kind can't land on the other.
- **Built-in recipes.** If a 16-bit ROM has these tables, the recipe works there too, because
  the IAM is kept as a share. No rule by kind is needed.
- **An IAM axis.** A part with an axis that follows the IAM (in the ECU's own units) gets a box
  of its own, as any typed axis; it isn't joined with the `addTimes` IAM. Joining them waits
  for a real case.
- **Taking values from the log later** (left out now): a logged IAM comes on the ECU's raw scale
  (0 to 16) or as a multiplier (0 to 1), by its units, and on 32-bit ECUs only as a multiplier.
  That step must go by the logged value's units, not the ECU's kind.

*Commands* (new fields on `RomCommand`: `Recipe`, `OldName`, `Key`, `CheckId`,
`CombinedNumber`; `Recipe` is a stack in the file's shape):
- `rom.setTypedValue (Key, Amount, RomNumber)`, in place of `rom.setIam`, which goes in step 2.
  The amount is on the open ROM's scale (see *16-bit and 32-bit ECUs*).
- `rom.checkCombined (Recipe, OldName, CheckId)`: for the builder; changes nothing. Answered
  by `romCombinedCheck`.
- `rom.saveCombined (Recipe, OldName)`: makes a new one (no OldName) or changes one. Checks
  again; refuses with the first problem; saves; opens it.
  - Changing one of the user's own under a new name renames it.
  - Changing a built-in under its own name saves the user's copy (`changedBuiltIn`), which
    replaces it.
  - Changing a built-in under a new name saves a new recipe of the user's own and leaves the
    built-in as it is, so both are listed; the builder says so before saving.
- `rom.removeCombined (Table)`: removes the user's recipe. A built-in that hasn't been changed
  can't be removed: the page doesn't show **Remove...** for it, and RomTrace refuses the
  command too. The user's changed copy of one can be removed, and then the built-in comes back;
  the page's confirmation says so.
- Every change to a combined table's cells sends `CombinedNumber` (below): refused if it's
  not the current one.

*Messages.* The page and RomTrace ship together, so these can change freely.
- `RomTableInfo` gets `Combined` (true for combined tables: the page groups by this, not by the
  category's text, so a definition's own "Combined" category can't mix in) and `Unavailable`
  (the reason, or null).
- **Which recipes are in the table list.** The usable ones, and, faded after them, those this
  ROM has the base (first) table of but can't work out, with the reason on hover. A recipe
  whose base this ROM hasn't got isn't in the table list; it's in the builder's list of
  recipes only, from `RomStateMessage.OtherRecipes` (`[{ name, recipe, recipeKind, reason }]`).
  `RomTableInfo` also gets `Recipe` and `RecipeKind` for combined tables, so a faded entry can
  open the builder.
- **The page's list.** A faded entry can have the same name as a real table ("The ROM has a
  table of its own called..."), so `rom.js` keys its list items, `byName` map and
  `tablesSignature` by combined-or-not plus name, not name alone. The signature also holds
  whether each combined entry is faded, so an entry that goes from faded to usable under the
  same name (or back) is rebuilt, not just re-marked. Clicking a faded entry opens the builder
  with its recipe; it never sends `rom.openTable`. If the open combined table becomes faded
  after a recipe changes, it's closed, and the status says why.
- **Two kinds of faded.** "This ROM can't work it out" (`Unavailable`, combined entries only)
  and "the other ROM hasn't got it" (`Compare` is `missing`, in Compare) look different: the
  first is faded and in italics, with a small "can't be worked out" mark; the second keeps
  today's faded look. Both always say why on hover.
- `RomTableMessage` for a combined table: `Iam` goes in step 2; it gets `TypedValues`
  (`[{ key, name, units, value, min, max }]`, for the boxes and the "Shown at" line; `min` and
  `max` are null with no range), `Breakdown` (one string a cell, lines joined by `\n`, like
  "My Base Timing 12.1\n+ My Advance A 4.2 × IAM 16\n= 16.3" on a 16-bit ECU, made with each
  table's own scaling), `Recipe` (for **Change...**), `RecipeKind` (`builtIn`, `changedBuiltIn`
  or `own`) and `CombinedNumber`. `Description` (the **i**) is built from the recipe: each
  table, how it's used, each box's value, and which table typing changes. The hover text is
  made in C#, not on the page, so the page does no sums and shows values as the ROM editor does
  everywhere else.
- **The hover's order** (`romGridDrawing.js` `makeCell`, then `romTrace.js`): the breakdown
  first, then "Was ..." for a changed cell, then the other ROM's value when comparing, then the
  knocks.
- `romCombinedCheck { checkId, problems, parts: [{ table, units, follows }], typedValues,
  preview }`: `follows` is plain words ("Engine Speed and Engine Load, like the base", "Coolant
  Temp, typed in"); `preview` is a `RomTableMessage` (null if there are problems), drawn with
  `makeGrid` as the compare grid is. Every page gets it; `checkId` says whose it is.
- `CombinedNumber` goes up whenever a recipe or a typed value changes, so a change typed in
  one tab can't be made through parts or values changed in another meanwhile.

*Editing.* `ValueEditor`'s `added` becomes a per-cell `(Factor, Added)`: shown = stored value
× Factor + Added, and the stored value wanted is (wanted total − Added) ÷ Factor, then clamped
as today. A cell whose Factor is less than 0.1 can't be reached: dividing by so small a
factor would write a huge base value the combined grid hides. It's left as it is and counted
in a new `EditResult.Unreachable`; the status says "<n> values couldn't be changed: the parts
multiply them by less than 0.1 there." One `rom.Apply`, so one Undo step, as today. Only the
base's cells change; its axes are changed on the base table, as today.

*Changed marks.* A combined cell is marked changed when its total from the ROM now differs
(as shown) from its total from the file (as opened or last saved), with "Was" the file's total.
So a changed part or base axis marks it too. The totals are worked out twice for each table
message: once from the current bytes (`ReadAllValues`) and once from the file's
(`ReadAllOriginalValues`), axes included. A few small tables, so that's quick.

*Threads.* All of this runs on RomSession's command thread, under `_gate`, as today: recipes,
typed values, `_combined` and the file. Reading and writing the small file there can hold up
only other ROM commands, not live rows (the trace has its own lock). Reasons are worked out
when a ROM is opened and when recipes change, not in every state message.

*Order.* Each step is back end first, then page, and each can be committed on its own. Steps
1 and 2 stay apart, so each is small; step 1 keeps the page working by listing only what
today's page can show.
1. Back end only, with tests, in two commits:
   - **The IAM fix:** read `MemModel`, work out the ECU's kind, keep the IAM as the share, and
     let `rom.setIam` take 0 to 16 on a 16-bit ECU (0 to 1 otherwise). `Iam` in
     `RomTableMessage` is on the ECU's scale; `OpenRomInfo` gets `EcuKind`. Then the page's IAM
     box title and the README say the range for each kind (a small page change).
   - **Parts:** the version 2 recipe shape and reading old files; parts, lining up and
     reasons; `(Factor, Added)` editing; the names ignoring capitals. Old messages kept: the
     table list has only recipes whose part axes all match the base's, and whose only typed
     value is the IAM. `rom.setIam` sets `value:IAM`. A recipe without an IAM part sends no
     `Iam`, so the page hides the IAM box. Recipes that need a typed axis box, and
     faded entries, wait for step 2 (left out with the reason in the log, as today).
2. Shown on the page: typed-value boxes, "Shown at" line, the hover in its order, the **i**
   text, faded entries with reasons. The Combined category goes at the top of the list when
   it has entries left after the filters (**Search tables**, **Modified only**, **Different
   only**), and isn't shown when it has none. `rom.setTypedValue` replaces `rom.setIam`.
   Hand-written version 2 recipes work from here. It also builds the *Changed marks* from all
   parts (`ReadAllOriginalValues`).
3. The builder, in two commits:
   - Back end: `rom.checkCombined`, `rom.saveCombined`, `rom.removeCombined`,
     `OtherRecipes` and the safe save, with tests. No page change yet.
   - Page: the builder, **Change...** and **Remove...** (from an open combined table, or by
     clicking a faded one), and the **New combined table...** button. The button is always at
     the top of the list, even with no combined tables, and even when the filters hide every
     combined table, so the Combined heading is always there from this step.

*Risks.*
- **A wrong total can lead to a wrong base value.** Typing sets the base from the total, so a
  part used the wrong way (add where it's a percentage), or an axis that should have matched
  but became a typed box (the names or logged values differ), gives a base value that looks
  right on the combined grid. Against that: the builder's preview and its plain words for what
  each part follows and its units, the "Shown at" line, the hover, and the base table's own
  changed marks. Old recipes whose axes didn't line up were left out; now they show, with a
  box. The status after an edit names the base table and the typed values.
- **The file.** Never written when it couldn't be read; a `.bak` of the user's hand-written
  one; written whole through a temporary file. An older RomTrace can't read a version 2 file:
  it shows only the built-ins and says the file couldn't be read, and doesn't write it.
- **Other names lost.** The builder must keep each part's list of names to try, unless the
  user picks another table for that part. Otherwise changing a built-in on one ROM would save
  only that ROM's name, and the copy would fail on a ROM with the other name.
- **Hard to change later:** the `way` names, the left-to-right order, and `formatVersion`.
  The message shapes and typed-value keys aren't saved, so they can change.
- **Many cars.** Recipes hold only table names and the user's own names for them, for all ROMs.
  Each ROM works out its own, from its own definition; nothing from one ROM is kept with another.
- **The IAM on the wrong scale.** Letting the IAM go to 16 without knowing the ECU's kind would
  make a 32-bit ROM's advance 16 times too big, and typing a total would then set the base far
  too low. Against that: the share is what's kept, the range comes from the open ROM's kind,
  and the commands carry `RomNumber`. Tests must cover moving between a 16-bit and a 32-bit ROM.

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

**Design.** Built after "Combine tables to see them work together", on its `(Factor, Added)`
editing and typed values.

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
