// Round dials for the live values, with a scale of ticks around them, and the lowest and highest
// seen marked on them.

// A dial is an arc of 270°, open at the bottom: from the bottom left, over the top, to the
// bottom right. Its centre is at (60, 60) and its radius is 48, with room around it. Each end
// is 45° below the centre, so 48 × cos 45° ≈ 33.94 to the side and the same distance down:
// (60 - 33.94, 60 + 33.94) and (60 + 33.94, 60 + 33.94). pathLength="100" means the filled
// part can be given as a percentage, with stroke-dasharray.
const dialCentre = 60;
const dialRadius = 48;
const dialArc = "M 26.06 93.94 A 48 48 0 1 1 93.94 93.94";
const svgNamespace = "http://www.w3.org/2000/svg";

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
    // The box starts above and to the left of the arc, to leave room for the numbers around it.
    '<svg viewBox="-16 -12 152 116" aria-hidden="true">' +
    `<path class="track" d="${dialArc}" pathLength="100"/>` +
    `<path class="fill" d="${dialArc}" pathLength="100"/>` +
    '<g class="ticks"></g>' +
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
    ticks: dial.querySelector(".ticks"),
    ticksRange: "", // the range the ticks are drawn for, so they are only drawn again when it changes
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
  drawTicks(dial, low, high);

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

// Draws the scale around the arc: evenly spaced ticks, every other one longer and with its number
// beside it. A rebuilt scale for every new value would be wasted work, so it's only drawn again
// when the range changes.
function drawTicks(dial, low, high) {
  const range = `${low}/${high}`;
  if (range === dial.ticksRange) return;
  dial.ticksRange = range;
  dial.ticks.replaceChildren();
  if (low === null || high <= low) return; // no range yet, so nothing to measure against

  const numberStep = numberedTickStep(low, high);
  const tickStep = numberStep / 2;
  // Enough decimal places to tell the numbers apart: one for a step of 0.5, none for 2000. Twenty
  // is plenty, and more than a hundred would be an error.
  const decimals = Math.min(20, Math.max(0, -Math.floor(Math.log10(numberStep))));
  // Counted in whole steps rather than by adding up the step, so rounding errors can't build up.
  // The small allowance is for a division that lands just to the wrong side of a whole number, like 1.2 / 0.1,
  // which would lose the tick at the end of the range.
  const firstTick = Math.ceil(low / tickStep - 1e-9);
  const lastTick = Math.floor(high / tickStep + 1e-9);
  // A range tiny next to its values has no scale worth drawing, and counting that high would never end.
  if (!Number.isSafeInteger(firstTick) || !Number.isSafeInteger(lastTick)) return;
  for (let tick = firstTick; tick <= lastTick; tick++) {
    const value = tick * tickStep;
    const fraction = fractionOfRange(value, low, high);
    const numbered = tick % 2 === 0;
    dial.ticks.append(makeTick(fraction, numbered));
    // The two ends of the arc have their numbers underneath it already.
    if (numbered && fraction > 0.04 && fraction < 0.96) {
      dial.ticks.append(makeTickNumber(fraction, value, decimals));
    }
  }
}

// The gap between numbered ticks: a round number like 2000 or 0.5, giving about five of them.
function numberedTickStep(low, high) {
  const wanted = (high - low) / 5;
  const powerOfTen = 10 ** Math.floor(Math.log10(wanted));
  for (const multiple of [1, 2, 5]) {
    if (multiple * powerOfTen >= wanted) return multiple * powerOfTen;
  }
  return 10 * powerOfTen;
}

// A short line just outside the arc (the arc's outer edge is 5 past its radius).
function makeTick(fraction, numbered) {
  const from = pointOnDial(fraction, dialRadius + 5);
  const to = pointOnDial(fraction, dialRadius + (numbered ? 11 : 8));
  const tick = document.createElementNS(svgNamespace, "line");
  tick.setAttribute("class", numbered ? "tick numbered" : "tick");
  tick.setAttribute("x1", from.x);
  tick.setAttribute("y1", from.y);
  tick.setAttribute("x2", to.x);
  tick.setAttribute("y2", to.y);
  return tick;
}

function makeTickNumber(fraction, value, decimals) {
  const place = pointOnDial(fraction, dialRadius + 19);
  const number = document.createElementNS(svgNamespace, "text");
  number.setAttribute("class", "tick-number");
  number.setAttribute("x", place.x);
  number.setAttribute("y", place.y);
  number.textContent = value.toFixed(decimals);
  return number;
}

// Draws a short line across the arc at a lowest or highest value, or hides it when there's
// none yet.
function showMark(mark, seen, low, high) {
  if (seen === undefined) {
    mark.setAttribute("hidden", "");
    return;
  }

  // From just inside the arc to just outside it (the arc is 10 wide).
  const fraction = fractionOfRange(seen.number, low, high);
  const inner = pointOnDial(fraction, dialRadius - 8);
  const outer = pointOnDial(fraction, dialRadius + 8);
  mark.setAttribute("x1", inner.x);
  mark.setAttribute("y1", inner.y);
  mark.setAttribute("x2", outer.x);
  mark.setAttribute("y2", outer.y);
  mark.removeAttribute("hidden");
}

// Where a point is, this far along the arc (0 to 1) and this far from the centre. The arc starts
// 135° round from pointing right (clockwise, because SVG's y goes down) and goes on for 270°.
function pointOnDial(fraction, radius) {
  const degrees = 135 + 270 * fraction;
  const radians = degrees * Math.PI / 180;
  return {
    x: dialCentre + radius * Math.cos(radians),
    y: dialCentre + radius * Math.sin(radians),
  };
}
