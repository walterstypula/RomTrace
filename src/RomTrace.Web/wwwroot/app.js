// RomTrace's UI. Everything happens in the RomTrace program; this page only shows what it
// says and sends it what the user does, over a WebSocket. This file starts the page and draws
// the rail and status bar; each other part of the page has a file of its own.
//
// From the server, as JSON:
//   { type: "state", ... }  everything to show; sent whenever any of it changes. See render().
//   { type: "row", values, numbers, rowsPerSecond }  one row of live values, in the order of
//       state.shown: as text to show, and as numbers (null for no value) for min/max and gauges.
//   { type: "error", title, text }  something the user should see straight away.
//   { type: "replayError", title, text }  the same, about replaying or analysing a log.
//   { type: "romState", ... }, { type: "romTable", ... } and { type: "romTrace", ... }  the ROM
//       tab; see rom.js, romTabs.js, romTable.js and romTrace.js.
//   { type: "agentState", ... }  whether an AI agent may work on the ROM; see agentSwitch.js.
//   { type: "liveState", ... }  how the ROM's tables compare with a patched car's, and whether
//       changes go to it; see romLive.js and romLiveWriting.js.
//   { type: "patchState", ... }  the live tuning patch the ROM has, and what can be made; see romPatch.js.
//   { type: "patchDraftOffer", ... } and { type: "patchDraftResult", ... }  drafting the patch data
//       file from the ROM; see romPatchDraft.js.
//   { type: "romCombinedCheck", ... } and { type: "romCombinedDone", ... }  the answers to
//       checking, saving and removing combined tables; see romCombinedBuilder.js.
//   { type: "replayState", ... }  replaying logs on the ROM tab; see replay.js.
//   { type: "logAnalysis", ... }  a whole log for the Analyze page; see analyze.js.
// To the server: { type: "connect", cable: "COM3" } and so on; see the send() calls.

import { $, replaceOptions } from "./dom.js";
import { connect, send, quit } from "./connection.js";
import { setUpViewButtons, setUpTabButtons } from "./choices.js";
import { renderParameters, applyFilter, setUpParametersButton } from "./parameters.js";
import { renderLive, useLiveView, resetMinMax, showRow, setUpLive } from "./live.js";
import { renderProfiles, setUpProfileButtons } from "./profiles.js";
import { openSettings, setUpSettingsDialog, showTheme, setCanPickFolders, folderPicked, stopWaitingForFolder } from "./settings.js";
import { renderNotices, showError, setUpErrorDialog } from "./messages.js";
import { renderRomState, romHasUnsavedChanges, setUpRomButtons } from "./rom.js";
import { renderRomTable, setUpRomGrid } from "./romTable.js";
import { setUpTabs, forgetPlaces } from "./romTabs.js";
import { focusPickedTable, setUpTableSwitcher } from "./romTableSwitcher.js";
import { showCombinedCheck, showCombinedDone, builderLostTouch, setUpCombinedBuilder } from "./romCombinedBuilder.js";
import { showTrace, showKnocks, setUpTrace } from "./romTrace.js";
import { drawWhenNotTyping, forgetWaiting, setUpWaitForTyping } from "./waitForTyping.js";
import { renderAgentState, showAgentSwitchFor, agentLostTouch, setUpAgentSwitch } from "./agentSwitch.js";
import { renderLiveState, showLiveTuningFor, liveLostTouch, setUpLiveTuning } from "./romLive.js";
import { renderPatchState, showPatchFor, patchLostTouch, setUpPatchWindow } from "./romPatch.js";
import { showDraftForCar, renderDraftOffer, renderDraftResult, draftLostTouch, setUpPatchDraft } from "./romPatchDraft.js";
import { renderReplayState, setUpReplay } from "./replay.js";
import { showAnalyzeLogs, showAnalysis, stopWaitingForLog, setUpAnalyze } from "./analyze.js";
import { setUpPopups, setUpPopup } from "./popups.js";
import { setUpSideTabs } from "./sideTabs.js";

let state = null;                // the last state message

function receive(message) {
  switch (message.type) {
    case "state":
      state = message;
      render();
      showDraftForCar(message.carRomId);
      break;
    case "row":
      // A page that has just connected can get a few rows before its first state. Without the
      // state there's nowhere to put them, so skip them.
      if (state) showRow(message);
      break;
    case "error":
      showError(message.title, message.text);
      break;
    case "replayError":
      // Only a replay's own error means a log the Analyze page asked for isn't coming.
      showError(message.title, message.text);
      stopWaitingForLog();
      break;
    case "romState":
      // Straight away, as the line about the AI agent must always name the right file, even
      // while the rest waits.
      showAgentSwitchFor(message);
      drawWhenNotTyping(message);
      break;
    case "romTable":
    case "romTrace":
    case "romKnocks":
      drawWhenNotTyping(message);
      break;
    case "agentState":
      renderAgentState(message);
      break;
    case "liveState":
      renderLiveState(message);
      break;
    case "patchState":
      renderPatchState(message);
      break;
    case "patchDraftOffer":
      renderDraftOffer(message);
      break;
    case "patchDraftResult":
      renderDraftResult(message);
      break;
    case "romCombinedCheck":
      showCombinedCheck(message);
      break;
    case "romCombinedDone":
      showCombinedDone(message);
      break;
    case "folderPicked":
      folderPicked(message);
      break;
    case "replayState":
      renderReplayState(message);
      showAnalyzeLogs(message.logFiles);
      break;
    case "logAnalysis":
      showAnalysis(message);
      break;
  }
}

