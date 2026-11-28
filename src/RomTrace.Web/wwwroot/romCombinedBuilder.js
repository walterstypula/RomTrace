// The builder for combined tables: a dialog where the user names one, picks its first table and
// the tables put together with it, sees what it will look like, and saves it. It also changes
// and removes them.
//
// A recipe is { name, base, parts }, with parts [{ tables, way, times }]. base and each part's
// tables are names to try, in order: the first one a ROM has is used. Those lists are kept as
// they came, unless the user picks another table, so a combined table keeps working on ROMs whose
// definitions name its tables differently. way is "add", "addTimes", "percent" or "multiply";
// times is the name of the value an addTimes part is times, like "IAM" (null for the others).
// The parts are applied in order, left to right.
//
// To RomTrace:
//   rom.checkCombined { recipe, oldName, checkId }  what the recipe would be on the open ROM.
//       oldName is the name of the combined table being changed, or null for a new one.
//   rom.saveCombined { recipe, oldName, romNumber, requestId }  save it; RomTrace then opens it.
//   rom.removeCombined { table, requestId }  remove one of the user's own. The ROM isn't changed.
// From RomTrace, to every page:
//   { type: "romCombinedDone", requestId, problem }  the answer to a save or a remove. problem
//       is null when it worked, or the reason it was refused (shown in an error as well).
//   { type: "romCombinedCheck", checkId, problems, parts, typedValues, preview }  the answer to a
//       check. parts are { table, units, follows } in the recipe's order, and typedValues are the
//       boxes it would have above its grid; both are empty when its tables can't be lined up.
//       preview is the table as it would be shown, only to look at, or null with problems.
// romState's otherRecipes are the combined tables whose first table this ROM hasn't got:
// [{ name, recipe, recipeKind, reason }]. recipeKind is "builtIn", "changedBuiltIn" (the user's
// copy of a built-in one, used instead of it) or "own".

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { makeGrid } from "./romGridDrawing.js";

// How long typing must pause before the recipe is checked. Each check makes RomTrace send the
// open table to every page again, so it isn't sent for every key.
const checkDelay = 300;

// The ways a table can be used, in the order they're offered.
const ways = [
  { way: "add", text: "Add", hint: "Adds its value, like a timing compensation in degrees." },
  { way: "addTimes", text: "Add × a value", hint: "Adds its value times a value typed in above the grid, like the knock advance × IAM." },
  { way: "percent", text: "Add as a percentage", hint: "Multiplies by 1 + its value ÷ 100, like most fuel compensations." },
  { way: "multiply", text: "Multiply by", hint: "Multiplies by its value, for a table that is already a factor, like 1.05." },
];

// Every page hears every answer, so this page's checks and requests start with this.
const pageId = String(Math.random());

let romState = null;      // the last romState message
let recipe = null;        // what's being built: { name, base, parts: [{ tables, way, times }] }, or null while the builder is shut
let changing = null;      // { oldName, recipeKind } of the combined table being changed, or null for a new one
let checkTimer = null;    // waiting for typing to pause before checking, or null
let checkCount = 0;       // how many checks this page has sent, to give each its own id
let waitingCheck = null;  // { checkId, partsSignature } of the check whose answer is wanted, or null
let lastCheck = null;     // the latest answer to this page's own check, with the partsSignature it was sent with
let picking = null;       // "base", or a part's index, while the user picks a table for it; null otherwise
let requestCount = 0;     // how many saves and removes this page has sent, to give each its own id
// { requestId, doing, name } of a save or remove sent from the builder, while waiting for its
// answer; null otherwise. doing is "save", "remove" (the one being changed) or "removeOther".
let waitingDone = null;
let openedAs = "";        // the recipe as the builder opened, as text, to tell whether it's been changed
let othersSignature = ""; // the other ROMs' combined tables in the list now, so it's only rebuilt when they change

// ---- Opening and shutting ----

// A new one starts with one table to combine with, as it needs at least one.
export function openNewCombined() {
  openBuilder({ name: "", base: [], parts: [newPart()] }, null, null);
}

// Opens the builder on a saved combined table. reason is why this ROM can't work it out, or null.
export function openCombinedToChange(savedRecipe, recipeKind, reason) {
  openBuilder(copyOfRecipe(savedRecipe), { oldName: savedRecipe.name, recipeKind }, reason);
}

