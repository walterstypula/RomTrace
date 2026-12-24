// The ROM tab's right side: the table in front as a grid, with its axes, and the ways to change
// it: the toolbar above it, the keys, and the menu a right-click on the cells opens.
//
// From RomTrace, only for the table in front:
// { type: "romTable", romNumber, name, kind, category, description, units,
// editable, sizeX, sizeY, x, y, cells, cellValues, cellColours, changed, changedBy, states, state, fineIncrement,
// coarseIncrement, compare, combined, typedValues, shownAt, breakdown, recipe, recipeKind,
// combinedNumber, compareProblem, xFollowNote, yFollowNote }. An axis is { name, units, labels,
// colours, editable, logParam }, or null when the definition doesn't give it.
// xFollowNote and yFollowNote are what there is to say about following the car along each axis,
// before any values are read: { text, canFollow }, or null for nothing. One whose axis is null
// can still say why the car can't be followed.
// changedBy lists the values that something other than the user changed last, saved or not:
// { part, index, name }, where name is who did, in words.
// compare is the same table in the ROM being compared with (see romCompare.js);
// compareProblem says why the other ROM can't work out a combined table, or is null.
// combined is true for a table worked out from a base and other tables. Then typedValues are
// the values it's worked out at, which the user types in: { key, name, units, label, value,
// min, max }, with min and max null when any number will do. While comparing, the values only
// the other ROM's combined table needs come after this table's own. shownAt says which values
// it's shown at, then any part that typing one makes no difference to (null with none), and
// breakdown says for each cell how its total is made. Its cells are changed like any others;
// RomTrace changes the base for them. Every such change sends combinedNumber, so RomTrace can
// refuse it if the parts or typed values changed meanwhile. For other tables these are all null.
//
// The grid itself is drawn by romGridDrawing.js; this file puts it on the page, and handles
// picking and changing values.
//
// Each number is drawn in its colour, from blue (the table's lowest) to red (its highest).
//
// Every change sends the table's romNumber, so RomTrace can refuse it if another ROM has
// been opened since.
//
// The grid has three parts: "cells", "x" (the axis across the top) and "y" (the axis down the
// side). A selection is a rectangle inside one part. Each value in a part has an index,
// counting row by row: in the cells, (col, row) is row * sizeX + col. That's how RomTrace
// counts them too.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { startTrace, drawTrace, showFollowNotes, rowsAreComing } from "./romTrace.js";
import { showCompare, askHowToCopy, compareRomNumber, setUpCompareScrolling, lineUpOtherTable } from "./romCompare.js";
import { watchGraphs, stopWatchingGraphs, pickGraphLines } from "./romGraph.js";
import { makeGrid, makeSwitchStates, indexIn } from "./romGridDrawing.js";
import { openCellEditor, openNumberBox, closeValueBox, isInValueBox, numberOrSayWhy } from "./romValueBoxes.js";
import { setUpPopup, openPopupAt, closePopup } from "./popups.js";
import { openCombinedToChange, askToRemoveCombined } from "./romCombinedBuilder.js";
import { showTypedValueBoxes } from "./romTypedValues.js";
import { keepPlace, placeIn } from "./romTabs.js";

let table = null;        // the last romTable message, or null when no table is shown
let selection = null;    // { part, startCol, startRow, endCol, endRow }: start is where it began
let dragging = false;    // the mouse button is down, picking cells
let busy = false;        // RomTrace is opening a ROM, or waiting in an Open or Save As window
let pressedTable = null; // the table shown when the mouse was last pressed on the toolbar

// While RomTrace is busy, the table stays on show but can't be changed: a change would only
// be made after the busy command, which may have opened another ROM.
export function setRomTableBusy(isBusy) {
  busy = isBusy;
  if (busy) {
    closeValueBox();
  }
}

// Sends a command that changes the ROM, unless RomTrace is busy. Gives true if it was sent.
function sendChange(type, fields) {
  if (busy) {
    sayWaitUntilFinished();
    return false;
  }
  return send(type, { romNumber: table.romNumber, ...fields });
}

