// The ROM tab's right side: the open table as a grid, with its axes, and the ways to change it.
//
// From SsmLogger: { type: "romTable", romNumber, name, kind, category, description, units,
// editable, sizeX, sizeY, x, y, cells, cellValues, cellColours, changed, states, state, fineIncrement,
// coarseIncrement, compare, iam }. An axis is { name, units, labels, colours, editable, logParam }.
// compare is the same table in the ROM being compared with (see romCompare.js).
// iam is null, except for a combined table (base + advance × IAM): then it's the IAM used, which
// the user can change. Its cells are changed like any others; SsmLogger changes the base for them.
//
// Each number is drawn in its colour, from blue (the table's lowest) to red (its highest).
//
// Every change sends the table's romNumber, so SsmLogger can refuse it if another ROM has
// been opened since.
//
// The grid has three parts: "cells", "x" (the axis across the top) and "y" (the axis down the
// side). A selection is a rectangle inside one part. Each value in a part has an index,
// counting row by row: in the cells, (col, row) is row * sizeX + col. That's how SsmLogger
// counts them too.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { startTrace, drawTrace } from "./romTrace.js";
import { showCompare, askHowToCopy, compareRomNumber, valueKey } from "./romCompare.js";
import { makeGraphCell, watchGraphs, stopWatchingGraphs } from "./romGraph.js";

let table = null;        // the last romTable message, or null when no table is shown
let selection = null;    // { part, startCol, startRow, endCol, endRow }: start is where it began
let dragging = false;    // the mouse button is down, picking cells
let editor = null;       // the text box for typing a value into a cell, while it's open
let quickBox = null;     // the small box for Ctrl+F, Ctrl+U or Ctrl+M, while it's open
let busy = false;        // SsmLogger is opening a ROM, or waiting in an Open or Save As window

// While SsmLogger is busy, the table stays on show but can't be changed: a change would only
// be made after the busy command, which may have opened another ROM.
export function setRomTableBusy(isBusy) {
  busy = isBusy;
  if (busy) {
    closeEditor();
    closeQuickBox();
  }
}

// Sends a command that changes the ROM, unless SsmLogger is busy.
function sendChange(type, fields) {
  if (busy) {
    sayWaitUntilFinished();
    return;
  }
  send(type, { romNumber: table.romNumber, ...fields });
}

export function renderRomTable(message) {
  // Another ROM can have a table of the same name, so the ROM must match too.
  const sameTable = table?.romNumber === message.romNumber && table?.name === message.name;
  table = message;
  closeEditor();
  closeQuickBox();

  $("tableTitle").textContent = table.name;
  $("tableInfo").textContent = describeTable();
  $("tableDescription").textContent = table.description;
  $("tableDescription").hidden = table.description === "";

  const isSwitch = table.kind === "Switch";
  $("editTools").hidden = isSwitch || !table.editable;
  $("gridHelp").hidden = isSwitch || !table.editable;
  $("iamTools").hidden = table.iam === null;
  // Not while the user is typing a new one in it.
  if (table.iam !== null && document.activeElement !== $("iamValue")) {
    $("iamValue").value = String(table.iam);
  }
  // The axes' names are in the grid; this says what the values themselves are.
  $("valuesCaption").textContent = !isSwitch && table.units ? `Values: ${table.units}.` : "";

  // A table just opened: ask the logger to tick what its axes follow, so it can show where
  // the car is.
  if (!sameTable) {
    send("tickForTable", { table: `${table.romNumber}/${table.name}`, values: valuesToFollow() });
    // A switch has no cells for the car to be in.
    startTrace(isSwitch ? "" : `${table.romNumber}/${table.name}`, table.sizeX);
  }

  // Keep what was selected when the same table comes back after a change.
  if (!sameTable || !selectionFits()) {
    selection = isSwitch ? null : { part: "cells", startCol: 0, startRow: 0, endCol: 0, endRow: 0 };
  }

  if (isSwitch) {
    drawSwitch();
  } else {
    drawGrid();
    drawTrace();
  }
  showSelectionInfo();
  showCompare(table);
}

