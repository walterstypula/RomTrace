// Drawing a table: the grid of its values with its axes and graphs, or a switch's buttons. The
// open table is drawn this way, and so is the same table in the ROM being compared with. Each
// function makes the elements from a romTable message and returns them; it doesn't put them on
// the page, and knows nothing of what's selected.
//
// Every value in the grid has data-part ("cells", "x" or "y"), data-col and data-row, so the
// code that picks and changes values can find it.

import { makeElement } from "./dom.js";
import { makeGraphCell } from "./romGraph.js";

// Names one value of a table, to look it up in a Map or Set: "cells:4" is the fifth cell.
export function valueKey(part, index) {
  return `${part}:${index}`;
}

// A value's index in its part, counting row by row: in the cells, (col, row) is
// row * sizeX + col. Each axis is a single row (across the top) or column (down the side).
export function indexIn(table, part, col, row) {
  if (part === "cells") return row * table.sizeX + col;
  if (part === "x") return col;
  return row;
}

// One value of a table, as it's shown.
export function valueAt(table, part, index) {
  if (part === "x") return table.x.labels[index];
  if (part === "y") return table.y.labels[index];
  return table.cells[index];
}

// The grid of a table's values, with graphs above and to the left when showGraphs is on.
export function makeGrid(table, showGraphs) {
  // What each marked value was in the file, what the ROM being compared with has there, and who
  // changed it last, if that wasn't the user.
  const marks = { changed: new Map(), differs: new Map(), changedBy: new Map() };
  for (const value of table.changed) {
    marks.changed.set(valueKey(value.part, value.index), value.original);
  }
  for (const value of table.compare?.different ?? []) {
    marks.differs.set(valueKey(value.part, value.index), value.theirs);
  }
  // The other ROM's table has none, as it's only looked at.
  for (const value of table.changedBy ?? []) {
    marks.changedBy.set(valueKey(value.part, value.index), value.name);
  }

  const grid = makeElement("table", "rom-grid");
  // Without a side axis there's no column for its name, so the grid is moved in by the same
  // amount: with no graph to the left, every table then starts the same distance from the left.
  if (!table.y) grid.classList.add("no-side-axis");

  // A line across the columns needs more than one column, and a line down the rows more than
  // one row.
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
      labelRow.append(makeCell(table, "th", "x", col, 0, label, table.x.colours[col], marks));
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
    if (table.y) tr.append(makeCell(table, "th", "y", 0, row, table.y.labels[row], table.y.colours[row], marks));
    for (let col = 0; col < table.sizeX; col++) {
      const index = row * table.sizeX + col;
      tr.append(makeCell(table, "td", "cells", col, row, table.cells[index], table.cellColours[index], marks));
    }
    body.append(tr);
  }
  grid.append(body);
  return grid;
}

// A switch is on or off (or one of a few states): one radio button for each. onPick is called
// with the state the user picks, and gives true if the change was sent.
export function makeSwitchStates(table, onPick) {
  const list = makeElement("div", "switch-states");
  for (const state of table.states) {
    const input = document.createElement("input");
    input.type = "radio";
    input.name = "switchState";
    input.value = state;
    input.checked = state === table.state;
    input.disabled = !table.editable;
    input.onchange = () => {
      if (onPick(state)) return;
      // Not sent, so no new table comes to put the buttons right: show the ROM's state again.
      for (const button of list.querySelectorAll("input")) {
        button.checked = button.value === table.state;
      }
    };
    const label = document.createElement("label");
    label.append(input, " ", state);
    list.append(label);
  }
  if (table.state === null) {
    list.append(makeElement("p", "muted", "Its bytes in this ROM match none of these."));
  }
  return list;
}

// An empty header cell, over the columns in front of the values.
function blankHeadCell(colSpan) {
  const blank = makeElement("th", "axis-name");
  blank.colSpan = colSpan;
  return blank;
}

// An axis's name and units, as a header cell as long as the axis: across the top, or down
// the side.
function makeAxisName(axis, where, length) {
  const cell = makeElement("th", `axis-name ${where}`);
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

// e.g. "Engine Speed (rpm)". Some definitions give an axis no name: then just its units.
function nameWithUnits(axis) {
  if (!axis.name) return axis.units;
  return axis.units ? `${axis.name} (${axis.units})` : axis.name;
}

// colour is like "#60a5fa", or "" or undefined for none (an axis with fixed labels, say).
// marks is what makeGrid made.
function makeCell(table, tag, part, col, row, text, colour, marks) {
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

  // Shown when the mouse is over the value: for a combined table's cell, how its total is made
  // first, then what it was, who changed it and what the other ROM has.
  const index = indexIn(table, part, col, row);
  const notes = [];
  const key = valueKey(part, index);
  const original = marks.changed.get(key);
  if (original !== undefined) {
    cell.classList.add("changed");
    notes.push(`Was ${original}`);
  }
  const changedBy = marks.changedBy.get(key);
  if (changedBy !== undefined) {
    cell.classList.add("changed-by-other");
    notes.push(`Changed by ${changedBy}`);
  }
  const theirs = marks.differs.get(key);
  if (theirs !== undefined) {
    cell.classList.add("differs");
    notes.push(`${table.compare.file} has ${theirs}`);
  }
  const hover = [];
  const breakdown = part === "cells" ? table.breakdown?.[index] : undefined;
  if (breakdown) hover.push(breakdown);
  if (notes.length > 0) hover.push(notes.join(". "));
  // The breakdown is several lines, so a blank line keeps it apart from the rest.
  if (hover.length > 0) cell.title = hover.join("\n\n");
  return cell;
}
