// SsmLogger's UI. Everything happens in the SsmLogger program; this page only shows what it
// says and sends it what the user does, over a WebSocket.
//
// From SsmLogger, as JSON:
//   { type: "state", ... }  everything to show; sent whenever any of it changes. See render().
//   { type: "row", values, rowsPerSecond }  one row of live values, in the order of state.shown.
//   { type: "error", title, text }  something the user should see straight away.
// To SsmLogger: { type: "connect", cable: "COM3" } and so on. See Command in UiMessages.cs.

"use strict";

const $ = id => document.getElementById(id);

let socket = null;
let state = null;                // the last state message
let shownSignature = "";         // which rows the live table has, so it's only rebuilt when they change
let parametersSignature = "";    // the same for the parameter list
const dismissedNotices = new Set();
let quitting = false;            // the user clicked Quit, so a closed socket is expected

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

  $("ecu").textContent = s.ecu ?? "Not connected";
  $("devices").textContent = s.devices.length ? "Connected: " + s.devices.join(", ") : "No devices connected";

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
  renderLiveTable();

  $("status").textContent = s.status;
  if (!s.reading) $("rate").textContent = "";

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

function renderParameters() {
  const list = $("parameters");
  const signature = state.parameters.map(p => p.key).join("\n");
  if (signature !== parametersSignature) {
    parametersSignature = signature;
    list.replaceChildren(...state.parameters.map(p => {
      const item = document.createElement("li");
      item.dataset.key = p.key;
      item.dataset.search = `${p.name} ${p.units} ${p.source}`.toLowerCase();
      const label = document.createElement("label");
      const box = document.createElement("input");
      box.type = "checkbox";
      box.onchange = () => send("select", { key: p.key, on: box.checked });
      const source = document.createElement("span");
      source.className = "source";
      source.textContent = p.source;
      label.append(box, `${p.name} (${p.units})`, source);
      item.append(label);
      return item;
    }));
    applyFilter();
  }

  // Ticks can change without the list changing (another tab, or a reconnect).
  const items = list.children;
  state.parameters.forEach((p, i) => { items[i].querySelector("input").checked = p.selected; });
}

function applyFilter() {
  const words = $("filter").value.toLowerCase().split(/\s+/).filter(Boolean);
  for (const item of $("parameters").children) {
    item.hidden = !words.every(word => item.dataset.search.includes(word));
  }
}

function renderLiveTable() {
  const signature = state.shown.map(p => `${p.name}\t${p.units}`).join("\n");
  if (signature === shownSignature) return;
  shownSignature = signature;
  $("live").replaceChildren(...state.shown.map(p => {
    const name = document.createElement("td");
    name.textContent = p.name;
    const value = document.createElement("td");
    value.className = "value"; // showRow fills this in
    const units = document.createElement("td");
    units.textContent = p.units;

    const row = document.createElement("tr");
    row.append(name, value, units);
    return row;
  }));
}

function showRow(message) {
  // A page that has just connected can get a few rows before its first state (see
  // ClientHub.RunAsync). Without the state there's no table to put them in, so skip them.
  if (!state) return;
  const rows = $("live").rows;
  message.values.forEach((value, i) => { if (rows[i]) rows[i].cells[1].textContent = value; });
  $("rate").textContent = `${message.rowsPerSecond.toFixed(1)} rows per second`;
}

function renderNotices() {
  const notices = state.notices.filter(text => !dismissedNotices.has(text));
  $("notices").replaceChildren(...notices.map(text => {
    const banner = document.createElement("div");
    banner.className = "banner notice";
    const message = document.createElement("span");
    message.textContent = text;
    const close = document.createElement("button");
    close.textContent = "Dismiss";
    close.onclick = () => { dismissedNotices.add(text); renderNotices(); };
    banner.append(message, close);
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

connect();
