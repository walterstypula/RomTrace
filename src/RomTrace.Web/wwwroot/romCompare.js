// Comparing the open table with the same table in another ROM: a line saying what's different,
// the other ROM's table beside this one or below it, and asking how to copy when the axes
// differ.
//
// From RomTrace, in each romTable message: compare is null (nothing being compared, or the
// other ROM hasn't got the table), or { file, sizeX, sizeY, xLabels, yLabels, cells,
// cellValues, cellColours, xColours, yColours, state, sameShape, sameAxes, different }.
// different lists the open table's values that differ: { part, index, theirs }, counted as the
// open table counts them.
//
// For a combined table, compare is the other ROM's combined table of the same name, worked out
// at the same typed values, with combinedFrom naming the tables it was made from there when
// they aren't this ROM's (null when they are). When the other ROM can't work it out, compare is
// null and the table's compareProblem says why.

import { $ } from "./dom.js";
import { makeGrid } from "./romGridDrawing.js";
import { watchGraphs, stopWatchingGraphs } from "./romGraph.js";

let compareFile = null;     // the ROM being compared with, or null when there's none
let compareNumber = null;   // its number, sent with each copy so RomTrace can refuse one meant for another
let compareKind = null;     // "16-bit" or "32-bit" for the ROM being compared with, or null when unknown
let openKind = null;        // the same for the open ROM

// compare is romState's compare: { file, path, xmlId, car, number, ecuKind }, or null. rom is
// romState's rom (the open ROM), or null.
export function setCompareRom(compare, rom) {
  compareFile = compare ? compare.file : null;
  compareNumber = compare ? compare.number : null;
  compareKind = compare?.ecuKind ?? null;
  openKind = rom?.ecuKind ?? null;
}

export function compareRomNumber() {
  return compareNumber;
}

// Says how the open table (null for none) compares, and draws the other ROM's beside it or
// below it if asked.
export function showCompare(table) {
  const nothingToCompare = compareFile === null || table === null;
  $("compareTools").hidden = nothingToCompare;
  $("compareViewChoice").hidden = nothingToCompare;
  showCompareLine(nothingToCompare ? null : table);
  if (nothingToCompare) {
    drawOtherTable(null, null);
    return;
  }

  const compare = table.compare;
  $("compareInfo").textContent = describe(table, compare);
  $("compareInfo").title = $("compareInfo").textContent; // a long one is cut short
  // A combined table the other ROM can't work out has no compare, so there's nothing to copy.
  const canCopy = Boolean(compare) && table.editable;
  $("copySelection").hidden = table.kind === "Switch";
  $("copySelection").disabled = !canCopy;
  $("copyTable").disabled = !canCopy;
  drawOtherTable(table, table.kind === "Switch" ? null : compare);
}