function newPart() {
  // No way is picked to begin with: using a table the wrong way gives a total that looks right
  // but isn't, so the user picks it.
  return { tables: [], way: "", times: "" };
}

// A copy to change, so nothing changes in the message it came from until it's saved.
function copyOfRecipe(saved) {
  const parts = [];
  for (const part of saved.parts ?? []) {
    parts.push({ tables: [...(part.tables ?? [])], way: part.way ?? "", times: part.times ?? "" });
  }
  return { name: saved.name ?? "", base: [...(saved.base ?? [])], parts };
}

function openBuilder(startRecipe, changingWhat, reason) {
  if (!romState?.rom) return;
  recipe = startRecipe;
  changing = changingWhat;
  picking = null;
  waitingDone = null;
  lastCheck = null;
  waitingCheck = null;
  openedAs = JSON.stringify(recipeToSend());

  $("combinedTitle").textContent = changing ? `Change ${changing.oldName}` : "New combined table";
  $("combinedReason").hidden = !reason;
  $("combinedReason").textContent = reason ? `As it's saved, it can't be worked out on this ROM. ${reason}` : "";
  $("combinedName").value = recipe.name;
  $("combinedRemove").hidden = !canRemove(changing);
  $("combinedSaveStatus").textContent = "";

  renderTables([]);
  showOthers();
  showSaveNote();
  showCheck();
  updateSaveButton();
  $("combinedDialog").showModal();
  sendCheck();
}

// A built-in one can't be removed; the user's copy of one can, and the built-in one comes back.
function canRemove(what) {
  return what !== null && what.recipeKind !== "builtIn";
}

// However the dialog is shut, nothing more is waited for.
function forgetBuilder() {
  clearTimeout(checkTimer);
  checkTimer = null;
  recipe = null;
  changing = null;
  picking = null;
  waitingDone = null;
  waitingCheck = null;
  lastCheck = null;
  $("combinedPreview").replaceChildren();
  $("combinedPicker")?.remove();
}

// Cancel and Escape ask first when something has been changed since the builder opened.
function closeIfNothingLost() {
  if (hasBeenChanged() && !confirm("Throw away what you've changed?")) return;
  $("combinedDialog").close();
}

function hasBeenChanged() {
  return recipe !== null && JSON.stringify(recipeToSend()) !== openedAs;
}

// ---- What RomTrace says ----

export function builderSeesRomState(state) {
  const romNumberBefore = romState?.romNumber;
  romState = state;
  if (recipe === null) return;

  // With no ROM there's nothing to pick from or check against.
  if (state.rom === null) {
    $("combinedDialog").close();
    return;
  }
  showOthers();
  updateSaveButton();

  // Another ROM was opened (in another tab, say): its tables are what can be picked now.
  if (state.romNumber !== romNumberBefore) {
    picking = null;
    renderTables([]);
    $("combinedSaveStatus").textContent = `Another ROM was opened, so this is checked against ${state.rom.file} now.`;
    sendCheck();
  }
}

// Out of touch with RomTrace, no answer is coming to a check, a save or a remove sent before.
export function builderLostTouch() {
  waitingCheck = null;
  $("combinedChecking").hidden = true;
  if (waitingDone === null) return;
  const done = waitingDone;
  waitingDone = null;
  $("combinedSaveStatus").textContent = done.doing === "save"
    ? "Lost touch with RomTrace, so it may not have been saved. Everything here is as you left it."
    : `Lost touch with RomTrace, so ${done.name} may not have been removed.`;
  updateSaveButton();
}

export function showCombinedCheck(message) {
  if (waitingCheck === null || message.checkId !== waitingCheck.checkId) return; // another page's, or an older one
  lastCheck = { ...message, partsSignature: waitingCheck.partsSignature };
  waitingCheck = null;
  $("combinedChecking").hidden = true;
  showCheck();
  showFollows();
}

// ---- Checking ----

// Something in the recipe changed: check it once typing pauses.
function recipeChanged() {
  clearTimeout(checkTimer);
  checkTimer = setTimeout(sendCheck, checkDelay);
  $("combinedChecking").hidden = false;
  showSaveNote();
  showFollows();
}

