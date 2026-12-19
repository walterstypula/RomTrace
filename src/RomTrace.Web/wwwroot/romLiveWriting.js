// Sending changes to the car's tables while the engine runs: the question before it's turned on,
// the line at the top that shows while it's on, why it went off, and the warning before a whole
// table is sent.
//
// It uses these parts of RomTrace's liveState message: writing is "off" when it can't be turned on
// now, "ask" when the user can turn it on, "turningOn" while waiting for the car, and "on".
// writingText says that it's being turned on, or why it couldn't be or went off, or is "".
// To RomTrace: { type: "live.allowWriting", on, romNumber, patchNumber }, and
// { type: "live.startFrom", romNumber, patchNumber, table, from: "table", cells }, where cells is
// how many the user was told will change.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { showError } from "./messages.js";
import { focusFrontTab } from "./romTabs.js";

// The question on screen, or null. { romNumber, patchNumber, table, cells }, with table and cells
// null when it's about turning on writing.
let question = null;

// anyRom is the last liveState, or null while out of touch with RomTrace. live is the same, but null
// when it's for another ROM than the one on show. The line at the top goes by anyRom: changes
// going to the car must never be hidden because the rest of the page is a moment behind.
export function showWriting(anyRom, live) {
  if (question !== null && !stillStands(question, live)) dropQuestion();

  const focused = document.activeElement; // before hiding anything, as that can lose it
  showSign(anyRom);
  $("liveAllow").hidden = !canTurnOnWriting(live);
  if ((focused === $("liveAllow") || focused === $("liveStop")) && focused.hidden) moveFocusOn();
}

export function canTurnOnWriting(live) {
  return live !== null && live.writing === "ask";
}

function showSign(anyRom) {
  const isOn = anyRom !== null && anyRom.writing === "on";
  let text = "";
  if (isOn) {
    text = `Changes to patched tables go to the car, ROM ${anyRom.romId}.`;
  } else if (anyRom !== null) {
    text = anyRom.writingText;
  }
  // Only when it differs, or a screen reader could say it again after every change.
  if ($("liveSignText").textContent !== text) $("liveSignText").textContent = text;
  $("liveSign").classList.toggle("showing", text !== "");
  $("liveSign").classList.toggle("on", isOn);
  // Also while it's being turned on, so the user can change their mind.
  $("liveStop").hidden = !isOn && anyRom?.writing !== "turningOn";
}

// The button the keyboard was on has just been hidden, which would drop its place to the start of
// the page.
function moveFocusOn() {
  if (!$("liveStop").hidden) {
    $("liveStop").focus();
  } else if (!$("liveAllow").hidden) {
    $("liveAllow").focus();
  } else {
    focusFrontTab();
  }
}

// ---- The questions ----

function askToTurnOn(live) {
  ask(
    "Send changes to the car?",
    `This writes to the running engine, ROM ${live.romId}. Check that this is the right car and the right ROM file. Changes to patched tables then go to the car as you make them. Switching the car off puts back what was flashed.`,
    "Send changes",
    { romNumber: live.romNumber, patchNumber: live.patchNumber, table: null, cells: null });
}

// Values past the table's limits are never sent.
function cellsToSend(carTable) {
  return carTable.cellsDiffering - carTable.cellsPastLimits;
}

export function askToStartFromTable(carTable, live) {
  const cells = cellsToSend(carTable);
  const willChange = cells === 1 ? "1 cell in the car will change to this ROM's value" : `${cells} cells in the car will change to this ROM's values`;
  const pastLimits = carTable.cellsPastLimits;
  const staying = pastLimits === 0 ? "" : ` ${pastLimits} more won't change, as this ROM's value is past the table's limits.`;
  ask(
    `Start from this table, ${carTable.name}?`,
    `This writes to the running engine, ROM ${live.romId}. ${willChange}.${staying} Changes you make to this table then go to the car too.`,
    "Start from this table",
    { romNumber: live.romNumber, patchNumber: live.patchNumber, table: carTable.name, cells });
}

// In a window of the page's own. The browser's own question would hold up RomTrace's messages, so
// the page couldn't notice that the car or the ROM changed while it was up.
function ask(title, text, yesText, about) {
  question = about;
  $("liveQuestionTitle").textContent = title;
  $("liveQuestionText").textContent = text;
  $("liveQuestionYes").textContent = yesText;
  // Closing with Esc leaves returnValue as it was, so clear the last answer first.
  $("liveQuestion").returnValue = "";
  $("liveQuestion").showModal();
}

function questionClosed() {
  const about = question;
  question = null;
  if (about === null || $("liveQuestion").returnValue !== "yes") return;

  const numbers = { romNumber: about.romNumber, patchNumber: about.patchNumber };
  if (about.table === null) {
    send("live.allowWriting", { ...numbers, on: true });
  } else {
    send("live.startFrom", { ...numbers, table: about.table, from: "table", cells: about.cells });
  }
}

// Whether what the user is being asked about is still how things are.
function stillStands(about, live) {
  if (live === null || live.romNumber !== about.romNumber || live.patchNumber !== about.patchNumber) return false;
  if (about.table === null) return canTurnOnWriting(live);
  const carTable = live.tables.find(table => table.name === about.table);
  return carTable !== undefined && carTable.canStartFromTable && cellsToSend(carTable) === about.cells;
}

function dropQuestion() {
  question = null; // first, so closing the window isn't taken as an answer
  $("liveQuestion").close();
  showError("Nothing was sent to the car", "The ROM, the car or the table changed while the question was showing. Look at how it is now, and try again.");
}

// getLive gives the liveState for the ROM on show, or null.
export function setUpLiveWriting(getLive) {
  $("liveAllow").onclick = () => {
    const live = getLive();
    if (canTurnOnWriting(live)) askToTurnOn(live);
  };
  // At once and without a question, and whichever ROM or patch it is by now.
  $("liveStop").onclick = () => send("live.allowWriting", { on: false });
  $("liveQuestion").addEventListener("close", questionClosed);
}
