// The trace on the ROM table, from live values or a log being replayed: where the car is
// now, where it has been in the last half minute (a line that fades), and how often it has
// been in each cell (the heat map), and where the ECU heard knock (a mark in the cell). Along
// the bottom, the latest values, each in a tile.
//
// From the server, for every row of values while a table is shown:
//   { type: "romTrace", romNumber, table, position, hits, values, xFollowNote, yFollowNote }
// position is { x, y, column, row }, or null when the row doesn't say where the car is. x and y
// are places counted in cells: 1.5 is halfway between the second column and the third. column
// and row are the nearest cell. hits counts the rows that fell in each cell, row by row like
// the cells. values are { id, name, units, text, number, otherIds }, the table's axes first.
// otherIds are the other values a log's column could be, when its name and units don't settle it.
// xFollowNote and yFollowNote are what there is to say about following the car along each axis:
// { text, canFollow }, or null for nothing. canFollow is false when text says why it can't be.
//
// When another table comes to the front, the page connects, or a replay opens or closes, one comes
// that isn't for a row: position is null and values is empty, and hits is the heat map so far.
//
// And when a table is shown, and whenever the knocks change:
//   { type: "romKnocks", romNumber, table, version, marks }
// version goes up by one with each, so one that arrives after a newer one is ignored. marks are
// { column, row, count, latest }: one for each cell where knock was heard, with how many times,
// and the latest few knocks as { when, values }, newest first.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { cellAt, placeInGrid } from "./gridGeometry.js";

const fadeSeconds = 30;         // how long the line stays, fading as it goes
const pointsApart = 200;        // milliseconds between points kept on the line, so it stays quick to draw
const rowsStoppedAfter = 2000;  // milliseconds without a row of values before they count as stopped
const svgNamespace = "http://www.w3.org/2000/svg";

let tracedTable = "";           // "romNumber/name" of the table shown, or "" when there's nothing to trace
let columns = 0;                // how many columns it has
let trail = [];                 // { x, y, time }: where the car has been, oldest first
let lastTrace = null;           // the latest romTrace message for the table shown
let lastTraceTime = 0;          // when the latest row of values came, from Date.now(), or 0 for none yet
let followedAxes = [];          // { id, name, units } of the value each axis follows, whose tiles are marked
let lastKnocks = null;          // the latest romKnocks message, for whichever table it was for
let shownKnocks = null;         // the latest one for the table shown, or null for none yet

// A new table is shown: forget the last one's trace. key is "romNumber/name", or "" for a
// switch or no table, which have nothing to trace. followed are the logged values the table's
// axes follow: { id, name, units }, with id "" for an axis followed by its name.
export function startTrace(key, columnCount, followed = []) {
  tracedTable = key;
  columns = columnCount;
  followedAxes = followed;
  trail = [];
  lastTrace = null;
  shownKnocks = lastKnocks !== null && areForShownTable(lastKnocks) ? lastKnocks : null;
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
  // Only a row has values. A heat map by itself doesn't mean rows are coming in.
  lastTraceTime = message.values.length > 0 ? Date.now() : 0;
  if (message.position) addToTrail(message.position);
  drawTrace();
  showValues(message.values);
  showFollowNotes(message.xFollowNote, message.yFollowNote);
}

// Whether rows of values are coming in for the table shown. They come several times a second.
export function rowsAreComing() {
  return lastTrace !== null && Date.now() - lastTraceTime < rowsStoppedAfter;
}

// Says above the grid why the table can't follow the car, or something to know about how it
// does. Each note is { text, canFollow }, or null. They replace the ones shown before.
export function showFollowNotes(xNote, yNote) {
  const reasons = [];   // why it can't
  const remarks = [];   // only something to know
  for (const note of [xNote, yNote]) {
    if (!note) continue;
    if (note.canFollow) {
      remarks.push(note.text);
    } else {
      reasons.push(note.text);
    }
  }
  // The reasons go first, so they're what comes after "Can't follow the car:".
  let text = [...reasons, ...remarks].join(" ");
  if (reasons.length > 0) text = `Can't follow the car: ${text}`;

  const line = $("followNote");
  // Rows come several times a second, mostly with the same notes. Writing them again would
  // undo a selection the user is making, to copy the text.
  if (line.textContent === text) return;
  line.textContent = text;
  line.hidden = text === "";
}

