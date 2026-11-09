// The Timeline view of the Analyze page: the log's values, stacked on one time axis. Hover to
// read them, drag across to zoom in, and click to pick a place to play from.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { showPage } from "./choices.js";
import { clock } from "./replay.js";
import { clearTrail } from "./romTrace.js";
import {
  LEFT, RIGHT, LANE_HEIGHT, AXIS_HEIGHT, svgElement, svgText, makeLane, laneY, drawLaneScale, drawLine,
  numberText, roundStep,
} from "./analyzeChart.js";

const STARTING_ROLES = ["rpm", "boost", "timing", "knock", "af"];
const SMALLEST_DRAG_PIXELS = 6;   // a shorter drag than this is a click with a wobble in it
const SMALLEST_ZOOM_MS = 500;

let analysis = null;
let lanes = [];
let view = [0, 1];        // the part of the log showing, in milliseconds
let playFromMs = null;    // the place clicked on, or null

// Drawn each time, so kept for the mouse to use.
let drawnWidth = 0;
let cursor = null;
let selection = null;
let readings = [];
let dragStartX = null;

export function setTimelineLog(newAnalysis) {
  analysis = newAnalysis;
  lanes = [];
  for (const role of STARTING_ROLES) {
    const column = analysis.columns.find(candidate => candidate.role === role);
    if (column) lanes.push(makeLane(column, lanes.length));
  }
  showWholeLog();
  setPlayFrom(null);
  showLaneChoices();
}

function duration() {
  const times = analysis.timesMs;
  return times.length > 0 ? Math.max(times[times.length - 1], 1) : 1;
}

function showWholeLog() {
  view = [0, duration()];
}

export function zoomTimeline(startMs, endMs) {
  view = [Math.max(0, startMs), Math.min(duration(), endMs)];
  drawTimeline();
}

// ---- Which values are showing ----

function showLaneChoices() {
  const chips = lanes.map(lane => {
    const chip = document.createElement("span");
    chip.className = "lane-chip";
    const remove = document.createElement("button");
    remove.type = "button";
    remove.textContent = "✕";
    remove.title = `Stop showing ${lane.column.name}`;
    remove.setAttribute("aria-label", remove.title);
    remove.onclick = () => {
      lanes = lanes.filter(other => other !== lane);
      showLaneChoices();
      drawTimeline();
    };
    chip.append(lane.column.name, remove);
    return chip;
  });

  const shown = lanes.map(lane => lane.column);
  const options = [new Option("Add a value...", "")];
  analysis.columns.forEach((column, index) => {
    if (!shown.includes(column)) options.push(new Option(column.name, index));
  });
  $("analyzeAddLane").replaceChildren(...options);
  $("analyzeLaneChips").replaceChildren(...chips);
}

function addLane() {
  const choice = $("analyzeAddLane").value;
  if (choice === "") return;
  lanes.push(makeLane(analysis.columns[Number(choice)], lanes.length));
  showLaneChoices();
  drawTimeline();
}

// ---- Drawing ----

function timeToX(ms) {
  return LEFT + (ms - view[0]) / (view[1] - view[0]) * (drawnWidth - LEFT - RIGHT);
}

function xToTime(x) {
  return view[0] + (x - LEFT) / (drawnWidth - LEFT - RIGHT) * (view[1] - view[0]);
}

// The number of the last row at or before this time (0 if there's none).
function rowAt(ms) {
  const times = analysis.timesMs;
  let low = 0;
  let high = times.length - 1;
  while (low < high) {
    const middle = Math.ceil((low + high) / 2);
    if (times[middle] <= ms) {
      low = middle;
    } else {
      high = middle - 1;
    }
  }
  return low;
}

