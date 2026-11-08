// Replaying logs on the ROM tab: the list of logs (in the side bar), and play, speed and the
// place in the log (along the bottom). The table follows the replayed values just as it follows
// live ones.
//
// From SsmLogger: { type: "replayState", logFiles, open, playing, speed, positionMs,
// durationMs, status }. logFiles are the logs in the log folder, newest first. open are the
// logs being replayed, the one playing first; empty when not replaying. While a log is
// playing, this comes ten times a second, so the slider moves.

import { $ } from "./dom.js";
import { send } from "./connection.js";
import { clearTrail } from "./romTrace.js";

let state = null;           // the last replayState message
let picked = [];            // the logs ticked, in the order they were ticked
let shownLogFiles = null;   // the list as last drawn, so it's only drawn again when it changes (null: nothing drawn yet)
let sliding = false;        // the user is dragging the slider

export function renderReplayState(message) {
  // When a replay starts, changes logs or ends, the car jumps to somewhere else in the table.
  // The line would draw that jump, so it starts again.
  const openBefore = state ? state.open.join("\n") : "";
  state = message;
  if (state.open.join("\n") !== openBefore) clearTrail();
  const replaying = state.open.length > 0;
  // A replay carries on over a page reload, so its part opens to show Back to live values. Only
  // when it starts, so the user can still fold it.
  if (replaying && openBefore === "") $("replayPart").open = true;
  // While replaying, the heat map is the logs, so there's nothing to reset.
  $("resetHeatMap").hidden = replaying;
  drawLogList();
  $("replayOpen").disabled = picked.length === 0;
  $("replayClose").hidden = !replaying;
  $("replayStatus").textContent = state.status;

  $("replayBar").hidden = !replaying;
  // The button shows pause while playing, and play otherwise (the stylesheet picks the icon).
  const playLabel = state.playing ? "Pause" : "Play";
  $("replayPlay").classList.toggle("playing", state.playing);
  $("replayPlay").title = playLabel;
  $("replayPlay").setAttribute("aria-label", playLabel);
  // Not while the user is choosing one, or the list would jump back.
  if (document.activeElement !== $("replaySpeed")) $("replaySpeed").value = String(state.speed);
  $("replaySlider").max = state.durationMs;
  if (!sliding) $("replaySlider").value = state.positionMs;
  if (replaying) {
    $("replayTime").textContent = `${clock(state.positionMs)} / ${clock(state.durationMs)} · ${state.open[0]}`;
  }
}

// One tick box for each log. It comes ten times a second while playing, so it's only drawn
// again when the logs change: drawn afresh, a click could be lost.
function drawLogList() {
  const names = state.logFiles.join("\n");
  if (names === shownLogFiles) return;
  shownLogFiles = names;

  // A log no longer in the folder can't stay picked.
  picked = picked.filter((name) => state.logFiles.includes(name));
  const items = [];
  for (const name of state.logFiles) {
    const label = document.createElement("label");
    const box = document.createElement("input");
    box.type = "checkbox";
    box.checked = picked.includes(name);
    box.addEventListener("change", () => {
      if (box.checked) {
        picked.push(name);
      } else {
        picked = picked.filter((other) => other !== name);
      }
      $("replayOpen").disabled = picked.length === 0;
    });
    label.append(box, ` ${name}`);
    items.push(label);
  }
  if (items.length === 0) {
    const empty = document.createElement("p");
    empty.className = "muted";
    empty.textContent = "No logs in the log folder yet.";
    items.push(empty);
  }
  $("replayLogs").replaceChildren(...items);
}

// 83500 milliseconds is "1:23".
function clock(milliseconds) {
  const seconds = Math.floor(milliseconds / 1000);
  const minutes = Math.floor(seconds / 60);
  return `${minutes}:${String(seconds % 60).padStart(2, "0")}`;
}

export function setUpReplay() {
  $("replayRefresh").addEventListener("click", () => send("replay.refresh"));
  $("replayOpen").addEventListener("click", () => send("replay.open", { files: picked }));
  $("replayClose").addEventListener("click", () => send("replay.close"));
  $("replayPlay").addEventListener("click", () => {
    send(state?.playing ? "replay.pause" : "replay.play");
  });
  $("replaySpeed").addEventListener("change", () => {
    send("replay.speed", { amount: Number($("replaySpeed").value) });
  });
  // While dragging, the slider stays where the user puts it; letting go jumps there.
  $("replaySlider").addEventListener("input", () => {
    sliding = true;
  });
  $("replaySlider").addEventListener("change", () => {
    sliding = false;
    // A jump, not a drive: the line starts again from the new place.
    clearTrail();
    send("replay.seek", { amount: Number($("replaySlider").value) });
  });
}
