// Live tuning on the ROM tab: how the open ROM's tables compare with the copies a patched car
// keeps. It has the line above the table, the sentences under the ROM's details in the side bar,
// and says which tables get the "differs from the car" mark.
//
// From RomTrace: { type: "liveState", romNumber, romId, patchNumber, patch, problem, writing,
// writingText, tables }, when the page connects and at each change. patch is "none", "ok" or
// "damaged", and romId and patchNumber are null unless it's "ok". problem is why nothing is read
// from the car, or "". writing and writingText are about sending changes to the car. Each table the
// patch covers is { name, state, text, cellsDiffering, cellsPastLimits, waitingCells,
// canStartFromTable }, where state is "inStep", "differs" or "notChecked", and text says it in words.
// cellsPastLimits is how many of cellsDiffering can't be sent, as they're past the table's limits.
// waitingCells is how many changed cells aren't in the car yet. Any other table is only in the ROM.
// To RomTrace: { type: "live.readAgain", romNumber, patchNumber, table } and
// { type: "live.startFrom", romNumber, patchNumber, table, from: "car" }.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { markListDiffersFromCar } from "./rom.js";
import { markTabsDifferFromCar } from "./romTabs.js";
import { askToStartFromTable, canTurnOnWriting, setUpLiveWriting, showWriting } from "./romLiveWriting.js";

let liveState = null;      // the last liveState message, or null while out of touch with RomTrace
let romState = null;       // the romState message the page shows now
let buttonsFor = null;     // which table the buttons were made for, as text, or null before the first
let startChoice = null;     // the two buttons below, which are one choice
let fromCarButton = null;   // copies the car's values into the table
let fromTableButton = null; // sends the table's values to the car
let readAgainButton = null;

// The short word for each state, beside the sentence.
const stateWords = {
  inStep: "In step",
  differs: "Differs",
  notChecked: "Not checked",
};

const gapsNote = "Reading tables from the car leaves gaps of up to about 1.2 seconds in the live values and the log.";
const turnOnFirstNote = "To send this table's values to the car instead, click Send changes to the car first.";
const pickFirstNote = "Until you pick one, changes to this table don't go to the car.";
const notSentNote = "Changes to it don't go to the car.";

export function renderLiveState(message) {
  liveState = message;
  render();
}

// Called with each romState once it's drawn, as the list and tabs may have been made again.
export function showLiveTuningFor(state) {
  romState = state;
  render();
}

// What was known of the car may be out of date by the time RomTrace is back.
export function liveLostTouch() {
  liveState = null;
  render();
}

export function setUpLiveTuning() {
  setUpLiveWriting(liveForRomOnShow);
  render();
}

function render() {
  const live = liveForRomOnShow();
  $("liveAbout").textContent = describePatch(live);
  const differing = namesThatDiffer(live);
  markListDiffersFromCar(differing);
  markTabsDifferFromCar(differing);
  showLine(live);
  showWriting(liveState, live);
}

// The last liveState, or null when it's for another ROM than the one on show. The two messages
// come separately, so one can be ahead of the other for a moment.
function liveForRomOnShow() {
  if (liveState === null || romState === null || romState.rom === null) return null;
  return liveState.romNumber === romState.romNumber ? liveState : null;
}

// For the ROM's details: whether it can be live tuned, and how its tables compare in all.
// This is the only place that says a ROM has no patch, as most haven't.
function describePatch(live) {
  if (live === null) return "";
  if (live.patch !== "ok") return live.problem;

  const covered = live.tables.length === 1 ? "1 table" : `${live.tables.length} tables`;
  const differing = live.tables.filter(table => table.state === "differs").length;
  let text = `Patched for live tuning: ${covered}.`;
  if (differing === 1) text += " 1 differs from the car.";
  if (differing > 1) text += ` ${differing} differ from the car.`;
  const waiting = live.tables.filter(table => table.waitingCells > 0).length;
  if (waiting === 1) text += " 1 has changes that aren't in the car yet.";
  if (waiting > 1) text += ` ${waiting} have changes that aren't in the car yet.`;
  if (live.problem !== "") text += ` ${live.problem}`;
  return `${text} ${gapsNote}`;
}

// ---- Which of the car's tables goes with a table on the page ----

// The name of the ROM's own table behind one on the page. For a combined table that's its base,
// as changes to it go there. A recipe lists names to try, and uses the first the ROM has.
function romTableName(table) {
  if (!table.combined || !table.recipe) return table.name;
  for (const name of table.recipe.base) {
    if (romState.tables.some(other => !other.combined && other.name === name)) return name;
  }
  return table.name;
}

// The car's side of a table on the page, or null when the patch doesn't cover it.
function carTableFor(table, live) {
  const name = romTableName(table);
  return live.tables.find(carTable => carTable.name === name) ?? null;
}

// The names of the tables to mark: those that differ, and those with changes that aren't in the car
// yet, as some may never be sent (a value past the limits, say). A combined table that can't be
// worked out is never shown, and can have the same name as one of the ROM's own tables, so it's
// left out.
function namesThatDiffer(live) {
  const names = new Set();
  if (live === null) return names;
  for (const table of romState.tables) {
    if (table.unavailable) continue;
    const carTable = carTableFor(table, live);
    if (carTable === null) continue;
    if (carTable.state === "differs" || carTable.waitingCells > 0) names.add(table.name);
  }
  return names;
}