function sendCheck() {
  clearTimeout(checkTimer);
  checkTimer = null;
  if (recipe === null) return;
  checkCount++;
  const checkId = `${pageId}/${checkCount}`;
  const toSend = recipeToSend();
  if (!send("rom.checkCombined", { recipe: toSend, oldName: changing?.oldName ?? null, checkId })) {
    $("combinedChecking").hidden = true;
    return;
  }
  waitingCheck = { checkId, partsSignature: partsSignature(toSend) };
  $("combinedChecking").hidden = false;
}

// The recipe in the shape RomTrace takes. A way not picked yet goes as "", which RomTrace says
// needs picking. (Not null: RomTrace drops a command with null where it wants text.)
function recipeToSend() {
  const parts = [];
  for (const part of recipe.parts) {
    const times = part.way === "addTimes" ? part.times.trim() : null;
    parts.push({ tables: [...part.tables], way: part.way, times });
  }
  return { name: recipe.name, base: [...recipe.base], parts };
}

// The parts as text, to tell whether a check's answer about them is still about these parts.
function partsSignature(sent) {
  return JSON.stringify(sent.parts);
}

// What it would look like, and what's wrong with it, from the latest check.
function showCheck() {
  const problems = lastCheck ? lastCheck.problems : [];
  const items = [];
  for (const problem of problems) {
    const item = document.createElement("li");
    item.textContent = problem;
    items.push(item);
  }
  $("combinedProblems").replaceChildren(...items);
  $("combinedProblems").hidden = items.length === 0;
  $("combinedReady").hidden = !(lastCheck && problems.length === 0);
  showTypedValues(lastCheck ? lastCheck.typedValues : []);
  showPreview(lastCheck ? lastCheck.preview : null);
}

// The values it would be worked out at. They can only be changed above the grid once it's
// saved, so here they're only said.
function showTypedValues(values) {
  $("combinedTyped").hidden = values.length === 0;
  const items = [];
  for (const value of values) {
    const item = document.createElement("li");
    let text = value.units ? `${value.label} (${value.units}): ${value.value}` : `${value.label}: ${value.value}`;
    if (value.min !== null && value.max !== null) text += `, from ${value.min} to ${value.max}`;
    item.textContent = text;
    items.push(item);
  }
  $("combinedTypedList").replaceChildren(...items);
}

// Drawn as the open table is, but only to look at. Graphs are left out to keep it small.
function showPreview(preview) {
  $("combinedPreviewPart").hidden = preview === null;
  if (preview === null) {
    $("combinedPreview").replaceChildren();
    return;
  }
  $("combinedShownAt").hidden = !preview.shownAt;
  $("combinedShownAt").textContent = preview.shownAt ?? "";
  $("combinedPreview").replaceChildren(makeGrid(preview, false));
}

// Under each part: the table used for it, what it follows, and its units. Only while the
// latest check is about the parts as they are now, as the parts can have been moved since.
function showFollows() {
  const current = recipe === null ? "" : partsSignature(recipeToSend());
  const fresh = lastCheck !== null && lastCheck.partsSignature === current;
  const lines = $("combinedParts").querySelectorAll(".combined-follows");
  lines.forEach((line, index) => {
    const part = fresh ? lastCheck.parts[index] : undefined;
    line.hidden = part === undefined;
    line.textContent = part === undefined ? "" : describeCheckedPart(part);
  });
}

// e.g. "Fuel Temp Comp: Coolant Temp, typed in (values in %)"
function describeCheckedPart(part) {
  const units = part.units ? ` (values in ${part.units})` : "";
  return `${part.table}: ${part.follows}${units}`;
}

// ---- Saving and removing ----

// What saving will do to a built-in one, or to the name, said before the user saves.
function showSaveNote() {
  const note = recipe === null ? "" : saveNote();
  $("combinedSaveNote").hidden = note === "";
  $("combinedSaveNote").textContent = note;
}