// Draws one of the messages that can wait until the user has finished typing.
function drawRomMessage(message) {
  switch (message.type) {
    case "romState":
      renderRomState(message);
      showLiveTuningFor(message);
      showPatchFor(message);
      setCanPickFolders(message.canPickFiles);
      break;
    case "romTable":
      renderRomTable(message);
      focusPickedTable(message.romNumber, message.name);
      break;
    case "romTrace":
      showTrace(message);
      break;
    case "romKnocks":
      showKnocks(message);
      break;
  }
}

// ---- Drawing the page from the state ----

function render() {
  const s = state;
  // Everything works while reading (RomTrace reads whatever is connected and ticked). Only
  // while connecting do the buttons wait.
  const idle = !s.busy;

  showTheme(s);
  fillSelect($("cable"), s.cables);
  fillSelect($("device"), s.deviceTypes, "No device plugins installed");
  fillSelect($("port"), s.ports, "No COM ports");

  $("devices").textContent = s.devices.length ? "Connected: " + s.devices.join(", ") : "No devices connected";
  $("devices").classList.toggle("ok", s.devices.length > 0);
  showConnectionChip(s);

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

  renderProfiles(s, idle);
  renderParameters(s);
  $("parameters").classList.toggle("disabled", !idle);
  renderLive(s.shown);

  // A log file is only being written while something is read, as well as logging being on.
  $("recording").hidden = !(s.logging && s.reading);
  $("status").textContent = s.status;
  if (!s.reading) $("rate").hidden = true;

  renderNotices(s.notices);
}

// The connection in a word on the rail, which is narrow, and in full at the top of its panel:
// the ECU, and how many other devices.
function showConnectionChip(s) {
  let word = s.ecu === null ? "Not connected" : "Connected";
  let detail = s.ecu === null ? "Not connected" : `Connected · ${s.ecu}`;
  // With only a device connected, the word says so, as "Not connected" would look like nothing is.
  if (s.ecu === null && s.devices.length === 1) word = "1 device";
  if (s.ecu === null && s.devices.length > 1) word = `${s.devices.length} devices`;
  if (s.busy) {
    word = "Connecting...";
    detail = "Connecting...";
  }
  if (s.devices.length === 1) detail += " · 1 device";
  if (s.devices.length > 1) detail += ` · ${s.devices.length} devices`;
  $("connectionText").textContent = word;
  $("connectionDetail").textContent = detail;
  $("connectionChip").classList.toggle("ok", s.ecu !== null);
}

// Fills a drop-down list. With no options, it shows emptyText instead (with the value "",
// so it can't be sent as a choice). Keeps the user's choice if it's still in the list.
function fillSelect(select, options, emptyText) {
  const current = select.value;

  const wanted = options.map(text => new Option(text, text));
  if (wanted.length === 0) {
    wanted.push(new Option(emptyText ?? "", ""));
  }

  replaceOptions(select, wanted);

  if (options.includes(current)) {
    select.value = current;
  }
}

// ---- Buttons ----

$("refresh").onclick = () => send("refreshCables");
$("connect").onclick = () => send("connect", { cable: $("cable").value });
$("disconnect").onclick = () => send("disconnect");
$("connectDevice").onclick = () => send("connectDevice", { device: $("device").value, port: $("port").value });
$("disconnectDevices").onclick = () => send("disconnectDevices");
$("logging").onchange = () => send("setLogging", { on: $("logging").checked });
$("openLogFolder").onclick = () => send("openLogFolder");
$("settings").onclick = () => { if (state) openSettings(state); };
$("filter").oninput = applyFilter;
$("tickedOnly").onchange = applyFilter;
$("resetMinMax").onclick = resetMinMax;
$("quit").onclick = () => {
  let question = "Stop RomTrace? This closes any log file and disconnects everything.";
  if (romHasUnsavedChanges()) question += " The ROM's changes that aren't saved will be lost.";
  if (!confirm(question)) return;
  quit();
};

// ---- Starting ----

setUpPopups();
setUpPopup($("connectionChip"), $("connectionPanel"));
setUpLive();
setUpParametersButton();
setUpViewButtons(useLiveView);
setUpProfileButtons();
setUpSettingsDialog();
setUpErrorDialog();
setUpSideTabs();
setUpRomButtons();
setUpTabs();
setUpTableSwitcher();
setUpRomGrid();
setUpWaitForTyping(drawRomMessage);
setUpAgentSwitch();
setUpLiveTuning();
setUpPatchWindow();
setUpPatchDraft();
setUpCombinedBuilder();
setUpTrace();
setUpReplay();
setUpAnalyze();
setUpTabButtons();
connect(receive, () => {
  stopWaitingForFolder();
  stopWaitingForLog();
  builderLostTouch();
  forgetPlaces();
  forgetWaiting();
  agentLostTouch();
  liveLostTouch();
  patchLostTouch();
  draftLostTouch();
});