function describe(table, compare) {
  // For a combined table the other ROM can't work out, RomTrace says why.
  if (!compare) return table.compareProblem ?? `${compareFile} hasn't got this table.`;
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

// The line under the tools for what's easy to miss in the one above, and too long for it: that
// the two ROMs are for different kinds of ECU (the same table can be stored and scaled
// differently), and which tables the other ROM's combined table was made from when they aren't
// this ROM's. It wraps rather than being cut short. table is null when nothing is compared.
function showCompareLine(table) {
  const sentences = [];
  if (table !== null) {
    const kinds = describeKinds();
    if (kinds !== null) sentences.push(kinds);
    const combinedFrom = table.compare?.combinedFrom;
    if (table.combined && combinedFrom) sentences.push(`In ${compareFile} it's worked out from ${combinedFrom}.`);
  }
  $("compareLine").hidden = sentences.length === 0;
  $("compareLine").textContent = sentences.join(" ");
}

// e.g. "other.bin is for a 32-bit ECU; this ROM is for a 16-bit one.", or null when both are
// known and the same. Some definitions don't say, and then it says the kind can't be told, as
// the tables may still differ in how they're stored.
function describeKinds() {
  if (compareKind !== null && openKind !== null) {
    if (compareKind === openKind) return null;
    return `${compareFile} is for a ${compareKind} ECU; this ROM is for a ${openKind} one.`;
  }
  if (compareKind === null && openKind === null) {
    return `Can't tell if ${compareFile} or this ROM is for a 16-bit or a 32-bit ECU.`;
  }
  if (compareKind === null) {
    return `Can't tell if ${compareFile} is for a 16-bit or a 32-bit ECU; this ROM is for a ${openKind} one.`;
  }
  return `${compareFile} is for a ${compareKind} ECU; can't tell if this ROM is for a 16-bit or a 32-bit one.`;
}

// The other ROM's table, drawn as the open one is, with its colours and graphs. It's only to
// look at: it can't be picked or changed, and has no trace, but the open table's selection is
// marked in it. "Beside" puts it to the right of the open table, so their rows line up;
// "Below" puts it underneath, so their columns sit one above the other.
function drawOtherTable(table, compare) {
  const view = $("compareView").value; // "hidden", "beside" or "below"
  const show = compare !== null && view !== "hidden";
  $("compareGrid").hidden = !show;
  $("grids").classList.toggle("below", show && view === "below");
  if (!show) {
    $("compareGrid").replaceChildren();
    stopWatchingGraphs("compare");
    return;
  }

  // Drawing new content can move this grid's scroll by itself (to fit a shorter table), and
  // that scroll mustn't pull the open grid along. Scroll events come before the next frame's
  // callbacks, so they're ignored until then. Clearing following then too means a scroll that
  // sent no echo can't swallow the user's next real scroll.
  drawingOtherTable = true;
  requestAnimationFrame(() => {
    drawingOtherTable = false;
    following = null;
  });
  const other = asTableMessage(table, compare);
  const grid = makeGrid(other, $("showGraphs").checked);
  $("compareGrid").replaceChildren(grid);
  watchGraphs("compare", grid, other);
  // A grid just drawn starts at the top left, so it's moved to line up with the open one.
  matchScroll($("romGrid"), $("compareGrid"), true, true);
  // Its content is new, so where it was scrolled before tells nothing.
  lastScroll.compareGrid = { left: $("compareGrid").scrollLeft, top: $("compareGrid").scrollTop };
}

// The other ROM's table in the shape of a romTable message, so it's drawn by the same code as
// the open table. It's the same table, so its axes have the open table's names and units. Its
// values that differ are marked, and say what the open ROM has there.
function asTableMessage(table, compare) {
  const different = [];
  for (const value of compare.different) {
    different.push({ part: value.part, index: value.index, theirs: openValue(table, value.part, value.index) });
  }
  return {
    sizeX: compare.sizeX,
    sizeY: compare.sizeY,
    x: compare.xLabels ? { name: table.x?.name ?? "", units: table.x?.units ?? "", labels: compare.xLabels, colours: compare.xColours } : null,
    y: compare.yLabels ? { name: table.y?.name ?? "", units: table.y?.units ?? "", labels: compare.yLabels, colours: compare.yColours } : null,
    cells: compare.cells,
    cellValues: compare.cellValues,
    cellColours: compare.cellColours,
    changed: [],
    // Where a value differs, the mouse over it shows "The open ROM has ...".
    compare: { file: "The open ROM", different },
  };
}

// One of the open table's values, as it's shown.
function openValue(table, part, index) {
  if (part === "x") return table.x.labels[index];
  if (part === "y") return table.y.labels[index];
  return table.cells[index];
}

// When the axes differ, a value copied to the same column and row no longer goes with the same
// engine speed or load, so the user picks how to copy. Resolves to "interpolate", "exactly" or
// "cancel". Exactly is only offered when the tables are the same size. combined is true for a
// combined table, whose axes are its base table's, so that's where copied axes go.
export function askHowToCopy(compare, wholeTable, combined) {
  const dialog = $("copyDialog");
  $("copyExactly").hidden = !compare.sameShape;
  let text;
  if (!compare.sameShape) {
    text = `The table in ${compare.file} is a different size. Its values can be worked out at this table's own axis values, which are kept.`;
  } else {
    text = `The table's axes in ${compare.file} aren't the same as this one's. Onto this table's axes works out each value at this table's own axis values, which are kept. Exactly copies each value to the same place`;
    if (!wholeTable) {
      text += ".";
    } else if (combined) {
      text += ", and puts the other table's axes into this ROM's base table.";
    } else {
      text += ", and takes the other table's axes too.";
    }
  }
  $("copyDialogText").textContent = text;
  // Closing with Esc leaves returnValue as it was, so clear the last answer first.
  dialog.returnValue = "";
  dialog.showModal();
  return new Promise(resolve => {
    dialog.addEventListener("close", () => resolve(dialog.returnValue || "cancel"), { once: true });
  });
}

// The two grids scroll together, up and down and across, so the same place in both tables stays
// in view.
export function setUpCompareScrolling() {
  $("romGrid").addEventListener("scroll", () => followScroll($("romGrid"), $("compareGrid")));
  $("compareGrid").addEventListener("scroll", () => followScroll($("compareGrid"), $("romGrid")));
}

// The grid whose scroll was just set to follow the other, or null. Setting it makes it send a
// scroll of its own, which mustn't be sent back: if it couldn't scroll as far as the other
// (it's shorter, say), that would pull the other one back, and it could never reach its end.
let following = null;

// True while the other grid has just been drawn, and its own scrolls are ignored.
let drawingOtherTable = false;

// Where each grid was scrolled to last, to tell which way it moved: { left, top } by its id.
const lastScroll = { romGrid: { left: 0, top: 0 }, compareGrid: { left: 0, top: 0 } };

// Lines the other ROM's grid up at once with the open one, which has just been scrolled to a new
// place by the page. Where both are is noted, so the scrolls this sends don't count as the user's:
// a shorter grid would otherwise pull the open one back.
export function lineUpOtherTable() {
  const open = $("romGrid");
  const other = $("compareGrid");
  if (!other.hidden) matchScroll(open, other, true, true);
  lastScroll.romGrid = { left: open.scrollLeft, top: open.scrollTop };
  lastScroll.compareGrid = { left: other.scrollLeft, top: other.scrollTop };
}

function followScroll(from, to) {
  // Only the way the grid moved is copied. The two can be scrolled to different places the other
  // way (one can't go as far as the other), and copying that too would make the other jump.
  const last = lastScroll[from.id];
  const across = from.scrollLeft !== last.left;
  const down = from.scrollTop !== last.top;
  last.left = from.scrollLeft;
  last.top = from.scrollTop;

  if (from === following) {
    following = null;
    return;
  }
  if (drawingOtherTable && from === $("compareGrid")) return;
  if ($("compareGrid").hidden) return;
  matchScroll(from, to, across, down);
}

// Scrolls one grid to where the other is: across, down, or both. Only a grid that really moved
// sends a scroll, so only then is it noted as following.
function matchScroll(from, to, across, down) {
  const left = to.scrollLeft;
  const top = to.scrollTop;
  if (across) to.scrollLeft = from.scrollLeft;
  if (down) to.scrollTop = from.scrollTop;
  if (to.scrollLeft !== left || to.scrollTop !== top) following = to;
}
