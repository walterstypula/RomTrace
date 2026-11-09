// Small panels that open over the page, from a button or at the mouse. Only one is open at a
// time, and it closes again when the user clicks somewhere else or presses Escape.

let shown = null;   // { panel, button }: the panel open now (button is null for one opened at the mouse), or null

// The button opens the panel, and closes it again if it's already open.
export function setUpPopup(button, panel) {
  button.addEventListener("click", () => {
    const wasOpen = shown?.panel === panel;
    closePopup();
    if (!wasOpen) show(panel, button);
  });
}

// Opens a panel at a place in the window, in pixels from its top left, moved in where it would
// go off the edge.
export function openPopupAt(panel, x, y) {
  closePopup();
  panel.style.left = `${x}px`;
  panel.style.top = `${y}px`;
  show(panel, null);
  const box = panel.getBoundingClientRect();
  if (box.right > window.innerWidth) panel.style.left = `${Math.max(0, window.innerWidth - box.width - 4)}px`;
  if (box.bottom > window.innerHeight) panel.style.top = `${Math.max(0, window.innerHeight - box.height - 4)}px`;
}

// Closes the open panel. Given a panel, only if that one is open.
export function closePopup(onlyThis = null) {
  if (!shown) return;
  if (onlyThis !== null && shown.panel !== onlyThis) return;
  // Hiding the panel would drop the keyboard's place to the start of the page, so it goes back
  // to the button the panel opened from.
  const hadFocus = shown.panel.contains(document.activeElement);
  shown.panel.hidden = true;
  if (shown.button) {
    shown.button.setAttribute("aria-expanded", "false");
    if (hadFocus) shown.button.focus();
  }
  shown = null;
}

function show(panel, button) {
  panel.hidden = false;
  button?.setAttribute("aria-expanded", "true");
  shown = { panel, button };
}

export function setUpPopups() {
  // mousedown rather than click, so a right-click elsewhere closes the menu before opening another.
  document.addEventListener("mousedown", event => {
    if (!shown) return;
    if (shown.panel.contains(event.target) || shown.button?.contains(event.target)) return;
    closePopup();
  });
  document.addEventListener("keydown", event => {
    if (event.key === "Escape") closePopup();
  });
}
