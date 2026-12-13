// The small text boxes on the ROM table's grid: one over a cell, for typing its new value,
// and one below a cell, asking for a number (to fill with, add, or multiply by).
//
// Only one box is open at a time. Enter hands what was typed to the caller; Escape, or
// clicking away, closes the box without changing anything. Either way the grid gets the
// focus back, so the keyboard keeps working on it.

import { $ } from "./dom.js";
import { placeInGrid } from "./gridGeometry.js";

let openBox = null;  // the box that's open, or null

// The number in some text, or null (and a message on the page saying why) if it isn't one.
// Infinity and numbers too big to store count as not a number.
export function numberOrSayWhy(text) {
  const trimmed = text.trim();
  const number = Number(trimmed);
  if (trimmed === "") {
    $("romStatus").textContent = "Type a number first.";
    return null;
  }
  if (!Number.isFinite(number)) {
    $("romStatus").textContent = `"${trimmed}" isn't a number.`;
    return null;
  }
  return number;
}

// Whether an element is the open box or inside it, so a click there is left to the box.
export function isInValueBox(element) {
  return openBox !== null && openBox.contains(element);
}

export function closeValueBox() {
  if (!openBox) return;
  const closing = openBox;
  openBox = null; // first, because removing it fires blur, which comes back here
  closing.remove();
}

// A text box over a cell, starting with startText. Enter calls onEnter with what's typed,
// unless it's empty.
export function openCellEditor(grid, cell, startText, onEnter) {
  closeValueBox();
  const input = makeInput(grid, typed => {
    const text = typed.trim();
    closeAndFocus(grid);
    if (text !== "") onEnter(text);
  });
  input.className = "cell-editor";
  input.value = startText;
  input.setAttribute("aria-label", "New value");

  openBox = input;
  cell.append(input);
  input.focus();
  input.setSelectionRange(input.value.length, input.value.length);
}

// A box just below a cell, asking for a number with label. Enter calls onNumber with it; if
// it isn't a number, the box stays open to put it right.
export function openNumberBox(grid, cell, label, onNumber) {
  closeValueBox();
  const input = makeInput(grid, typed => {
    const number = numberOrSayWhy(typed);
    if (number === null) return;
    closeAndFocus(grid);
    onNumber(number);
  });

  // The label wraps the input, so it's what a screen reader says for it.
  const labelElement = document.createElement("label");
  labelElement.append(label, " ", input);
  const box = document.createElement("div");
  box.className = "quick-box";
  box.append(labelElement);
  // A click on the label or the box's edge would otherwise take the focus out of the input,
  // and losing the focus closes the box.
  box.onmousedown = event => {
    if (event.target !== input) event.preventDefault();
  };

  openBox = box;
  // Placed in the grid's scrolling area, below the cell, so it scrolls with the values.
  const cellEdge = cell.getBoundingClientRect();
  const corner = placeInGrid(grid, cellEdge.left, cellEdge.bottom);
  let left = corner.x;
  box.style.top = `${corner.y}px`;
  grid.append(box);
  // Near the right edge, moved left so it doesn't stick out past the values.
  const furthestLeft = grid.scrollWidth - box.offsetWidth;
  if (left > furthestLeft) left = Math.max(furthestLeft, 0);
  box.style.left = `${left}px`;
  input.focus();
}

// A text box for a number, which calls onEnter with what's typed when Enter is pressed in it.
function makeInput(grid, onEnter) {
  const input = document.createElement("input");
  input.type = "text";
  input.inputMode = "decimal";
  input.onkeydown = event => {
    event.stopPropagation(); // these keys are for the box, not the grid
    if (event.key === "Enter" && event.repeat) {
      // Still held down from opening the box: it would enter the value over every picked cell.
    } else if (event.key === "Enter") {
      onEnter(input.value);
    } else if (event.key === "Escape") {
      closeAndFocus(grid);
    }
  };
  input.onblur = () => closeValueBox();
  return input;
}

function closeAndFocus(grid) {
  closeValueBox();
  grid.focus();
}
