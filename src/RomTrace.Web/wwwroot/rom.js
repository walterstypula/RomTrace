// The ROM tab's side bar: the open ROM with Open, Save as and Save definition as JSON, the ROM's
// tables by category, and the ROM to compare with. Undo and Redo (above the table) are here too,
// as they undo changes anywhere in the ROM. The open tables' tabs are drawn by romTabs.js, and the
// table in front by romTable.js.
//
// From RomTrace: { type: "romState", canPickFiles, romNumber, rom, compare, tables, openTables,
// openTable, canUndo, canRedo, busy, status, otherRecipes, changesByOthers }. openTables are the names of the open
// tables, and openTable the one in front, or null. compare is the ROM being compared with, or
// null. Each table is { name, category, kind, modified, compare, combined, unavailable, recipe,
// recipeKind, compareProblem }, where compare is "same", "differs", "missing" or null, and
// compareProblem says why the other ROM can't work out a combined table ("missing"), or is
// null. combined is true for a table worked out from other tables; unavailable is why this ROM
// can't work one out, or null when it can (and for every other table). An unavailable one can
// have the same name as one of the ROM's own tables, so the list tells tables apart by whether
// they're combined as well as by name. otherRecipes are for the builder of combined tables.
// changesByOthers goes up by one each time something other than the user changes or saves the ROM.

import { $, makeButton, makeElement } from "./dom.js";
import { send } from "./connection.js";
import { clearRomTable, setRomTableBusy } from "./romTable.js";
import { renderTabs } from "./romTabs.js";
import { setCompareRom } from "./romCompare.js";
import { showSideTab } from "./sideTabs.js";
import { makeCarMark } from "./romCarMark.js";
import { openNewCombined, openCombinedToChange, builderSeesRomState } from "./romCombinedBuilder.js";

let romState = null;             // the last romState message
let tablesSignature = null;      // which tables are in the list, so it's only rebuilt when they change (null: nothing drawn yet)
let tableItems = [];             // one per table in the list: { key, name, unavailable, recipe, recipeKind, modified, differs, button, carMark, group }
let categoryGroups = [];         // one per category: { category, details, summary, carMark, items, alwaysShown, newButton }
let combinedListedFor = null;    // the romNumber the Combined category was last made for, or null
let warningBeforeSaving = () => ""; // gives what to ask before the ROM is saved, or "" for nothing

// The category combined tables are listed in, at the top of the list.
const combinedCategory = "Combined";

// What the mark on a table in the list means, when comparing.
const compareNotes = {
  differs: "differs from the ROM being compared with",
  missing: "isn't in the ROM being compared with",
};

export function renderRomState(state) {
  // With no ROM open, the ROM tab has the button that opens one. Once one is, the tables are next.
  if (romState === null && state.rom === null) showSideTab("rom");
  if (romState !== null && romState.rom === null && state.rom !== null) showSideTab("tables");
  romState = state;
  const rom = state.rom;
  const idle = !state.busy;

  $("romBadge").textContent = rom ? `${rom.xmlId} · ${carAndKind(rom)}` : "No ROM open";
  $("romBadge").classList.toggle("ok", rom !== null);
  $("romInfo").textContent = rom ? describeRom(rom) : "";

  $("romOpen").disabled = !idle;
  $("romUndo").disabled = !idle || !state.canUndo;
  $("romRedo").disabled = !idle || !state.canRedo;
  $("romSaveAs").disabled = !idle || !rom;
  $("romDefinitionTools").hidden = !canSaveDefinitionAsJson(rom);
  $("romSaveDefinitionAsJson").disabled = !idle;
  setRomTableBusy(state.busy);

  const compare = state.compare;
  setCompareRom(compare, rom);
  $("compareOpen").disabled = !idle;
  $("compareClose").hidden = compare === null;
  $("compareTab").classList.toggle("running", compare !== null);
  $("compareTab").title = compare === null ? "" : "Comparing with another ROM";
  $("compareRomInfo").textContent = compare ? `Comparing with ${compare.path}: ${compare.xmlId} · ${carAndKind(compare)}. ${rom ? describeDifferences(state.tables) : ""}` : "";
  // Only while comparing. Unticked when comparing stops, or it would hide every table with no
  // way to untick it.
  $("differentOnlySwitch").hidden = compare === null;
  if (compare === null) $("differentOnly").checked = false;

  renderTableList(state.tables, state.openTable, rom !== null);
  renderTabs(state);
  if (state.openTable === null) clearRomTable();
  builderSeesRomState(state);

  $("romStatus").textContent = state.status;
}

