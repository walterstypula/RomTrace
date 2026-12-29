// The "Live tuning patch" window: the user picks which tables of the open ROM the ECU reads from
// RAM, and puts the patch in the ROM, changes it or takes it out. It then shows what was changed.
//
// From RomTrace: { type: "patchState", romNumber, problem, hasPatch, ramFree, tables, changes,
// checksums, toCheck }, when the page connects, when the ROM changes, and after each command below,
// also one that failed. problem is why no patch can be made, or "". ramFree is the bytes there are for
// tables. Each table is { name, group, picked, bytes, goesWith, problem }: picked is whether the
// patch covers it or, without a patch, whether it's suggested. goesWith has every table that's
// ticked and unticked with it, and problem is why it can't be picked, or "". changes has a sentence
// for each thing the patch changed, and checksums says what saving does about them.
// toCheck has a sentence for each thing still to be checked by hand, if the file with what's known
// about the ECU is an unchecked draft, and is empty otherwise.
// To RomTrace, each with romNumber: { type: "patch.look" } to read what's known about the ROM's ECU
// again, { type: "patch.make", tables } and { type: "patch.takeOut" }.

import { $, fillList, makeElement, setText } from "./dom.js";
import { send } from "./connection.js";
import { saveAs, setWarningBeforeSaving } from "./rom.js";
import { showDraftFor } from "./romPatchDraft.js";

let patchState = null;     // the last patchState message, or null while out of touch with RomTrace
let romState = null;       // the romState message the page shows now
let choicesFor = null;     // { romNumber, patch } the choices below were made for, or null before the first
const choices = new Map(); // what the user ticked (true) or unticked (false), by table name, until it's in the patch
let waitingFor = null;     // "look", "make" or "takeOut" while waiting for RomTrace's answer, or null
let note = "";             // what the user should know about what just happened, or ""
let showsRomStatus = false; // whether RomTrace's own words on the last thing done are about this window
let boxes = [];            // the tick box of each table in the list, in the order they came
let listSignature = null;  // the tables in the list now, as text, so it's only made again when they change

const waitingTexts = {
  look: "Looking at this ROM...",
  make: "Making the patch and trying it on a pretend processor. This can take some seconds...",
  takeOut: "Taking the patch out...",
};

// ---- What RomTrace says ----

export function renderPatchState(message) {
  const wasMaking = waitingFor === "make";
  patchState = message;
  // If the ROM is changed elsewhere while waiting, that message ends the wait too. The buttons are
  // then back early, which does no harm: a patch that was being made is refused, as the ROM isn't
  // the same any more, and the user is told.
  waitingFor = null;
  const patchChanged = forgetOldChoices(message);
  render();

  // What was changed and the warning are below the tables, so the user is taken there. For someone
  // using a screen reader, it's read out.
  if (wasMaking && patchChanged && $("patchDialog").open) $("patchResultTitle").focus();
}

// The ticks are kept when only a table's values changed, but not for another ROM or another patch.
// Gives true if it's the same ROM with its patch changed.
function forgetOldChoices(message) {
  const before = choicesFor;
  choicesFor = { romNumber: message.romNumber, patch: JSON.stringify([message.hasPatch, message.changes]) };
  const sameRom = before !== null && before.romNumber === choicesFor.romNumber;
  if (sameRom && before.patch === choicesFor.patch) return false;

  choices.clear();
  if (!sameRom) return false;
  note = "";
  showsRomStatus = true;
  return true;
}

// Called with each romState once it's drawn.
export function showPatchFor(state) {
  const isOtherRom = romState !== null && romState.romNumber !== state.romNumber;
  romState = state;
  if (state.rom === null && $("patchDialog").open) $("patchDialog").close();
  if (state.rom !== null && isOtherRom) {
    showsRomStatus = false;
    note = `Another ROM was opened, so this is about ${state.rom.file} now.`;
  }
  render();
}

// No answer is coming to what was sent before. The ticks stay, for when RomTrace is back.
export function patchLostTouch() {
  patchState = null;
  waitingFor = null;
  render();
}

// The last patchState, or null when it's for another ROM than the one on show. The two messages
// come separately, so one can be ahead of the other for a moment.
function patchForRomOnShow() {
  if (patchState === null || romState === null || romState.rom === null) return null;
  return patchState.romNumber === romState.romNumber ? patchState : null;
}