export function renderRomTable(message) {
  const sameTable = isSameTable(table, message);
  // A combined table's parts or typed values changed (in another tab, say): its totals are
  // different now, so a number typed against the old ones mustn't be sent at the new ones.
  const totalsChanged = sameTable && message.combined && table.combinedNumber !== message.combinedNumber;
  // The notes about following the car differ for the same table once logger.json has changed.
  const notesChanged = sameTable
    && (table.xFollowNote?.text !== message.xFollowNote?.text || table.yFollowNote?.text !== message.yFollowNote?.text);
  if (!sameTable && table !== null) {
    keepPlaceInTable();
    stopChangingTable();
  }
  table = message;
  closeValueBox();
  if (totalsChanged) {
    closeTablePopups();
    $("editValue").value = "";
    $("editValue").blur();
  }

  $("tableTitle").textContent = table.name;
  $("tableTitle").title = table.name; // a long name is cut short
  $("tableInfo").textContent = describeTable();
  $("tableInfo").title = $("tableInfo").textContent; // cut short when there is no room
  $("tableDescription").textContent = table.description;
  $("tableAbout").hidden = table.description === "";

  const isSwitch = table.kind === "Switch";
  $("editTools").hidden = isSwitch || !table.editable;
  $("gridHelp").hidden = isSwitch || !table.editable;
  // Graphs and the heat map are for a grid of values, not a switch's buttons.
  $("tableViewTools").hidden = isSwitch;
  showTypedValueBoxes(table, sendChange);
  showShownAt();
  // While rows are coming in, the latest row's notes stay on show. Putting the table's own back
  // after every edit, only until the next row, would make them flicker.
  if (!sameTable || notesChanged || !rowsAreComing()) {
    showFollowNotes(table.xFollowNote, table.yFollowNote);
  }
  showCombinedTools();
  // A table just opened: ask the logger to tick what its axes follow, so it can show where
  // the car is.
  if (!sameTable) {
    const followed = valuesToFollow();
    send("tickForTable", { table: `${table.romNumber}/${table.name}`, values: followed });
    // A switch has no cells for the car to be in.
    startTrace(isSwitch ? "" : `${table.romNumber}/${table.name}`, table.sizeX, followed);
  }

  // What was selected stays when the same table comes back after a change.
  const place = sameTable ? null : placeIn(table.romNumber, table.name);
  if (!sameTable) bringBackPlace(place);
  if (!selectionFits()) {
    selection = isSwitch ? null : { part: "cells", startCol: 0, startRow: 0, endCol: 0, endRow: 0 };
  }

  if (isSwitch) {
    drawSwitch();
  } else {
    drawGrid();
    drawTrace();
  }
  showSelectionInfo();
  showCompareWithSelection();
  // Last, as drawing the grids can move them.
  if (!sameTable) scrollToPlace(place);
}

// Whether two romTable messages are for the same table, so that what the user picked or typed
// in one still goes with the other. Another ROM can have a table of the same name, and a combined
// table can be made again at another size.
function isSameTable(first, second) {
  return first?.romNumber === second?.romNumber && first?.name === second?.name
    && first?.sizeX === second?.sizeX && first?.sizeY === second?.sizeY;
}

export function clearRomTable() {
  if (table !== null) stopChangingTable();
  table = null;
  selection = null;
  closeValueBox();
  $("editValue").value = "";
  $("tableTitle").textContent = "No table open";
  $("tableTitle").title = "";
  $("tableInfo").textContent = "";
  $("tableInfo").title = "";
  $("tableDescription").textContent = "";
  $("tableAbout").hidden = true;
  closeTablePopups();
  $("editTools").hidden = true;
  $("gridHelp").hidden = true;
  showTypedValueBoxes(table, sendChange);
  showShownAt();
  showCombinedTools();
  $("tableViewTools").hidden = true;
  $("selectionInfo").textContent = "";
  $("romGrid").replaceChildren();
  stopWatchingGraphs("open");
  setGridTabStop(false);
  startTrace("", 0);
  showFollowNotes(null, null);
  showCompare(null);
}

// ---- Going from one table to another ----

// Another table is about to be shown, perhaps picked on another page while the user is typing
// here. The boxes close and the keyboard leaves everything that can change a table, so the next
// keys, or the rest of a drag, can't change or pick anything in the new one.
function stopChangingTable() {
  dragging = false;
  closeValueBox();
  closeTablePopups();
  const focused = document.activeElement;
  if (focused?.closest(".table-toolbar, #typedValues, #grids")) focused.blur();
}

// Keeps where the user is in the table being shown, for when they come back to it.
function keepPlaceInTable() {
  keepPlace(table.romNumber, table.name, {
    sizeX: table.sizeX,
    sizeY: table.sizeY,
    combinedNumber: table.combinedNumber,
    selection,
    graphs: $("showGraphs").checked,
    typed: $("editValue").value,
    scrollLeft: scrollingGrid().scrollLeft,
    scrollTop: scrollingGrid().scrollTop,
  });
}

