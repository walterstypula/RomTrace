// Round dials for the live values, with the lowest and highest seen marked on them.

// A dial is an arc of 270°, open at the bottom: from the bottom left, over the top, to the
// bottom right. In a 120 by 104 box, its centre is at (60, 60) and its radius is 48. Each end
// is 45° below the centre, so 48 × cos 45° ≈ 33.94 to the side and the same distance down:
// (60 - 33.94, 60 + 33.94) and (60 + 33.94, 60 + 33.94). pathLength="100" means the filled
// part can be given as a percentage, with stroke-dasharray.
const dialCentre = 60;
const dialRadius = 48;
const dialArc = "M 26.06 93.94 A 48 48 0 1 1 93.94 93.94";

// One gauge, for parameter p. cells are the places for its value, units, lowest and highest;
// the parts of the dial that change are added to them, as cells.dial, for showOnDial.
export function makeGauge(p, cells) {
  const name = document.createElement("div");
  name.className = "name";
  name.textContent = p.name;
  name.title = p.name; // the whole name, when it's too long for the gauge

  const dial = document.createElement("div");
  dial.className = "dial";
  dial.innerHTML =
    '<svg viewBox="0 0 120 104" aria-hidden="true">' +
    `<path class="track" d="${dialArc}" pathLength="100"/>` +
    `<path class="fill" d="${dialArc}" pathLength="100"/>` +
    '<line class="mark lowest" hidden/>' +
    '<line class="mark highest" hidden/>' +
    "</svg>";
  const reading = document.createElement("div");
  reading.className = "reading";
  reading.append(cells.value, cells.unit);
  dial.append(reading);

  // The numbers at each end of the arc.
  const start = document.createElement("span");
  const end = document.createElement("span");
  const scale = document.createElement("div");
  scale.className = "scale";
  scale.append(start, end);

  const minMax = document.createElement("div");
  minMax.className = "minmax";
  minMax.append("min ", cells.lowest, " · max ", cells.highest);

  const gauge = document.createElement("div");
  gauge.className = "gauge";
  gauge.append(name, dial, scale, minMax);

  cells.dial = {
    fill: dial.querySelector(".fill"),
    lowestMark: dial.querySelector(".mark.lowest"),
    highestMark: dial.querySelector(".mark.highest"),
    start,
    end,
  };
  return gauge;
}

// Fills a gauge's arc up to its latest value, and marks the lowest and highest seen on it. The
// arc goes from the parameter's gauge range in the definitions, if they give one. If not, it
// goes from the lowest to the highest seen so far. lowest and highest are { number, text }, or
// undefined before the first value.
export function showOnDial(dial, p, value, lowest, highest) {
  let low = null;
  let high = null;
  let startText = "";
  let endText = "";
  if (typeof p.gaugeMin === "number" && typeof p.gaugeMax === "number") {
    low = p.gaugeMin;
    high = p.gaugeMax;
    startText = String(low);
    endText = String(high);
  } else if (lowest !== undefined && highest !== undefined) {
    low = lowest.number;
    high = highest.number;
    startText = lowest.text;
    endText = highest.text;
  }
  dial.start.textContent = startText;
  dial.end.textContent = endText;

  // Nothing to measure against (no range, or only one value seen so far): leave the dial empty.
  const hasRange = low !== null && high > low;
  let percent = 0;
  if (hasRange && typeof value === "number") {
    percent = fractionOfRange(value, low, high) * 100;
  }
  dial.fill.style.strokeDasharray = `${percent} 100`;

  showMark(dial.lowestMark, hasRange ? lowest : undefined, low, high);
  showMark(dial.highestMark, hasRange ? highest : undefined, low, high);
}

// How far along the range a value is, from 0 at the start to 1 at the end. A value outside the
// range stops at the end it's past.
function fractionOfRange(value, low, high) {
  const fraction = (value - low) / (high - low);
  return Math.min(1, Math.max(0, fraction));
}

// Draws a short line across the arc at a lowest or highest value, or hides it when there's
// none yet.
function showMark(mark, seen, low, high) {
  if (seen === undefined) {
    mark.setAttribute("hidden", "");
    return;
  }

  // The arc starts 135° round from pointing right (clockwise, because SVG's y goes down) and
  // goes on for 270°.
  const degrees = 135 + 270 * fractionOfRange(seen.number, low, high);
  const radians = degrees * Math.PI / 180;
  // From just inside the arc to just outside it (the arc is 10 wide).
  const inner = dialRadius - 8;
  const outer = dialRadius + 8;
  mark.setAttribute("x1", dialCentre + inner * Math.cos(radians));
  mark.setAttribute("y1", dialCentre + inner * Math.sin(radians));
  mark.setAttribute("x2", dialCentre + outer * Math.cos(radians));
  mark.setAttribute("y2", dialCentre + outer * Math.sin(radians));
  mark.removeAttribute("hidden");
}
