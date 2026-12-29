// The part of the "Live tuning patch" window about drafts. It drafts the patch data file from the
// open ROM when there's none, and lists what to check by hand for as long as a file is an
// unchecked draft.
//
// From RomTrace: { type: "patchDraftOffer", romNumber, canDraft, whyNot, romId, romIdText }.
// romId is what to fill in, or "", and romIdText says where it's from, or why there's none.
// whyNot is "" when the patch's own problem already says why there's nothing to draft.
// { type: "patchDraftResult", romNumber, problem, missing, file, tables, leftOut, freeRam, freeRom }
// is always sent once a draft is asked for. problem is why no file was written, or "".
// To RomTrace, each with romNumber: { type: "patchDraft.look" } to get the offer,
// { type: "patchDraft.make", romId }, and { type: "patchDraft.checked", toCheck } with the list the
// user was shown. A patchState comes after a file was written, and after the last one.

import { $, fillList, setText } from "./dom.js";
import { send } from "./connection.js";

let romState = null;   // the romState the window shows now
let patch = null;      // the patchState for that ROM, or null while there's none
let carRomId = null;   // the connected car's ROM ID, or null
let offer = null;      // the last patchDraftOffer, or null
let askedAbout = null; // what the last offer was asked for, as text, so it's only asked again when that changes
let typed = null;      // { rom, text }: the ROM ID the user typed, and for which ROM, or null
let making = null;     // { romNumber, romFile } while a draft is being made, or null
let result = null;     // the last patchDraftResult to show, with the romFile it's about, or null
let note = "";         // what the user should know about what just happened, or ""

// ---- What RomTrace says ----

// Called each time the window is drawn. patchNow is null until RomTrace has looked at this ROM.
export function showDraftFor(romStateNow, patchNow) {
  if (romState !== null && romState.romNumber !== romStateNow.romNumber) note = "";
  if ($("patchDialog").open && checksWereDone(patch, patchNow)) note = "The patch data file has nothing left to check.";
  romState = romStateNow;
  patch = patchNow;
  render();
}

// The list is also empty when the file is gone or broken, but then there's a problem.
function checksWereDone(before, now) {
  if (before === null || now === null || before.romNumber !== now.romNumber) return false;
  return before.toCheck.length > 0 && now.toCheck.length === 0 && now.problem === "";
}

export function showDraftForCar(romId) {
  if (romId === carRomId) return;
  carRomId = romId;
  render();
}

export function renderDraftOffer(message) {
  offer = message;
  render();
}

export function renderDraftResult(message) {
  const wasMaking = making !== null && making.romNumber === message.romNumber;
  // Every page gets this. If another page asked, only a file that was written matters here.
  if (!wasMaking && message.problem !== "") return;

  result = { ...message, romFile: wasMaking ? making.romFile : "" };
  if (wasMaking) making = null;
  render();
  if (wasMaking && $("patchDialog").open) $("patchDraftResultTitle").focus();
}

// No answer is coming to what was sent before, and after a restart another ROM can have the same
// number. What the user typed stays, for when RomTrace is back.
export function draftLostTouch() {
  offer = null;
  askedAbout = null;
  making = null;
  result = null;
  note = "";
  render();
}

// ---- Drawing ----

function render() {
  if (romState === null) return;
  askForOffer();
  showOffer();
  showStatus();
  showResult();
  showToCheck();
}

// An offer is only needed when no patch can be made, and only while the user is looking.
function askForOffer() {
  if (!$("patchDialog").open || patch === null || patch.problem === "") return;
  const about = JSON.stringify([patch.romNumber, patch.problem, patch.hasPatch, carRomId]);
  if (about === askedAbout) return;
  if (send("patchDraft.look", { romNumber: patch.romNumber })) askedAbout = about;
}

function showOffer() {
  const isForThisRom = offer !== null && patch !== null && patch.problem !== "" && offer.romNumber === patch.romNumber;
  showLine($("patchDraftWhyNot"), isForThisRom ? offer.whyNot : "");
  showPart($("patchDraftOffer"), isForThisRom && offer.canDraft);
  if (!isForThisRom) return;

  const box = $("patchDraftRomId");
  const romId = typed !== null && typed.rom === romOnShow() ? typed.text : offer.romId;
  if (box.value !== romId) box.value = romId; // only then, or the cursor would jump to the end
  box.disabled = making !== null;
  setText($("patchDraftRomIdText"), describeRomId(romId));
  showLine($("patchDraftRomIdRule"), isRomId(romId) ? "" : "A ROM ID is 10 hex digits: 0 to 9 and A to F.");
  $("patchDraftMake").disabled = making !== null || romState.busy || !isRomId(romId);
}