// Puts back the picked cells, the graphs switch and the typed value for the table just opened.
// place is null for a new tab, which has nothing typed, and graphs as they are now.
function bringBackPlace(place) {
  selection = null;
  $("editValue").value = "";
  if (place === null) return;
  $("showGraphs").checked = place.graphs;

  // At another size, the same places are other cells. What was typed was for the cells picked
  // then, so it goes with them.
  if (place.sizeX !== table.sizeX || place.sizeY !== table.sizeY) return;
  selection = place.selection;
  if (!selectionFits()) return;
  // A combined table's totals are different once its parts or typed values have changed, so a
  // number typed against the old ones goes too.
  if (place.combinedNumber === table.combinedNumber) $("editValue").value = place.typed;
}

// Scrolls the table just opened to where it was left, or to its start for a new tab.
function scrollToPlace(place) {
  scrollingGrid().scrollLeft = place?.scrollLeft ?? 0;
  scrollingGrid().scrollTop = place?.scrollTop ?? 0;
  lineUpOtherTable();
}

// With the other ROM's table below this one, the space around both scrolls, not this grid.
function scrollingGrid() {
  return $("grids").classList.contains("below") ? $("grids") : $("romGrid");
}

// A press on a button above the table counts when the mouse button is let go. If another table
// came to the front in between, it would change a table the user didn't mean, so it's dropped.
function ignorePressesAcrossTables() {
  const toolbar = document.querySelector(".table-toolbar");
  toolbar.addEventListener("mousedown", () => { pressedTable = table; }, true);
  toolbar.addEventListener("click", event => {
    // A button pressed with the keyboard has no mouse press before it (its detail is 0).
    if (event.detail === 0 || isSameTable(pressedTable, table)) return;
    event.preventDefault();
    event.stopPropagation();
    $("romStatus").textContent = "Another table came to the front meanwhile, so nothing was done.";
  }, true);
}

// Closes whichever of the table's pop-ups is open: they're about the table that was shown, and
// their buttons may be hidden for the next one.
function closeTablePopups() {
  closePopup($("tableDescription"));
  closePopup($("viewMenu"));
  closePopup($("helpPanel"));
  closePopup($("cellMenu"));
}

function describeTable() {
  let text = table.kind === "Switch" ? "Switch" : `${table.kind} · ${table.sizeX} × ${table.sizeY}`;
  if (table.category) text += ` · ${table.category}`;
  // The axes' names are in the grid; this says what the values themselves are.
  if (table.kind !== "Switch" && table.units) text += ` · values in ${table.units}`;
  if (!table.editable) text += " · can't be changed";
  return text;
}

// The logged values the axes follow: { id, name, units } for each axis. Some definitions
// don't say which logged value an axis is; then the id is "" and the logger looks for a
// value with the axis's name instead. An axis with neither has nothing to follow.
function valuesToFollow() {
  const values = [];
  for (const axis of [table.x, table.y]) {
    if (!axis) continue;
    const logParam = (axis.logParam ?? "").trim();
    const name = (axis.name ?? "").trim();
    if (logParam !== "") {
      values.push({ id: axis.logParam, name: axis.name, units: axis.units });
    } else if (name !== "") {
      values.push({ id: "", name: axis.name, units: axis.units });
    }
  }
  return values;
}

// Says which typed values a combined table is shown at, so nobody takes it for the whole
// picture.
function showShownAt() {
  const text = table?.combined ? table.shownAt : null;
  $("shownAt").hidden = !text;
  $("shownAt").textContent = text ?? "";
}

// Change... and Remove... for an open combined table. A built-in one that hasn't been changed
// can't be removed, so it has only Change....
function showCombinedTools() {
  const hasRecipe = table?.combined === true && table.recipe !== null && table.recipe !== undefined;
  $("combinedTools").hidden = !hasRecipe;
  $("tableRemoveCombined").hidden = !hasRecipe || table.recipeKind === "builtIn";
}

// ---- Drawing ----

// Tab stops at the grid only when it has cells to move around and type into. -1 still lets
// a click give it the focus.
function setGridTabStop(hasCells) {
  $("romGrid").tabIndex = hasCells ? 0 : -1;
}

function drawGrid() {
  setGridTabStop(true);
  const grid = makeGrid(table, $("showGraphs").checked);
  $("romGrid").replaceChildren(grid);
  watchGraphs("open", grid, table);
  markSelection();
}

