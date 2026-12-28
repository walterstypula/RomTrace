// The line behind a tile's number, showing how the value has moved lately.

import { svgElement } from "./dom.js";

// How many of the latest values the line goes through.
export const trendLength = 200;

// Left clear at the top and bottom of the drawing, so the line isn't cut in half at the edges.
const margin = 4;

// The drawing is 100 high with room for trendLength values across it, and the page stretches it
// to fill the tile. Stretching would make the line thicker in places, which "non-scaling-stroke"
// stops.
export function makeTrend() {
  const trend = svgElement("svg", {
    class: "trend", viewBox: `0 0 ${trendLength - 1} 100`, preserveAspectRatio: "none", "aria-hidden": "true",
  });
  trend.append(svgElement("polyline", { "vector-effect": "non-scaling-stroke" }));
  return trend;
}

// Draws the line through these numbers, oldest first, with the newest at the right-hand edge.
// The lowest of them is at the bottom and the highest at the top.
export function drawTrend(line, numbers) {
  const lowest = Math.min(...numbers);
  const highest = Math.max(...numbers);
  const points = [];
  numbers.forEach((number, i) => {
    const x = trendLength - numbers.length + i;
    // A value that hasn't moved has no lowest or highest to measure from, so it's a flat line
    // across the middle.
    const height = highest > lowest ? (number - lowest) / (highest - lowest) : 0.5;
    // Up from the bottom margin; y counts down from the top of the drawing.
    const y = 100 - margin - height * (100 - 2 * margin);
    points.push(`${x},${y.toFixed(1)}`);
  });
  line.setAttribute("points", points.join(" "));
}
