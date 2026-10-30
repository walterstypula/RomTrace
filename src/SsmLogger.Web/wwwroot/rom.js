// The ROM tab's left side: the open ROM, Open, Undo, Redo and Save as, and the ROM's tables by
// category. The table being shown is drawn by romTable.js.
//
// From SsmLogger: { type: "romState", canPickFiles, romNumber, rom, tables, openTable, canUndo,
// canRedo, busy, status }.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { clearRomTable, setRomTableBusy } from "./romTable.js";

let romState = null;             // the last romState message
let tablesSignature = null;      // which tables are in the list, so it's only rebuilt when they change (null: nothing drawn yet)
let tableItems = [];             // one per table in the list: { name, modified, button, group }
let categoryGroups = [];         // one per category: { details, items }

export function renderRomState(state) {
  romState = state;
  const rom = state.rom;
  const idle = !state.busy;

  $("romBadge").textContent = rom ? `${rom.xmlId} · ${rom.car}` : "No ROM open";
  $("romBadge").classList.toggle("ok", rom !== null);
  $("romInfo").textContent = rom
    ? `${rom.path}${rom.unsaved ? " (unsaved changes)" : ""}. Definition: ${rom.definitionFile}. ${rom.checksums}`
    : "";

  $("romOpen").disabled = !idle;
  $("romUndo").disabled = !idle || !state.canUndo;
  $("romRedo").disabled = !idle || !state.canRedo;
  $("romSaveAs").disabled = !idle || !rom;
  setRomTableBusy(state.busy);

  renderTableList(state.tables, state.openTable);
  if (state.openTable === null) clearRomTable();

  $("romStatus").textContent = state.status;
}

// True if the open ROM has changes that would be lost by opening another one, or quitting.
export function romHasUnsavedChanges() {
  return romState?.rom?.unsaved === true;
}

// Where SsmLogger can show the computer's own Open window, it does. Elsewhere, the user types
// the ROM's full path.
function openRom() {
  const rom = romState?.rom;
  if (rom?.unsaved && !confirm(`Open another ROM? The changes to ${rom.file} that aren't saved will be lost.`)) return;

  if (romState?.canPickFiles) {
    send("rom.open");
    return;
  }
  const typed = prompt("The full path of the ROM file (.bin or .hex) to open:", folderOf(rom?.path));
  if (typed === null || typed.trim() === "") return; // cancelled
  send("rom.open", { file: typed.trim() });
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

  const modifiedNames = new Set(tables.filter(t => t.modified).map(t => t.name));
  for (const item of tableItems) {
    item.modified = modifiedNames.has(item.name);
    item.button.classList.toggle("modified", item.modified);
    item.button.title = item.modified ? `${item.name} (has unsaved changes)` : item.name;
    item.button.classList.toggle("open", item.name === openTable);
  }
  for (const group of categoryGroups) {
    group.details.classList.toggle("modified", group.items.some(item => item.modified));
  }
  applyTableFilter(); // "Modified only" depends on the marks, which may have changed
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
    summary.textContent = category;
    details.append(summary);

    const group = { details, items: [] };
    const sorted = byCategory.get(category).sort((a, b) => a.name.localeCompare(b.name));
    for (const table of sorted) {
      const button = document.createElement("button");
      button.type = "button";
      button.className = "table-item";
      button.textContent = table.name;
      button.onclick = () => send("rom.openTable", { table: table.name });
      details.append(button);
      const item = { name: table.name, modified: false, button, group };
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

// Shows only the tables whose name has the search text in it (and only modified ones, if
// that's ticked). While searching, the categories with a match fold open.
function applyTableFilter() {
  const text = $("tableFilter").value.trim().toLowerCase();
  const modifiedOnly = $("modifiedOnly").checked;
  const searching = text !== "" || modifiedOnly;

  for (const item of tableItems) {
    const matches = item.name.toLowerCase().includes(text) && (!modifiedOnly || item.modified);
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
  $("tableFilter").oninput = applyTableFilter;
  $("modifiedOnly").onchange = applyTableFilter;
}

// Saving always makes a new file, so the one that was opened is never changed. As with opening,
// SsmLogger shows the computer's own Save As window where it can, and otherwise the user types a path.
function saveAs() {
  const rom = romState?.rom;
  if (!rom) return;
  // Taken now, before the box below waits for the user: another tab could open another ROM
  // meanwhile, and SsmLogger then refuses, rather than saving that one by mistake.
  const romNumber = romState.romNumber;
  if (romState.canPickFiles) {
    send("rom.saveAs", { romNumber });
    return;
  }
  const typed = prompt("Save as a new file, with its checksums fixed. Its full path:", rom.suggestedSavePath);
  if (typed === null || typed.trim() === "") return; // cancelled
  send("rom.saveAs", { file: typed.trim(), romNumber });
}
