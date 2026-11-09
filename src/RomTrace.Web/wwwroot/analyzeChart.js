// What the charts on the Analyze page share. A chart is a stack of lanes, one for each value,
// with one axis along the bottom.

export const LEFT = 56;            // room for the numbers on the left of each lane
export const RIGHT = 10;
export const LANE_HEIGHT = 76;
export const AXIS_HEIGHT = 24;
const ROOM_ABOVE_LINE = 20;        // inside a lane, for its name
const ROOM_BELOW_LINE = 8;         // inside a lane, to keep it off the next one

// Colours for the lanes, as hues. They use the theme's lightness for graphs, so that they can be
// read on a dark theme or a light one.
const HUES_BY_ROLE = { rpm: 38, boost: 200, timing: 95, af: 18 };
const OTHER_HUES = [280, 330, 165, 55, 240];

export function svgElement(name, attributes = {}) {
  const element = document.createElementNS("http://www.w3.org/2000/svg", name);
  for (const [attribute, value] of Object.entries(attributes)) {
    element.setAttribute(attribute, value);
  }
  return element;
}

export function svgText(text, attributes) {
  const element = svgElement("text", attributes);
  element.textContent = text;
  return element;
}

// A column as a lane of a chart: its colour, and a scale that fits all of its values.
export function makeLane(column, position) {
  // A column with no numbers in it still needs some scale to draw.
  const range = lowestAndHighest(column.values) ?? { lowest: 0, highest: 1 };
  const lane = { column, ...roundScale(range.lowest, range.highest) };
  lane.title = column.units ? `${column.name} (${column.units})` : column.name;
  if (column.role === "knock") {
    lane.color = "var(--knock)";
  } else {
    const hue = HUES_BY_ROLE[column.role] ?? OTHER_HUES[position % OTHER_HUES.length];
    lane.color = `hsl(${hue} 70% var(--graph-lightness))`;
  }
  return lane;
}

// A scale that starts and ends on round numbers, with a few ticks between.
function roundScale(lowest, highest) {
  if (lowest === highest) {
    lowest -= 1;
    highest += 1;
  }
  const step = roundStep((highest - lowest) / 3);
  const min = Math.floor(lowest / step) * step;
  const max = Math.ceil(highest / step) * step;
  const ticks = [];
  for (let i = 0; min + i * step <= max + step / 2; i++) {
    ticks.push(min + i * step);
  }

  let digits = 2;
  if (step >= 100) digits = 0;
  else if (step >= 1) digits = 1;
  return { min, max, ticks, digits, tickDigits: decimalsOf(step) };
}

// The smallest round number (1, 2, 2.5 or 5, times a power of ten) that's at least this big.
export function roundStep(atLeast) {
  const power = 10 ** Math.floor(Math.log10(atLeast));
  for (const round of [1, 2, 2.5, 5, 10]) {
    if (round * power >= atLeast) return round * power;
  }
  return 10 * power;
}

// How many decimals it takes to write this step and the numbers that are multiples of it.
export function decimalsOf(step) {
  let digits = 0;
  while (digits < 6 && Math.abs(Math.round(step * 10 ** digits) - step * 10 ** digits) > 1e-9) {
    digits++;
  }
  return digits;
}

export function laneY(lane, position, value) {
  const top = position * LANE_HEIGHT + ROOM_ABOVE_LINE;
  const height = LANE_HEIGHT - ROOM_ABOVE_LINE - ROOM_BELOW_LINE;
  const inRange = Math.min(lane.max, Math.max(lane.min, value));
  return top + height - (inRange - lane.min) / (lane.max - lane.min) * height;
}

// A lane's name and its scale. Gives the text at the lane's right, which can show a value.
export function drawLaneScale(svg, lane, position, width) {
  for (const tick of lane.ticks) {
    const y = laneY(lane, position, tick);
    svg.append(svgElement("line", { x1: LEFT, x2: width - RIGHT, y1: y, y2: y, stroke: "var(--border)" }));
    svg.append(svgText(tick.toFixed(lane.tickDigits), { x: LEFT - 6, y: y + 4, "text-anchor": "end" }));
  }
  const textY = position * LANE_HEIGHT + 12;
  svg.append(svgText(lane.title, { class: "lane-name", x: LEFT, y: textY }));
  const reading = svgText("", { x: width - RIGHT, y: textY, "text-anchor": "end" });
  svg.append(reading);
  return reading;
}

export function drawLine(svg, points, color) {
  svg.append(svgElement("polyline", {
    points, fill: "none", stroke: color, "stroke-width": 1.5, "stroke-linejoin": "round",
  }));
}

export function numberText(value, digits) {
  return value.toLocaleString("en-US", { minimumFractionDigits: digits, maximumFractionDigits: digits });
}

// The column with this role, or undefined if the log hasn't got one.
export function columnWithRole(analysis, role) {
  return analysis.columns.find(column => column.role === role);
}

// The lowest and highest numbers in a list that can have nulls in it, or null if there are none.
export function lowestAndHighest(values) {
  let lowest = Infinity;
  let highest = -Infinity;
  for (const value of values) {
    if (value === null) continue;
    lowest = Math.min(lowest, value);
    highest = Math.max(highest, value);
  }
  return lowest === Infinity ? null : { lowest, highest };
}
