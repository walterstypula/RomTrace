// The Grid view of the Analyze page: the log's rows sorted into cells by two values,
// like engine speed and load, with what happened in each cell.

import { $ } from "./dom.js";
import { columnWithRole, decimalsOf, lowestAndHighest, numberText, roundStep } from "./analyzeChart.js";

const MOST_CELLS_ACROSS = 14;
const FEWEST_SAMPLES_TO_TRUST = 5;  // a cell with fewer is drawn faded
const WARM_CELSIUS = 80;
const WARM_FAHRENHEIT = 176;
const STRONGEST_TINT_PERCENT = 60;  // for the lowest and highest cells; the middle has none

let analysis = null;
let pickedEvent = null;   // the pull, knock or spike whose cells are outlined, or null

export function setTableLog(newAnalysis) {
  analysis = newAnalysis;
  pickedEvent = null;
  fillColumnChoices($("analyzeAcross"), ["rpm"]);
  fillColumnChoices($("analyzeDown"), ["load", "boost"]);
  fillColumnChoices($("analyzeShow"), ["af", "knock", "timing"]);
  useTheRightSum();

  $("analyzeThrottleFilter").hidden = !columnWithRole(analysis, "throttle");
  $("analyzeWarmFilter").hidden = !columnWithRole(analysis, "coolant");
}

// Every column in a list, starting on the first of these roles the log has.
function fillColumnChoices(select, preferredRoles) {
  select.replaceChildren(...analysis.columns.map((column, index) => new Option(column.name, index)));
  for (const role of preferredRoles) {
    const column = columnWithRole(analysis, role);
    if (column) {
      select.selectedIndex = analysis.columns.indexOf(column);
      return;
    }
  }
}

// What matters about knock correction is how far it fell, and for the rest it's the average.
function useTheRightSum() {
  const column = analysis.columns[Number($("analyzeShow").value)];
  $("analyzeSum").value = column?.role === "knock" ? "lowest" : "average";
}

// The axis for a value: round numbers, close enough together to be useful.
function makeAxis(values) {
  const range = lowestAndHighest(values);
  if (range === null) return null;
  const span = Math.max(range.highest - range.lowest, 1e-6);
  const step = roundStep(span / (MOST_CELLS_ACROSS - 1));
  const first = Math.round(range.lowest / step);
  const last = Math.round(range.highest / step);
  const points = [];
  for (let i = first; i <= last; i++) points.push(i * step);
  return { first, points, step, digits: decimalsOf(step) };
}

function cellIndex(axis, value) {
  return Math.round(value / axis.step) - axis.first;
}

function isWarmEnough(coolant, row) {
  const temperature = coolant.values[row];
  if (temperature === null) return false;
  const isFahrenheit = coolant.units.toUpperCase().includes("F");
  return temperature >= (isFahrenheit ? WARM_FAHRENHEIT : WARM_CELSIUS);
}

// Outlines the cells this event's rows went through, the next time the table is drawn. Null
// for none.
export function showEventOnTable(found) {
  pickedEvent = found;
}

function isInPickedEvent(row) {
  if (pickedEvent === null) return false;
  const ms = analysis.timesMs[row];
  return ms >= pickedEvent.startMs && ms <= pickedEvent.endMs;
}

// Whether to count a row, from the filters. A missing throttle or temperature doesn't count.
function rowPasses(row, filters) {
  if (filters.throttle && filters.lowestThrottle > 0) {
    const opening = filters.throttle.values[row];
    if (opening === null || opening < filters.lowestThrottle) return false;
  }
  if (filters.coolant && filters.warmOnly && !isWarmEnough(filters.coolant, row)) return false;
  return true;
}

function sumOf(values, kind) {
  if (kind === "count") return values.length;
  if (kind === "lowest") return lowestAndHighest(values).lowest;
  if (kind === "highest") return lowestAndHighest(values).highest;
  return values.reduce((total, value) => total + value, 0) / values.length;
}

// Blue for the lowest number showing, red for the highest. A tint of the cell's background,
// stronger the further from the middle, unlike a ROM table, which colours the numbers.
function cellColor(fraction) {
  const hue = fraction < 0.5 ? "#3b78ad" : "#c04f42";
  const distanceFromMiddle = Math.abs(fraction - 0.5) * 2;
  return `color-mix(in srgb, ${hue} ${distanceFromMiddle * STRONGEST_TINT_PERCENT}%, var(--panel-alt))`;
}

function headerCell(text, scope) {
  const th = document.createElement("th");
  th.scope = scope;
  th.textContent = text;
  return th;
}

