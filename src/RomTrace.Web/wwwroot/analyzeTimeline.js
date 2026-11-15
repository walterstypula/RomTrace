// The Timeline view of the Analyze page: the log's values, stacked on one time axis. Hover to
// read them, scroll to zoom, drag to move along, and click to pick a place to play from.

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
const ZOOM_STEP = 1.5;            // each zoom shows this many times more, or less, of the log
const PIXELS_PER_ZOOM_STEP = 100; // one notch of a mouse wheel, about; a touchpad sends less at a time
const PIXELS_PER_WHEEL_LINE = 16; // for a browser that says how far the wheel turned in lines

let analysis = null;
let lanes = [];
let view = [0, 1];        // the part of the log showing, in milliseconds
let playFromMs = null;    // the place clicked on, or null
let markedTimes = [];     // the moments of a cell picked on the grid, drawn as faint lines

// Drawn each time, so kept for the mouse to use.
let drawnWidth = 0;
let cursor = null;
let readings = [];
let dragStartX = null;      // where the mouse went down, or null when it's up
let dragStartView = null;   // what was showing then
let dragged = false;        // whether it has moved far enough to be a drag rather than a click

export function setTimelineLog(newAnalysis) {
  analysis = newAnalysis;
  lanes = [];
  for (const role of STARTING_ROLES) {
    const column = analysis.columns.find(candidate => candidate.role === role);
    if (column) lanes.push(makeLane(column, lanes.length));
  }
  showWholeLog();
  setPlayFrom(null);
  clearMarks();
  showLaneChoices();
}

// Marks these moments, from a cell of the grid, and shows the whole log so they're all in sight.
export function markTimes(times, text) {
  markedTimes = times;
  $("analyzeMarksText").textContent = text;
  $("analyzeMarksNote").hidden = false;
  showWholeLog();
}

function clearMarks() {
  markedTimes = [];
  $("analyzeMarksNote").hidden = true;
}

function duration() {
  const times = analysis.timesMs;
  return times.length > 0 ? Math.max(times[times.length - 1], 1) : 1;
}

function showWholeLog() {
  view = [0, duration()];
}

function isWholeLog() {
  return view[0] === 0 && view[1] === duration();
}

// Shows this part of the log the next time the timeline is drawn, kept inside the log and no
// shorter than the smallest zoom. Something past an end moves it back in, rather than cutting
// it short.
export function setTimelineView(startMs, endMs) {
  const span = allowedSpan(endMs - startMs);
  const start = Math.min(Math.max(0, startMs), duration() - span);
  view = [start, start + span];
}

// How much of the log can be shown: no more than all of it, and no less than the smallest zoom.
function allowedSpan(spanMs) {
  return Math.min(duration(), Math.max(SMALLEST_ZOOM_MS, spanMs));
}

// Like setTimelineView, and says whether that changed what's showing. Already at the end of
// the log, say, moving on further changes nothing.
function changeView(startMs, endMs) {
  const before = view;
  setTimelineView(startMs, endMs);
  return view[0] !== before[0] || view[1] !== before[1];
}

// Zooms in (a factor under 1) or out (over 1), keeping the time at this place on the chart
// where it is, so it stays under the mouse. Says whether anything changed.
function zoomAround(ms, factor) {
  const span = view[1] - view[0];
  const newSpan = span * factor;
  // Already zoomed as far as it goes. Without this, the time under the mouse would still
  // slide a little, from the rounding.
  if (Math.abs(allowedSpan(newSpan) - span) < 0.001) return false;
  const shareBefore = (ms - view[0]) / span;
  const changed = changeView(ms - shareBefore * newSpan, ms + (1 - shareBefore) * newSpan);
  if (changed) zoomedByHand();
  return changed;
}

function zoomAroundTheMiddle(factor) {
  zoomAround((view[0] + view[1]) / 2, factor);
}