// The ROM's file, its definition and checksums. While the setting to ignore a definition's limits
// is on, it says so on every ROM, so a tuner moving on to the next car's ROM sees it's still on.
function describeRom(rom) {
  let text = `${rom.path}${rom.unsaved ? " (unsaved changes)" : ""}. Definition: ${describeDefinition(rom)}. ${rom.checksums}`;
  if (rom.limitsIgnored) {
    text += " The definition's min and max are being ignored (Settings).";
  }
  return text;
}

// The car, then whether its ECU is 16-bit or 32-bit, as the definition says. Some definitions
// don't say, and then only the car is shown.
function carAndKind(rom) {
  if (rom.ecuKind === null || rom.ecuKind === undefined) return rom.car;
  return `${rom.car} · ${rom.ecuKind}`;
}

// The definition's file name with its format after it, e.g. "32BITBASE.xml (EcuFlash)", as the
// same ROM's definition can be in more than one format.
function describeDefinition(rom) {
  if (!rom.definitionFormat) return rom.definitionFile;
  return `${rom.definitionFile} (${rom.definitionFormat})`;
}

// A definition that's RomTrace JSON already is a file in the folder, so saving it again would
// only make a second copy. Without a format given, nothing is offered, rather than guessing.
function canSaveDefinitionAsJson(rom) {
  if (!rom || !rom.definitionFormat) return false;
  return rom.definitionFormat !== "RomTrace JSON";
}

// True if the open ROM has changes that would be lost by opening another one, or quitting.
export function romHasUnsavedChanges() {
  return romState?.rom?.unsaved === true;
}

// Where RomTrace can show the computer's own Open window, it does. Elsewhere, the user types
// the ROM's full path.
function openRom() {
  const rom = romState?.rom;
  if (rom?.unsaved && !confirm(`Open another ROM? The changes to ${rom.file} that aren't saved will be lost.`)) return;
  sendOpen("rom.open", "The full path of the ROM file (.bin or .hex) to open:");
}

// The ROM to compare with is only read, so nothing can be lost by opening it.
function openCompare() {
  sendOpen("rom.openCompare", "The full path of the ROM file (.bin or .hex) to compare with:");
}

// Sends a command that opens a ROM file: in RomTrace's Open window, or by the path typed here.
function sendOpen(type, question) {
  if (romState?.canPickFiles) {
    send(type);
    return;
  }
  const typed = prompt(question, folderOf(romState?.rom?.path));
  if (typed === null || typed.trim() === "") return; // cancelled
  send(type, { file: typed.trim() });
}

// The folder part of a path, with its last / or \ (or "" with no path), to start a typed path from.
function folderOf(path) {
  if (!path) return "";
  const lastSeparator = Math.max(path.lastIndexOf("/"), path.lastIndexOf("\\"));
  return path.slice(0, lastSeparator + 1);
}

