// The tabs above the ROM table, one for each open table, and the user's place in each:
// where it was scrolled to, the picked cells, graphs on or off, and a value typed but not applied.
//
// RomTrace keeps the list of open tables, so every page shows the same tabs, with the same one
// in front. From romState: romNumber, openTables (their names, in the order of the tabs),
// openTable (the one in front, or null) and tables (for which have unsaved changes).
// The places are kept here, so each page has its own, and loading the page again loses them.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { makeCarMark } from "./romCarMark.js";

let romNumber = null;       // the ROM the tabs are for
let openTables = [];        // the open tables' names, in the order of their tabs
let frontTable = null;      // the name of the one in front, or null
let lastInFront = [];       // the open tables that have been in front, the one in front now last
let modifiedTables = new Set(); // the names of the tables with unsaved changes
let tabs = [];              // one per open table: { name, box, tabButton, carMark, closeButton }
let widthsHeld = false;     // whether the tabs keep their widths while the mouse closes them
let widthsTimer = 0;        // the wait before the tabs are resized after a close

// The places in the open tables, by tableKey: whatever the caller gave keepPlace.
const places = new Map();

// Names a table together with its ROM, as another ROM can have a table of the same name.
function tableKey(rom, name) {
  return `${rom}/${name}`;
}

// Draws the tabs from a romState message.
export function renderTabs(state) {
  forgetClosedTables(state);

  const sameTabs = romNumber === state.romNumber && openTables.join("\n") === state.openTables.join("\n");
  const newInFront = !sameTabs || frontTable !== state.openTable;
  const tabsOpened = state.openTables.length > openTables.length;
  rememberFront(state);
  romNumber = state.romNumber;
  openTables = state.openTables;
  frontTable = state.openTable;

  // Only made again when they differ, so the keyboard's place in the tabs is kept.
  if (!sameTabs) makeTabs();
  $("openTableTabs").hidden = openTables.length === 0;
  markTabs(state.tables);
  // With no tabs left, the mouse has none to leave, so the widths are let go here.
  if (tabsOpened || openTables.length === 0) widthsHeld = false;
  setTabWidths();
  if (newInFront) scrollToFrontTab();
}

// Puts the table in front at the end of lastInFront, and leaves out any that have closed.
function rememberFront(state) {
  if (romNumber !== state.romNumber) lastInFront = [];
  lastInFront = lastInFront.filter(name => name !== state.openTable && state.openTables.includes(name));
  if (state.openTable) lastInFront.push(state.openTable);
}

// The open tables as they are now: the ROM's number, each table's { name, modified } in the order of
// the tabs, the name of the one in front, and of the one in front before it, or null.
export function openTablesNow() {
  const tables = openTables.map(name => ({ name, modified: modifiedTables.has(name) }));
  const before = lastInFront.filter(name => name !== frontTable).at(-1) ?? null;
  return { romNumber, tables, front: frontTable, before };
}

// ---- The user's place in each table ----

// Keeps the place in a table, to be given back when the user returns to it. A table that has
// just been closed has no tab to return to, so its place isn't kept.
export function keepPlace(rom, name, place) {
  if (rom !== romNumber || !openTables.includes(name)) return;
  places.set(tableKey(rom, name), place);
}

// The place kept for a table, or null when there's none, as for a tab just opened.
export function placeIn(rom, name) {
  return places.get(tableKey(rom, name)) ?? null;
}

// For when RomTrace goes out of touch: it may come back with another ROM under the same number.
export function forgetPlaces() {
  places.clear();
}

// Tables whose tabs have gone, closed on this page or another, or with their ROM: their places
// are dropped, and the logger forgets the values it would have ticked for them. Each is named, as
// other pages may have opened others meanwhile.
function forgetClosedTables(state) {
  for (const name of openTables) {
    if (romNumber === state.romNumber && state.openTables.includes(name)) continue;
    places.delete(tableKey(romNumber, name));
    send("tickForTable", { table: tableKey(romNumber, name), values: [] });
  }
}

// ---- The tabs ----

// Each sends the ROM's number, so it's refused if another ROM has been opened since. The tab in
// front is sent too: another tab clicked just before may not have come to the front yet.
function bringForward(name) {
  send("rom.openTable", { table: name, romNumber });
}

