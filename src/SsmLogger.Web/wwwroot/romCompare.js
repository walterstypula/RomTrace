// Comparing the open table with the same table in another ROM: a line saying what's different,
// the other ROM's grid beside this one ("Side by side"), and asking how to copy when the axes
// differ.
//
// From SsmLogger, in each romTable message: compare is null (nothing being compared, or the
// other ROM hasn't got the table), or { file, sizeX, sizeY, xLabels, yLabels, cells, state,
// sameShape, sameAxes, different }. different lists the open table's values that differ:
// { part, index, theirs }, counted as the open table counts them.

import { $ } from "./dom.js";
import { valueKey } from "./romGridDrawing.js";

let compareFile = null;     // the ROM being compared with, or null when there's none
let compareNumber = null;   // its number, sent with each copy so SsmLogger can refuse one meant for another

// compare is romState's compare: { file, path, xmlId, car, number }, or null.
export function setCompareRom(compare) {
  compareFile = compare ? compare.file : null;
  compareNumber = compare ? compare.number : null;
}

export function compareRomNumber() {
  return compareNumber;
}

// Says how the open table (null for none) compares, and draws the other ROM's beside it if asked.
export function showCompare(table) {
  // A combined table is worked out, not stored, so there's nothing in the other ROM to compare
  // it with.
  const nothingToCompare = compareFile === null || table === null || table.combined;
  $("compareTools").hidden = nothingToCompare;
  if (nothingToCompare) {
    drawSideBySide(null);
    return;
  }

  const compare = table.compare;
  $("compareInfo").textContent = describe(table, compare);
  $("copySelection").hidden = table.kind === "Switch";
  $("copySelection").disabled = !compare || !table.editable;
  $("copyTable").disabled = !compare || !table.editable;
  drawSideBySide(table.kind === "Switch" ? null : compare);
}

function describe(table, compare) {
  if (!compare) return `${compareFile} hasn't got this table.`;
  if (table.kind === "Switch") return `In ${compare.file}: ${compare.state ?? "none of its states"}.`;
  if (!compare.sameShape) {
    return `In ${compare.file} it's ${compare.sizeX} × ${compare.sizeY}, a different size, so its values can only be worked out at this table's axis values.`;
  }

  const count = compare.different.length;
  let text;
  if (count === 0) {
    text = `The same as in ${compare.file}.`;
  } else if (count === 1) {
    text = `1 value differs from ${compare.file}.`;
  } else {
    text = `${count} values differ from ${compare.file}.`;
  }
  if (!compare.sameAxes) text += " The axes differ.";
  return text;
}

// The other ROM's table as a plain grid, only to look at. Its values that differ are marked,
// as they are in the open table. It's drawn here on purpose, apart from the open table's grid:
// it has no selection, graphs, colours or trace, so it needs none of that drawing code.
function drawSideBySide(compare) {
  const show = compare !== null && $("sideBySide").checked;
  $("compareGrid").hidden = !show;
  if (!show) {
    $("compareGrid").replaceChildren();
    return;
  }

  const differs = new Set(compare.different.map(value => valueKey(value.part, value.index)));
  const grid = document.createElement("table");
  grid.className = "rom-grid";
  const caption = document.createElement("caption");
  caption.textContent = compare.file;
  grid.append(caption);

  if (compare.xLabels) {
    const head = document.createElement("thead");
    const labelRow = document.createElement("tr");
    if (compare.yLabels) {
      const corner = document.createElement("th");
      corner.className = "corner";
      labelRow.append(corner);
    }
    compare.xLabels.forEach((label, col) => {
      labelRow.append(makeCell("th", label, differs.has(valueKey("x", col))));
    });
    head.append(labelRow);
    grid.append(head);
  }

  const body = document.createElement("tbody");
  for (let row = 0; row < compare.sizeY; row++) {
    const tr = document.createElement("tr");
    if (compare.yLabels) tr.append(makeCell("th", compare.yLabels[row], differs.has(valueKey("y", row))));
    for (let col = 0; col < compare.sizeX; col++) {
      const index = row * compare.sizeX + col;
      tr.append(makeCell("td", compare.cells[index], differs.has(valueKey("cells", index))));
    }
    body.append(tr);
  }
  grid.append(body);
  $("compareGrid").replaceChildren(grid);
}

function makeCell(tag, text, differs) {
  const cell = document.createElement(tag);
  cell.textContent = text;
  if (differs) cell.classList.add("differs");
  return cell;
}

// When the axes differ, a value copied to the same column and row no longer goes with the same
// engine speed or load, so the user picks how to copy. Resolves to "interpolate", "exactly" or
// "cancel". Exactly is only offered when the tables are the same size.
export function askHowToCopy(compare, wholeTable) {
  const dialog = $("copyDialog");
  $("copyExactly").hidden = !compare.sameShape;
  let text;
  if (!compare.sameShape) {
    text = `The table in ${compare.file} is a different size. Its values can be worked out at this table's own axis values, which are kept.`;
  } else {
    text = `The table's axes in ${compare.file} aren't the same as this one's. Onto this table's axes works out each value at this table's own axis values, which are kept. Exactly copies each value to the same place`;
    text += wholeTable ? ", and takes the other table's axes too." : ".";
  }
  $("copyDialogText").textContent = text;
  // Closing with Esc leaves returnValue as it was, so clear the last answer first.
  dialog.returnValue = "";
  dialog.showModal();
  return new Promise(resolve => {
    dialog.addEventListener("close", () => resolve(dialog.returnValue || "cancel"), { once: true });
  });
}