// The tables in groups by category, each group folding open and shut. A new ROM rebuilds the
// list; otherwise only the marks change (which are modified, and which is open). romOpen says
// whether a ROM is open, as then the Combined category is there even with nothing in it.
function renderTableList(tables, openTable, romOpen) {
  // A combined table that becomes one this ROM can work out (or stops being one) is made again,
  // as it's clicked and drawn differently.
  const lines = tables.map(t => `${tableKey(t)}${isUnavailable(t) ? " (unavailable)" : ""}`);
  const signature = `${romOpen ? "open" : "none"}\n${lines.join("\n")}`;
  if (signature !== tablesSignature) {
    tablesSignature = signature;
    buildTableList(tables, romOpen);
  }

  const byKey = new Map(tables.map(t => [tableKey(t), t]));
  for (const item of tableItems) {
    const table = byKey.get(item.key);
    item.unavailable = table.unavailable ?? null;
    item.recipe = table.recipe ?? null;
    item.recipeKind = table.recipeKind ?? null;
    item.modified = table.modified;
    item.differs = table.compare === "differs";
    item.button.classList.toggle("modified", item.modified);
    item.button.classList.toggle("differs", item.differs);
    item.button.classList.toggle("missing", table.compare === "missing");
    // One that can't be worked out is never open, though one of the ROM's own tables of the
    // same name can be.
    item.button.classList.toggle("open", item.name === openTable && item.unavailable === null);
    item.button.title = describeItem(item, table);
  }
  for (const group of categoryGroups) {
    group.details.classList.toggle("modified", group.items.some(item => item.modified));
    group.details.classList.toggle("differs", group.items.some(item => item.differs));
    // Said in words too, for a folded category whose tables can't be seen.
    const notes = [];
    if (group.details.classList.contains("modified")) notes.push("has tables with unsaved changes");
    if (group.details.classList.contains("differs")) notes.push("has tables that differ");
    group.summary.title = notes.length > 0 ? `${group.category} (${notes.join(", ")})` : group.category;
  }
  applyTableFilter(); // "Modified only" and "Different only" depend on the marks, which may have changed
}

// Marks the tables that differ from the car's copies, given their names, and the categories with one.
export function markListDiffersFromCar(names) {
  for (const item of tableItems) {
    // One that can't be worked out can have the same name as one of the ROM's own tables.
    item.carMark.hidden = item.unavailable !== null || !names.has(item.name);
  }
  for (const group of categoryGroups) {
    group.carMark.hidden = group.items.every(item => item.carMark.hidden);
  }
}

// Names a table in the list. A combined table that can't be worked out can have the same name
// as one of the ROM's own tables, so whether it's combined is part of it.
function tableKey(table) {
  return table.combined ? `combined:${table.name}` : `rom:${table.name}`;
}

function isUnavailable(table) {
  return table.combined && table.unavailable !== null && table.unavailable !== undefined;
}

// What the mouse over a table in the list shows: its name, and what its marks mean.
function describeItem(item, table) {
  if (item.unavailable !== null) return `${item.name}: can't be worked out. ${item.unavailable} Click it to change or remove it.`;
  const notes = [];
  if (item.modified) notes.push("has unsaved changes");
  // A combined table the other ROM can't work out has a sentence saying why, so it goes last.
  const problem = table.compareProblem ?? null;
  if (compareNotes[table.compare] && problem === null) notes.push(compareNotes[table.compare]);
  const text = notes.length > 0 ? `${item.name} (${notes.join(", ")})` : item.name;
  return problem === null ? text : `${text}. ${problem}`;
}

function buildTableList(tables, romOpen) {
  // Combined tables go in a group of their own, whatever category the definition has: one of
  // its own called "Combined" stays apart from them.
  const combined = [];
  const byCategory = new Map();
  for (const table of tables) {
    if (table.combined) {
      combined.push(table);
      continue;
    }
    if (!byCategory.has(table.category)) byCategory.set(table.category, []);
    byCategory.get(table.category).push(table);
  }

  const combinedOpen = combinedStartsOpen();
  tableItems = [];
  categoryGroups = [];
  // The combined tables first, as they're easy to miss in among the rest: the ones that can be
  // shown, then the ones that can't, each by name. With a ROM open the group is always there,
  // with the button for making one, even when it has none yet.
  if (romOpen) {
    const usable = combined.filter(table => !isUnavailable(table)).sort(byName);
    const unavailable = combined.filter(isUnavailable).sort(byName);
    categoryGroups.push(makeCombinedGroup([...usable, ...unavailable], combinedOpen));
  }
  const categories = [...byCategory.keys()].sort((a, b) => a.localeCompare(b));
  for (const category of categories) {
    categoryGroups.push(makeCategoryGroup(category, byCategory.get(category).sort(byName)));
  }

  if (!romOpen) {
    $("romTables").replaceChildren(makeElement("p", "empty", "Open a ROM to see its tables."));
  } else {
    $("romTables").replaceChildren(...listElements());
  }
}