export function drawTable() {
  if (analysis === null) return;
  $("analyzeThrottleValue").textContent = `${$("analyzeThrottle").value}%`;

  const across = analysis.columns[Number($("analyzeAcross").value)];
  const down = analysis.columns[Number($("analyzeDown").value)];
  const shown = analysis.columns[Number($("analyzeShow").value)];
  const sum = $("analyzeSum").value;
  const axisAcross = across ? makeAxis(across.values) : null;
  const axisDown = down ? makeAxis(down.values) : null;
  if (axisAcross === null || axisDown === null || !shown) {
    $("analyzeGrid").replaceChildren();
    $("analyzeAxesSummary").textContent = "Change what's across and down...";
    $("analyzeAxesNote").textContent = "There aren't any numbers in these columns to put in a table.";
    return;
  }

  const filters = {
    throttle: columnWithRole(analysis, "throttle"),
    lowestThrottle: Number($("analyzeThrottle").value),
    coolant: columnWithRole(analysis, "coolant"),
    warmOnly: $("analyzeWarm").checked,
  };
  const cells = axisDown.points.map(() => axisAcross.points.map(() => []));
  const cellTimes = axisDown.points.map(() => axisAcross.points.map(() => []));  // when each value was
  const pickedCells = new Set();  // "down,across" for each cell the picked event went through
  for (let row = 0; row < analysis.timesMs.length; row++) {
    const x = across.values[row];
    const y = down.values[row];
    const value = shown.values[row];
    if (x === null || y === null || value === null || !rowPasses(row, filters)) continue;
    const cellDown = cellIndex(axisDown, y);
    const cellAcross = cellIndex(axisAcross, x);
    cells[cellDown][cellAcross].push(value);
    cellTimes[cellDown][cellAcross].push(analysis.timesMs[row]);
    if (isInPickedEvent(row)) pickedCells.add(`${cellDown},${cellAcross}`);
  }

  const sums = cells.map(line => line.map(values => (values.length > 0 ? sumOf(values, sum) : null)));
  const range = lowestAndHighest(sums.flat());
  // A count of samples is a whole number. Anything else gets two decimals.
  const digits = sum === "count" ? 0 : 2;

  const head = document.createElement("tr");
  head.append(headerCell("", "col"), ...axisAcross.points.map(point => headerCell(numberText(point, axisAcross.digits), "col")));
  const rows = [head];
  sums.forEach((line, y) => {
    const tr = document.createElement("tr");
    tr.append(headerCell(numberText(axisDown.points[y], axisDown.digits), "row"));
    line.forEach((value, x) => {
      const td = document.createElement("td");
      if (value === null) {
        td.className = "none";
      } else {
        td.textContent = numberText(value, digits);
        const count = cells[y][x].length;
        td.title = `${count} ${count === 1 ? "sample" : "samples"}. Click to see when, on the timeline.`;
        const cellName = `${numberText(axisAcross.points[x], axisAcross.digits)} ${across.name}, ${numberText(axisDown.points[y], axisDown.digits)} ${down.name}`;
        td.addEventListener("click", () => showCellOnTimeline(cellTimes[y][x], cellName));
        td.classList.toggle("thin", cells[y][x].length < FEWEST_SAMPLES_TO_TRUST);
        td.classList.toggle("picked", pickedCells.has(`${y},${x}`));
        const span = range.highest - range.lowest;
        td.style.background = cellColor(span > 0 ? (value - range.lowest) / span : 0.5);
      }
      tr.append(td);
    });
    rows.push(tr);
  });
  $("analyzeGrid").replaceChildren(...rows);
  $("analyzeAxesSummary").textContent = `Across is ${across.name}, down is ${down.name}. Change...`;
  $("analyzeAxesNote").textContent = `Click a cell to see when the log was in it. Faded cells have fewer than ${FEWEST_SAMPLES_TO_TRUST} samples, so don't trust them yet.`;
}

// The page shows these moments on the timeline. It's an event for the page to hear, rather
// than a call, as the timeline is another view.
function showCellOnTimeline(times, cellName) {
  document.dispatchEvent(new CustomEvent("analyzeCellPicked", { detail: { times, cellName } }));
}

export function setUpTable() {
  for (const id of ["analyzeAcross", "analyzeDown", "analyzeSum", "analyzeThrottle", "analyzeWarm"]) {
    $(id).addEventListener("input", drawTable);
  }
  $("analyzeShow").addEventListener("input", () => {
    useTheRightSum();
    drawTable();
  });
}