function saveNote() {
  if (changing === null) return "";
  const newName = recipe.name.trim();
  if (newName === "") return "";
  const oldName = changing.oldName;
  const keepsName = sameName(newName, oldName);
  if (changing.recipeKind === "builtIn" && keepsName) {
    return `This saves your own copy of ${oldName}, used instead of the built-in one. Removing your copy brings the built-in one back.`;
  }
  if (changing.recipeKind === "builtIn") {
    return `${oldName} is built into RomTrace and stays as it is, so both will be listed.`;
  }
  if (changing.recipeKind === "changedBuiltIn" && !keepsName) {
    return `Your copy of ${oldName} stays as it is, so both will be listed.`;
  }
  if (!keepsName) return `This renames ${oldName}.`;
  return "";
}

// While a save or a remove is waiting for its answer, nothing else can be saved or removed.
function updateSaveButton() {
  const waiting = waitingDone !== null;
  $("combinedSave").disabled = waiting || romState?.busy === true;
  $("combinedRemove").disabled = waiting;
  for (const button of $("combinedOthersList").querySelectorAll("button")) {
    button.disabled = waiting;
  }
}

// Every page hears every answer, so each request has an id of its own.
function newRequestId() {
  requestCount++;
  return `${pageId}/request ${requestCount}`;
}

// RomTrace checks it again before saving, and refuses with the first problem. It runs this
// page's commands one after another, so a check sent before is answered first.
function save() {
  if (recipe === null || waitingDone !== null) return;
  if (romState?.busy) {
    $("combinedSaveStatus").textContent = "Wait until RomTrace has finished, then try again.";
    return;
  }
  // A check still waiting to be sent isn't needed: RomTrace checks it as it saves.
  clearTimeout(checkTimer);
  checkTimer = null;
  $("combinedChecking").hidden = waitingCheck === null;

  const requestId = newRequestId();
  // With the ROM's number, so it's refused if another ROM was opened after the last check.
  const sent = send("rom.saveCombined", { recipe: recipeToSend(), oldName: changing?.oldName ?? null, romNumber: romState.romNumber, requestId });
  if (!sent) {
    $("combinedSaveStatus").textContent = "RomTrace can't be reached, so it wasn't saved.";
    return;
  }
  waitingDone = { requestId, doing: "save", name: recipe.name.trim() };
  $("combinedSaveStatus").textContent = "Saving...";
  updateSaveButton();
}

// Asks first, then removes one of the user's own combined tables. Gives the request's id if it
// was sent, or null. A built-in one that hasn't been changed can't be removed, so it isn't
// asked about.
export function askToRemoveCombined(name, recipeKind) {
  if (recipeKind === "builtIn") return null;
  const question = recipeKind === "changedBuiltIn"
    ? `Remove your copy of ${name}? The built-in one comes back. The ROM isn't changed.`
    : `Remove the combined table ${name}? The ROM isn't changed.`;
  if (!confirm(question)) return null;
  const requestId = newRequestId();
  if (!send("rom.removeCombined", { table: name, requestId })) return null;
  return requestId;
}

// The builder stays open until RomTrace says it's removed, so nothing is lost if it isn't.
function removeThisOne() {
  if (changing === null || waitingDone !== null) return;
  removeFromBuilder(changing.oldName, changing.recipeKind, "remove");
}

// One of the other ROMs' combined tables, listed at the bottom. The builder stays open.
function removeOther(name, recipeKind) {
  if (waitingDone !== null) return;
  removeFromBuilder(name, recipeKind, "removeOther");
}

function removeFromBuilder(name, recipeKind, doing) {
  const requestId = askToRemoveCombined(name, recipeKind);
  if (requestId === null) return;
  waitingDone = { requestId, doing, name };
  $("combinedSaveStatus").textContent = `Removing ${name}...`;
  updateSaveButton();
}

// The answer to a save or a remove this page sent. problem is null when it worked, or says why
// not; RomTrace shows that in an error too.
export function showCombinedDone(message) {
  if (waitingDone === null || message.requestId !== waitingDone.requestId) return;
  const done = waitingDone;
  waitingDone = null;
  updateSaveButton();

  if (message.problem === null || message.problem === undefined) {
    // Saved, RomTrace opens it; removed, the status says so. The other ROMs' list changes
    // with the next state, and the builder stays open for what's being built.
    if (done.doing === "removeOther") {
      $("combinedSaveStatus").textContent = `Removed ${done.name}.`;
      return;
    }
    $("combinedDialog").close();
    return;
  }

  if (done.doing === "save") {
    $("combinedSaveStatus").textContent = `It wasn't saved: ${message.problem} Everything here is as you left it.`;
  } else {
    $("combinedSaveStatus").textContent = `${done.name} wasn't removed: ${message.problem}`;
  }
}