function closeTab(name) {
  send("rom.closeTable", { table: name, romNumber });
}

// Closes a tab with the mouse. The other tabs keep their widths for a moment, so several can be
// closed without moving it.
function closeTabWithMouse(name, event) {
  // Only for the mouse, which stays where it is for the next close. A finger or the keyboard doesn't.
  if (event.pointerType === "mouse") holdWidths();
  closeTab(name);
}

// Keeps the widths until half a second after the last close, so the next close button comes under the
// mouse when closing several, and the tabs still resize soon after the last one.
function holdWidths() {
  widthsHeld = true;
  clearTimeout(widthsTimer);
  widthsTimer = setTimeout(letWidthsGo, 500);
}

// Lets the tabs take the widths that suit how many there are.
function letWidthsGo() {
  if (!widthsHeld) return;
  widthsHeld = false;
  setTabWidths();
  scrollToFrontTab();
}

// The style sheet works out the widths from how many tabs go in each of two rows.
function setTabWidths() {
  if (widthsHeld) return;
  const halfTheTabs = Math.max(1, Math.ceil(tabs.length / 2));
  $("openTableTabs").style.setProperty("--half-the-tabs", String(halfTheTabs));
}

// Makes the tabs afresh. If the keyboard was on one, it goes back to the same table's tab, or
// to the one in front if that has gone.
function makeTabs() {
  const tabList = $("openTableTabs");
  const focused = focusedTab();
  const wasOnClose = focused !== null && document.activeElement === focused.closeButton;

  tabs = openTables.map(makeTab);
  tabList.replaceChildren(...tabs.map(tab => tab.box));

  if (focused === null) return;
  if (tabs.length === 0) {
    focusSideBar();
    return;
  }
  // Scrolling to the tab would move the next close button from under the mouse.
  const noScrolling = { preventScroll: widthsHeld };
  const sameTab = tabOf(focused.name);
  if (sameTab !== null && wasOnClose) {
    sameTab.closeButton.focus(noScrolling);
  } else {
    (sameTab ?? tabOf(frontTable))?.tabButton.focus(noScrolling);
  }
}

// For when a button the keyboard was on is taken away.
export function focusFrontTab() {
  const front = tabOf(frontTable);
  if (front === null) {
    focusSideBar();
  } else {
    front.tabButton.focus();
  }
}

// For when there's no tab to go to, like after the last one is closed, which would otherwise drop
// the keyboard's place to the start of the page. It goes to the side bar, to open the next table
// from: to the tab picked there, or if the side bar is folded away, to the button that brings it back.
function focusSideBar() {
  const pickedSideTab = document.querySelector('[data-side-choice][aria-selected="true"]');
  pickedSideTab.focus();
  if (document.activeElement !== pickedSideTab) $("sidebarToggle").focus();
}

// A tab with its close button beside it, as a button can't have another one inside it.
function makeTab(name, number) {
  const tabButton = document.createElement("button");
  tabButton.type = "button";
  tabButton.id = `openTableTab${number}`;
  tabButton.className = "open-table-name";
  // Before the name, as the end of a long name is cut off.
  const carMark = makeCarMark("Differs from the car");
  tabButton.append(carMark, name);
  tabButton.setAttribute("role", "tab");
  tabButton.setAttribute("aria-controls", "grids");
  tabButton.onclick = () => bringForward(name);

  const closeButton = document.createElement("button");
  closeButton.type = "button";
  closeButton.className = "open-table-close";
  closeButton.textContent = "×";
  closeButton.title = `Close ${name}`;
  closeButton.setAttribute("aria-label", `Close ${name}`);
  closeButton.onclick = event => closeTabWithMouse(name, event);

  const box = document.createElement("div");
  box.className = "open-table-tab";
  box.setAttribute("role", "presentation");
  box.append(tabButton, closeButton);
  // The middle button closes it. Its usual jobs (scrolling by moving the mouse, or pasting on
  // some computers) are stopped, as a paste could go into the table.
  box.addEventListener("mousedown", event => {
    if (event.button === 1) event.preventDefault();
  });
  box.addEventListener("auxclick", event => {
    if (event.button !== 1) return;
    event.preventDefault();
    closeTabWithMouse(name, event);
  });
  return { name, box, tabButton, carMark, closeButton };
}

