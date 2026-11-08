// The parameter list: the ECU's parameters, then each device's, each under a heading. A value
// that comes in several units (a temperature in C and in F) is one row, with a list of units.

import { $ } from "./dom.js";
import { send } from "./connection.js";

let parametersSignature = "";    // which parameters are in the list, so it's only rebuilt when they change
let parameterRows = [];          // one per value in the list, with its checkbox and units; see makeParameterRows

// The Parameters button opens and closes the list. It starts closed, so the live values have the
// whole window.
export function setUpParametersButton() {
  $("parametersToggle").onclick = () => {
    const opening = $("parametersPane").hidden;
    $("parametersPane").hidden = !opening;
    $("parametersToggle").setAttribute("aria-expanded", String(opening));
  };
}

export function renderParameters(state) {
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
export function applyFilter() {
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