// With the ID from the definition too, as the numbers start again when RomTrace does. An ID typed
// for one car mustn't go in another car's file.
function romOnShow() {
  return `${romState.romNumber} ${romState.rom.xmlId}`;
}

function isRomId(text) {
  return /^[0-9a-f]{10}$/i.test(text.trim());
}

// Where the ROM ID is from. That's about RomTrace's own one, so if the user has another in the
// box, it says which one is meant.
function describeRomId(romId) {
  if (offer.romId === "" || romId.trim().toUpperCase() === offer.romId) return offer.romIdText;
  return `RomTrace suggests ${offer.romId}. ${offer.romIdText}`;
}

function showStatus() {
  const text = making === null
    ? note
    : `Looking through ${making.romFile} to make a draft. This can take some seconds. You can close this window meanwhile.`;
  setText($("patchDraftStatus"), text);
}

// Why there's no draft is also shown when another ROM was opened meanwhile, or the user would
// never know. A draft that was made is only shown with its own ROM.
function showResult() {
  const isForThisRom = result !== null && result.romNumber === romState.romNumber;
  const isShown = result !== null && (isForThisRom || result.problem !== "");
  showPart($("patchDraftResult"), isShown);
  if (!isShown) return;

  setText($("patchDraftResultTitle"), result.problem === "" ? "The draft" : "No draft was made");
  showLine($("patchDraftOtherRom"), isForThisRom ? "" : `This is about ${result.romFile}, not the ROM that's open now.`);
  setText($("patchDraftResultText"), result.problem === "" ? `The draft is saved in ${result.file}.` : result.problem);
  fillList($("patchDraftMissing"), result.missing);
  $("patchDraftMissing").hidden = result.missing.length === 0;
  showLine($("patchDraftRam"), result.freeRam === "" ? "" : `Free RAM chosen: ${result.freeRam}`);
  showLine($("patchDraftRom"), result.freeRom === "" ? "" : `Free ROM chosen: ${result.freeRom}`);
  showTables("patchDraftTables", "Tables found", result.tables);
  showTables("patchDraftLeftOut", "Tables left out, and why", result.leftOut);
}

// A list that folds, with how many are in it.
function showTables(id, title, tables) {
  const part = $(id);
  part.hidden = tables.length === 0;
  setText(part.querySelector("summary"), `${title} (${tables.length})`);
  fillList(part.querySelector("ul"), tables);
}

function showToCheck() {
  const toCheck = patch === null ? [] : patch.toCheck;
  showPart($("patchToCheck"), toCheck.length > 0);
  fillList($("patchToCheckList"), toCheck);
}

function showLine(line, text) {
  setText(line, text);
  line.hidden = text === "";
}

// If the keyboard is in a part that goes away, it goes to the window's title and not nowhere.
function showPart(part, isShown) {
  const hadFocus = part.contains(document.activeElement);
  part.hidden = !isShown;
  if (hadFocus && !isShown) $("patchTitle").focus();
}

// ---- The buttons ----

function typeRomId() {
  typed = { rom: romOnShow(), text: $("patchDraftRomId").value };
  render();
}

function makeDraft() {
  const romId = $("patchDraftRomId").value.trim();
  if (!send("patchDraft.make", { romNumber: offer.romNumber, romId })) return;

  making = { romNumber: offer.romNumber, romFile: romState.rom.file };
  result = null;
  note = "";
  render();
  // The button that was pressed can't be used while waiting, which would drop the keyboard's place.
  $("patchDraftStatus").focus();
}

function sayChecked() {
  // Taken before the question: the file could change meanwhile, and the user hasn't seen that list.
  const { romNumber, toCheck } = patch;
  if (!confirm("Have you done every check in the list? RomTrace can't check them for you. The warning then goes away for good, for every ROM that uses this patch data file.")) return;
  send("patchDraft.checked", { romNumber, toCheck });
}

// What went wrong was read by now. A draft that was made stays, for as long as its ROM is open.
function forgetWhenClosed() {
  if (result !== null && result.problem !== "") result = null;
  note = "";
  askedAbout = null; // the user may add or delete the file before opening the window again
}

export function setUpPatchDraft() {
  $("patchDraftRomId").oninput = typeRomId;
  $("patchDraftMake").onclick = makeDraft;
  $("patchChecked").onclick = sayChecked;
  $("patchDialog").addEventListener("close", forgetWhenClosed);
}
