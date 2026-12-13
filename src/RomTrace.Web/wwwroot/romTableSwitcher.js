// The window for going to another open table from the keyboard. Ctrl+P (or Cmd+P) opens it on the ROM
// page: type part of a name, move with the up and down arrows, and press Enter.
//
// It shows the tables that were open when it opened. One closed on another page meanwhile opens
// again when it's picked.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { closePopup } from "./popups.js";
import { openTablesNow } from "./romTabs.js";

let romNumber = null;       // the ROM the listed tables are from
let frontTable = null;      // the name of the table in front when the window opened
let items = [];             // one per open table, in the order of the tabs: { name, element }
let marked = null;          // the item Enter picks, or null when nothing matches
let waitingFor = null;      // the name of the table picked, until it arrives

// ---- Opening it ----

// Ctrl+P is the browser's Print everywhere else. Held with Shift or Alt it's something else again.
function onShortcut(event) {
  const ctrl = event.ctrlKey || event.metaKey;
  if (!ctrl || event.shiftKey || event.altKey || event.key.toLowerCase() !== "p") return;
  const alreadyOpen = $("switchTableDialog").open;
  if (!alreadyOpen && !canOpen()) return;
  event.preventDefault();
  if (!alreadyOpen) openSwitcher();
}

function canOpen() {
  if ($("romTab").hidden || document.querySelector("dialog[open]")) return false;
  return openTablesNow().tables.length > 0;
}

function openSwitcher() {
  waitingFor = null; // one that was refused never arrives
  leaveSmallBoxes();
  const open = openTablesNow();
  romNumber = open.romNumber;
  frontTable = open.front;
  items = open.tables.map(makeItem);
  $("switchTableList").replaceChildren(...items.map(item => item.element));
  $("switchTableSearch").value = "";
  showMatches();
  $("switchTableDialog").showModal(); // the search box has autofocus

  // The table in front before this one, so the shortcut and Enter go back and forth between two.
  mark(items.find(item => item.name === open.before)
    ?? items.find(item => item.name !== frontTable)
    ?? items[0]);
}

// Closing it gives the keyboard back to what had it, like the cells. If another page has brought another
// table to the front meanwhile, those are now that table's cells, and keys would change it.
function closeSwitcher() {
  $("switchTableDialog").close();
  if (!isInFront(frontTable)) document.activeElement?.blur();
}

// Whether a table of the ROM the list is from is in front now. Another ROM can have one of the same name.
function isInFront(name) {
  const now = openTablesNow();
  return now.romNumber === romNumber && now.front === name;
}

// A box over the cells and the cells' menu both go when they lose the keyboard. Closing the window
// gives the keyboard back to what had it, so it's moved to the cells first.
function leaveSmallBoxes() {
  const focused = document.activeElement;
  if (focused?.closest(".cell-editor, .quick-box, #cellMenu")) $("romGrid").focus();
  closePopup();
}

function makeItem(table, number) {
  const element = document.createElement("li");
  element.id = `switchTableItem${number}`;
  element.textContent = table.name;
  element.title = table.modified ? `${table.name} (has unsaved changes)` : table.name;
  element.setAttribute("role", "option");
  element.classList.toggle("modified", table.modified);

  if (table.name === frontTable) {
    const note = document.createElement("span");
    note.className = "muted";
    note.textContent = " in front now";
    element.append(note);
  }

  const item = { name: table.name, element };
  element.onclick = () => pick(item);
  return item;
}

// ---- Searching and moving ----

function matchingItems() {
  return items.filter(item => !item.element.hidden);
}

// Shows only the tables with the typed text in their name.
function showMatches() {
  const text = $("switchTableSearch").value.trim().toLowerCase();
  for (const item of items) {
    item.element.hidden = !item.name.toLowerCase().includes(text);
  }
  $("switchTableNone").hidden = matchingItems().length > 0;
}

function onSearch() {
  showMatches();
  mark(matchingItems()[0] ?? null);
}

// Marks the item Enter picks. The keyboard stays in the search box, so a screen reader is told
// which one is marked.
function mark(item) {
  marked = item;
  for (const each of items) {
    each.element.setAttribute("aria-selected", String(each === marked));
  }
  if (marked === null) {
    $("switchTableSearch").removeAttribute("aria-activedescendant");
    return;
  }
  $("switchTableSearch").setAttribute("aria-activedescendant", marked.element.id);
  marked.element.scrollIntoView({ block: "nearest" });
}

// Moves the mark down (1) or up (-1), round from one end to the other.
function moveMark(step) {
  const matching = matchingItems();
  if (matching.length === 0) return;
  const next = matching.indexOf(marked) + step;
  mark(matching[(next + matching.length) % matching.length]);
}

function onSearchKeyDown(event) {
  if (event.key === "ArrowDown") {
    moveMark(1);
  } else if (event.key === "ArrowUp") {
    moveMark(-1);
  } else if (event.key === "Enter") {
    if (marked !== null) pick(marked);
  } else {
    return;
  }
  event.preventDefault();
}

// ---- Picking one ----

function pick(item) {
  closeSwitcher();
  send("rom.openTable", { table: item.name, romNumber });
  waitingFor = item.name;
  // Asked now, as another table may have come to the front since the window opened.
  if (isInFront(item.name)) {
    focusTable();
    return;
  }
  // Until the picked table arrives, the one on show is still the last one, and keys typed now
  // would change it. So the keyboard is on nothing until then.
  document.activeElement?.blur();
}

// Call when a table has been drawn. Gives it the keyboard if it's the one picked here, unless the
// user has gone to something else meanwhile. Any other table drawn first, like the last one after
// a change to it, is let by.
export function focusPickedTable(rom, name) {
  if (rom !== romNumber || name !== waitingFor) return;
  waitingFor = null;
  if (document.activeElement === document.body) focusTable();
}

// A switch has no cells. Its tab gets the keyboard rather than its states, as an arrow pressed there
// would change the switch.
function focusTable() {
  const grid = $("romGrid");
  const hasCells = grid.tabIndex === 0;
  if (hasCells) {
    grid.focus();
  } else {
    $("openTableTabs").querySelector('[aria-selected="true"]')?.focus();
  }
}

export function setUpTableSwitcher() {
  // While capturing, as the boxes over the cells keep their keys to themselves.
  document.addEventListener("keydown", onShortcut, true);
  $("switchTableDialog").oncancel = event => { // Escape
    event.preventDefault();
    closeSwitcher();
  };
  $("switchTableSearch").oninput = onSearch;
  $("switchTableSearch").onkeydown = onSearchKeyDown;
}