// A long log has many rows for each pixel across. Drawing the lowest and highest of each pixel's
// rows keeps the spikes, with far fewer points to draw.
function linePoints(lane, position) {
  const times = analysis.timesMs;
  const values = lane.column.values;
  const lastRow = Math.min(times.length - 1, rowAt(view[1]) + 1);
  const points = [];
  let pixel = null;
  let lowest = 0;
  let highest = 0;

  const finishPixel = () => {
    points.push(`${pixel},${laneY(lane, position, lowest).toFixed(1)}`);
    if (highest !== lowest) points.push(`${pixel},${laneY(lane, position, highest).toFixed(1)}`);
  };

  for (let row = rowAt(view[0]); row <= lastRow; row++) {
    const value = values[row];
    if (value === null) continue;
    const here = Math.round(timeToX(times[row]));
    if (here !== pixel) {
      if (pixel !== null) finishPixel();
      pixel = here;
      lowest = value;
      highest = value;
    } else {
      lowest = Math.min(lowest, value);
      highest = Math.max(highest, value);
    }
  }
  if (pixel !== null) finishPixel();
  return points.join(" ");
}

function drawPullBands(svg, chartBottom) {
  for (const found of analysis.events) {
    if (found.kind !== "pull") continue;
    const from = Math.max(LEFT, timeToX(found.startMs));
    const to = Math.min(drawnWidth - RIGHT, timeToX(found.endMs));
    if (to > from) {
      svg.append(svgElement("rect", { x: from, y: 0, width: to - from, height: chartBottom, fill: "var(--panel-alt)" }));
    }
  }
}

function drawKnockMarks(svg, chartBottom) {
  for (const found of analysis.events) {
    if (found.kind !== "knock" || found.startMs < view[0] || found.startMs > view[1]) continue;
    const x = timeToX(found.startMs);
    svg.append(svgElement("line", { x1: x, x2: x, y1: 0, y2: chartBottom, stroke: "var(--knock)", "stroke-dasharray": "2 3" }));
  }
}

function drawTimeAxis(svg, chartHeight) {
  // In whole seconds, as that's all the labels can show.
  const step = Math.ceil(roundStep((view[1] - view[0]) / 8) / 1000) * 1000;
  for (let ms = Math.ceil(view[0] / step) * step; ms <= view[1]; ms += step) {
    svg.append(svgText(clock(ms), { x: timeToX(ms), y: chartHeight - 8, "text-anchor": "middle" }));
  }
}

export function drawTimeline() {
  const width = $("analyzeChart").clientWidth;
  if (analysis === null || width === 0) return;
  drawnWidth = width;

  const chartBottom = lanes.length * LANE_HEIGHT;
  const chartHeight = chartBottom + AXIS_HEIGHT;
  const svg = svgElement("svg", { class: "chart", viewBox: `0 0 ${width} ${chartHeight}`, height: chartHeight, role: "img", "aria-label": "The log's values over time" });

  // Zoomed in, the lines run on to the rows just outside the view, and they'd draw over the
  // numbers at the side without this to cut them off.
  const clip = svgElement("clipPath", { id: "analyzeLinesClip" });
  clip.append(svgElement("rect", { x: LEFT, y: 0, width: width - LEFT - RIGHT, height: chartBottom }));
  const lines = svgElement("g", { "clip-path": "url(#analyzeLinesClip)" });

  drawPullBands(svg, chartBottom);
  readings = lanes.map((lane, position) => {
    const reading = drawLaneScale(svg, lane, position, width);
    drawLine(lines, linePoints(lane, position), lane.color);
    return reading;
  });
  svg.append(clip, lines);
  drawKnockMarks(svg, chartBottom);
  drawTimeAxis(svg, chartHeight);

  if (playFromMs !== null && playFromMs >= view[0] && playFromMs <= view[1]) {
    const x = timeToX(playFromMs);
    svg.append(svgElement("line", { x1: x, x2: x, y1: 0, y2: chartBottom, stroke: "var(--accent)", "stroke-width": 2 }));
  }
  cursor = svgElement("line", { y1: 0, y2: chartBottom, stroke: "var(--text)", "stroke-opacity": 0.55, visibility: "hidden" });
  selection = svgElement("rect", { y: 0, height: chartBottom, fill: "var(--accent)", "fill-opacity": 0.18, visibility: "hidden" });
  svg.append(cursor, selection);
  $("analyzeChart").replaceChildren(svg);

  $("analyzeWholeLog").disabled = view[0] === 0 && view[1] === duration();
}

