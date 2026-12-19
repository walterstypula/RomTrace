// The mark on a table that differs from the car's copy, also while a change is on its way. It's a
// sign and not just a colour, and doesn't look like the dots for unsaved changes and for differing
// from another ROM.

// Makes one, hidden until the table is found to differ. meaning is what it says to the mouse and
// to a screen reader.
export function makeCarMark(meaning) {
  const mark = document.createElement("span");
  mark.className = "car-mark";
  mark.textContent = "≠ car";
  mark.title = meaning;
  mark.setAttribute("role", "img");
  mark.setAttribute("aria-label", meaning);
  mark.hidden = true;
  return mark;
}
