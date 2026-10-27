// SsmLogger's UI. Everything happens in the SsmLogger program; this page only shows what it
// says and sends it what the user does, over a WebSocket.
//
// From SsmLogger, as JSON:
//   { type: "state", ... }  everything to show; sent whenever any of it changes. See render().
//   { type: "row", values, numbers, rowsPerSecond }  one row of live values, in the order of
//       state.shown: as text to show, and as numbers (null for no value) for min/max and gauges.
//   { type: "error", title, text }  something the user should see straight away.
// To SsmLogger: { type: "connect", cable: "COM3" } and so on; see the send() calls below.

"use strict";

const $ = id => document.getElementById(id);

let socket = null;
let state = null;                // the last state message
let shownSignature = "";         // which live values are on screen, so they're only rebuilt when they change
let shownView = "";              // and whether they're shown as a "table", "tiles" or "gauges"
let liveCells = [];              // where each live value, and its min and max, go; in the order of state.shown
let lastValues = [];             // the latest row's values, to fill in again when the cells are rebuilt
let lastNumbers = [];            // and the same values as numbers, for the gauges
let lowest = [];                 // each value's lowest so far, as { number, text }; see rememberLowestAndHighest
let highest = [];                // and its highest
let parametersSignature = "";    // which parameters are in the list, for the same reason
let parameterRows = [];          // one per value in the list, with its checkbox and units; see makeParameterRows
const dismissedNotices = new Set();
let quitting = false;            // the user clicked Quit, so a closed socket is expected
let liveView = loadSetting("liveView");
if (liveView !== "tiles" && liveView !== "gauges") liveView = "table";

// ---- Remembered in this browser ----

// The theme and the live values view are remembered by the browser, not SsmLogger: they're
// only about how this page looks. Some browsers refuse storage (a private window, say); then
// the page works the same, it just doesn't remember.
function loadSetting(name) {
  try {
    return localStorage.getItem(name);
  } catch {
    return null;
  }
}

function saveSetting(name, value) {
  try {
    localStorage.setItem(name, value);
  } catch {
    // Not remembered; see loadSetting.
  }
}

// ---- Talking to SsmLogger ----

function connect() {
  socket = new WebSocket(`ws://${location.host}/ws`);
  socket.onopen = () => { $("offline").hidden = true; };
  socket.onmessage = event => receive(JSON.parse(event.data));
  socket.onclose = () => {
    if (quitting) {
      $("offline").textContent = "SsmLogger has stopped. You can close this tab.";
      $("offline").hidden = false;
      return;
    }

    // SsmLogger stopped or restarted. Keep trying, so the page comes back by itself.
    $("offline").hidden = false;
    setTimeout(connect, 2000);
  };
}

function send(type, fields = {}) {
  if (socket?.readyState === WebSocket.OPEN) {
    socket.send(JSON.stringify({ type, ...fields }));
  }
}

function receive(message) {
  switch (message.type) {
    case "state": state = message; render(); break;
    case "row": showRow(message); break;
    case "error": showError(message.title, message.text); break;
  }
}

// ---- Drawing the page from the state ----

function render() {
  const s = state;
  // Everything works while reading (SsmLogger reads whatever is connected and ticked). Only
  // while connecting do the buttons wait.
  const idle = !s.busy;

  fillSelect($("cable"), s.cables);
  fillSelect($("device"), s.deviceTypes, "No device plugins installed");
  fillSelect($("port"), s.ports, "No COM ports");

  $("ecu").textContent = s.ecu === null ? "Not connected" : `Connected · ${s.ecu}`;
  $("ecu").classList.toggle("ok", s.ecu !== null);
  $("devices").textContent = s.devices.length ? "Connected: " + s.devices.join(", ") : "No devices connected";
  $("devices").classList.toggle("ok", s.devices.length > 0);

  const hasDeviceTypes = s.deviceTypes.length > 0;
  $("cable").disabled = !idle;
  $("refresh").disabled = !idle;
  $("connect").disabled = !idle;
  $("disconnect").disabled = !idle || s.ecu === null;
  $("device").disabled = !idle || !hasDeviceTypes;
  $("port").disabled = !idle || !hasDeviceTypes;
  $("connectDevice").disabled = !idle || !hasDeviceTypes || s.ports.length === 0;
  $("disconnectDevices").disabled = !idle || s.devices.length === 0;
  $("logging").checked = s.logging;

  // These start disabled in index.html, until the first state arrives, because they need it.
  $("logging").disabled = false;
  $("openLogFolder").disabled = false;
  $("settings").disabled = false;
  $("quit").disabled = false;

  renderProfiles(idle);
  renderParameters();
  $("parameters").classList.toggle("disabled", !idle);
  renderLive();

  // A log file is only being written while something is read, as well as logging being on.
  $("recording").hidden = !(s.logging && s.reading);
  $("status").textContent = s.status;
  if (!s.reading) $("rate").hidden = true;

  renderNotices();
}