// What's showing no longer matches an event picked from the list.
function zoomedByHand() {
  document.dispatchEvent(new CustomEvent("analyzeZoomed"));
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

// A faint line for each marked moment. Moments close together draw as a band. Only one line
// is drawn for each pixel across, as a busy cell can have thousands.
function drawMarks(svg, chartBottom) {
  const drawn = new Set();
  for (const ms of markedTimes) {
    if (ms < view[0] || ms > view[1]) continue;
    const x = Math.round(timeToX(ms));
    if (drawn.has(x)) continue;
    drawn.add(x);
    // Blue, so they aren't taken for the place picked to play from.
    svg.append(svgElement("line", { x1: x, x2: x, y1: 0, y2: chartBottom, stroke: "hsl(200 70% var(--graph-lightness))", "stroke-opacity": 0.5, "stroke-width": 2 }));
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
  drawMarks(svg, chartBottom);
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
  svg.append(cursor);
  $("analyzeChart").replaceChildren(svg);
  placePlayButton();

  $("analyzeWholeLog").disabled = isWholeLog();
  $("analyzeZoomOut").disabled = isWholeLog();
  $("analyzeZoomIn").disabled = view[1] - view[0] <= SMALLEST_ZOOM_MS;
}

// The Play button sits just under the place picked, and goes when that's zoomed or moved out
// of sight. It's kept wholly inside the chart, so one near an end isn't cut off.
function placePlayButton() {
  const button = $("analyzePlayFrom");
  button.hidden = playFromMs === null || playFromMs < view[0] || playFromMs > view[1];
  if (button.hidden) return;
  const half = button.offsetWidth / 2;
  const x = Math.min(Math.max(timeToX(playFromMs), half), drawnWidth - half);
  button.style.left = `${x}px`;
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

// While the mouse is down, dragging moves the log along under it, like dragging a page.
function onMouseMove(event) {
  if (analysis === null || cursor === null) return;
  const x = mouseX(event);
  if (dragStartX !== null && Math.abs(x - dragStartX) > SMALLEST_DRAG_PIXELS) dragged = true;
  if (dragged) {
    const msPerPixel = (dragStartView[1] - dragStartView[0]) / (drawnWidth - LEFT - RIGHT);
    const movedMs = (dragStartX - x) * msPerPixel;
    // Drawing a long log takes a while, so only when it moved: not when it's at an end.
    if (changeView(dragStartView[0] + movedMs, dragStartView[1] + movedMs)) drawTimeline();
  }
  showReadings(x);
}

function onMouseLeave() {
  if (cursor === null) return;
  cursor.setAttribute("visibility", "hidden");
  for (const reading of readings) reading.textContent = "";
}

function onMouseUp(event) {
  if (dragStartX === null) return;
  const wasDrag = dragged;
  dragStartX = null;
  dragged = false;
  $("analyzeChart").classList.remove("dragging");

  // A click, or a wobble of the hand that's nearly one, picks a place. A drag that couldn't
  // move, at an end of the log, leaves everything as it was, the event picked included.
  if (wasDrag) {
    const moved = view[0] !== dragStartView[0] || view[1] !== dragStartView[1];
    if (moved) zoomedByHand();
  } else {
    setPlayFrom(xToTime(mouseX(event)));
    drawTimeline();
  }
}

function setPlayFrom(ms) {
  playFromMs = ms;
  if (ms !== null) $("analyzePlayFrom").textContent = `▶ Play from ${clock(ms)}`;
}

// How far the wheel turned, in pixels. Some browsers count it in lines, or in pages.
function wheelPixels(event, amount) {
  if (event.deltaMode === WheelEvent.DOM_DELTA_LINE) return amount * PIXELS_PER_WHEEL_LINE;
  if (event.deltaMode === WheelEvent.DOM_DELTA_PAGE) return amount * (drawnWidth - LEFT - RIGHT);
  return amount;
}

// The wheel zooms in and out around the mouse. Sideways, as on a touchpad, it moves along.
// It zooms as far as the wheel turned: a touchpad sends many small turns for one swipe, and
// a whole step for each would zoom right in at once. When it can't zoom or move any further,
// the wheel is left to scroll the page instead. Not while dragging, which works from where
// the drag started and would undo it.
function onWheel(event) {
  if (analysis === null || dragStartX !== null) return;
  const across = wheelPixels(event, event.deltaX);
  const down = wheelPixels(event, event.deltaY);
  let changed;
  if (Math.abs(across) > Math.abs(down)) {
    const movedMs = across / (drawnWidth - LEFT - RIGHT) * (view[1] - view[0]);
    changed = changeView(view[0] + movedMs, view[1] + movedMs);
    if (changed) zoomedByHand();
  } else {
    changed = zoomAround(xToTime(mouseX(event)), Math.pow(ZOOM_STEP, down / PIXELS_PER_ZOOM_STEP));
  }
  if (changed) event.preventDefault();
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
  dragged = false;
  $("analyzeChart").classList.remove("dragging");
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
    dragStartView = [...view];
    chart.classList.add("dragging");
    chart.setPointerCapture(event.pointerId);
  });
  // Not passive, so it can stop the page scrolling while it zooms.
  chart.addEventListener("wheel", onWheel, { passive: false });
  $("analyzeAddLane").addEventListener("change", addLane);
  $("analyzePlayFrom").addEventListener("click", playFromHere);
  $("analyzeZoomIn").addEventListener("click", () => zoomAroundTheMiddle(1 / ZOOM_STEP));
  $("analyzeZoomOut").addEventListener("click", () => zoomAroundTheMiddle(ZOOM_STEP));
  $("analyzeMarksClear").addEventListener("click", () => {
    clearMarks();
    drawTimeline();
  });
  $("analyzeWholeLog").addEventListener("click", () => {
    showWholeLog();
    zoomedByHand();
  });
}