function drawSwitch() {
  const states = makeSwitchStates(table, state => sendChange("rom.setSwitch", { table: table.name, state }));
  $("romGrid").replaceChildren(states);
  stopWatchingGraphs("open");
  setGridTabStop(false);
}

// Draws the other ROM's table, if it's shown, with the selection marked in it too.
function showCompareWithSelection() {
  showCompare(table);
  if (selection) markSelection();
}

// Marks the selection in the open table, and at the same place in the other ROM's table when
// it's shown, so the values being changed can be seen in both.
function markSelection() {
  for (const cell of document.querySelectorAll("#romGrid [data-part], #compareGrid [data-part]")) {
    const col = Number(cell.dataset.col);
    const row = Number(cell.dataset.row);
    cell.classList.toggle("selected", isSelected(cell.dataset.part, col, row));
    cell.classList.toggle("active", isActive(cell.dataset.part, col, row));
  }
  markGraphLines();
  showSelectionInfo();
}

// Marks the graph lines the selection is on. Picked cells are on their rows' lines and their
// columns' lines. A value on the axis across the top is on its column's line, and one on the
// axis down the side on its row's line.
function markGraphLines() {
  if (!selection) return;
  const b = bounds();
  const rows = [];
  const columns = [];
  if (selection.part !== "x") {
    for (let row = b.top; row <= b.bottom; row++) rows.push(row);
  }
  if (selection.part !== "y") {
    for (let col = b.left; col <= b.right; col++) columns.push(col);
  }
  pickGraphLines(rows, columns);
}

function showSelectionInfo() {
  if (!selection) {
    $("selectionInfo").textContent = "";
    return;
  }
  const indexes = selectedIndexes();
  if (indexes.length === 1) {
    $("selectionInfo").textContent = `Selected: ${valueOf(selection.part, indexes[0])}`;
  } else {
    $("selectionInfo").textContent = `${indexes.length} selected`;
  }
}

// ---- The selection ----

// How many columns and rows a part has.
function sizeOf(part) {
  if (part === "x") return { cols: table.sizeX, rows: 1 };
  if (part === "y") return { cols: 1, rows: table.sizeY };
  return { cols: table.sizeX, rows: table.sizeY };
}

function valueOf(part, index) {
  if (part === "x") return table.x.labels[index];
  if (part === "y") return table.y.labels[index];
  return table.cells[index];
}

function canChange(part) {
  if (!table.editable) return false;
  if (part === "x") return table.x?.editable === true;
  if (part === "y") return table.y?.editable === true;
  return true;
}

function bounds() {
  return {
    left: Math.min(selection.startCol, selection.endCol),
    right: Math.max(selection.startCol, selection.endCol),
    top: Math.min(selection.startRow, selection.endRow),
    bottom: Math.max(selection.startRow, selection.endRow),
  };
}

function isSelected(part, col, row) {
  if (!selection || selection.part !== part) return false;
  const b = bounds();
  return col >= b.left && col <= b.right && row >= b.top && row <= b.bottom;
}

// The cell the keyboard is on: the corner of the selection that moves.
function isActive(part, col, row) {
  return selection?.part === part && selection.endCol === col && selection.endRow === row;
}

function selectionFits() {
  if (!selection) return false;
  if (selection.part === "x" && !table.x) return false;
  if (selection.part === "y" && !table.y) return false;
  const size = sizeOf(selection.part);
  return Math.max(selection.startCol, selection.endCol) < size.cols
    && Math.max(selection.startRow, selection.endRow) < size.rows;
}

function selectedIndexes() {
  const b = bounds();
  const indexes = [];
  for (let row = b.top; row <= b.bottom; row++) {
    for (let col = b.left; col <= b.right; col++) {
      indexes.push(indexIn(table, selection.part, col, row));
    }
  }
  return indexes;
}

function select(part, col, row, extend) {
  if (extend && selection?.part === part) {
    selection.endCol = col;
    selection.endRow = row;
  } else {
    selection = { part, startCol: col, startRow: row, endCol: col, endRow: row };
  }
  markSelection();
}

function moveBy(cols, rows, extend) {
  const size = sizeOf(selection.part);
  const col = Math.min(Math.max(selection.endCol + cols, 0), size.cols - 1);
  const row = Math.min(Math.max(selection.endRow + rows, 0), size.rows - 1);
  select(selection.part, col, row, extend);
  activeCell()?.scrollIntoView({ block: "nearest", inline: "nearest" });
}