// Fills a drop-down list. With no options, it shows emptyText instead (with the value "",
// so it can't be sent as a choice). Keeps the user's choice if it's still in the list.
function fillSelect(select, options, emptyText) {
  const current = select.value;

  let wanted = [];
  for (const text of options) {
    wanted.push(new Option(text, text));
  }
  if (wanted.length === 0) {
    wanted.push(new Option(emptyText ?? "", ""));
  }

  // Only replace the options when they've changed, or the list would close while the user has it open.
  const oldTexts = [];
  for (const option of select.options) {
    oldTexts.push(option.text);
  }
  const newTexts = wanted.map(option => option.text);
  if (oldTexts.join("\n") !== newTexts.join("\n")) {
    select.replaceChildren(...wanted);
  }

  if (options.includes(current)) {
    select.value = current;
  }
}

// The Profile list. Its first choice isn't a profile: it says which profile was loaded or saved
// last, if any, and it's always the one shown. So picking any profile, even that same one
// again (after changing some ticks, say), is a change, and loads it.
function renderProfiles(idle) {
  const select = $("profile");
  const first = state.profile === null ? "(pick one to load)" : `${state.profile} (last used)`;
  const wanted = [new Option(first, "")];
  for (const name of state.profiles) {
    wanted.push(new Option(name, name));
  }

  // Only replace the options when they've changed, or the list would close while the user has it open.
  const oldTexts = [];
  for (const option of select.options) {
    oldTexts.push(option.text);
  }
  const newTexts = wanted.map(option => option.text);
  if (oldTexts.join("\n") !== newTexts.join("\n")) {
    select.replaceChildren(...wanted);
  }

  select.value = "";
  select.disabled = !idle;
  $("saveProfile").disabled = !idle;
  $("deleteProfile").disabled = !idle || state.profile === null;
}

// The parameter list: the ECU's parameters, then each device's, each under a heading. A value
// that comes in several units (a temperature in C and in F) is one row, with a list of units.
function renderParameters() {
  const list = $("parameters");
  const signature = state.parameters.map(p => p.key).join("\n");
  if (signature !== parametersSignature) {
    parametersSignature = signature;
    parameterRows = makeParameterRows(state.parameters);
    const items = [];
    let lastSource = null;
    for (const row of parameterRows) {
      // The parameters come grouped by where they're from, so a new source starts a new group.
      if (row.source !== lastSource) {
        lastSource = row.source;
        items.push(makeGroupHeading(row.source));
      }
      items.push(makeParameterItem(row));
    }
    list.replaceChildren(...items);
  }

  // Ticks can change without the list changing (another tab, or a reconnect).
  const tickedKeys = new Set();
  for (const p of state.parameters) {
    if (p.selected) tickedKeys.add(p.key);
  }
  let ticked = 0;
  for (const row of parameterRows) {
    const tickedUnits = row.units.find(u => tickedKeys.has(u.key));
    row.box.checked = tickedUnits !== undefined;
    if (row.box.checked) ticked++;
    // Show the units being read. When none is, leave the list on whatever the user picked.
    if (row.unitsList && tickedUnits !== undefined) row.unitsList.value = tickedUnits.key;
  }

  $("tickedCount").textContent = parameterRows.length ? `${ticked} of ${parameterRows.length} ticked` : "";
  applyFilter(); // "Ticked only" depends on the ticks, which may have changed
}

