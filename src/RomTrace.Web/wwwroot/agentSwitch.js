// The switch that lets an AI agent work on the open ROM, the line above the table that shows
// while it's on, and the reason when it goes off by itself.
//
// From RomTrace: { type: "agentState", allowed, romNumber, why }, when the page connects and at
// each change. romNumber is the ROM it was last turned on for (0 before the first time), and why
// is the reason it went off by itself, or null while it's on and when the user turned it off.
// To RomTrace: { type: "agent.allow", romNumber, on }.

import { $ } from "./dom.js";
import { send } from "./connection.js";

let agentState = null;    // the last agentState message, or null while out of touch with RomTrace
let romNumber = 0;        // the open ROM's number
let romFile = null;       // the open ROM's file name, or null with none open
let reasonSeen = false;   // the user has clicked OK on the reason it went off

export function renderAgentState(message) {
  agentState = message;
  reasonSeen = false;
  render();
}

// Called with each romState, as the switch is for that ROM only, and saving changes its file name.
export function showAgentSwitchFor(romState) {
  romNumber = romState.romNumber;
  romFile = romState.rom === null ? null : romState.rom.file;
  render();
}

// RomTrace turns it off when it loses the page, so the page mustn't go on showing it as on.
export function agentLostTouch() {
  agentState = null;
  romFile = null;
  render();
}

function render() {
  const isOn = isOnForOpenRom();
  $("agentAllowed").checked = isOn;
  $("agentAllowed").disabled = agentState === null || romFile === null;
  // The dot on the side bar's tab, for when another tab is showing or the bar is folded.
  $("romSideTab").classList.toggle("running", isOn);
  $("romSideTab").title = isOn ? "An AI agent can change this ROM" : "";
  showSign(isOn);
}

function isOnForOpenRom() {
  return agentState !== null && agentState.allowed && romFile !== null && agentState.romNumber === romNumber;
}

// The line above the table: which ROM the agent can change, or why it can't any more.
function showSign(isOn) {
  const reason = isOn || reasonSeen || agentState === null ? null : agentState.why;
  let text = "";
  if (isOn) {
    text = `An AI agent can change ${romFile}.`;
  } else if (reason !== null) {
    text = `The AI agent switch is off. ${reason}`;
  }
  // Only when it differs, or a screen reader could say it again after every change to the ROM.
  if ($("agentSignText").textContent !== text) $("agentSignText").textContent = text;

  const focused = document.activeElement; // before hiding anything, as that can lose it
  $("agentSign").classList.toggle("showing", text !== "");
  $("agentSign").classList.toggle("on", isOn);
  $("agentTurnOff").hidden = !isOn;
  $("agentReasonSeen").hidden = reason === null;
  if ($("agentSign").contains(focused) && focused.hidden) moveFocusOn();
}

// The button the keyboard was on has just been hidden, which would drop its place to the start
// of the page.
function moveFocusOn() {
  if (!$("agentReasonSeen").hidden) {
    $("agentReasonSeen").focus();
    return;
  }
  const frontTableTab = document.querySelector('#openTableTabs [role="tab"][aria-selected="true"]');
  const next = frontTableTab ?? $("romSideTab");
  next.focus();
  // With the side bar folded, its tabs can't have the focus, but the button that unfolds it can.
  if (document.activeElement !== next) $("sidebarToggle").focus();
}

// RomTrace answers with how the switch is now. If this couldn't be sent, it's still as it was.
function allow(on) {
  if (!send("agent.allow", { romNumber, on })) render();
}

export function setUpAgentSwitch() {
  $("agentAllowed").onchange = () => allow($("agentAllowed").checked);
  $("agentTurnOff").onclick = () => allow(false);
  $("agentReasonSeen").onclick = () => {
    reasonSeen = true;
    render();
  };
  render();
}