// ---- The mouse ----

// Where the mouse is across the chart, kept inside the part with the lines in.
function mouseX(event) {
  const box = $("analyzeChart").getBoundingClientRect();
  return Math.min(drawnWidth - RIGHT, Math.max(LEFT, event.clientX - box.left));
}

function showReadings(x) {
  if (analysis.timesMs.length === 0) return;
  const row = rowAt(xToTime(x));
  lanes.forEach((lane, position) => {
    const value = lane.column.values[row];
    readings[position].textContent = value === null ? "" : numberText(value, lane.digits);
  });
  cursor.setAttribute("x1", x);
  cursor.setAttribute("x2", x);
  cursor.setAttribute("visibility", "visible");
}

function onMouseMove(event) {
  if (analysis === null || cursor === null) return;
  const x = mouseX(event);
  showReadings(x);
  if (dragStartX !== null) {
    selection.setAttribute("x", Math.min(dragStartX, x));
    selection.setAttribute("width", Math.abs(x - dragStartX));
    selection.setAttribute("visibility", "visible");
  }
}

function onMouseLeave() {
  if (cursor === null) return;
  cursor.setAttribute("visibility", "hidden");
  for (const reading of readings) reading.textContent = "";
}

function onMouseUp(event) {
  if (dragStartX === null) return;
  const x = mouseX(event);
  const startX = dragStartX;
  dragStartX = null;

  // A drag zooms in. A click, or a wobble of the hand that's nearly one, picks a place.
  if (Math.abs(x - startX) > SMALLEST_DRAG_PIXELS) {
    const from = xToTime(Math.min(x, startX));
    const to = xToTime(Math.max(x, startX));
    view = [from, Math.max(to, from + SMALLEST_ZOOM_MS)];
    document.dispatchEvent(new CustomEvent("analyzeZoomed"));
  } else {
    setPlayFrom(xToTime(x));
  }
  drawTimeline();
}

function setPlayFrom(ms) {
  playFromMs = ms;
  $("analyzePlayFrom").hidden = ms === null;
  if (ms !== null) $("analyzePlayFrom").textContent = `Play from ${clock(ms)} on the ROM table`;
  $("analyzeHint").hidden = ms !== null;
}

// Opens this log in the replay at the place, and goes to the table it's played on. It's a jump,
// so the line on the table starts again.
function playFromHere() {
  clearTrail();
  send("replay.open", { files: [analysis.file], amount: playFromMs });
  showPage("rom");
}

// The browser took the drag over, for a scroll say.
function onDragCancelled() {
  dragStartX = null;
  selection?.setAttribute("visibility", "hidden");
}

export function setUpTimeline() {
  const chart = $("analyzeChart");
  chart.addEventListener("pointermove", onMouseMove);
  chart.addEventListener("pointerleave", onMouseLeave);
  chart.addEventListener("pointerup", onMouseUp);
  chart.addEventListener("pointercancel", onDragCancelled);
  chart.addEventListener("pointerdown", event => {
    // Only the main button: a right-click isn't picking a place.
    if (analysis === null || event.button !== 0) return;
    dragStartX = mouseX(event);
    chart.setPointerCapture(event.pointerId);
  });
  $("analyzeAddLane").addEventListener("change", addLane);
  $("analyzePlayFrom").addEventListener("click", playFromHere);
  $("analyzeWholeLog").addEventListener("click", () => {
    showWholeLog();
    document.dispatchEvent(new CustomEvent("analyzeZoomed"));
    drawTimeline();
  });
}