// ---- The tables: the first one, and the ones put together with it ----

// Draws the first table and the parts again. focusKeys says what gets the keyboard's focus
// after, by data-focus: the first of them that's there and can take it.
function renderTables(focusKeys) {
  $("combinedBase").replaceChildren(...makeBaseRow());
  $("combinedBaseNote").textContent = describeBaseNote();
  const rows = [];
  recipe.parts.forEach((part, index) => rows.push(makePartRow(part, index)));
  $("combinedParts").replaceChildren(...rows);
  showFollows();
  putFocus(focusKeys);
}

function putFocus(focusKeys) {
  for (const key of focusKeys) {
    const element = $("combinedDialog").querySelector(`[data-focus="${key}"]`);
    if (element && !element.disabled) {
      element.focus();
      return;
    }
  }
}

function describeBaseNote() {
  const base = nameOnThisRom(recipe.base);
  const which = base === null ? "the first table" : base;
  return `Its axes are the combined table's axes. Typing into the combined table changes ${which}, so the total is what you typed; the other tables stay as they are.`;
}

function makeBaseRow() {
  const elements = [makePickButton("base", recipe.base, "First table")];
  const otherNames = makeOtherNames(recipe.base);
  if (otherNames) elements.push(otherNames);
  if (picking === "base") elements.push(makePicker("base"));
  return elements;
}

function makePartRow(part, index) {
  const number = index + 1;
  const item = document.createElement("li");
  item.className = "combined-part";

  const tools = document.createElement("div");
  tools.className = "toolbar";
  const numberText = document.createElement("span");
  numberText.className = "combined-part-number";
  numberText.textContent = `${number}.`;
  numberText.setAttribute("aria-hidden", "true"); // each control's label says which one it is
  const spacer = document.createElement("span");
  spacer.className = "spacer";
  const last = index === recipe.parts.length - 1;
  tools.append(
    numberText,
    makePickButton(index, part.tables, `Table ${number}`),
    makeWayChoice(part, index),
    makeTimesBox(part, index),
    spacer,
    makeSmallButton("↑", `Move table ${number} up`, `up-${index}`, index === 0, () => movePart(index, -1)),
    makeSmallButton("↓", `Move table ${number} down`, `down-${index}`, last, () => movePart(index, 1)),
    makeSmallButton("×", `Take table ${number} out`, `remove-${index}`, false, () => removePart(index)));
  item.append(tools);

  const otherNames = makeOtherNames(part.tables);
  if (otherNames) item.append(otherNames);
  const hint = document.createElement("p");
  hint.className = "combined-hint";
  hint.textContent = wayHint(part.way);
  hint.hidden = hint.textContent === "";
  const follows = document.createElement("p");
  follows.className = "combined-hint combined-follows";
  follows.hidden = true; // filled in from the check
  item.append(hint, follows);
  if (picking === index) item.append(makePicker(index));
  return item;
}

function wayHint(way) {
  for (const choice of ways) {
    if (choice.way === way) return choice.hint;
  }
  return "";
}

// The button that shows a table's name and opens the list to pick another. slot is "base" or
// a part's index.
function makePickButton(slot, names, label) {
  const button = document.createElement("button");
  button.type = "button";
  button.className = "table-pick";
  button.dataset.focus = `pick-${slot}`;
  const shown = describeNames(names);
  button.textContent = shown;
  button.title = names.length === 0 ? "Pick a table" : `${shown}. Click to pick another.`;
  button.setAttribute("aria-label", `${label}: ${shown}`);
  button.setAttribute("aria-expanded", String(picking === slot));
  button.onclick = () => {
    // Clicked again, it closes the list.
    picking = picking === slot ? null : slot;
    renderTables(picking === null ? [`pick-${slot}`] : ["search"]);
  };
  return button;
}

