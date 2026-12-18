// Live tuning on the ROM tab: how the open ROM's tables compare with the copies a patched car
// keeps. It has the line above the table, the sentences under the ROM's details in the side bar,
// and says which tables get the "differs from the car" mark.
//
// From RomTrace: { type: "liveState", romNumber, patchNumber, patch, problem, writing, tables },
// when the page connects and at each change. patch is "none", "ok" or "damaged", and patchNumber is
// null unless it's "ok". problem is why nothing is read from the car, or "". Each table the
// patch covers is { name, state, text, cellsDiffering, waitingCells }, where state is "inStep",
// "differs" or "notChecked", and text says it in words. Any other table is only in the ROM.
// To RomTrace: { type: "live.readAgain", romNumber, patchNumber, table } and
// { type: "live.startFrom", romNumber, patchNumber, table, from: "car" }.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { markListDiffersFromCar } from "./rom.js";
import { markTabsDifferFromCar } from "./romTabs.js";

let liveState = null;      // the last liveState message, or null while out of touch with RomTrace
let romState = null;       // the romState message the page shows now
let buttonsFor = null;     // which table the buttons were made for, as text, or null before the first
let startButton = null;    // copies the car's values into the table
let readAgainButton = null;

// The short word for each state, beside the sentence.
const stateWords = {
  inStep: "In step",
  differs: "Differs",
  notChecked: "Not checked",
};

const gapsNote = "Reading tables from the car leaves gaps of up to about 1.2 seconds in the live values and the log.";
const onlyFromCarNote = "Sending this ROM's table to the car instead comes later: nothing is written to the car yet.";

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

function render() {
  const live = liveForRomOnShow();
  $("liveAbout").textContent = describePatch(live);
  const differing = namesThatDiffer(live);
  markListDiffersFromCar(differing);
  markTabsDifferFromCar(differing);
  showLine(live);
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

// The names of the tables to mark. A combined table that can't be worked out is never shown, and
// can have the same name as one of the ROM's own tables, so it's left out.
function namesThatDiffer(live) {
  const names = new Set();
  if (live === null) return names;
  for (const table of romState.tables) {
    if (table.unavailable) continue;
    if (carTableFor(table, live)?.state === "differs") names.add(table.name);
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

  // With neither, an empty line would still take some room.
  $("liveLine").hidden = live.problem === "" && table === null;
}

function showTable(table, live) {
  const carTable = carTableFor(table, live);
  const differs = carTable?.state === "differs";
  setText($("liveWord"), carTable === null ? "Only in the ROM" : stateWords[carTable.state]);
  $("liveWord").classList.toggle("ok", carTable?.state === "inStep");
  $("liveWord").classList.toggle("car-differs", differs);
  setText($("liveText"), describeTable(table, carTable));
  setText($("liveNote"), noteFor(carTable, live));
  showButtons(table, carTable, live);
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
  if (carTable?.state === "differs") return onlyFromCarNote;
  // With a problem, nothing is being read, so there are no gaps.
  if (carTable?.state === "notChecked" && live.problem === "") return gapsNote;
  return "";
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
  const wasOnStart = document.activeElement === startButton;
  startButton.hidden = carTable.state !== "differs";
  if (wasOnStart && startButton.hidden) readAgainButton.focus();
}

// Made afresh for each table. Another table can come to the front while the mouse is pressed on a
// button, or the keyboard is on one, and a new button gets neither. So the old table's press can't
// change the new table.
function makeButtons(tableName, live) {
  const fields = { romNumber: live.romNumber, patchNumber: live.patchNumber, table: tableName };

  startButton = document.createElement("button");
  startButton.type = "button";
  startButton.textContent = "Start from the car";
  startButton.title = `Copy the car's values into ${tableName} in this ROM. One undo puts them all back.`;
  startButton.onclick = () => send("live.startFrom", { ...fields, from: "car" });

  readAgainButton = document.createElement("button");
  readAgainButton.type = "button";
  readAgainButton.textContent = "Read again";
  readAgainButton.title = `Read ${tableName} from the car again`;
  readAgainButton.onclick = () => send("live.readAgain", fields);

  $("liveButtons").replaceChildren(startButton, readAgainButton);
}

// Only when it differs, or a screen reader could say it again after every piece that's read.
function setText(element, text) {
  if (element.textContent !== text) element.textContent = text;
}
