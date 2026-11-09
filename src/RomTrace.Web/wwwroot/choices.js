// Table, tiles or gauges, and which page is showing. These are remembered by the browser, not
// RomTrace: they're only about how this page looks.

import { $ } from "./dom.js";

// Some browsers refuse storage (a private window, say); then the page works the same, it just
// doesn't remember.
function loadSetting(name) {
  try {
    return localStorage.getItem(name);
  } catch {
    return null;
  }
}

function saveSetting(name, value) {
  try {
    localStorage.setItem(name, value);
  } catch {
    // Not remembered; see loadSetting.
  }
}

// Marks which of a group of buttons is picked, for the eye and for screen readers.
function markPressed(buttons, isPicked) {
  for (const button of buttons) {
    button.setAttribute("aria-pressed", isPicked(button));
  }
}

// Goes to a page: "logger", "rom" or "analyze". It's remembered for next time.
export function showPage(picked) {
  saveSetting("tab", picked);
  for (const button of document.querySelectorAll("[data-tab-choice]")) {
    button.setAttribute("aria-selected", button.dataset.tabChoice === picked);
  }
  $("loggerTab").hidden = picked !== "logger";
  $("romTab").hidden = picked !== "rom";
  $("analyzeTab").hidden = picked !== "analyze";
}

// Shows the page last picked, and the one clicked from then on.
export function setUpTabButtons() {
  let tab = loadSetting("tab");
  if (tab !== "rom" && tab !== "analyze") tab = "logger";

  showPage(tab);
  for (const button of document.querySelectorAll("[data-tab-choice]")) {
    button.onclick = () => showPage(button.dataset.tabChoice);
  }
}

// Shows the live values the way last picked, and calls useView with each new pick.
export function setUpViewButtons(useView) {
  let view = loadSetting("liveView");
  if (view !== "table" && view !== "gauges") view = "tiles";

  const buttons = document.querySelectorAll("[data-view-choice]");
  markPressed(buttons, button => button.dataset.viewChoice === view);
  useView(view);

  for (const button of buttons) {
    button.onclick = () => {
      const picked = button.dataset.viewChoice;
      markPressed(buttons, other => other === button);
      saveSetting("liveView", picked);
      useView(picked);
    };
  }
}
