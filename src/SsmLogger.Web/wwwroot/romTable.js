// The ROM tab's right side: the open table as a grid, with its axes, and the ways to change it.
//
// From SsmLogger: { type: "romTable", romNumber, name, kind, category, description, units,
// editable, sizeX, sizeY, x, y, cells, cellValues, cellColours, changed, states, state, fineIncrement,
// coarseIncrement, compare, combined, iam }. An axis is { name, units, labels, colours, editable, logParam }.
// compare is the same table in the ROM being compared with (see romCompare.js).
// combined is true for a table worked out from others (base + advance × IAM); then iam is the
// IAM used, which the user can change. Its cells are changed like any others; SsmLogger
// changes the base for them.
//
// The grid itself is drawn by romGridDrawing.js; this file puts it on the page, and handles
// picking and changing values.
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
import { showCompare, askHowToCopy, compareRomNumber } from "./romCompare.js";
import { watchGraphs, stopWatchingGraphs } from "./romGraph.js";
import { makeGrid, makeSwitchStates, indexIn } from "./romGridDrawing.js";
import { placeInGrid } from "./gridGeometry.js";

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
  // Graphs and the heat map are for a grid of values, not a switch's buttons.
  $("tableViewTools").hidden = isSwitch;
  $("iamTools").hidden = !table.combined;
  // Not while the user is typing a new one in it.
  if (table.combined && document.activeElement !== $("iamValue")) {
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
  $("tableViewTools").hidden = true;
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
  watchGraphs(grid, table);
  markSelection();
}

function drawSwitch() {
  const states = makeSwitchStates(table, state => sendChange("rom.setSwitch", { table: table.name, state }));
  $("romGrid").replaceChildren(states);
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
  const grid = $("romGrid");
  const cellEdge = cell.getBoundingClientRect();
  const corner = placeInGrid(grid, cellEdge.left, cellEdge.bottom);
  const top = corner.y;
  let left = corner.x;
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
    openEditor(valueOf(selection.part, indexIn(table, selection.part, selection.endCol, selection.endRow)));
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
      openEditor(valueOf(selection.part, indexIn(table, selection.part, selection.endCol, selection.endRow)));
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
    sendEdit("rom.paste", { rows, indexes: [indexIn(table, selection.part, b.left, b.top)] });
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
