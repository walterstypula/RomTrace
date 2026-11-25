// The ROM tab's side bar: the open ROM with Open and Save as, the ROM's tables by category, and
// the ROM to compare with. Undo and Redo (above the table) are here too, as they undo changes
// anywhere in the ROM. The table being shown is drawn by romTable.js.
//
// From RomTrace: { type: "romState", canPickFiles, romNumber, rom, compare, tables, openTable,
// canUndo, canRedo, busy, status }. compare is the ROM being compared with, or null. Each table
// is { name, category, kind, modified, compare }, where compare is "same", "differs", "missing"
// or null.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { clearRomTable, setRomTableBusy } from "./romTable.js";
import { setCompareRom } from "./romCompare.js";
import { showSideTab } from "./sideTabs.js";

let romState = null;             // the last romState message
let tablesSignature = null;      // which tables are in the list, so it's only rebuilt when they change (null: nothing drawn yet)
let tableItems = [];             // one per table in the list: { name, modified, differs, button, group }
let categoryGroups = [];         // one per category: { category, details, summary, items }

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
  $("romInfo").textContent = rom
    ? `${rom.path}${rom.unsaved ? " (unsaved changes)" : ""}. Definition: ${rom.definitionFile}. ${rom.checksums}`
    : "";

  $("romOpen").disabled = !idle;
  $("romUndo").disabled = !idle || !state.canUndo;
  $("romRedo").disabled = !idle || !state.canRedo;
  $("romSaveAs").disabled = !idle || !rom;
  setRomTableBusy(state.busy);

  const compare = state.compare;
  setCompareRom(compare);
  $("compareOpen").disabled = !idle;
  $("compareClose").hidden = compare === null;
  $("compareTab").classList.toggle("running", compare !== null);
  $("compareTab").title = compare === null ? "" : "Comparing with another ROM";
  $("compareRomInfo").textContent = compare ? `Comparing with ${compare.path}: ${compare.xmlId} · ${carAndKind(compare)}. ${rom ? describeDifferences(state.tables) : ""}` : "";
  // Only while comparing. Unticked when comparing stops, or it would hide every table with no
  // way to untick it.
  $("differentOnlySwitch").hidden = compare === null;
  if (compare === null) $("differentOnly").checked = false;

  renderTableList(state.tables, state.openTable);
  if (state.openTable === null) clearRomTable();

  $("romStatus").textContent = state.status;
}

// The car, then whether its ECU is 16-bit or 32-bit, as the definition says. Some definitions
// don't say, and then only the car is shown.
function carAndKind(rom) {
  if (rom.ecuKind === null || rom.ecuKind === undefined) return rom.car;
  return `${rom.car} · ${rom.ecuKind}`;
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
// list; otherwise only the marks change (which are modified, and which is open).
function renderTableList(tables, openTable) {
  const signature = tables.map(t => t.name).join("\n");
  if (signature !== tablesSignature) {
    tablesSignature = signature;
    buildTableList(tables);
  }

  const byName = new Map(tables.map(t => [t.name, t]));
  for (const item of tableItems) {
    const table = byName.get(item.name);
    item.modified = table.modified;
    item.differs = table.compare === "differs";
    item.button.classList.toggle("modified", item.modified);
    item.button.classList.toggle("differs", item.differs);
    item.button.classList.toggle("missing", table.compare === "missing");
    item.button.classList.toggle("open", item.name === openTable);

    const notes = [];
    if (item.modified) notes.push("has unsaved changes");
    if (compareNotes[table.compare]) notes.push(compareNotes[table.compare]);
    item.button.title = notes.length > 0 ? `${item.name} (${notes.join(", ")})` : item.name;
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

function buildTableList(tables) {
  const byCategory = new Map();
  for (const table of tables) {
    if (!byCategory.has(table.category)) byCategory.set(table.category, []);
    byCategory.get(table.category).push(table);
  }

  tableItems = [];
  categoryGroups = [];
  const categories = [...byCategory.keys()].sort((a, b) => a.localeCompare(b));
  for (const category of categories) {
    const details = document.createElement("details");
    const summary = document.createElement("summary");
    // After the name, the marks that show when a table in it has unsaved changes, or differs.
    summary.append(category, makeMark("changed-mark"), makeMark("differs-mark"));
    details.append(summary);

    const group = { category, details, summary, items: [] };
    const sorted = byCategory.get(category).sort((a, b) => a.name.localeCompare(b.name));
    for (const table of sorted) {
      const button = document.createElement("button");
      button.type = "button";
      button.className = "table-item";
      button.textContent = table.name;
      button.onclick = () => send("rom.openTable", { table: table.name });
      details.append(button);
      const item = { name: table.name, modified: false, differs: false, button, group };
      group.items.push(item);
      tableItems.push(item);
    }
    categoryGroups.push(group);
  }

  if (tables.length === 0) {
    const empty = document.createElement("p");
    empty.className = "empty";
    empty.textContent = "Open a ROM to see its tables.";
    $("romTables").replaceChildren(empty);
  } else {
    $("romTables").replaceChildren(...categoryGroups.map(group => group.details));
  }
}

// A mark after a category's name, shown by the stylesheet when the category has the matching
// class (modified or differs).
function makeMark(className) {
  const mark = document.createElement("span");
  mark.className = className;
  mark.textContent = "●";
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
    group.details.hidden = !anyShown;
    if (searching && anyShown) group.details.open = true;
  }
}

export function setUpRomButtons() {
  $("romOpen").onclick = openRom;
  // With the ROM's number, so it's refused if another ROM was opened meanwhile (in another tab).
  $("romUndo").onclick = () => send("rom.undo", { romNumber: romState.romNumber });
  $("romRedo").onclick = () => send("rom.redo", { romNumber: romState.romNumber });
  $("romSaveAs").onclick = saveAs;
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
function saveAs() {
  const rom = romState?.rom;
  if (!rom) return;
  // Taken now, before the box below waits for the user: another tab could open another ROM
  // meanwhile, and RomTrace then refuses, rather than saving that one by mistake.
  const romNumber = romState.romNumber;
  if (romState.canPickFiles) {
    send("rom.saveAs", { romNumber });
    return;
  }
  const typed = prompt("Save as a new file, with its checksums fixed. Its full path:", rom.suggestedSavePath);
  if (typed === null || typed.trim() === "") return; // cancelled
  send("rom.saveAs", { file: typed.trim(), romNumber });
}