// Puts the parameters that are the same value in other units (the same valueKey) together,
// one row each, in the order the first of each comes.
function makeParameterRows(parameters) {
  const rows = [];
  const rowsByValueKey = new Map();
  for (const p of parameters) {
    let row = rowsByValueKey.get(p.valueKey);
    if (row === undefined) {
      row = { name: p.name, source: p.source, units: [], box: null, unitsList: null };
      rowsByValueKey.set(p.valueKey, row);
      rows.push(row);
    }
    row.units.push({ key: p.key, units: p.units });
  }
  return rows;
}

function makeGroupHeading(text) {
  const heading = document.createElement("li");
  heading.className = "group-head";
  heading.textContent = text;
  return heading;
}

// A row of the list: the tick box and name, then the units. With more than one units, the
// units are a list to pick from.
function makeParameterItem(row) {
  const box = document.createElement("input");
  box.type = "checkbox";
  row.box = box;

  const label = document.createElement("label");
  label.append(box, row.name);

  let units;
  if (row.units.length === 1) {
    units = document.createElement("span");
    units.textContent = row.units[0].units;
  } else {
    units = document.createElement("select");
    units.setAttribute("aria-label", `Units for ${row.name}`);
    for (const choice of row.units) {
      units.append(new Option(choice.units, choice.key));
    }
    row.unitsList = units;
    units.onchange = () => changeUnits(row);
  }
  units.classList.add("units");

  // SsmLogger ticks a value in one units at a time, so unticking any of its units unticks
  // whichever is ticked.
  box.onchange = () => send("select", { key: chosenKey(row), on: box.checked });

  const item = document.createElement("li");
  item.className = "parameter";
  const allUnits = row.units.map(u => u.units).join(" ");
  item.dataset.search = `${row.name} ${allUnits} ${row.source}`.toLowerCase();
  item.append(label, units);
  return item;
}

// The key of the units picked for a row: from its list, or its only units.
function chosenKey(row) {
  if (row.unitsList) return row.unitsList.value;
  return row.units[0].key;
}

// Picking other units for a ticked value reads it in those units instead: ticking them unticks
// the old ones. For a value that isn't ticked, the pick is just kept for when it is.
function changeUnits(row) {
  if (!row.box.checked) return;
  send("select", { key: chosenKey(row), on: true });
}

// Hides the parameters that don't match the filter (or aren't ticked, with "Ticked only"),
// and the headings with nothing left under them.
function applyFilter() {
  const words = $("filter").value.toLowerCase().split(/\s+/).filter(Boolean);
  const tickedOnly = $("tickedOnly").checked;

  let heading = null;
  let headingHasSomethingShown = false;
  for (const item of $("parameters").children) {
    if (item.classList.contains("group-head")) {
      if (heading) heading.hidden = !headingHasSomethingShown;
      heading = item;
      headingHasSomethingShown = false;
      continue;
    }

    const matches = words.every(word => item.dataset.search.includes(word));
    const ticked = item.querySelector("input").checked;
    item.hidden = !matches || (tickedOnly && !ticked);
    if (!item.hidden) headingHasSomethingShown = true;
  }
  if (heading) heading.hidden = !headingHasSomethingShown;
}