// The knocks can come before the table they're for is drawn, so they're kept whatever table
// they're for, and marked once it's the one shown. Until then the table shown keeps its own.
export function showKnocks(message) {
  // Two can be sent at about the same time, and arrive the wrong way round.
  if (lastKnocks && message.version < lastKnocks.version) return;
  lastKnocks = message;
  if (!areForShownTable(message)) return;
  shownKnocks = message;
  markKnocks();
}

function areForShownTable(knocks) {
  return `${knocks.romNumber}/${knocks.table}` === tracedTable;
}

// Draws the trace over the grid again. The grid is drawn afresh after every change, which
// takes the trace with it, so this runs after that too.
export function drawTrace() {
  // Knocks are marked even when no rows are coming in: after a drive, say.
  markKnocks();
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

// A light ring around the cell nearest to where the car is.
function markCurrentCell() {
  for (const cell of $("romGrid").querySelectorAll("td.trace-cell")) {
    cell.classList.remove("trace-cell");
  }
  const position = lastTrace.position;
  if (!position) return;
  cellAt($("romGrid"), position.column, position.row)?.classList.add("trace-cell");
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

// A mark in each cell where the ECU heard knock. With the mouse over it, each knock there:
// when, and its values (engine speed, load, boost and so on).
function markKnocks() {
  const marks = shownKnocks !== null && $("knockMarks").checked ? shownKnocks.marks : [];

  // The mark for each cell, by "column/row".
  const markIn = new Map();
  for (const mark of marks) {
    markIn.set(`${mark.column}/${mark.row}`, mark);
  }

  for (const cell of $("romGrid").querySelectorAll('td[data-part="cells"]')) {
    const mark = markIn.get(`${cell.dataset.col}/${cell.dataset.row}`);
    // The cell's own hover text (how a combined table's total is made, or what it was before a
    // change, say) is saved in data-notes the first time, so each update starts from it and
    // doesn't add the knocks twice. The knocks go after it.
    if (cell.dataset.notes === undefined) cell.dataset.notes = cell.title;
    const notes = cell.dataset.notes ? [cell.dataset.notes] : [];
    if (mark) {
      cell.classList.add("knock");
      notes.push(describeKnocks(mark));
    } else {
      cell.classList.remove("knock");
    }
    cell.title = notes.join("\n\n");
  }
}

// How many times knock was heard in a cell, and the latest few knocks, each with its values on
// lines of their own.
function describeKnocks(mark) {
  const lines = [mark.count === 1 ? "Knock heard here once" : `Knock heard here ${mark.count} times`];
  for (const knock of mark.latest) {
    lines.push("", `At ${knock.when}:`);
    for (const value of knock.values) {
      lines.push(value.units ? `  ${value.name}: ${value.text} ${value.units}` : `  ${value.name}: ${value.text}`);
    }
  }
  if (mark.count > mark.latest.length) {
    lines.push("", `…and ${mark.count - mark.latest.length} earlier`);
  }
  return lines.join("\n");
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
  const cell = cellAt($("romGrid"), column, row);
  const start = middleOf(cell);
  // On the last column (or row) there's no next one, and nothing to go between.
  const across = middleOf(cellAt($("romGrid"), column + 1, row) ?? cell);
  const down = middleOf(cellAt($("romGrid"), column, row + 1) ?? cell);
  return {
    x: start.x + (point.x - column) * (across.x - start.x),
    y: start.y + (point.y - row) * (down.y - start.y),
  };
}

function middleOf(cell) {
  const box = cell.getBoundingClientRect();
  return placeInGrid($("romGrid"), box.left + box.width / 2, box.top + box.height / 2);
}

// The latest values along the bottom: a tile for each, with a big number to read at a glance
// and its name small underneath. The tiles of the values the axes follow are marked.
function showValues(values) {
  const followed = valuesFollowedByAxes(values);
  const tiles = [];
  for (const value of values) {
    const tile = document.createElement("div");
    tile.className = "tile";
    tile.classList.toggle("axis", followed.has(value));
    const number = document.createElement("div");
    number.className = "number";
    number.textContent = value.text;
    const name = document.createElement("div");
    name.className = "name";
    name.textContent = value.units ? `${value.name} · ${value.units}` : value.name;
    name.title = name.textContent; // a long name is cut short in the tile
    tile.append(number, name);
    tiles.push(tile);
  }
  $("traceValues").replaceChildren(...tiles);
}

// The values the axes follow, whose tiles are marked: one for each axis, if it's there. An axis
// is followed by its name only when its definition gives no id.
function valuesFollowedByAxes(values) {
  const followed = new Set();
  for (const axis of followedAxes) {
    const value = axis.id === "" ? valueFollowedByName(axis, values) : valueFollowedById(axis, values);
    if (value !== null) followed.add(value);
  }
  return followed;
}

// The one value an axis with an id follows: the first with that id, or that could be the value
// with that id, in units the table accepts.
// The same value can be logged in other units too, and those tiles aren't marked. Null when
// none match.
function valueFollowedById(axis, values) {
  for (const value of values) {
    const couldBeIt = value.id === axis.id || value.otherIds.includes(axis.id);
    if (couldBeIt && isSameUnits(axis.units ?? "", value.units ?? "")) return value;
  }
  return null;
}

// The one value an axis with no id follows: the first with its name and units. The logger
// follows the ECU's value before a device's of the same name, so a value with an id (from the
// ECU) comes first, and a device's value (no id) only when the ECU has none. Null when none match.
function valueFollowedByName(axis, values) {
  let deviceValue = null;
  for (const value of values) {
    if (!isSameName(axis.name, value.name)) continue;
    // The units are checked too, so the same value logged in other units isn't marked.
    if (!isSameUnits(axis.units ?? "", value.units ?? "")) continue;
    if (value.id !== "") return value;
    if (deviceValue === null) deviceValue = value;
  }
  return deviceValue;
}

// The logger matches an axis to a value by name like this: capitals and spaces at the ends
// don't count.
function isSameName(first, second) {
  return first.trim().toLowerCase() === second.trim().toLowerCase();
}

// The logger matches units like this too. Definitions write units differently from the logger
// ("Degrees F" for "F", "RPM" for "rpm"), so the logged units may also be one word of the
// table's. A table with no units takes any.
function isSameUnits(tableUnits, loggedUnits) {
  const table = tableUnits.trim().toLowerCase();
  const logged = loggedUnits.trim().toLowerCase();
  if (table === "") return true;
  if (table === logged) return true;
  // e.g. "Degrees F" is the words "degrees" and "f", and "(F)" is just "f".
  const words = table.split(/[ ()]+/);
  for (const word of words) {
    if (word !== "" && word === logged) return true;
  }
  return false;
}

export function setUpTrace() {
  $("heatMap").addEventListener("change", () => {
    if (lastTrace) paintHeatMap();
  });
  $("knockMarks").addEventListener("change", markKnocks);
  $("resetHeatMap").addEventListener("click", () => {
    send("rom.resetHeatMap");
    // The heat map is cleared here straight away; the server's counts come with the next row.
    // The knocks come back from the server cleared.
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
    if (!rowsAreComing() && (lastTrace.position || lastTrace.values.length > 0)) {
      lastTrace.position = null;
      lastTrace.values = [];
      markCurrentCell();
      showValues([]);
    }
  }, 1000);
}