function selectAll() {
  const size = sizeOf(selection.part);
  selection = { part: selection.part, startCol: 0, startRow: 0, endCol: size.cols - 1, endRow: size.rows - 1 };
  markSelection();
}

function activeCell() {
  return $("romGrid").querySelector(".active");
}

// ---- Changing values ----

// Sends a change for the selected values. Says so on the page, instead of sending, when the
// selection can't be changed.
function sendEdit(type, fields) {
  if (!table || !selection) return;
  if (!canChange(selection.part)) {
    sayWhyItCantChange();
    return;
  }
  const change = { table: table.name, part: selection.part, indexes: selectedIndexes(), ...fields };
  // A combined table's totals depend on its parts and typed values, so RomTrace checks they're
  // still the ones these cells were seen with.
  if (table.combined) change.combinedNumber = table.combinedNumber;
  sendChange(type, change);
}

// Whether the selected part can be copied into from the other ROM. A combined table's axes are
// its base table's, and can't be changed here; a copy of them is sent anyway, so RomTrace's
// answer can name the table to copy them in.
function canCopyInto(part) {
  if (table.combined && part !== "cells") return true;
  return canChange(part);
}

function sayWaitUntilFinished() {
  $("romStatus").textContent = "Wait until RomTrace has finished, then try again.";
}

function sayWhyItCantChange() {
  $("romStatus").textContent = selection.part === "cells"
    ? "This table can't be changed."
    : "This axis can't be changed.";
}

function step(amount, coarse) {
  sendEdit("rom.step", { amount, coarse });
}

// The number in the toolbar's box, or null (and a message) if it isn't one.
function toolbarNumber() {
  const number = numberOrSayWhy($("editValue").value);
  if (number === null) $("editValue").focus();
  return number;
}

// A text box over the active cell. Enter sets every selected value to what's typed.
function openEditor(startText) {
  closeValueBox();
  const cell = activeCell();
  if (busy || !cell || !canChange(selection.part)) return;
  openCellEditor($("romGrid"), cell, startText, text => sendEdit("rom.set", { value: text }));
}

// The small boxes that Ctrl+F, Ctrl+U and Ctrl+M open: what each asks for, and what it does
// with the number to the selected values. Setting takes the value as text; adding and
// multiplying take it as an amount.
const quickBoxKinds = {
  fill: { label: "Fill with:", send: number => sendEdit("rom.set", { value: String(number) }) },
  add: { label: "Add (− to subtract):", send: number => sendEdit("rom.add", { amount: number }) },
  multiply: { label: "Multiply by (1.1 is 10% more):", send: number => sendEdit("rom.multiply", { amount: number }) },
};

// A small box just below the active cell, asking for a number to do to every selected value.
function openQuickBox(kindName) {
  closeValueBox();
  const cell = activeCell();
  if (!cell) return;
  if (busy) {
    sayWaitUntilFinished();
    return;
  }
  if (!canChange(selection.part)) {
    sayWhyItCantChange();
    return;
  }
  const kind = quickBoxKinds[kindName];
  openNumberBox($("romGrid"), cell, kind.label, kind.send);
}

// ---- Copying from the ROM being compared with ----

// Copies the selected values, or the whole table, from the same table in the ROM being
// compared with. When the axes differ, it asks how to copy the cells; axis values are always
// copied exactly.
async function copyFromCompare(wholeTable) {
  const compare = table?.compare;
  if (!compare) return;
  if (!wholeTable && !selection) {
    $("romStatus").textContent = "Pick the cells to copy first.";
    return;
  }
  if (!wholeTable && !canCopyInto(selection.part)) {
    sayWhyItCantChange();
    return;
  }

  // Kept now: while the question below waits for the user, another tab can open another
  // table, or a change can draw this one again with another selection. A combined table's
  // totals depend on its parts and typed values, so RomTrace checks they're still the ones the
  // user chose to copy onto.
  const asked = { romNumber: table.romNumber, table: table.name, compareNumber: compareRomNumber() };
  if (table.combined) asked.combinedNumber = table.combinedNumber;
  const part = wholeTable ? null : selection.part;
  const indexes = wholeTable ? null : selectedIndexes();

  let interpolate = false;
  const copiesCells = wholeTable || part === "cells";
  if (copiesCells && table.kind !== "Switch" && (!compare.sameShape || !compare.sameAxes)) {
    const how = await askHowToCopy(compare, wholeTable, table.combined === true);
    if (how === "cancel") return;
    interpolate = how === "interpolate";
    if (table?.name !== asked.table || table?.romNumber !== asked.romNumber) {
      $("romStatus").textContent = "Another table was opened meanwhile, so nothing was copied.";
      return;
    }
  }

  // The same table of the same ROM as asked about, so sendChange's romNumber is the one kept.
  const fields = { table: asked.table, compareNumber: asked.compareNumber, interpolate };
  if (asked.combinedNumber !== undefined) fields.combinedNumber = asked.combinedNumber;
  if (wholeTable) {
    sendChange("rom.copyTableFromCompare", fields);
  } else {
    sendChange("rom.copyFromCompare", { ...fields, part, indexes });
  }
}