// The name used on this ROM: the first of the names to try that it has.
function describeNames(names) {
  if (names.length === 0) return "Pick a table...";
  const onThisRom = nameOnThisRom(names);
  if (onThisRom !== null) return onThisRom;
  return `${names[0]} (not in this ROM)`;
}

// The first of the names that's one of this ROM's own tables, or null. Table names must match
// exactly, as they do in the definition.
function nameOnThisRom(names) {
  for (const name of names) {
    for (const table of romState?.tables ?? []) {
      if (!table.combined && table.name === name) return name;
    }
  }
  return null;
}

// The other names a table goes by on other ROMs, which are kept when it's saved. Null with none.
function makeOtherNames(names) {
  if (names.length < 2) return null;
  const used = nameOnThisRom(names) ?? names[0];
  const others = names.filter(name => name !== used);
  const line = document.createElement("p");
  line.className = "combined-hint";
  line.textContent = `Also goes by ${others.join(", ")} on other ROMs.`;
  return line;
}

function makeWayChoice(part, index) {
  const select = document.createElement("select");
  select.dataset.focus = `way-${index}`;
  select.setAttribute("aria-label", `How table ${index + 1} is used`);
  select.append(new Option("How it's used...", ""));
  for (const choice of ways) {
    select.append(new Option(choice.text, choice.way));
  }
  select.value = part.way;
  select.onchange = () => {
    part.way = select.value;
    // The IAM is what a part is times nearly always.
    if (part.way === "addTimes" && part.times.trim() === "") part.times = "IAM";
    renderTables([`way-${index}`]);
    recipeChanged();
  };
  return select;
}

// For Add × a value: the name of the value, typed in above the grid.
function makeTimesBox(part, index) {
  const label = document.createElement("label");
  label.className = "combined-times";
  label.hidden = part.way !== "addTimes";
  const input = document.createElement("input");
  input.type = "text";
  input.value = part.times;
  input.spellcheck = false;
  input.autocomplete = "off";
  input.setAttribute("aria-label", `The value table ${index + 1} is times, like IAM`);
  input.oninput = () => {
    part.times = input.value;
    recipeChanged();
  };
  label.append("×", input);
  return label;
}

function makeSmallButton(text, label, focusKey, disabled, onClick) {
  const button = document.createElement("button");
  button.type = "button";
  button.className = "icon-button";
  button.textContent = text;
  button.title = label;
  button.setAttribute("aria-label", label);
  button.dataset.focus = focusKey;
  button.disabled = disabled;
  button.onclick = onClick;
  return button;
}

// Parts are applied left to right, so their order changes the total.
function movePart(index, step) {
  const to = index + step;
  const moving = recipe.parts[index];
  recipe.parts[index] = recipe.parts[to];
  recipe.parts[to] = moving;
  picking = null;
  // The focus stays on the button just pressed; at the end it can't move further, so the
  // other way's button has it.
  const pressed = step < 0 ? "up" : "down";
  const other = step < 0 ? "down" : "up";
  renderTables([`${pressed}-${to}`, `${other}-${to}`]);
  recipeChanged();
}

function removePart(index) {
  recipe.parts.splice(index, 1);
  picking = null;
  renderTables([`remove-${index}`, `remove-${index - 1}`, "add"]);
  recipeChanged();
}

function addPart() {
  recipe.parts.push(newPart());
  picking = recipe.parts.length - 1;
  renderTables(["search"]);
  recipeChanged();
}

// Picking a table replaces the names to try with that one.
// Picking the table it already uses here keeps its whole list: the other names are for other
// ROMs, whose definitions call the table something else.
function pickTable(slot, name) {
  const names = slot === "base" ? recipe.base : recipe.parts[slot].tables;
  const keepNames = nameOnThisRom(names) === name;
  if (!keepNames && slot === "base") {
    recipe.base = [name];
  } else if (!keepNames) {
    recipe.parts[slot].tables = [name];
  }
  picking = null;
  renderTables([`pick-${slot}`]);
  recipeChanged();
}

function closePicker() {
  const slot = picking;
  picking = null;
  renderTables([`pick-${slot}`]);
}

// ---- The list to pick a table from ----

// The ROM's own tables that have values, by name. Switches have none to work with.
function tablesToPick() {
  const tables = [];
  for (const table of romState?.tables ?? []) {
    if (!table.combined && table.kind !== "Switch") tables.push(table);
  }
  return tables.sort((a, b) => a.name.localeCompare(b.name));
}

