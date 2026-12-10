// A combined table's typed-value boxes, above the grid: one for each value the table is worked
// out at, like the IAM or a coolant temperature, with a Use button to send a new one.
//
// The table message is the one the grid shows; its typedValues are { key, name, units, label,
// value, min, max }, with min and max null when any number will do.

import { $ } from "./dom.js";
import { numberOrSayWhy } from "./romValueBoxes.js";

let table = null;        // the last romTable message, or null when no table is shown
let sendChange = null;   // sends a command that changes the ROM, unless RomTrace is busy
// A combined table's typed-value boxes now on the page, by their values' keys and labels. They're
// only made again when another set is needed, as that would lose what the user is typing.
let typedBoxesSignature = "";
let typedBoxInputs = new Map(); // a value's key → its text box

// Shows the boxes for a table message (or none, for null). Called each time a table is drawn
// or closed, with the function that sends a change to the ROM.
export function showTypedValueBoxes(tableMessage, sendChangeToRom) {
  table = tableMessage;
  sendChange = sendChangeToRom;
  showTypedValues();
}

// One box above the grid for each value a combined table is worked out at, like the IAM or a
// coolant temperature. None for any other table, or for a combined table that needs none.
function showTypedValues() {
  const values = table?.combined ? table.typedValues ?? [] : [];
  $("typedValues").hidden = values.length === 0;

  const signature = values.map(value => `${value.key}\t${value.label}\t${value.units}`).join("\n");
  if (signature !== typedBoxesSignature) {
    typedBoxesSignature = signature;
    makeTypedBoxes(values);
  }

  for (const value of values) {
    const input = typedBoxInputs.get(value.key);
    // Not while the user is typing a new one in it.
    if (document.activeElement !== input) input.value = String(value.value);
    input.title = describeRange(value);
  }
}

// A label, a text box and a Use button for each value. Enter in the box does what Use does.
function makeTypedBoxes(values) {
  typedBoxInputs = new Map();
  const boxes = [];
  values.forEach((value, number) => {
    const input = document.createElement("input");
    input.type = "text";
    input.inputMode = "decimal";
    input.id = `typedValue${number}`;
    input.addEventListener("keydown", event => {
      if (event.key === "Enter") sendTypedValue(value.key, input);
    });

    const label = document.createElement("label");
    label.htmlFor = input.id;
    label.textContent = value.units ? `${value.label} (${value.units})` : value.label;

    const use = document.createElement("button");
    use.type = "button";
    use.textContent = "Use";
    use.setAttribute("aria-label", `Use this ${value.name}`);
    // Some browsers move the focus to a button as it's pressed, which would leave the box and
    // put the old value back before the click reads what was typed. So the box keeps it.
    use.addEventListener("mousedown", event => event.preventDefault());
    use.onclick = () => sendTypedValue(value.key, input);

    // Left, or after Use, the box shows the value the table is worked out at. A number
    // RomTrace refuses isn't kept: its message says why.
    input.addEventListener("blur", event => {
      // Tabbing to its own Use button keeps what was typed, so Space or Enter there sends it.
      if (event.relatedTarget === use) return;
      putBackValueInUse(value.key, input);
    });
    // Tabbing on past Use without pressing it puts the value in use back too.
    use.addEventListener("blur", () => putBackValueInUse(value.key, input));

    const box = document.createElement("div");
    box.className = "typed-value";
    box.append(label, input, use);
    boxes.push(box);
    typedBoxInputs.set(value.key, input);
  });
  $("typedValues").replaceChildren(...boxes);
}

// e.g. "From 0 to 16". The IAM's range depends on the ECU; most other values take any number.
function describeRange(value) {
  if (value.min === null || value.max === null) return "";
  return `From ${value.min} to ${value.max}`;
}

// RomTrace checks the range, and says so if the number is outside it. The box is left, so the
// tables drawn after keep it up to date. Not a number: it stays, to be put right.
function sendTypedValue(key, input) {
  const number = numberOrSayWhy(input.value);
  if (number === null) return;
  input.blur();
  sendChange("rom.setTypedValue", { key, amount: number });
}

// Fills a typed-value box with the value the open table is worked out at.
function putBackValueInUse(key, input) {
  const values = table?.typedValues ?? [];
  for (const value of values) {
    if (value.key === key) input.value = String(value.value);
  }
}