// ---- Drawing ----

function render() {
  const hasRom = romState !== null && romState.rom !== null;
  $("patchOpen").disabled = !hasRom;
  if (!hasRom) return;

  const patch = patchForRomOnShow();
  showRom(romState.rom);
  showProblem(patch);
  showDraftFor(romState, patch);
  showTables(patch);
  showRam(patch);
  showResult(patch);
  showStatus(patch);
  showButtons(patch);
}

// Which car's ROM it is, so a patch isn't put in another customer's.
function showRom(rom) {
  setText($("patchRom"), `${rom.file} · ${rom.xmlId} · ${rom.car}`);
  $("patchUnsaved").hidden = !rom.unsaved;
}

function showProblem(patch) {
  const problem = patch === null ? "" : patch.problem;
  setText($("patchProblem"), problem);
  $("patchProblem").hidden = problem === "";
  $("patchIsThere").hidden = patch === null || !patch.hasPatch;
}

function showTables(patch) {
  $("patchTablesPart").hidden = patch === null || patch.tables.length === 0;
  if (patch === null) return;
  makeListIfChanged(patch.tables);

  const canPick = patch.problem === "" && waitingFor !== "make" && waitingFor !== "takeOut";
  patch.tables.forEach((table, index) => {
    const box = boxes[index];
    box.checked = isTicked(table);
    box.disabled = !canPick || table.problem !== "";
  });
}

function isTicked(table) {
  if (table.problem !== "") return false;
  return choices.get(table.name) ?? table.picked;
}

function tickedTables(patch) {
  return patch.tables.filter(isTicked);
}

// How many bytes are left for more tables; below 0 when those ticked don't fit.
function ramLeft(patch) {
  let left = patch.ramFree;
  for (const table of tickedTables(patch)) {
    left -= table.bytes;
  }
  return left;
}

function showRam(patch) {
  $("patchRam").hidden = patch === null || patch.tables.length === 0;
  if (patch === null) return;
  const left = ramLeft(patch);
  const text = left >= 0
    ? `RAM left: ${left} of ${patch.ramFree} bytes.`
    : `The ticked tables need ${-left} bytes more than the ${patch.ramFree} bytes of RAM there are.`;
  setText($("patchRam"), text);
  $("patchRam").classList.toggle("too-much", left < 0);
}

// What the patch in the ROM changed, and what to know before it goes in a car.
function showResult(patch) {
  const hasPatch = patch !== null && patch.hasPatch;
  $("patchResult").hidden = !hasPatch;
  if (!hasPatch) return;

  setText($("patchChecksums"), patch.checksums);
  fillList($("patchChanges"), patch.changes);
}

function showStatus(patch) {
  let text = note;
  if (note === "" && showsRomStatus) text = romState.status;
  if (patch === null) text = patchState === null ? "Out of touch with RomTrace." : waitingTexts.look;
  if (waitingFor !== null) text = waitingTexts[waitingFor];
  setText($("patchStatus"), text);
}

function showButtons(patch) {
  const isReady = patch !== null && waitingFor === null && !romState.busy;
  const hasPatch = patch !== null && patch.hasPatch;
  const reason = patch === null ? "" : whyNotMake(patch);

  setText($("patchMake"), hasPatch ? "Change the patch" : "Make the patch");
  $("patchMake").disabled = !isReady || reason !== "";
  setText($("patchWhyNot"), reason);
  $("patchTakeOut").hidden = !hasPatch;
  $("patchTakeOut").disabled = !isReady;
  $("patchSaveAs").disabled = !isReady;
}

// Why the patch can't be made with what's ticked, or "" if it can.
function whyNotMake(patch) {
  if (patch.problem !== "") {
    return patch.hasPatch ? "The patch can't be changed. The top of this window says why." : "No patch can be made. The top of this window says why.";
  }
  if (tickedTables(patch).length === 0) {
    return patch.hasPatch ? "Tick at least one table, or take the patch out." : "Tick at least one table.";
  }
  if (ramLeft(patch) < 0) return "There isn't enough RAM. Untick some tables.";
  // Making the same one again would give it a new number, and the car would need flashing for nothing.
  if (patch.hasPatch && patch.tables.every(table => isTicked(table) === table.picked)) {
    return "To change the patch, tick or untick a table.";
  }
  return "";
}