function byName(a, b) {
  return a.name.localeCompare(b.name);
}

// One category that folds open and shut, with a button for each of its tables, in the order given.
function makeCategoryGroup(category, tables) {
  const details = document.createElement("details");
  const summary = document.createElement("summary");
  // After the name, the marks that show when a table in it has unsaved changes, or differs.
  const carMark = makeCarMark("Has tables that differ from the car");
  summary.append(category, makeMark("changed-mark"), makeMark("differs-mark"), carMark);
  details.append(summary);

  const group = { category, details, summary, carMark, items: [], alwaysShown: false, newButton: null };
  for (const table of tables) {
    const item = makeTableItem(table, group);
    details.append(item.button);
    group.items.push(item);
    tableItems.push(item);
  }
  return group;
}

// The Combined category, with the button for making a new one just above it. The button is
// outside the folding part, so folding the category can't hide it, and the filters never hide
// the category, so its heading is always there too. open says whether it starts open.
function makeCombinedGroup(tables, open) {
  const group = makeCategoryGroup(combinedCategory, tables);
  group.alwaysShown = true;
  group.details.open = open;

  const button = makeButton("New combined table...");
  button.className = "new-combined";
  button.title = "Make a table worked out from several of this ROM's tables, like base timing with the knock advance × IAM";
  button.onclick = openNewCombined;
  group.newButton = button;
  return group;
}

// The Combined category opens by itself the first time it's shown for a ROM. After that, made
// again (a combined table saved or removed, say), it stays open or folded as the user left it.
function combinedStartsOpen() {
  const romNumber = romState?.romNumber ?? null;
  let open = true;
  for (const group of categoryGroups) {
    if (group.alwaysShown && combinedListedFor === romNumber) open = group.details.open;
  }
  combinedListedFor = romNumber;
  return open;
}

// What goes in the list for each category: its New button first, if it has one, then the
// category itself.
function listElements() {
  const elements = [];
  for (const group of categoryGroups) {
    if (group.newButton) elements.push(group.newButton);
    elements.push(group.details);
  }
  return elements;
}

function makeTableItem(table, group) {
  const button = makeButton("");
  button.className = "table-item";
  // Before the name, as the end of a long name is cut off.
  const carMark = makeCarMark("Differs from the car");
  button.append(carMark, table.name);
  const item = { key: tableKey(table), name: table.name, unavailable: null, recipe: null, recipeKind: null, modified: false, differs: false, button, carMark, group };

  if (isUnavailable(table)) {
    // Faded, with a small mark, so it isn't taken for a table the other ROM hasn't got.
    button.classList.add("unavailable");
    const mark = makeElement("span", "unavailable-mark", "can't be worked out");
    button.append(" ", mark);
    // There's nothing to show, so it opens the builder, to put it right or remove it. The
    // recipe and reason are read when clicked, as they can change while the list stays as it is.
    button.onclick = () => {
      if (item.recipe === null) {
        $("romStatus").textContent = `${item.name} can't be worked out on this ROM. ${item.unavailable}`;
        return;
      }
      openCombinedToChange(item.recipe, item.recipeKind, item.unavailable);
    };
  } else {
    // With the ROM's number, so it's refused if another ROM was opened meanwhile (on another page).
    button.onclick = () => send("rom.openTable", { table: table.name, romNumber: romState.romNumber });
  }
  return item;
}