// The live values, as a table, tiles or gauges. Only rebuilt when what's shown changes; showRow
// fills in the values.
function renderLive() {
  // The gauge range is in it too: the same parameters from other definitions can have another range.
  const signature = state.shown.map(p => `${p.name}\t${p.units}\t${p.gaugeMin}\t${p.gaugeMax}`).join("\n");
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

  if (state.shown.length === 0) {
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
    if (cells.dial) showOnDial(cells.dial, i);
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
  for (const p of state.shown) {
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
  for (const p of state.shown) {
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

// A dial is an arc of 270°, open at the bottom: from the bottom left, over the top, to the
// bottom right. In a 120 by 104 box, its centre is at (60, 60) and its radius is 48. Each end
// is 45° below the centre, so 48 × cos 45° ≈ 33.94 to the side and the same distance down:
// (60 - 33.94, 60 + 33.94) and (60 + 33.94, 60 + 33.94). pathLength="100" means the filled
// part can be given as a percentage, with stroke-dasharray.
const dialCentre = 60;
const dialRadius = 48;
const dialArc = "M 26.06 93.94 A 48 48 0 1 1 93.94 93.94";

function makeGauges() {
  const gauges = document.createElement("div");
  gauges.className = "gauges";
  for (const p of state.shown) {
    const cells = makeCells(p);
    const name = document.createElement("div");
    name.className = "name";
    name.textContent = p.name;
    name.title = p.name; // the whole name, when it's too long for the gauge

    const dial = document.createElement("div");
    dial.className = "dial";
    dial.innerHTML =
      '<svg viewBox="0 0 120 104" aria-hidden="true">' +
      `<path class="track" d="${dialArc}" pathLength="100"/>` +
      `<path class="fill" d="${dialArc}" pathLength="100"/>` +
      '<line class="mark lowest" hidden/>' +
      '<line class="mark highest" hidden/>' +
      "</svg>";
    const reading = document.createElement("div");
    reading.className = "reading";
    reading.append(cells.value, cells.unit);
    dial.append(reading);

    // The numbers at each end of the arc.
    const start = document.createElement("span");
    const end = document.createElement("span");
    const scale = document.createElement("div");
    scale.className = "scale";
    scale.append(start, end);

    const minMax = document.createElement("div");
    minMax.className = "minmax";
    minMax.append("min ", cells.lowest, " · max ", cells.highest);

    const gauge = document.createElement("div");
    gauge.className = "gauge";
    gauge.append(name, dial, scale, minMax);
    gauges.append(gauge);

    cells.dial = {
      fill: dial.querySelector(".fill"),
      lowestMark: dial.querySelector(".mark.lowest"),
      highestMark: dial.querySelector(".mark.highest"),
      start,
      end,
    };
  }
  return gauges;
}

// Fills a gauge's arc up to its latest value, and marks the lowest and highest seen on it. The
// arc goes from the parameter's gauge range in the definitions, if they give one. If not, it
// goes from the lowest to the highest seen so far.
function showOnDial(dial, i) {
  const p = state.shown[i];
  let low = null;
  let high = null;
  let startText = "";
  let endText = "";
  if (typeof p.gaugeMin === "number" && typeof p.gaugeMax === "number") {
    low = p.gaugeMin;
    high = p.gaugeMax;
    startText = String(low);
    endText = String(high);
  } else if (lowest[i] !== undefined && highest[i] !== undefined) {
    low = lowest[i].number;
    high = highest[i].number;
    startText = lowest[i].text;
    endText = highest[i].text;
  }
  dial.start.textContent = startText;
  dial.end.textContent = endText;

  // Nothing to measure against (no range, or only one value seen so far): leave the dial empty.
  const hasRange = low !== null && high > low;
  const value = lastNumbers[i];
  let percent = 0;
  if (hasRange && typeof value === "number") {
    percent = fractionOfRange(value, low, high) * 100;
  }
  dial.fill.style.strokeDasharray = `${percent} 100`;

  showMark(dial.lowestMark, hasRange ? lowest[i] : undefined, low, high);
  showMark(dial.highestMark, hasRange ? highest[i] : undefined, low, high);
}

// How far along the range a value is, from 0 at the start to 1 at the end. A value outside the
// range stops at the end it's past.
function fractionOfRange(value, low, high) {
  const fraction = (value - low) / (high - low);
  return Math.min(1, Math.max(0, fraction));
}

// Draws a short line across the arc at a lowest or highest value, or hides it when there's
// none yet.
function showMark(mark, seen, low, high) {
  if (seen === undefined) {
    mark.setAttribute("hidden", "");
    return;
  }

  // The arc starts 135° round from pointing right (clockwise, because SVG's y goes down) and
  // goes on for 270°.
  const degrees = 135 + 270 * fractionOfRange(seen.number, low, high);
  const radians = degrees * Math.PI / 180;
  // From just inside the arc to just outside it (the arc is 10 wide).
  const inner = dialRadius - 8;
  const outer = dialRadius + 8;
  mark.setAttribute("x1", dialCentre + inner * Math.cos(radians));
  mark.setAttribute("y1", dialCentre + inner * Math.sin(radians));
  mark.setAttribute("x2", dialCentre + outer * Math.cos(radians));
  mark.setAttribute("y2", dialCentre + outer * Math.sin(radians));
  mark.removeAttribute("hidden");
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

function showRow(message) {
  // A page that has just connected can get a few rows before its first state. Without the
  // state there's nowhere to put them, so skip them.
  if (!state) return;
  lastValues = message.values;
  lastNumbers = message.numbers;
  rememberLowestAndHighest(lastValues, lastNumbers);
  showValues();
  $("rate").textContent = `${message.rowsPerSecond.toFixed(1)} rows/s`;
  $("rate").hidden = false;
}

function renderNotices() {
  const notices = state.notices.filter(text => !dismissedNotices.has(text));
  $("notices").replaceChildren(...notices.map(text => {
    const icon = document.createElement("strong");
    icon.textContent = "⚠";
    icon.setAttribute("aria-hidden", "true");
    const message = document.createElement("span");
    message.textContent = text;
    const close = document.createElement("button");
    close.textContent = "×";
    close.title = "Dismiss";
    close.setAttribute("aria-label", "Dismiss");
    close.onclick = () => { dismissedNotices.add(text); renderNotices(); };

    const banner = document.createElement("div");
    banner.className = "banner notice";
    banner.append(icon, message, close);
    return banner;
  }));
}

// Errors that came while another one was on screen. Each is shown in turn, so none is lost.
const waitingErrors = [];

function showError(title, text) {
  if ($("errorDialog").open) {
    waitingErrors.push({ title, text });
    return;
  }
  $("errorTitle").textContent = title;
  $("errorText").textContent = text;
  $("errorDialog").showModal();
}

$("errorDialog").addEventListener("close", () => {
  const next = waitingErrors.shift();
  if (next) showError(next.title, next.text);
});

// ---- Settings ----

function openSettings() {
  const settings = state.settings;
  $("logFolder").value = settings.logFolder;
  fillFolderList($("definitionFolders"), settings.definitionFolders);
  fillFolderList($("pluginFolders"), settings.pluginFolders);
  $("fastPolling").checked = settings.fastPolling;
  $("settingsPath").textContent = state.settingsPath;
  // Closing with Esc leaves returnValue as it was, so clear the last "save" or it would save again.
  $("settingsDialog").returnValue = "";
  $("settingsDialog").showModal();
}

// One text box per folder, with buttons to reorder and remove it, and one to add another.
function fillFolderList(container, folders) {
  container.replaceChildren();
  folders.forEach(folder => addFolderRow(container, folder));
  const add = makeButton("Add folder");
  add.onclick = () => addFolderRow(container, "").querySelector("input").focus();
  container.append(add);
}

function addFolderRow(container, folder) {
  const row = document.createElement("div");
  row.className = "folder";
  const input = document.createElement("input");
  input.type = "text";
  input.value = folder;
  const up = makeButton("↑");
  up.onclick = () => {
    const previous = row.previousElementSibling;
    if (previous) {
      previous.before(row);
    }
  };

  const down = makeButton("↓");
  down.onclick = () => {
    const next = row.nextElementSibling;
    // The last thing in the list is the "Add folder" button, which must stay last.
    if (next && next.classList.contains("folder")) {
      next.after(row);
    }
  };

  const remove = makeButton("Remove");
  remove.onclick = () => row.remove();

  row.append(input, up, down, remove);

  // New rows go just above the "Add folder" button (which isn't there yet while the list is first filled).
  const addButton = container.querySelector(":scope > button");
  if (addButton) {
    addButton.before(row);
  } else {
    container.append(row);
  }
  return row;
}

// type="button", so clicking it inside the settings form doesn't close the dialog.
function makeButton(text) {
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = text;
  return button;
}

function folderListValues(container) {
  return [...container.querySelectorAll(".folder input")].map(input => input.value.trim()).filter(Boolean);
}

$("settingsDialog").addEventListener("close", () => {
  if ($("settingsDialog").returnValue !== "save") return;
  send("saveSettings", {
    settings: {
      logFolder: $("logFolder").value.trim(),
      definitionFolders: folderListValues($("definitionFolders")),
      pluginFolders: folderListValues($("pluginFolders")),
      fastPolling: $("fastPolling").checked,
    },
  });
});

// ---- Buttons ----

$("refresh").onclick = () => send("refreshCables");
$("connect").onclick = () => send("connect", { cable: $("cable").value });
$("disconnect").onclick = () => send("disconnect");
$("connectDevice").onclick = () => send("connectDevice", { device: $("device").value, port: $("port").value });
$("disconnectDevices").onclick = () => send("disconnectDevices");
$("logging").onchange = () => send("setLogging", { on: $("logging").checked });
$("openLogFolder").onclick = () => send("openLogFolder");
$("settings").onclick = () => { if (state) openSettings(); };
$("filter").oninput = applyFilter;
$("tickedOnly").onchange = applyFilter;
$("resetMinMax").onclick = () => {
  lowest = [];
  highest = [];
  showValues();
};
$("quit").onclick = () => {
  if (!confirm("Stop SsmLogger? This closes any log file and disconnects everything.")) return;
  quitting = true;
  send("quit");
};

// ---- Profiles ----

// Picking a profile loads it: its parameters get ticked. The profile itself doesn't change.
$("profile").onchange = () => {
  const name = $("profile").value;
  $("profile").value = ""; // back to the first choice, so the same profile can be picked again
  if (name) send("loadProfile", { name });
};

// The saved profile with this name, ignoring capitals (file names on Windows and macOS do too,
// so "track day" would replace "Track day"), or undefined if there isn't one.
function findProfile(name) {
  return state.profiles.find(saved => saved.toLowerCase() === name.toLowerCase());
}

$("saveProfile").onclick = () => {
  const typed = prompt("Save the ticked parameters to the profile called:", state.profile ?? "");
  if (typed === null) return; // cancelled
  const name = typed.trim();
  const existing = findProfile(name);
  if (existing !== undefined && !confirm(`Replace the profile "${existing}" with what's ticked now?`)) return;
  send("saveProfile", { name });
};

$("deleteProfile").onclick = () => {
  if (state.profile === null) return;
  if (!confirm(`Delete the profile "${state.profile}"?`)) return;
  send("deleteProfile", { name: state.profile });
};

// ---- Light or dark, and table, tiles or gauges ----

// "system" follows the computer's own light or dark setting. The script at the top of
// index.html sets the theme too, before the page is drawn; this marks which button is picked.
function useTheme(choice) {
  if (choice === "light" || choice === "dark") {
    document.documentElement.dataset.theme = choice;
  } else {
    choice = "system";
    delete document.documentElement.dataset.theme;
  }
  for (const button of document.querySelectorAll("[data-theme-choice]")) {
    button.setAttribute("aria-pressed", button.dataset.themeChoice === choice);
  }
}

for (const button of document.querySelectorAll("[data-theme-choice]")) {
  button.onclick = () => {
    useTheme(button.dataset.themeChoice);
    saveSetting("theme", button.dataset.themeChoice);
  };
}

function useLiveView(view) {
  liveView = view;
  for (const button of document.querySelectorAll("[data-view-choice]")) {
    button.setAttribute("aria-pressed", button.dataset.viewChoice === view);
  }
  if (state) renderLive();
}

for (const button of document.querySelectorAll("[data-view-choice]")) {
  button.onclick = () => {
    useLiveView(button.dataset.viewChoice);
    saveSetting("liveView", button.dataset.viewChoice);
  };
}

useTheme(loadSetting("theme"));
useLiveView(liveView);
connect();