// Marks the tab in front, and the tables with unsaved changes as they are in the list.
function markTabs(tables) {
  modifiedTables = new Set();
  for (const table of tables) {
    if (table.modified) modifiedTables.add(table.name);
  }
  for (const tab of tabs) {
    const isFront = tab.name === frontTable;
    tab.box.classList.toggle("front", isFront);
    tab.tabButton.setAttribute("aria-selected", String(isFront));
    tab.box.classList.toggle("modified", modifiedTables.has(tab.name));
    // The whole name, as a long one is cut short.
    tab.tabButton.title = modifiedTables.has(tab.name) ? `${tab.name} (has unsaved changes)` : tab.name;
  }
  setTabStop(focusedTab() ?? tabOf(frontTable));
  labelTable();
}

// Marks the tabs of the tables that differ from the car's copies, given their names.
export function markTabsDifferFromCar(names) {
  for (const tab of tabs) {
    tab.carMark.hidden = !names.has(tab.name);
  }
}

// The table is what the tab in front shows, and is named after it.
function labelTable() {
  const front = tabOf(frontTable);
  if (front === null) {
    $("grids").removeAttribute("role");
    $("grids").removeAttribute("aria-labelledby");
  } else {
    $("grids").setAttribute("role", "tabpanel");
    $("grids").setAttribute("aria-labelledby", front.tabButton.id);
  }
}

function tabOf(name) {
  return tabs.find(tab => tab.name === name) ?? null;
}

// The tab the keyboard is on, or on the close button of, or null.
function focusedTab() {
  return tabs.find(tab => tab.box.contains(document.activeElement)) ?? null;
}

// The Tab key stops at one tab and its close button, not at all of them: the arrow keys go
// along the tabs.
function setTabStop(stop) {
  for (const tab of tabs) {
    const index = tab === stop ? 0 : -1;
    tab.tabButton.tabIndex = index;
    tab.closeButton.tabIndex = index;
  }
}

// Scrolls the tabs, and only the tabs, so the one in front can be seen. They only scroll when
// there are too many rows of them, and not while the mouse is closing them.
function scrollToFrontTab() {
  if (widthsHeld) return;
  const front = tabOf(frontTable);
  if (front === null) return;
  const tabList = $("openTableTabs");
  const listEdge = tabList.getBoundingClientRect();
  const tabEdge = front.box.getBoundingClientRect();
  if (tabEdge.top < listEdge.top) {
    tabList.scrollTop -= listEdge.top - tabEdge.top;
  } else if (tabEdge.bottom > listEdge.bottom) {
    tabList.scrollTop += tabEdge.bottom - listEdge.bottom;
  }
}

// Left, Right, Home and End move along the tabs, and Delete closes the one the keyboard is on.
// Enter and Space press a button anyway. Keys held with Ctrl or Alt are the browser's own.
function onKeyDown(event) {
  const focused = focusedTab();
  if (focused === null || event.ctrlKey || event.altKey || event.metaKey) return;
  const here = tabs.indexOf(focused);
  if (event.key === "Delete") {
    // Held down, it would go on to close the tabs after this one.
    if (!event.repeat) closeTab(focused.name);
  } else if (event.key === "ArrowLeft") {
    tabs[(here + tabs.length - 1) % tabs.length].tabButton.focus();
  } else if (event.key === "ArrowRight") {
    tabs[(here + 1) % tabs.length].tabButton.focus();
  } else if (event.key === "Home") {
    tabs[0].tabButton.focus();
  } else if (event.key === "End") {
    tabs[tabs.length - 1].tabButton.focus();
  } else {
    return;
  }
  event.preventDefault();
}

export function setUpTabs() {
  const tabList = $("openTableTabs");
  tabList.addEventListener("keydown", onKeyDown);
  tabList.addEventListener("focusin", () => setTabStop(focusedTab()));
  // Coming back to the tabs later starts at the tab in front.
  tabList.addEventListener("focusout", event => {
    if (!tabList.contains(event.relatedTarget)) setTabStop(tabOf(frontTable));
  });
  tabList.addEventListener("pointerleave", letWidthsGo);
  // A narrower window can leave the tab in front out of sight, and nothing can be scrolled
  // while another page is showing.
  new ResizeObserver(scrollToFrontTab).observe(tabList);
}