// ---- The list of tables ----

// Made again only when the tables change, so the box the keyboard is on isn't swept away.
function makeListIfChanged(tables) {
  const signature = JSON.stringify(tables.map(table => [table.name, table.group, table.bytes, table.goesWith, table.problem]));
  if (signature === listSignature) return;
  listSignature = signature;

  const hadFocus = $("patchTables").contains(document.activeElement);
  boxes = [];
  const groups = new Map(); // each group's box, by its name, in the order they first come
  for (const table of tables) {
    if (!groups.has(table.group)) groups.set(table.group, makeGroup(table.group));
    groups.get(table.group).append(makeRow(table));
  }
  $("patchTables").replaceChildren(...groups.values());
  if (hadFocus) $("patchTitle").focus();
}

function makeGroup(name) {
  const group = document.createElement("fieldset");
  const heading = document.createElement("legend");
  heading.textContent = name === "" ? "Other" : name;
  group.append(heading);
  return group;
}

function makeRow(table) {
  const number = boxes.length;
  const box = document.createElement("input");
  box.type = "checkbox";
  box.onchange = () => tick(table, box.checked);
  boxes.push(box);

  const name = makeElement("span", "patch-table-name", table.name);
  const bytes = makeElement("span", "muted", `${table.bytes} bytes`);
  const label = document.createElement("label");
  label.append(box, name, bytes);

  const row = makeElement("div", "patch-table");
  row.append(label);

  const about = describeRow(table);
  if (about !== "") {
    const line = makeElement("p", table.problem === "" ? "muted" : "patch-table-problem", about);
    line.id = `patchTableAbout${number}`;
    box.setAttribute("aria-describedby", line.id);
    row.append(line);
  }
  return row;
}

function describeRow(table) {
  if (table.problem !== "") return `Can't be picked. ${table.problem}`;
  if (table.goesWith.length > 0) return `Ticked and unticked together with ${table.goesWith.join(", ")}.`;
  return "";
}

// The ECU switches between tables that go together, so a patch with only some of them could have
// the user changing one the engine isn't using.
function tick(table, isOn) {
  choices.set(table.name, isOn);
  for (const other of table.goesWith) {
    choices.set(other, isOn);
  }
  note = "";
  showsRomStatus = false;
  render();
}

// ---- The buttons ----

function openWindow() {
  note = "";
  showsRomStatus = false;
  render();
  $("patchDialog").showModal();
  // The user may just have added the file with what's known about this ECU.
  ask("look", "patch.look");
}

function makePatch() {
  const patch = patchForRomOnShow();
  if (patch === null) return;
  ask("make", "patch.make", { tables: tickedTables(patch).map(table => table.name) });
}

// Sends a command about the ROM on show, unless one is still waiting for its answer.
function ask(what, type, fields = {}) {
  const patch = patchForRomOnShow();
  if (patch === null || waitingFor !== null) return;
  if (!send(type, { romNumber: patch.romNumber, ...fields })) return;

  waitingFor = what;
  note = "";
  showsRomStatus = false;
  render();
  // The button that was pressed can't be used while waiting, which would drop the keyboard's place.
  if (what !== "look") $("patchStatus").focus();
}

function saveRom() {
  note = "";
  showsRomStatus = true; // it says where the ROM was saved, and whether its checksums were fixed
  saveAs();
  render();
}

// What to ask before the ROM is saved, or "". Saving isn't refused: the user may only want to look
// around, or use the Simulator.
function warningBeforeSaving() {
  const patch = patchForRomOnShow();
  if (patch === null || !patch.hasPatch || patch.toCheck.length === 0) return "";
  return "This ROM's live tuning patch is from a draft that isn't checked. If the draft is wrong, the car may not start, or the engine could be damaged. The checks are listed in the Live tuning patch window. Save it anyway?";
}

export function setUpPatchWindow() {
  $("patchOpen").onclick = openWindow;
  $("patchMake").onclick = makePatch;
  $("patchTakeOut").onclick = () => ask("takeOut", "patch.takeOut");
  $("patchSaveAs").onclick = saveRom;
  $("patchClose").onclick = () => $("patchDialog").close();
  setWarningBeforeSaving(warningBeforeSaving);
}
