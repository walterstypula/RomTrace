// Replaying logs on the ROM tab: the list of logs (in the side bar), and play, speed and the
// place in the log (along the bottom). The table follows the replayed values just as it follows
// live ones.
//
// From RomTrace: { type: "replayState", logFiles, open, playing, speed, positionMs,
// durationMs, status }. logFiles are the logs in the log folder, newest first, as { name, bytes,
// lastWrittenUtc, lengthMs, tooBig }; lengthMs is null if it couldn't be read. open are the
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
  $("replayTab").classList.toggle("running", replaying);
  $("replayTab").title = replaying ? "Replaying a log" : "";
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
  const logs = JSON.stringify(state.logFiles);
  if (logs === shownLogFiles) return;
  shownLogFiles = logs;

  // A log no longer in the folder can't stay picked.
  const names = state.logFiles.map((log) => log.name);
  picked = picked.filter((name) => names.includes(name));
  const items = [];
  for (const log of state.logFiles) {
    const name = log.name;
    const box = document.createElement("input");
    box.type = "checkbox";
    box.checked = picked.includes(name);
    // Ticking it would only say it's too big.
    box.disabled = log.tooBig;
    box.addEventListener("change", () => {
      if (box.checked) {
        picked.push(name);
      } else {
        picked = picked.filter((other) => other !== name);
      }
      $("replayOpen").disabled = picked.length === 0;
    });
    items.push(logLabel(box, log));
  }
  if (items.length === 0) {
    const empty = document.createElement("p");
    empty.className = "muted";
    empty.textContent = "No logs in the log folder yet.";
    items.push(empty);
  }
  $("replayLogs").replaceChildren(...items);
}

// A log in a list, with its tick box or radio button: when it was written, how long it runs and
// how big it is. The file name ("romtrace-20261029-101500.csv") says little, so it's only the
// tooltip.
export function logLabel(input, log) {
  const label = document.createElement("label");
  label.className = "log-item";
  label.title = log.name;

  const when = document.createElement("span");
  when.className = "log-when";
  const written = new Date(log.lastWrittenUtc);
  const dateParts = { weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" };
  // The year only for a log from another year, as most are from this one.
  if (written.getFullYear() !== new Date().getFullYear()) dateParts.year = "numeric";
  when.textContent = written.toLocaleString(undefined, dateParts);

  const details = [];
  if (log.lengthMs !== null) details.push(clock(log.lengthMs));
  details.push(sizeText(log.bytes));
  if (log.tooBig) details.push("too big to open");
  const about = document.createElement("span");
  about.className = "log-about";
  about.textContent = details.join(" · ");

  label.append(input, when, about);
  return label;
}

// 2400000 bytes is "2.3 MB".
function sizeText(bytes) {
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

// 83500 milliseconds is "1:23".
export function clock(milliseconds) {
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
  // Dragged back to where it began, the slider gives no "change". On the whole document, as the
  // pointer can be let go away from the slider.
  for (const type of ["pointerup", "pointercancel"]) {
    document.addEventListener(type, () => { sliding = false; });
  }
}
