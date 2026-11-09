// The Analyze page: pick a log, see what was found in it, and look at it three ways. Each of the
// three views has a file of its own.
//
// From RomTrace: { type: "logAnalysis", file, timesMs, columns, events }. columns are
// { name, units, role, values }, with a value for each row (null if there's none). role says
// what a column is for, like "rpm". events are { kind, title, startMs, endMs, detail }, earliest
// first, and kind is "pull", "knock" or "boost".

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { clock } from "./replay.js";
import { columnWithRole, lowestAndHighest, numberText } from "./analyzeChart.js";
import { setTimelineLog, drawTimeline, zoomTimeline, setUpTimeline } from "./analyzeTimeline.js";
import { setTableLog, drawTable, setUpTable } from "./analyzeTable.js";
import { setCompareLog, drawCompare, setUpCompare } from "./analyzeCompare.js";

// Zooming to an event leaves this much on each side, and shows at least this much in all.
const ZOOM_MARGIN_MS = 1500;
const SMALLEST_ZOOM_MS = 5000;

let analysis = null;
let pickedEvent = null;
let shownLogFiles = null;   // the list as last drawn, so it's only drawn again when it changes
let askedForFile = null;    // the log this page last asked for; every open page hears each answer

const VIEWS = [
  { tab: "analyzeTabTimeline", panel: "analyzeViewTimeline", draw: drawTimeline },
  { tab: "analyzeTabTable", panel: "analyzeViewTable", draw: drawTable },
  { tab: "analyzeTabCompare", panel: "analyzeViewCompare", draw: drawCompare },
];

// Called with each replay state, which has the logs in the log folder.
export function showAnalyzeLogs(logFiles) {
  const names = logFiles.join("\n");
  if (names === shownLogFiles) return;
  shownLogFiles = names;

  const items = logFiles.map(name => {
    const label = document.createElement("label");
    const radio = document.createElement("input");
    radio.type = "radio";
    radio.name = "analyzeLog";
    radio.value = name;
    radio.checked = analysis?.file === name;
    radio.addEventListener("change", () => askForLog(name));
    label.append(radio, ` ${name}`);
    return label;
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
  $("analyzeWholeLog").hidden = picked.tab !== "analyzeTabTimeline";
  drawCurrentView();
}

function summaryItem(value, name, isBad) {
  const item = document.createElement("div");
  item.className = isBad ? "stat bad" : "stat";
  const number = document.createElement("b");
  number.textContent = value;
  const label = document.createElement("span");
  label.textContent = name;
  item.append(number, label);
  return item;
}

// Only for the values this log has.
function showSummary() {
  const items = [];
  const boost = columnWithRole(analysis, "boost");
  const boostRange = boost ? lowestAndHighest(boost.values) : null;
  if (boostRange) items.push(summaryItem(`${numberText(boostRange.highest, 1)} ${boost.units}`, "Top boost", false));

  const rpm = columnWithRole(analysis, "rpm");
  const rpmRange = rpm ? lowestAndHighest(rpm.values) : null;
  if (rpmRange) items.push(summaryItem(numberText(rpmRange.highest, 0), "Peak rpm", false));

  const knock = columnWithRole(analysis, "knock");
  const knockRange = knock ? lowestAndHighest(knock.values) : null;
  if (knockRange) items.push(summaryItem(numberText(knockRange.lowest, 2), "Worst knock correction", knockRange.lowest < 0));

  const knocks = analysis.events.filter(found => found.kind === "knock").length;
  const pulls = analysis.events.filter(found => found.kind === "pull").length;
  items.push(summaryItem(String(knocks), "Knock events", knocks > 0));
  items.push(summaryItem(String(pulls), "Pulls", false));

  const times = analysis.timesMs;
  items.push(summaryItem(clock(times.length > 0 ? times[times.length - 1] : 0), "Length", false));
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

    button.addEventListener("click", () => zoomToEvent(found));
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

function zoomToEvent(found) {
  pickedEvent = found;
  showEvents();
  showView(VIEWS[0]);
  const spare = Math.max(ZOOM_MARGIN_MS, (SMALLEST_ZOOM_MS - (found.endMs - found.startMs)) / 2);
  zoomTimeline(found.startMs - spare, found.endMs + spare);
}

export function setUpAnalyze() {
  setUpTimeline();
  setUpTable();
  setUpCompare();
  for (const view of VIEWS) {
    $(view.tab).addEventListener("click", () => showView(view));
  }
  $("analyzeRefresh").addEventListener("click", () => send("replay.refresh"));

  // Zooming by hand means the picked event no longer says what's showing.
  document.addEventListener("analyzeZoomed", () => {
    pickedEvent = null;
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