// A mark after a category's name, shown by the stylesheet when the category has the matching
// class (modified or differs).
function makeMark(className) {
  const mark = makeElement("span", className, "●");
  mark.setAttribute("aria-hidden", "true"); // the category's title says what's marked
  return mark;
}

// How many tables differ from the ROM being compared with, e.g. "12 tables differ."
function describeDifferences(tables) {
  let count = 0;
  for (const table of tables) {
    if (table.compare === "differs") count++;
  }
  if (count === 0) return "No tables differ.";
  if (count === 1) return "1 table differs.";
  return `${count} tables differ.`;
}

// Shows only the tables whose name has the search text in it and, if ticked, only the modified
// ones and only the ones that differ. While searching, the categories with a match fold open.
// The Combined category stays, even with none of its tables shown, for its New button.
function applyTableFilter() {
  const text = $("tableFilter").value.trim().toLowerCase();
  const modifiedOnly = $("modifiedOnly").checked;
  const differentOnly = $("differentOnly").checked;
  const searching = text !== "" || modifiedOnly || differentOnly;

  for (const item of tableItems) {
    const matches = item.name.toLowerCase().includes(text)
      && (!modifiedOnly || item.modified)
      && (!differentOnly || item.differs);
    item.button.hidden = !matches;
  }
  for (const group of categoryGroups) {
    const anyShown = group.items.some(item => !item.button.hidden);
    group.details.hidden = !anyShown && !group.alwaysShown;
    if (searching && anyShown) group.details.open = true;
  }
}

export function setUpRomButtons() {
  $("romOpen").onclick = openRom;
  // With the ROM's number, so it's refused if another ROM was opened meanwhile (in another tab).
  $("romUndo").onclick = () => send("rom.undo", { romNumber: romState.romNumber });
  $("romRedo").onclick = () => send("rom.redo", { romNumber: romState.romNumber });
  $("romSaveAs").onclick = saveAs;
  // Always saved in the ECU definitions folder, under the ROM's ID, so there's nothing to ask.
  // With the ROM's number, so it's refused if another ROM was opened meanwhile (in another tab).
  $("romSaveDefinitionAsJson").onclick = () => send("rom.saveDefinitionAsJson", { romNumber: romState.romNumber });
  $("compareOpen").onclick = openCompare;
  $("compareClose").onclick = () => send("rom.closeCompare");
  $("tableFilter").oninput = applyTableFilter;
  $("modifiedOnly").onchange = applyTableFilter;
  $("differentOnly").onchange = applyTableFilter;
  $("sidebarToggle").onclick = toggleSidebar;
}

// Folds the side bar away to give the table more room, or brings it back.
function toggleSidebar() {
  const folded = $("romSidebar").classList.toggle("folded");
  const label = folded ? "Show the side bar" : "Hide the side bar";
  $("sidebarToggle").title = label;
  $("sidebarToggle").setAttribute("aria-label", label);
  $("sidebarToggle").setAttribute("aria-expanded", String(!folded));
}

// Saving always makes a new file, so the one that was opened is never changed. As with opening,
// RomTrace shows the computer's own Save As window where it can, and otherwise the user types a path.
export function saveAs() {
  const rom = romState?.rom;
  if (!rom) return;
  // Taken now, before the questions below wait for the user: another tab could open another ROM
  // meanwhile, and RomTrace then refuses, rather than saving that one by mistake.
  const romNumber = romState.romNumber;
  const warning = warningBeforeSaving();
  if (warning !== "" && !confirm(warning)) return;
  if (romState.canPickFiles) {
    send("rom.saveAs", { romNumber });
    return;
  }
  const typed = prompt("Save as a new file, with its checksums fixed. Its full path:", rom.suggestedSavePath);
  if (typed === null || typed.trim() === "") return; // cancelled
  send("rom.saveAs", { file: typed.trim(), romNumber });
}

export function setWarningBeforeSaving(giveWarning) {
  warningBeforeSaving = giveWarning;
}
