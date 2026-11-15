// The Analyze page: pick a log, see what was found in it, and look at it three ways. Each of the
// three views has a file of its own.
//
// From RomTrace: { type: "logAnalysis", file, timesMs, columns, events }. columns are
// { name, units, role, values }, with a value for each row (null if there's none). role says
// what a column is for, like "rpm". events are { kind, title, startMs, endMs, detail }, earliest
// first, and kind is "pull", "knock" or "boost".

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { clock, logLabel } from "./replay.js";
import { columnWithRole, lowestAndHighest, numberText } from "./analyzeChart.js";
import { setTimelineLog, drawTimeline, setTimelineView, markTimes, setUpTimeline } from "./analyzeTimeline.js";
import { setTableLog, drawTable, showEventOnTable, setUpTable } from "./analyzeTable.js";
import { setCompareLog, drawCompare, comparePullOf, setUpCompare } from "./analyzeCompare.js";

// Zooming to an event leaves this much on each side, and shows at least this much in all.
const ZOOM_MARGIN_MS = 1500;
const SMALLEST_EVENT_VIEW_MS = 5000;

let analysis = null;
let pickedEvent = null;
let shownLogFiles = null;   // the list as last drawn, so it's only drawn again when it changes
let askedForFile = null;    // the log this page last asked for; every open page hears each answer

const VIEWS = [
  { tab: "analyzeTabTimeline", panel: "analyzeViewTimeline", draw: drawTimeline },
  { tab: "analyzeTabTable", panel: "analyzeViewTable", draw: drawTable },
  { tab: "analyzeTabCompare", panel: "analyzeViewCompare", draw: drawCompare },
];

// Called with each replay state, which has the logs in the log folder, newest first: each
// { name, bytes, lastWrittenUtc, lengthMs, tooBig }.
export function showAnalyzeLogs(logFiles) {
  const logs = JSON.stringify(logFiles);
  if (logs === shownLogFiles) return;
  shownLogFiles = logs;

  const items = logFiles.map(log => {
    const radio = document.createElement("input");
    radio.type = "radio";
    radio.name = "analyzeLog";
    radio.value = log.name;
    radio.checked = analysis?.file === log.name;
    // Picking it would only say it's too big.
    radio.disabled = log.tooBig;
    radio.addEventListener("change", () => askForLog(log.name));
    return logLabel(radio, log);
  });
  if (items.length === 0) {
    const empty = document.createElement("p");
    empty.className = "muted";
    empty.textContent = "No logs in the log folder yet.";
    items.push(empty);
  }
  $("analyzeLogs").replaceChildren(...items);
}

function askForLog(name) {
  askedForFile = name;
  $("analyzeStatus").textContent = `Reading ${name}...`;
  // Not sent means RomTrace is out of touch, so no answer is coming.
  if (!send("replay.analyze", { file: name })) stopWaitingForLog();
}

// The log showing is the one marked. After a log that couldn't be read, that also means the
// user can pick it again, as a radio button that's already on doesn't say when it's clicked.
function markShownLog() {
  for (const radio of $("analyzeLogs").querySelectorAll("input")) {
    radio.checked = radio.value === analysis?.file;
  }
}

// Something went wrong, or RomTrace went out of touch, so the answer may never come.
export function stopWaitingForLog() {
  $("analyzeStatus").textContent = "";
  markShownLog();
}

export function showAnalysis(message) {
  // Another open page asked for this one.
  if (message.file !== askedForFile) return;
  // One answer for each time of asking. Another page picking this log later mustn't redraw this one.
  askedForFile = null;

  analysis = message;
  pickedEvent = null;
  stopWaitingForLog();
  $("analyzeEmpty").hidden = true;
  $("analyzeContent").hidden = false;
  showSummary();
  showEvents();
  setTimelineLog(analysis);
  setTableLog(analysis);
  setCompareLog(analysis);
  drawCurrentView();
}

function currentView() {
  return VIEWS.find(view => $(view.tab).getAttribute("aria-selected") === "true");
}

function drawCurrentView() {
  currentView().draw();
}

function showView(picked) {
  for (const view of VIEWS) {
    $(view.tab).setAttribute("aria-selected", view === picked);
    $(view.panel).hidden = view !== picked;
  }
  $("analyzeZoomButtons").hidden = picked.tab !== "analyzeTabTimeline";
  drawCurrentView();
}

// atMs is when it happened, for a number that happened at one moment: clicking it shows that
// moment on the timeline. Null for a number about the whole log.
function summaryItem(value, name, isBad, atMs) {
  const item = document.createElement(atMs === null ? "div" : "button");
  item.className = isBad ? "stat bad" : "stat";
  if (atMs !== null) {
    item.type = "button";
    item.title = `Show where on the timeline (${clock(atMs)})`;
    item.addEventListener("click", () => showMoment(atMs));
  }
  const number = document.createElement("b");
  number.textContent = value;
  const label = document.createElement("span");
  label.textContent = name;
  item.append(number, label);
  return item;
}

// When this value was first at this number.
function timeOf(column, number) {
  return analysis.timesMs[column.values.indexOf(number)];
}