// A search box and the tables, as in the table list. Enter picks the first one shown; Escape
// (see the dialog's cancel) closes the list.
function makePicker(slot) {
  const box = document.createElement("div");
  box.id = "combinedPicker";
  box.className = "table-picker";

  const search = document.createElement("input");
  search.type = "search";
  search.placeholder = "Search tables";
  search.setAttribute("aria-label", "Search tables");
  search.dataset.focus = "search";

  const list = document.createElement("div");
  list.className = "table-picker-list";
  const items = [];
  for (const table of tablesToPick()) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "table-picker-item";
    const category = document.createElement("span");
    category.className = "muted";
    category.textContent = table.category;
    button.append(table.name, " ", category);
    button.onclick = () => pickTable(slot, table.name);
    list.append(button);
    items.push({ button, name: table.name.toLowerCase() });
  }

  const none = document.createElement("p");
  none.className = "combined-hint";
  none.textContent = items.length === 0 ? "This ROM has no tables with values to pick." : "No tables match.";
  none.hidden = items.length > 0;

  search.oninput = () => {
    const text = search.value.trim().toLowerCase();
    let shown = 0;
    for (const item of items) {
      item.button.hidden = !item.name.includes(text);
      if (!item.button.hidden) shown++;
    }
    none.hidden = shown > 0;
  };
  search.onkeydown = event => {
    if (event.key !== "Enter") return;
    event.preventDefault();
    const first = items.find(item => !item.button.hidden);
    if (first) first.button.click();
  };

  box.append(search, list, none);
  return box;
}

// ---- Other ROMs' combined tables ----

// The combined tables whose first table this ROM hasn't got, with why. RomTrace can't check
// them here, so they can only be removed, not changed.
function showOthers() {
  const others = romState?.otherRecipes ?? [];
  $("combinedOthers").hidden = others.length === 0;
  $("combinedOthersSummary").textContent = `Combined tables for other ROMs (${others.length})`;

  // Only rebuilt when they change, so a button the keyboard is on isn't swept away.
  const signature = JSON.stringify(others.map(other => [other.name, other.recipeKind, other.reason]));
  if (signature === othersSignature) return;
  othersSignature = signature;

  const items = [];
  for (const other of others) {
    const item = document.createElement("li");
    const name = document.createElement("strong");
    name.textContent = other.name;
    const reason = document.createElement("span");
    reason.className = "muted";
    reason.textContent = other.reason;
    item.append(name, reason);
    if (other.recipeKind === "builtIn") {
      const builtIn = document.createElement("span");
      builtIn.className = "muted";
      builtIn.textContent = "Built in";
      item.append(builtIn);
    } else {
      const remove = document.createElement("button");
      remove.type = "button";
      remove.className = "danger";
      remove.textContent = "Remove...";
      remove.setAttribute("aria-label", `Remove ${other.name}`);
      remove.disabled = waitingDone !== null;
      remove.onclick = () => removeOther(other.name, other.recipeKind);
      item.append(remove);
    }
    items.push(item);
  }
  $("combinedOthersList").replaceChildren(...items);
}

// ---- Names ----

// Combined tables' names are told apart ignoring capitals and the spaces around them.
function sameName(a, b) {
  return a.trim().toLowerCase() === b.trim().toLowerCase();
}

// ---- Starting ----

export function setUpCombinedBuilder() {
  const dialog = $("combinedDialog");
  $("combinedName").oninput = () => {
    if (recipe === null) return;
    recipe.name = $("combinedName").value;
    recipeChanged();
  };
  $("combinedAddPart").onclick = addPart;
  $("combinedSave").onclick = save;
  $("combinedCancel").onclick = closeIfNothingLost;
  $("combinedRemove").onclick = removeThisOne;
  // Escape while picking a table closes only the list. Otherwise it's Cancel, and asks first
  // if anything was changed.
  dialog.addEventListener("cancel", event => {
    event.preventDefault();
    if (picking !== null) {
      closePicker();
      return;
    }
    closeIfNothingLost();
  });
  dialog.addEventListener("close", forgetBuilder);
}
