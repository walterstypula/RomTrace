// The tabs at the top of the ROM side bar: Tables, Compare, Replay and ROM. One shows at a time,
// with the whole height of the side bar.

import { $ } from "./dom.js";

// Shows one part of the side bar: "tables", "compare", "replay" or "rom".
export function showSideTab(picked) {
  for (const button of document.querySelectorAll("[data-side-choice]")) {
    const isPicked = button.dataset.sideChoice === picked;
    const part = $(button.getAttribute("aria-controls"));
    // Hiding the part the keyboard is in would drop its place to the start of the page.
    if (!isPicked && part.contains(document.activeElement)) {
      document.querySelector(`[data-side-choice="${picked}"]`).focus();
    }
    button.setAttribute("aria-selected", isPicked);
    part.hidden = !isPicked;
  }
}

export function setUpSideTabs() {
  for (const button of document.querySelectorAll("[data-side-choice]")) {
    button.onclick = () => showSideTab(button.dataset.sideChoice);
  }
  showSideTab("tables");
}
