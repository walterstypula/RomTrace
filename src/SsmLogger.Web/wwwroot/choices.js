// Table, tiles or gauges, and the Logger or ROM tab. These are remembered by the browser, not
// SsmLogger: they're only about how this page looks.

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

// Shows the tab last picked ("logger" or "rom"), and the one clicked from then on.
export function setUpTabButtons() {
  let tab = loadSetting("tab");
  if (tab !== "rom") tab = "logger";

  const buttons = document.querySelectorAll("[data-tab-choice]");
  const show = picked => {
    for (const button of buttons) {
      button.setAttribute("aria-selected", button.dataset.tabChoice === picked);
    }
    $("loggerTab").hidden = picked !== "logger";
    $("romTab").hidden = picked !== "rom";
  };

  show(tab);
  for (const button of buttons) {
    button.onclick = () => {
      saveSetting("tab", button.dataset.tabChoice);
      show(button.dataset.tabChoice);
    };
  }
}

// Shows the live values the way last picked, and calls useView with each new pick.
export function setUpViewButtons(useView) {
  let view = loadSetting("liveView");
  if (view !== "tiles" && view !== "gauges") view = "table";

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