export function clearRomTable() {
  // Drop what a closed table was still waiting to have ticked.
  if (table !== null) send("tickForTable", { values: [] });
  table = null;
  selection = null;
  closeEditor();
  closeQuickBox();
  $("tableTitle").textContent = "No table open";
  $("tableInfo").textContent = "";
  $("tableDescription").textContent = "";
  $("valuesCaption").textContent = "";
  $("editTools").hidden = true;
  $("gridHelp").hidden = true;
  $("iamTools").hidden = true;
  $("selectionInfo").textContent = "";
  $("romGrid").replaceChildren();
  stopWatchingGraphs();
  setGridTabStop(false);
  startTrace("", 0);
  showCompare(null);
}

function describeTable() {
  let text = table.kind === "Switch" ? "Switch" : `${table.kind} · ${table.sizeX} × ${table.sizeY}`;
  if (table.category) text += ` · ${table.category}`;
  if (!table.editable) text += " · can't be changed";
  return text;
}

// The logged values the axes follow: { id, name, units } for each axis that says which.
function valuesToFollow() {
  const values = [];
  for (const axis of [table.x, table.y]) {
    if (axis?.logParam) values.push({ id: axis.logParam, name: axis.name, units: axis.units });
  }
  return values;
}

// e.g. "Engine Speed (rpm)". Some definitions give an axis no name: then just its units.
function nameWithUnits(axis) {
  if (!axis.name) return axis.units;
  return axis.units ? `${axis.name} (${axis.units})` : axis.name;
}

// ---- Drawing ----

// Tab stops at the grid only when it has cells to move around and type into. -1 still lets
// a click give it the focus.
function setGridTabStop(hasCells) {
  $("romGrid").tabIndex = hasCells ? 0 : -1;
}

function drawGrid() {
  setGridTabStop(true);
  // What each marked value was in the file, and what the ROM being compared with has there.
  const marks = { changed: new Map(), differs: new Map() };
  for (const value of table.changed) {
    marks.changed.set(valueKey(value.part, value.index), value.original);
  }
  for (const value of table.compare?.different ?? []) {
    marks.differs.set(valueKey(value.part, value.index), value.theirs);
  }

  const grid = document.createElement("table");
  grid.className = "rom-grid";
  // Without a side axis there's no column for its name, so the grid is moved in by the same
  // amount: with no graph to the left, every table then starts the same distance from the left.
  if (!table.y) grid.classList.add("no-side-axis");

  // A line across the columns needs more than one column, and a line down the rows more than
  // one row.
  const showGraphs = $("showGraphs").checked;
  const rowGraph = showGraphs && table.sizeX > 1;
  const columnGraph = showGraphs && table.sizeY > 1;

  // Before the values, the grid can have: the graph of the columns, then (with a side axis) the
  // side axis's name, written sideways, then its labels. Rows above the values leave those
  // columns blank.
  const head = document.createElement("thead");
  const blankColumns = (columnGraph ? 1 : 0) + (table.y ? 2 : 0);

  if (rowGraph) {
    const graphRow = document.createElement("tr");
    if (blankColumns > 0) graphRow.append(blankHeadCell(blankColumns));
    graphRow.append(makeGraphCell("th", "rows", table.sizeX));
    head.append(graphRow);
  }

  if (table.x) {
    // The top axis's name, in a row of its own above its labels.
    const nameRow = document.createElement("tr");
    if (blankColumns > 0) nameRow.append(blankHeadCell(blankColumns));
    nameRow.append(makeAxisName(table.x, "top", table.sizeX));
    head.append(nameRow);

    const labelRow = document.createElement("tr");
    if (columnGraph) labelRow.append(blankHeadCell(1)); // above the graph
    if (table.y) {
      const corner = document.createElement("th");
      corner.className = "corner"; // above the side axis's labels
      labelRow.append(blankHeadCell(1), corner); // the blank is above the side axis's name
    }
    table.x.labels.forEach((label, col) => {
      labelRow.append(makeCell("th", "x", col, 0, label, table.x.colours[col], marks));
    });
    head.append(labelRow);
  }
  if (head.children.length > 0) grid.append(head);

  const body = document.createElement("tbody");
  for (let row = 0; row < table.sizeY; row++) {
    const tr = document.createElement("tr");
    // The graph of the columns is one tall cell, next to every row.
    if (columnGraph && row === 0) tr.append(makeGraphCell("td", "columns", table.sizeY));
    // The side axis's name is one tall cell, next to all of its labels.
    if (table.y && row === 0) tr.append(makeAxisName(table.y, "side", table.sizeY));
    if (table.y) tr.append(makeCell("th", "y", 0, row, table.y.labels[row], table.y.colours[row], marks));
    for (let col = 0; col < table.sizeX; col++) {
      const index = row * table.sizeX + col;
      tr.append(makeCell("td", "cells", col, row, table.cells[index], table.cellColours[index], marks));
    }
    body.append(tr);
  }
  grid.append(body);

  $("romGrid").replaceChildren(grid);
  watchGraphs(grid, table);
  markSelection();
}