// Only for the values this log has.
function showSummary() {
  const items = [];
  const boost = columnWithRole(analysis, "boost");
  const boostRange = boost ? lowestAndHighest(boost.values) : null;
  if (boostRange) {
    items.push(summaryItem(`${numberText(boostRange.highest, 1)} ${boost.units}`, "Top boost", false, timeOf(boost, boostRange.highest)));
  }

  const rpm = columnWithRole(analysis, "rpm");
  const rpmRange = rpm ? lowestAndHighest(rpm.values) : null;
  if (rpmRange) items.push(summaryItem(numberText(rpmRange.highest, 0), "Peak rpm", false, timeOf(rpm, rpmRange.highest)));

  const knock = columnWithRole(analysis, "knock");
  const knockRange = knock ? lowestAndHighest(knock.values) : null;
  if (knockRange) {
    items.push(summaryItem(numberText(knockRange.lowest, 2), "Worst knock correction", knockRange.lowest < 0, timeOf(knock, knockRange.lowest)));
  }

  const knocks = analysis.events.filter(found => found.kind === "knock").length;
  const pulls = analysis.events.filter(found => found.kind === "pull").length;
  items.push(summaryItem(String(knocks), "Knock events", knocks > 0, null));
  items.push(summaryItem(String(pulls), "Pulls", false, null));

  const times = analysis.timesMs;
  items.push(summaryItem(clock(times.length > 0 ? times[times.length - 1] : 0), "Length", false, null));
  $("analyzeSummary").replaceChildren(...items);
}

function showEvents() {
  $("analyzeEventsHeading").textContent = `Found in this log (${analysis.events.length})`;
  const buttons = analysis.events.map(found => {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "analyze-event";
    button.setAttribute("aria-pressed", found === pickedEvent);

    const dot = document.createElement("span");
    dot.className = `dot ${found.kind}`;
    const title = document.createElement("span");
    title.textContent = found.title;
    const when = document.createElement("span");
    when.className = "when";
    when.textContent = clock(found.startMs);
    const detail = document.createElement("span");
    detail.className = "detail";
    detail.textContent = found.detail;
    button.append(dot, title, when, detail);

    button.addEventListener("click", () => pickEvent(found));
    return button;
  });
  if (buttons.length === 0) {
    const none = document.createElement("p");
    none.className = "muted";
    none.textContent = "No pulls, knocks or boost spikes found.";
    buttons.push(none);
  }
  $("analyzeEvents").replaceChildren(...buttons);
}

// A pull, knock or boost spike picked from the list is shown in every view, so it's there in
// whichever one is looked at next: zoomed to on the timeline, its cells outlined on the grid,
// and its pull being compared. The view showing stays, unless it can't show this one. Each
// view only takes note here, and is drawn once at the end.
function pickEvent(found) {
  pickedEvent = found;
  showEvents();
  zoomTimelineTo(found.startMs, found.endMs);
  showEventOnTable(found);
  const hasAPullToCompare = comparePullOf(found);
  if (currentView().tab === "analyzeTabCompare" && !hasAPullToCompare) {
    showView(VIEWS[0]);
  } else {
    drawCurrentView();
  }
}

// A moment from the numbers at the top, on the timeline.
function showMoment(ms) {
  pickedEvent = null;
  showEvents();
  showEventOnTable(null);
  zoomTimelineTo(ms, ms);
  showView(VIEWS[0]);
}

// Sets what the timeline shows, without drawing it.
function zoomTimelineTo(startMs, endMs) {
  const spare = Math.max(ZOOM_MARGIN_MS, (SMALLEST_EVENT_VIEW_MS - (endMs - startMs)) / 2);
  setTimelineView(startMs - spare, endMs + spare);
}

export function setUpAnalyze() {
  setUpTimeline();
  setUpTable();
  setUpCompare();
  for (const view of VIEWS) {
    $(view.tab).addEventListener("click", () => showView(view));
  }
  $("analyzeRefresh").addEventListener("click", () => send("replay.refresh"));

  // A cell picked on the grid: when the log was in it, on the timeline.
  document.addEventListener("analyzeCellPicked", event => {
    const { times, cellName } = event.detail;
    pickedEvent = null;
    showEventOnTable(null);
    showEvents();
    const samples = times.length === 1 ? "the 1 sample" : `the ${times.length} samples`;
    markTimes(times, `Marked: ${samples} at ${cellName}.`);
    showView(VIEWS[0]);
  });

  // Zooming by hand means the picked event no longer says what's showing.
  document.addEventListener("analyzeZoomed", () => {
    pickedEvent = null;
    showEventOnTable(null);
    if (analysis) showEvents();
  });

  // The charts are drawn to fit, so they're drawn again when the room for them changes, which
  // includes when the page first comes into view.
  let lastWidth = 0;
  new ResizeObserver(() => {
    const width = $("analyzeWork").clientWidth;
    if (width === lastWidth || analysis === null) return;
    lastWidth = width;
    drawCurrentView();
  }).observe($("analyzeWork"));
}