// ---- Copy and paste, as tab-separated text like Excel's ----

function selectionAsText() {
  const b = bounds();
  const lines = [];
  for (let row = b.top; row <= b.bottom; row++) {
    const values = [];
    for (let col = b.left; col <= b.right; col++) {
      values.push(valueOf(selection.part, indexIn(table, selection.part, col, row)));
    }
    lines.push(values.join("\t"));
  }
  return lines.join("\r\n");
}

// Text from Excel is rows on lines, with tabs between the values, and usually a line break at the end.
function textAsRows(text) {
  const lines = text.split(/\r?\n/);
  if (lines.at(-1) === "") lines.pop();
  return lines.map(line => line.split("\t"));
}

// The pasted values go with their top left at the selection's top left.
function pasteText(text) {
  const rows = textAsRows(text);
  if (rows.length === 0) return;
  const b = bounds();
  sendEdit("rom.paste", { rows, indexes: [indexIn(table, selection.part, b.left, b.top)] });
}

function gridHasFocus() {
  return table !== null && selection !== null && document.activeElement === $("romGrid");
}

// ---- The right-click menu ----

// What each of the menu's entries does to the selected values.
const cellMenuActions = {
  fill: () => openQuickBox("fill"),
  add: () => openQuickBox("add"),
  multiply: () => openQuickBox("multiply"),
  stepUp: () => step(1, false),
  stepDown: () => step(-1, false),
  copy: copyToClipboard,
  paste: pasteFromClipboard,
  copyFromCompare: () => copyFromCompare(false),
  copyTableFromCompare: () => copyFromCompare(true),
  undo: () => sendChange("rom.undo", {}),
  redo: () => sendChange("rom.redo", {}),
};

// The entries that change the selected values, greyed out when they can't be changed. Copying
// from the other ROM has its own check, below. Copying the whole table, undo and redo aren't
// about the selection: they're greyed out when their buttons above the table are.
const changingActions = ["fill", "add", "multiply", "stepUp", "stepDown", "paste"];

function onContextMenu(event) {
  if (!table || !selection || isInValueBox(event.target)) return;
  const clicked = event.target.closest("[data-part]");
  if (clicked) {
    event.preventDefault();
    const part = clicked.dataset.part;
    const col = Number(clicked.dataset.col);
    const row = Number(clicked.dataset.row);
    // A right-click outside the selection picks that cell instead, as in a spreadsheet.
    if (!isSelected(part, col, row)) select(part, col, row, false);
    openCellMenu(event.clientX, event.clientY);
  } else if (event.target === $("romGrid") && activeCell()) {
    // The menu key (or Shift+F10) opens it on the grid itself, as does a right-click on the space
    // around the cells: then it's for the active cell.
    event.preventDefault();
    const box = activeCell().getBoundingClientRect();
    openCellMenu(box.right, box.top);
  }
  // Anywhere else, like on an axis's name, the browser's own menu opens.
}

function openCellMenu(x, y) {
  const changeable = !busy && canChange(selection.part);
  for (const entry of $("cellMenu").querySelectorAll("[data-action]")) {
    entry.disabled = changingActions.includes(entry.dataset.action) && !changeable;
  }
  // Copying from the other ROM only while comparing, and only when the buttons above the table
  // for it can be used.
  $("cellMenuCompare").hidden = $("compareTools").hidden;
  const copyable = !busy && canCopyInto(selection.part);
  menuEntry("copyFromCompare").disabled = !copyable || $("copySelection").disabled || $("copySelection").hidden;
  menuEntry("copyTableFromCompare").disabled = $("copyTable").disabled;
  menuEntry("undo").disabled = $("romUndo").disabled;
  menuEntry("redo").disabled = $("romRedo").disabled;

  openPopupAt($("cellMenu"), x, y);
  // So the arrow keys and Enter work in it straight away.
  $("cellMenu").querySelector("button:not(:disabled)")?.focus();
}