// An empty header cell, over the columns in front of the values.
function blankHeadCell(colSpan) {
  const blank = document.createElement("th");
  blank.className = "axis-name";
  blank.colSpan = colSpan;
  return blank;
}

// An axis's name and units, as a header cell as long as the axis: across the top, or down
// the side.
function makeAxisName(axis, where, length) {
  const cell = document.createElement("th");
  cell.className = `axis-name ${where}`;
  // The text is in a span of its own, so the stylesheet can place it apart from the cell:
  // kept in view on a wide table, or cut short down the side of a short one.
  const text = document.createElement("span");
  text.textContent = nameWithUnits(axis);
  cell.append(text);
  cell.title = text.textContent; // the whole name, when it's cut short
  if (where === "top") {
    cell.colSpan = length;
  } else {
    cell.rowSpan = length;
  }
  return cell;
}

// colour is like "#60a5fa", or "" or undefined for none (an axis with fixed labels, say).
// marks is what drawGrid made.
function makeCell(tag, part, col, row, text, colour, marks) {
  const cell = document.createElement(tag);
  cell.textContent = text;
  cell.dataset.part = part;
  cell.dataset.col = col;
  cell.dataset.row = row;
  if (part !== "cells") cell.classList.add("axis");
  // With no side axis, the first cell of each row is the table's left edge.
  if (!table.y && col === 0) cell.classList.add("first-in-row");
  if (colour) {
    // Set as a CSS variable rather than as the colour itself, so the stylesheet can still
    // show picked cells in plain text.
    cell.style.setProperty("--value-colour", colour);
    cell.classList.add("coloured");
  }

  // Shown when the mouse is over the value.
  const notes = [];
  const key = valueKey(part, indexOf(part, col, row));
  const original = marks.changed.get(key);
  if (original !== undefined) {
    cell.classList.add("changed");
    notes.push(`Was ${original}`);
  }
  const theirs = marks.differs.get(key);
  if (theirs !== undefined) {
    cell.classList.add("differs");
    notes.push(`${table.compare.file} has ${theirs}`);
  }
  if (notes.length > 0) cell.title = notes.join(". ");
  return cell;
}

// A switch is on or off (or one of a few states): one radio button for each.
function drawSwitch() {
  const list = document.createElement("div");
  list.className = "switch-states";
  for (const state of table.states) {
    const input = document.createElement("input");
    input.type = "radio";
    input.name = "switchState";
    input.checked = state === table.state;
    input.disabled = !table.editable;
    input.onchange = () => sendChange("rom.setSwitch", { table: table.name, state });
    const label = document.createElement("label");
    label.append(input, " ", state);
    list.append(label);
  }
  if (table.state === null) {
    const note = document.createElement("p");
    note.className = "muted";
    note.textContent = "Its bytes in this ROM match none of these.";
    list.append(note);
  }
  $("romGrid").replaceChildren(list);
  stopWatchingGraphs();
  setGridTabStop(false);
}

