// The trace on the ROM table, from live values or a log being replayed: where the car is
// now, where it has been in the last half minute (a line that fades), and how often it has
// been in each cell (the heat map). Below the table, the latest values.
//
// From SsmLogger, for every row of values while a table is shown:
//   { type: "romTrace", romNumber, table, position, hits, values }
// position is { x, y, column, row }, or null when the row doesn't say where the car is. x and y
// are places counted in cells: 1.5 is halfway between the second column and the third. column
// and row are the nearest cell. hits counts the rows that fell in each cell, row by row like
// the cells. values are { id, name, units, text, number }, the table's axes first.

import { $ } from "./dom.js";
import { send } from "./connection.js";

const fadeSeconds = 30;         // how long the line stays, fading as it goes
const pointsApart = 200;        // milliseconds between points kept on the line, so it stays quick to draw
const svgNamespace = "http://www.w3.org/2000/svg";

let tracedTable = "";           // "romNumber/name" of the table shown, or "" when there's nothing to trace
let columns = 0;                // how many columns it has
let trail = [];                 // { x, y, time }: where the car has been, oldest first
let lastTrace = null;           // the latest romTrace message for the table shown
let lastTraceTime = 0;          // when it came, from Date.now()

// A new table is shown: forget the last one's trace. key is "romNumber/name", or "" for a
// switch or no table, which have nothing to trace.
export function startTrace(key, columnCount) {
  tracedTable = key;
  columns = columnCount;
  trail = [];
  lastTrace = null;
  $("traceTools").hidden = key === "";
  $("traceValues").replaceChildren();
}

// The car has jumped somewhere else (a replay opened or closed, or the user moved the slider),
// so the line starts again from where it is next.
export function clearTrail() {
  trail = [];
  $("romGrid").querySelector(".trace-line")?.remove();
}

export function showTrace(message) {
  // A row read just before another table was opened can arrive just after.
  if (`${message.romNumber}/${message.table}` !== tracedTable) return;

  lastTrace = message;
  lastTraceTime = Date.now();
  if (message.position) addToTrail(message.position);
  drawTrace();
  showValues(message.values);
}

// Draws the trace over the grid again. The grid is drawn afresh after every change, which
// takes the trace with it, so this runs after that too.
export function drawTrace() {
  if (!lastTrace) return;
  markCurrentCell();
  paintHeatMap();
  drawTrail();
}

function addToTrail(position) {
  const point = { x: position.x, y: position.y, time: Date.now() };
  const beforeLast = trail[trail.length - 2];
  // Points come many times a second. Close together, the newest replaces the last one, so
  // the line still ends where the car is.
  if (beforeLast && point.time - beforeLast.time < pointsApart) {
    trail[trail.length - 1] = point;
  } else {
    trail.push(point);
  }
}

function cellAt(column, row) {
  return $("romGrid").querySelector(`td[data-col="${column}"][data-row="${row}"]`);
}

// A light ring around the cell nearest to where the car is.
function markCurrentCell() {
  for (const cell of $("romGrid").querySelectorAll("td.trace-cell")) {
    cell.classList.remove("trace-cell");
  }
  const position = lastTrace.position;
  if (!position) return;
  cellAt(position.column, position.row)?.classList.add("trace-cell");
}

// Each cell is tinted by how often the car has been in it: the most visited one the most.
function paintHeatMap() {
  const show = $("heatMap").checked;
  const most = Math.max(1, ...lastTrace.hits);
  for (const cell of $("romGrid").querySelectorAll('td[data-part="cells"]')) {
    const hits = lastTrace.hits[Number(cell.dataset.row) * columns + Number(cell.dataset.col)] ?? 0;
    if (show && hits > 0) {
      cell.style.setProperty("--heat", hits / most);
      cell.classList.add("heat");
    } else {
      cell.classList.remove("heat");
    }
  }
}

// The line through where the car has been, each piece fainter the older it is.
function drawTrail() {
  const grid = $("romGrid");
  grid.querySelector(".trace-line")?.remove();

  const oldest = Date.now() - fadeSeconds * 1000;
  trail = trail.filter((point) => point.time >= oldest);
  if (trail.length < 2) return;

  const svg = document.createElementNS(svgNamespace, "svg");
  svg.classList.add("trace-line");
  svg.setAttribute("width", grid.scrollWidth);
  svg.setAttribute("height", grid.scrollHeight);

  let from = pixelsAt(trail[0]);
  for (let i = 1; i < trail.length; i++) {
    const to = pixelsAt(trail[i]);
    const line = document.createElementNS(svgNamespace, "line");
    line.setAttribute("x1", from.x);
    line.setAttribute("y1", from.y);
    line.setAttribute("x2", to.x);
    line.setAttribute("y2", to.y);
    line.setAttribute("opacity", (trail[i].time - oldest) / (fadeSeconds * 1000));
    svg.append(line);
    from = to;
  }
  grid.append(svg);
}

// A place counted in cells, in pixels from the top left of everything the grid scrolls:
// between the middles of the cells on either side of it.
function pixelsAt(point) {
  const column = Math.floor(point.x);
  const row = Math.floor(point.y);
  const cell = cellAt(column, row);
  const start = middleOf(cell);
  // On the last column (or row) there's no next one, and nothing to go between.
  const across = middleOf(cellAt(column + 1, row) ?? cell);
  const down = middleOf(cellAt(column, row + 1) ?? cell);
  return {
    x: start.x + (point.x - column) * (across.x - start.x),
    y: start.y + (point.y - row) * (down.y - start.y),
  };
}

function middleOf(cell) {
  const grid = $("romGrid");
  const gridBox = grid.getBoundingClientRect();
  const box = cell.getBoundingClientRect();
  return {
    x: box.left + box.width / 2 - gridBox.left - grid.clientLeft + grid.scrollLeft,
    y: box.top + box.height / 2 - gridBox.top - grid.clientTop + grid.scrollTop,
  };
}

// The latest values, in a row below the table.
function showValues(values) {
  const shown = [];
  for (const value of values) {
    const item = document.createElement("span");
    const name = document.createElement("span");
    name.className = "muted";
    name.textContent = value.name;
    const units = document.createElement("span");
    units.className = "unit";
    units.textContent = value.units;
    item.append(name, ` ${value.text}`, units);
    shown.push(item);
  }
  $("traceValues").replaceChildren(...shown);
}

export function setUpTrace() {
  $("heatMap").addEventListener("change", () => {
    if (lastTrace) paintHeatMap();
  });
  $("resetHeatMap").addEventListener("click", () => {
    send("rom.resetHeatMap");
    // Cleared here straight away; SsmLogger's counts come with the next row.
    if (lastTrace) {
      lastTrace.hits = lastTrace.hits.map(() => 0);
      paintHeatMap();
    }
  });
  setInterval(() => {
    if (!lastTrace) return;
    // The line keeps fading when no rows come (the logger stopped, say).
    if (trail.length > 0) drawTrail();
    // With no rows for a while, the ring and the values would be out of date, so they go.
    // The heat map stays.
    if (Date.now() - lastTraceTime > 2000 && (lastTrace.position || lastTrace.values.length > 0)) {
      lastTrace.position = null;
      lastTrace.values = [];
      markCurrentCell();
      showValues([]);
    }
  }, 1000);
}