function tableOnShow() {
  return romState.tables.find(table => table.name === romState.openTable && !table.unavailable) ?? null;
}

// ---- The line above the table ----

// Not there at all for a ROM with no patch, so it's out of the way of someone only editing ROMs.
function showLine(live) {
  const hasPatch = live !== null && live.patch !== "none";
  $("liveLine").hidden = !hasPatch;
  if (!hasPatch) return;

  setText($("liveProblem"), live.problem);
  $("liveProblem").hidden = live.problem === "";

  const table = live.patch === "ok" ? tableOnShow() : null;
  $("liveTable").hidden = table === null;
  if (table !== null) showTable(table, live);

  // With nothing in it, an empty line would still take some room.
  $("liveLine").hidden = live.problem === "" && table === null && !canTurnOnWriting(live);
}

function showTable(table, live) {
  const carTable = carTableFor(table, live);
  const isWaiting = carTable !== null && carTable.waitingCells > 0;
  const differs = carTable?.state === "differs" || isWaiting;
  setText($("liveWord"), wordFor(carTable, isWaiting));
  $("liveWord").classList.toggle("ok", carTable?.state === "inStep");
  $("liveWord").classList.toggle("car-differs", differs);
  setText($("liveText"), describeTable(table, carTable));
  setText($("liveNote"), noteFor(carTable, live));
  showButtons(table, carTable, live);
}

function wordFor(carTable, isWaiting) {
  if (carTable === null) return "Only in the ROM";
  return isWaiting ? "Not in the car yet" : stateWords[carTable.state];
}

function describeTable(table, carTable) {
  const baseName = romTableName(table);
  const isBase = baseName !== table.name;
  if (carTable === null) {
    return isBase ? `The patch doesn't cover its base table, ${baseName}.` : "The patch doesn't cover this table.";
  }
  return isBase ? `Its base table, ${baseName}: ${carTable.text}` : carTable.text;
}

function noteFor(carTable, live) {
  if (carTable === null) return live.writing === "on" ? notSentNote : "";
  if (carTable.state === "differs") {
    if (carTable.canStartFromTable) return pickFirstNote;
    return canTurnOnWriting(live) ? turnOnFirstNote : "";
  }
  // Not for changes on their way to the car: it would come and go with each one.
  const isBeingRead = carTable.state === "notChecked" && carTable.waitingCells === 0;
  // With a problem, nothing is being read, so there are no gaps.
  return isBeingRead && live.problem === "" ? gapsNote : "";
}

function showButtons(table, carTable, live) {
  $("liveButtons").hidden = carTable === null;
  if (carTable === null) return;

  const wanted = `${live.romNumber}/${live.patchNumber}/${table.name}/${carTable.name}`;
  if (buttonsFor !== wanted) {
    buttonsFor = wanted;
    makeButtons(carTable.name, live);
  }

  // Hiding the button the keyboard is on would drop its place to the start of the page.
  const focused = document.activeElement;
  const wasOnStart = focused === fromCarButton || focused === fromTableButton;
  startChoice.hidden = carTable.state !== "differs";
  fromTableButton.hidden = !carTable.canStartFromTable;
  if (wasOnStart && (startChoice.hidden || focused.hidden)) readAgainButton.focus();
}

// Made afresh for each table. Another table can come to the front while the mouse is pressed on a
// button, or the keyboard is on one, and a new button gets neither. So the old table's press can't
// change the new table.
function makeButtons(tableName, live) {
  const fields = { romNumber: live.romNumber, patchNumber: live.patchNumber, table: tableName };

  fromCarButton = document.createElement("button");
  fromCarButton.type = "button";
  fromCarButton.textContent = "Start from the car";
  fromCarButton.title = `Copy the car's values into ${tableName} in this ROM. One undo puts them all back.`;
  fromCarButton.onclick = () => send("live.startFrom", { ...fields, from: "car" });

  fromTableButton = document.createElement("button");
  fromTableButton.type = "button";
  fromTableButton.textContent = "Start from this table";
  fromTableButton.title = `Send this ROM's values of ${tableName} to the car. It asks first.`;
  fromTableButton.onclick = () => startFromTable(tableName);

  startChoice = document.createElement("span");
  startChoice.className = "live-choice";
  startChoice.setAttribute("role", "group");
  startChoice.setAttribute("aria-label", "Which values to start from");
  startChoice.append(fromCarButton, fromTableButton);

  readAgainButton = document.createElement("button");
  readAgainButton.type = "button";
  readAgainButton.textContent = "Read again";
  readAgainButton.title = `Read ${tableName} from the car again`;
  readAgainButton.onclick = () => send("live.readAgain", fields);

  $("liveButtons").replaceChildren(startChoice, readAgainButton);
}

// How many cells differ is looked up now, as it can change while the button stays the same.
function startFromTable(tableName) {
  const live = liveForRomOnShow();
  const carTable = live?.tables.find(table => table.name === tableName);
  if (carTable?.canStartFromTable) askToStartFromTable(carTable, live);
}

// Only when it differs, or a screen reader could say it again after every piece that's read.
function setText(element, text) {
  if (element.textContent !== text) element.textContent = text;
}