function menuEntry(action) {
  return $("cellMenu").querySelector(`[data-action="${action}"]`);
}

// The menu can't use the browser's own copy and paste, so it asks for the clipboard. A browser
// can refuse; then Ctrl+C and Ctrl+V still work.
async function copyToClipboard() {
  try {
    await navigator.clipboard.writeText(selectionAsText());
  } catch {
    $("romStatus").textContent = "The browser wouldn't let the page copy. Use Ctrl+C.";
  }
}

async function pasteFromClipboard() {
  // Kept now: the browser can ask the user first, and another table can be opened or a
  // combined table's totals can change meanwhile.
  const asked = table;
  let text;
  try {
    text = await navigator.clipboard.readText();
  } catch {
    $("romStatus").textContent = "The browser wouldn't let the page paste. Use Ctrl+V.";
    return;
  }
  if (!isSameTable(table, asked) || table.combinedNumber !== asked.combinedNumber || !selection) {
    $("romStatus").textContent = "The table changed while the browser was asking, so nothing was pasted.";
    return;
  }
  pasteText(text);
}

function setUpCellMenu() {
  const menu = $("cellMenu");
  $("romGrid").addEventListener("contextmenu", onContextMenu);
  menu.addEventListener("click", event => {
    const entry = event.target.closest("[data-action]");
    if (!entry || entry.disabled) return;
    closePopup();
    // The table can have gone while the menu was open (another browser tab opened another ROM).
    if (!table || !selection) return;
    $("romGrid").focus(); // back where the keys work, and where the small boxes open
    cellMenuActions[entry.dataset.action]();
  });
  menu.addEventListener("keydown", event => {
    // Escape, or Tab out of it, goes back to the grid, so its keys work again. (The menu closes
    // as the focus leaves it.) Tab would otherwise go on to the bottom of the page.
    if (event.key === "Escape" || event.key === "Tab") {
      event.preventDefault();
      $("romGrid").focus();
      return;
    }
    if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
    event.preventDefault();
    // Up and down go round the entries that can be used: not greyed out, and not in a hidden
    // group (the copying from the other ROM, when there's none).
    const entries = [...menu.querySelectorAll("button")].filter(entry => !entry.disabled && !entry.closest("[hidden]"));
    if (entries.length === 0) return;
    let next;
    const here = entries.indexOf(document.activeElement);
    if (here === -1) {
      // Not on an entry yet: down goes to the first, up to the last.
      next = event.key === "ArrowDown" ? 0 : entries.length - 1;
    } else {
      next = event.key === "ArrowDown" ? here + 1 : here - 1;
    }
    entries[(next + entries.length) % entries.length].focus();
  });
  // A click on a line or a greyed-out entry would take the focus away from the menu, and close it.
  menu.addEventListener("mousedown", event => event.preventDefault());
  // Like other menus, it closes when the focus leaves it (Tab out of it, say).
  menu.addEventListener("focusout", event => {
    if (!menu.contains(event.relatedTarget)) closePopup(menu);
  });
}

// ---- Mouse and keyboard ----

function onMouseDown(event) {
  // A click in the text box moves the caret there. Selecting the cell would close the box,
  // losing what was typed.
  if (isInValueBox(event.target)) return;
  const cell = event.target.closest("[data-part]");
  if (!cell || !selection || event.button !== 0) return;
  event.preventDefault(); // no text selection while dragging
  // Select first, so that when the grid gets the focus the active cell is the one clicked,
  // which is already in view.
  select(cell.dataset.part, Number(cell.dataset.col), Number(cell.dataset.row), event.shiftKey);
  $("romGrid").focus();
  dragging = true;
}

function onMouseOver(event) {
  if (!dragging) return;
  const cell = event.target.closest("[data-part]");
  if (cell && cell.dataset.part === selection.part) {
    select(selection.part, Number(cell.dataset.col), Number(cell.dataset.row), true);
  }
}

