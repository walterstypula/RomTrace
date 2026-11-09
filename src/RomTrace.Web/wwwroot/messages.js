// Notices (problems found at startup, shown as banners) and errors (shown in a dialog).

import { $ } from "./dom.js";

let notices = [];                        // from the last state
const dismissedNotices = new Set();      // the ones the user closed, so they stay closed
const waitingErrors = [];                // errors that came while another was on screen

export function renderNotices(noticesNow) {
  notices = noticesNow;
  const showing = notices.filter(text => !dismissedNotices.has(text));
  $("notices").replaceChildren(...showing.map(makeNotice));
}

function makeNotice(text) {
  const icon = document.createElement("strong");
  icon.textContent = "⚠";
  icon.setAttribute("aria-hidden", "true");
  const message = document.createElement("span");
  message.textContent = text;
  const close = document.createElement("button");
  close.textContent = "×";
  close.title = "Dismiss";
  close.setAttribute("aria-label", "Dismiss");
  close.onclick = () => {
    dismissedNotices.add(text);
    renderNotices(notices);
  };

  const banner = document.createElement("div");
  banner.className = "banner notice";
  banner.append(icon, message, close);
  return banner;
}

// Shows an error. One that comes while another is on screen waits its turn, so none is lost.
export function showError(title, text) {
  if ($("errorDialog").open) {
    waitingErrors.push({ title, text });
    return;
  }
  $("errorTitle").textContent = title;
  $("errorText").textContent = text;
  $("errorDialog").showModal();
}

export function setUpErrorDialog() {
  $("errorDialog").addEventListener("close", () => {
    const next = waitingErrors.shift();
    if (next) showError(next.title, next.text);
  });
}