function markSelection() {
  for (const cell of $("romGrid").querySelectorAll("[data-part]")) {
    const col = Number(cell.dataset.col);
    const row = Number(cell.dataset.row);
    cell.classList.toggle("selected", isSelected(cell.dataset.part, col, row));
    cell.classList.toggle("active", isActive(cell.dataset.part, col, row));
  }
  showSelectionInfo();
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

function indexOf(part, col, row) {
  return row * sizeOf(part).cols + col;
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
      indexes.push(indexOf(selection.part, col, row));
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
  sendChange(type, { table: table.name, part: selection.part, indexes: selectedIndexes(), ...fields });
}

function sayWaitUntilFinished() {
  $("romStatus").textContent = "Wait until SsmLogger has finished, then try again.";
}

function sayWhyItCantChange() {
  $("romStatus").textContent = selection.part === "cells"
    ? "This table can't be changed."
    : "This axis can't be changed.";
}

function step(amount, coarse) {
  sendEdit("rom.step", { amount, coarse });
}

// The number in some text, or null (and a message on the page) if it isn't one. Infinity and
// numbers too big to store count as not a number.
function numberIn(text) {
  const trimmed = text.trim();
  const number = Number(trimmed);
  if (trimmed === "") {
    $("romStatus").textContent = "Type a number first.";
    return null;
  }
  if (!Number.isFinite(number)) {
    $("romStatus").textContent = `"${trimmed}" isn't a number.`;
    return null;
  }
  return number;
}

// The number in the toolbar's box, or null (and a message) if it isn't one.
function toolbarNumber() {
  const number = numberIn($("editValue").value);
  if (number === null) $("editValue").focus();
  return number;
}

// A text box over the active cell. Enter sets every selected value to what's typed; Escape,
// or clicking away, leaves them as they were.
function openEditor(startText) {
  closeEditor(); // only ever one
  const cell = activeCell();
  if (busy || !cell || !canChange(selection.part)) return;

  editor = document.createElement("input");
  editor.type = "text";
  editor.inputMode = "decimal";
  editor.className = "cell-editor";
  editor.value = startText;
  editor.setAttribute("aria-label", "New value");
  editor.onkeydown = event => {
    event.stopPropagation(); // these keys are for the text box, not the grid
    if (event.key === "Enter") {
      const text = editor.value.trim();
      closeEditor();
      if (text !== "") sendEdit("rom.set", { value: text });
      $("romGrid").focus();
    } else if (event.key === "Escape") {
      closeEditor();
      $("romGrid").focus();
    }
  };
  editor.onblur = () => closeEditor();
  cell.append(editor);
  editor.focus();
  editor.setSelectionRange(editor.value.length, editor.value.length);
}

function closeEditor() {
  if (!editor) return;
  const closing = editor;
  editor = null; // first, because removing it fires blur, which comes back here
  closing.remove();
}

// The small boxes that Ctrl+F, Ctrl+U and Ctrl+M open: what each asks for, and the command it
// sends for the selected values.
const quickBoxKinds = {
  fill: { label: "Fill with:", type: "rom.set" },
  add: { label: "Add (− to subtract):", type: "rom.add" },
  multiply: { label: "Multiply by % (105 is 5% more):", type: "rom.multiply" },
};

// Sends a quick box's command. Setting takes the value as text; adding and multiplying take
// it as an amount.
function sendQuickBoxChange(type, number) {
  if (type === "rom.set") {
    sendEdit(type, { value: String(number) });
  } else {
    sendEdit(type, { amount: number });
  }
}

// A small box just below the active cell, asking for a number. Enter does it to every selected
// value; Escape, or clicking away, closes it without changing anything.
function openQuickBox(kindName) {
  closeEditor();
  closeQuickBox(); // only ever one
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

  const input = document.createElement("input");
  input.type = "text";
  input.inputMode = "decimal";
  input.onkeydown = event => {
    event.stopPropagation(); // these keys are for the box, not the grid
    if (event.key === "Enter") {
      const number = numberIn(input.value);
      if (number === null) return; // the box stays open, to put it right
      closeQuickBox();
      sendQuickBoxChange(kind.type, number);
      $("romGrid").focus();
    } else if (event.key === "Escape") {
      closeQuickBox();
      $("romGrid").focus();
    }
  };
  input.onblur = () => closeQuickBox();

  // The label wraps the input, so it's what a screen reader says for it.
  const label = document.createElement("label");
  label.append(kind.label, " ", input);
  quickBox = document.createElement("div");
  quickBox.className = "quick-box";
  quickBox.append(label);
  // A click on the label or the box's edge would otherwise take the focus out of the input,
  // and losing the focus closes the box.
  quickBox.onmousedown = event => {
    if (event.target !== input) event.preventDefault();
  };

  // Placed in the grid's scrolling area, below the active cell, so it scrolls with the values.
  // Positions inside the grid are measured from inside its border, hence clientTop and clientLeft.
  const grid = $("romGrid");
  const gridEdge = grid.getBoundingClientRect();
  const cellEdge = cell.getBoundingClientRect();
  const top = cellEdge.bottom - gridEdge.top - grid.clientTop + grid.scrollTop;
  let left = cellEdge.left - gridEdge.left - grid.clientLeft + grid.scrollLeft;
  quickBox.style.top = `${top}px`;
  grid.append(quickBox);
  // Near the right edge, moved left so it doesn't stick out past the values.
  const furthestLeft = grid.scrollWidth - quickBox.offsetWidth;
  if (left > furthestLeft) left = Math.max(furthestLeft, 0);
  quickBox.style.left = `${left}px`;
  input.focus();
}

function closeQuickBox() {
  if (!quickBox) return;
  const closing = quickBox;
  quickBox = null; // first, because removing it fires blur, which comes back here
  closing.remove();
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
  if (!wholeTable && !canChange(selection.part)) {
    sayWhyItCantChange();
    return;
  }

  // Kept now: while the question below waits for the user, another tab can open another
  // table, or a change can draw this one again with another selection.
  const asked = { romNumber: table.romNumber, table: table.name, compareNumber: compareRomNumber() };
  const part = wholeTable ? null : selection.part;
  const indexes = wholeTable ? null : selectedIndexes();

  let interpolate = false;
  const copiesCells = wholeTable || part === "cells";
  if (copiesCells && table.kind !== "Switch" && (!compare.sameShape || !compare.sameAxes)) {
    const how = await askHowToCopy(compare, wholeTable);
    if (how === "cancel") return;
    interpolate = how === "interpolate";
    if (table?.name !== asked.table || table?.romNumber !== asked.romNumber) {
      $("romStatus").textContent = "Another table was opened meanwhile, so nothing was copied.";
      return;
    }
  }

  // The same table of the same ROM as asked about, so sendChange's romNumber is the one kept.
  const fields = { table: asked.table, compareNumber: asked.compareNumber, interpolate };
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
      values.push(valueOf(selection.part, indexOf(selection.part, col, row)));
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

function gridHasFocus() {
  return table !== null && selection !== null && document.activeElement === $("romGrid");
}

// ---- Mouse and keyboard ----

function onMouseDown(event) {
  // A click in the text box moves the caret there. Selecting the cell would close the box,
  // losing what was typed.
  if (editor && event.target === editor) return;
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
  } else if (key === "Enter" || key === "F2") {
    openEditor(valueOf(selection.part, indexOf(selection.part, selection.endCol, selection.endRow)));
  } else if (!ctrl && /^[0-9.]$/.test(key)) {
    openEditor(key); // typing a number starts a new value
  } else {
    return; // not one of ours: let the browser have it (Ctrl+C and Ctrl+V among them)
  }
  event.preventDefault();
}

export function setUpRomGrid() {
  const grid = $("romGrid");
  grid.addEventListener("mousedown", onMouseDown);
  grid.addEventListener("mouseover", onMouseOver);
  grid.addEventListener("dblclick", event => {
    // A double-click in the text box picks a word in it, as usual.
    if (editor && event.target === editor) return;
    if (event.target.closest("[data-part]") && selection) {
      openEditor(valueOf(selection.part, indexOf(selection.part, selection.endCol, selection.endRow)));
    }
  });
  grid.addEventListener("keydown", onKeyDown);
  // The active cell's blue outline is what shows the grid has the focus, so bring it into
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
    const rows = textAsRows(event.clipboardData.getData("text/plain"));
    if (rows.length === 0) return;
    // The pasted values go with their top left at the selection's top left.
    const b = bounds();
    sendEdit("rom.paste", { rows, indexes: [indexOf(selection.part, b.left, b.top)] });
  });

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

  $("setIam").onclick = () => {
    const number = numberIn($("iamValue").value);
    if (number !== null) sendChange("rom.setIam", { amount: number });
  };
  $("iamValue").addEventListener("keydown", event => {
    if (event.key === "Enter") $("setIam").click();
  });

  $("copySelection").onclick = () => copyFromCompare(false);
  $("copyTable").onclick = () => copyFromCompare(true);
  $("sideBySide").onchange = () => showCompare(table);
  $("showGraphs").onchange = () => {
    if (!table || table.kind === "Switch") return;
    // Redrawing can leave the grid scrolled somewhere else, so it's put back where it was.
    const grid = $("romGrid");
    const scrollTop = grid.scrollTop;
    const scrollLeft = grid.scrollLeft;
    drawGrid();
    drawTrace(); // drawn afresh, the grid lost the trace
    grid.scrollTop = scrollTop;
    grid.scrollLeft = scrollLeft;
  };
}
