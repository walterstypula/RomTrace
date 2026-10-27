// The live values, as a table, tiles or gauges, with each value's lowest and highest. Only
// rebuilt when what's shown changes; showRow fills in the values.

import { $ } from "./dom.js";
import { makeGauge, showOnDial } from "./gauges.js";

let shown = null;                // the parameters being read (state.shown), or null before the first state
let liveView = "table";          // how to show them: "table", "tiles" or "gauges"
let shownSignature = "";         // which live values are on screen, so they're only rebuilt when they change
let shownView = "";              // and how they're shown
let liveCells = [];              // where each live value, and its min and max, go; in the order of shown
let lastValues = [];             // the latest row's values, to fill in again when the cells are rebuilt
let lastNumbers = [];            // and the same values as numbers, for the gauges
let lowest = [];                 // each value's lowest so far, as { number, text }; see rememberLowestAndHighest
let highest = [];                // and its highest

// Shows these parameters' live values (state.shown). Called with every state.
export function renderLive(shownNow) {
  shown = shownNow;
  redraw();
}

// Shows the live values as "table", "tiles" or "gauges".
export function useLiveView(view) {
  liveView = view;
  if (shown !== null) redraw();
}

export function resetMinMax() {
  lowest = [];
  highest = [];
  showValues();
}

// One row of live values from SsmLogger.
export function showRow(message) {
  lastValues = message.values;
  lastNumbers = message.numbers;
  rememberLowestAndHighest(lastValues, lastNumbers);
  showValues();
  $("rate").textContent = `${message.rowsPerSecond.toFixed(1)} rows/s`;
  $("rate").hidden = false;
}

function redraw() {
  // The gauge range is in it too: the same parameters from other definitions can have another range.
  const signature = shown.map(p => `${p.name}\t${p.units}\t${p.gaugeMin}\t${p.gaugeMax}`).join("\n");
  const sameParameters = signature === shownSignature;
  if (sameParameters && liveView === shownView) return;

  // Other parameters: the last values, and the lowest and highest, were for the old ones.
  if (!sameParameters) {
    lastValues = [];
    lastNumbers = [];
    lowest = [];
    highest = [];
  }
  shownSignature = signature;
  shownView = liveView;
  liveCells = [];

  if (shown.length === 0) {
    const empty = document.createElement("p");
    empty.className = "empty";
    empty.textContent = "Tick some parameters to see their live values here.";
    $("live").replaceChildren(empty);
  } else if (liveView === "tiles") {
    $("live").replaceChildren(makeTiles());
  } else if (liveView === "gauges") {
    $("live").replaceChildren(makeGauges());
  } else {
    $("live").replaceChildren(makeTable());
  }

  // After switching views, show the latest values again straight away. When reading has
  // stopped, no new row will come to fill them in.
  showValues();
}

// Fills in each value, and its lowest and highest, from what's been seen so far.
function showValues() {
  liveCells.forEach((cells, i) => {
    cells.value.textContent = lastValues[i] ?? "";
    // A dash until there's a value, so "min · max" doesn't look like something's missing.
    cells.lowest.textContent = lowest[i]?.text ?? "–";
    cells.highest.textContent = highest[i]?.text ?? "–";
    if (cells.dial) showOnDial(cells.dial, shown[i], lastNumbers[i], lowest[i], highest[i]);
  });
}

// Keeps each value's lowest and highest since the shown parameters changed, or the user
// clicked Reset. The text is kept as SsmLogger wrote it, so it looks the same as the value.
function rememberLowestAndHighest(values, numbers) {
  numbers.forEach((number, i) => {
    if (number === null) return; // no reading yet, like a device with nothing new
    const text = values[i];

    // -0 and 0 are the same number, but SsmLogger writes the first as "-0". Seeing both, keep
    // "0": a lowest or highest of "-0" looks like a value below zero.
    if (number === 0 && !text.startsWith("-")) {
      if (lowest[i]?.number === 0) lowest[i] = { number, text };
      if (highest[i]?.number === 0) highest[i] = { number, text };
    }

    if (lowest[i] === undefined || number < lowest[i].number) lowest[i] = { number, text };
    if (highest[i] === undefined || number > highest[i].number) highest[i] = { number, text };
  });
}

function makeTable() {
  const head = document.createElement("thead");
  head.innerHTML = '<tr><th>Parameter</th><th class="value">Value</th><th class="value">Min</th><th class="value">Max</th></tr>';

  const body = document.createElement("tbody");
  for (const p of shown) {
    const cells = makeCells(p);
    const name = document.createElement("td");
    name.textContent = p.name;
    const value = document.createElement("td");
    value.className = "value";
    value.append(cells.value, cells.unit);
    const min = document.createElement("td");
    min.className = "value minmax";
    min.append(cells.lowest);
    const max = document.createElement("td");
    max.className = "value minmax";
    max.append(cells.highest);

    const row = document.createElement("tr");
    row.append(name, value, min, max);
    body.append(row);
  }

  const table = document.createElement("table");
  table.append(head, body);
  return table;
}

function makeTiles() {
  const tiles = document.createElement("div");
  tiles.className = "tiles";
  for (const p of shown) {
    const cells = makeCells(p);
    const name = document.createElement("div");
    name.className = "name";
    name.textContent = p.name;
    name.title = p.name; // the whole name, when it's too long for the tile
    const value = document.createElement("div");
    value.append(cells.value, cells.unit);
    const minMax = document.createElement("div");
    minMax.className = "minmax";
    minMax.append("min ", cells.lowest, " · max ", cells.highest);

    const tile = document.createElement("div");
    tile.className = "tile";
    tile.append(name, value, minMax);
    tiles.append(tile);
  }
  return tiles;
}

function makeGauges() {
  const gauges = document.createElement("div");
  gauges.className = "gauges";
  for (const p of shown) {
    gauges.append(makeGauge(p, makeCells(p)));
  }
  return gauges;
}

// The places for a parameter's value (empty until the first row comes), its units, and its
// lowest and highest. Remembers them, for showValues to fill in.
function makeCells(p) {
  const value = document.createElement("span");
  value.className = "number";
  const unit = document.createElement("span");
  unit.className = "unit";
  unit.textContent = p.units;
  const cells = {
    value,
    unit,
    lowest: document.createElement("span"),
    highest: document.createElement("span"),
  };
  liveCells.push(cells);
  return cells;
}
