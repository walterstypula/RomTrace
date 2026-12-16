// Holds back somebody else's change to the ROM while the user is typing a value. Drawing it
// straight away would take the box they're typing in, and may bring another table to the front.
//
// The ROM tab's messages all come through here. Most are drawn at once. When one brings somebody
// else's change while the user is typing, the newest of each type is kept, the line under the
// table says what happened, and they're drawn once the typing ends. Until then the page still
// has the table the value was typed for, so that's the one it goes to.

import { $ } from "./dom.js";
import { openTablesNow } from "./romTabs.js";

// The order what's waiting is drawn in. The state goes first, as it has the tabs, and the table
// before its trace, as a trace for a table that isn't on the page is ignored.
const messageTypes = ["romState", "romTable", "romTrace", "romKnocks"];

let draw = null;            // draws one message; given to setUpWaitForTyping()
let lastState = null;       // the last romState from RomTrace, drawn or not; null before the first
let waiting = null;         // the messages held back, by type, or null when nothing is
let pressedOnTable = false; // the mouse button is down, and was pressed on the table or its tools

// Draws a message about the ROM, now or once the user has finished typing.
export function drawWhenNotTyping(message) {
  if (message.type === "romState") {
    receiveState(message);
    return;
  }
  if (waiting === null) {
    draw(message);
    return;
  }
  // Live values go on showing. They aren't kept as well: drawn again later, they'd show where
  // the car was as where it is now.
  if (message.type === "romTrace" && isForTableOnShow(message)) {
    draw(message);
    return;
  }
  waiting[message.type] = message;
}

function isForTableOnShow(trace) {
  const onShow = openTablesNow();
  return trace.romNumber === onShow.romNumber && trace.table === onShow.front;
}

function receiveState(state) {
  const othersChangedIt = isChangeByOthers(state);
  lastState = state;
  if (othersChangedIt && (waiting !== null || isTyping())) {
    holdBack(state);
    return;
  }
  // The answer to something the user did, or another ROM. What was waiting is drawn before it, as
  // not all of it is sent again: a table's heat map comes only once when it comes to the front,
  // and the knocks for this state have come already.
  if (waiting !== null) drawWaiting();
  draw(state);
}

// Whether somebody else has changed or saved the ROM since the last state. Not when it's another
// ROM: what's being typed can't go to the old one any more, so there's nothing to wait for.
function isChangeByOthers(state) {
  return lastState !== null
    && state.romNumber === lastState.romNumber
    && state.changesByOthers > lastState.changesByOthers;
}

function holdBack(state) {
  if (waiting === null) waiting = {};
  waiting.romState = state;
  // With no table open, none comes after this, and an older one mustn't be drawn.
  if (state.openTable === null) delete waiting.romTable;
  $("romStatus").textContent = `${state.status} You'll see it here once you finish typing.`;
}

// ---- Whether the user is typing a value ----

// In another window, they aren't, even if the box still has what they typed.
function isTyping() {
  const focused = document.activeElement;
  if (!document.hasFocus() || focused === null) return false;
  // This box is always there, so it only counts with something in it.
  if (focused.id === "editValue") return focused.value.trim() !== "";
  return focused.matches(".cell-editor, .quick-box input, #typedValues input");
}

// From a box the user can go on to the buttons beside it, which use what's typed. So typing
// isn't over until the keyboard has left those too, or what was typed is gone.
function isStillTyping() {
  if (isTyping()) return true;
  const focused = document.activeElement;
  if (!document.hasFocus() || focused === null) return false;
  if (focused.closest("#typedValues") !== null) return true;
  return focused.closest("#editTools") !== null && $("editValue").value.trim() !== "";
}

// ---- When the typing ends ----

function drawWaitingIfDone() {
  if (waiting === null || pressedOnTable || isStillTyping()) return;
  drawWaiting();
}

function drawWaiting() {
  const messages = waiting;
  waiting = null;
  for (const type of messageTypes) {
    if (messages[type] !== undefined) draw(messages[type]);
  }
}

// A box closes just before its value is sent, and a button's click comes just after the mouse is
// let go. Both must still find the old table, so this looks a moment later.
function checkSoon() {
  if (waiting !== null) setTimeout(drawWaitingIfDone, 0);
}

function mouseLetGo() {
  pressedOnTable = false;
  checkSoon();
}

// The page has lost touch with RomTrace, which sends everything again once it's back.
export function forgetWaiting() {
  lastState = null;
  waiting = null;
}

export function setUpWaitForTyping(drawMessage) {
  draw = drawMessage;
  document.addEventListener("focusin", checkSoon);
  document.addEventListener("focusout", checkSoon);
  $("editValue").addEventListener("input", checkSoon); // emptied, there's nothing to wait for
  // Between pressing a button or tab by the table and letting go, drawing could take it away, and
  // the click with it. A press anywhere else doesn't wait, so a question about unsaved changes,
  // like the one before opening a ROM, knows about the new ones.
  document.addEventListener("mousedown", event => {
    pressedOnTable = event.target.closest("#romTablePane") !== null;
  }, true);
  document.addEventListener("mouseup", mouseLetGo, true);
  // Letting go isn't always reported (after a drop-down list, or outside the window).
  document.addEventListener("mousemove", event => {
    if (pressedOnTable && event.buttons === 0) mouseLetGo();
  });
  window.addEventListener("blur", mouseLetGo);
}