function onKeyDown(event) {
  if (!table || !selection) return;
  const ctrl = event.ctrlKey || event.metaKey;
  const key = event.key;

  const arrows = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
  if (arrows[key]) {
    moveBy(arrows[key][0], arrows[key][1], event.shiftKey);
  } else if (ctrl && key.toLowerCase() === "z") {
    sendChange("rom.undo", {});
  } else if (ctrl && key.toLowerCase() === "y") {
    sendChange("rom.redo", {});
  } else if (ctrl && key.toLowerCase() === "a") {
    selectAll();
  } else if (ctrl && key.toLowerCase() === "f") {
    openQuickBox("fill");
  } else if (ctrl && key.toLowerCase() === "u") {
    openQuickBox("add");
  } else if (ctrl && key.toLowerCase() === "m") {
    openQuickBox("multiply");
  } else if (event.code === "NumpadAdd") {
    step(1, ctrl); // the number pad's + and -: Ctrl with them for the big step
  } else if (event.code === "NumpadSubtract") {
    step(-1, ctrl);
  } else if (!ctrl && (key === "+" || key === "=")) {
    // The other + and - keys, wherever the keyboard has them. Ctrl with them is left to the
    // browser, which zooms. ("=" is the + key without Shift on many keyboards.)
    step(1, false);
  } else if (!ctrl && key === "-") {
    // So - steps down rather than starting a negative number: type one with Ctrl+F or F2.
    step(-1, false);
  } else if (key === "Enter" && event.repeat) {
    // Still held down from picking this table, or from entering a value: it would open the box
    // over the cell.
  } else if (key === "Enter" || key === "F2") {
    openEditor(valueOf(selection.part, indexIn(table, selection.part, selection.endCol, selection.endRow)));
  } else if (!ctrl && /^[0-9.]$/.test(key)) {
    openEditor(key); // typing a number starts a new value
  } else {
    return; // not one of ours: let the browser have it (Ctrl+C and Ctrl+V among them)
  }
  event.preventDefault();
}

export function setUpRomGrid() {
  ignorePressesAcrossTables();
  const grid = $("romGrid");
  grid.addEventListener("mousedown", onMouseDown);
  grid.addEventListener("mouseover", onMouseOver);
  grid.addEventListener("dblclick", event => {
    // A double-click in the text box picks a word in it, as usual.
    if (isInValueBox(event.target)) return;
    if (event.target.closest("[data-part]") && selection) {
      openEditor(valueOf(selection.part, indexIn(table, selection.part, selection.endCol, selection.endRow)));
    }
  });
  grid.addEventListener("keydown", onKeyDown);
  // The active cell's coloured outline is what shows the grid has the focus, so bring it into
  // view when the grid gets the focus: it may have been scrolled away with the mouse.
  grid.addEventListener("focus", () => {
    activeCell()?.scrollIntoView({ block: "nearest", inline: "nearest" });
  });
  document.addEventListener("mouseup", () => { dragging = false; });

  // Copy and paste come to the whole page, so only take them while the grid has the focus.
  document.addEventListener("copy", event => {
    if (!gridHasFocus()) return;
    event.preventDefault();
    event.clipboardData.setData("text/plain", selectionAsText());
  });
  document.addEventListener("paste", event => {
    if (!gridHasFocus()) return;
    event.preventDefault();
    pasteText(event.clipboardData.getData("text/plain"));
  });
  setUpCellMenu();

  $("setCells").onclick = () => {
    const number = toolbarNumber();
    if (number !== null) sendEdit("rom.set", { value: String(number) });
  };
  $("addCells").onclick = () => {
    const number = toolbarNumber();
    if (number !== null) sendEdit("rom.add", { amount: number });
  };
  $("multiplyCells").onclick = () => {
    const number = toolbarNumber();
    if (number !== null) sendEdit("rom.multiply", { amount: number });
  };

  $("tableChangeCombined").onclick = () => {
    if (table?.recipe) openCombinedToChange(table.recipe, table.recipeKind, null);
  };
  $("tableRemoveCombined").onclick = () => {
    if (table?.combined) askToRemoveCombined(table.name, table.recipeKind);
  };

  $("copySelection").onclick = () => copyFromCompare(false);
  $("copyTable").onclick = () => copyFromCompare(true);
  setUpPopup($("tableAbout"), $("tableDescription"));
  setUpPopup($("viewButton"), $("viewMenu"));
  setUpPopup($("helpButton"), $("helpPanel"));
  $("compareView").onchange = showCompareWithSelection;
  setUpCompareScrolling();
  $("showGraphs").onchange = () => {
    if (!table || table.kind === "Switch") return;
    // Redrawing can leave the grid scrolled somewhere else, so it's put back where it was.
    const grid = $("romGrid");
    const scrollTop = grid.scrollTop;
    const scrollLeft = grid.scrollLeft;
    drawGrid();
    drawTrace(); // drawn afresh, the grid lost the trace
    showCompareWithSelection(); // the other ROM's table, if shown, has graphs too
    grid.scrollTop = scrollTop;
    grid.scrollLeft = scrollLeft;
  };
}
