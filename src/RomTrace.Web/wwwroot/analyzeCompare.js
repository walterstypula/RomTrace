// The "Compare pulls" view of the Analyze page: two pulls drawn over each other, lined up by
// engine speed, so the same revs are in the same place for both.

import { $ } from "./dom.js";
import {
  LEFT, RIGHT, LANE_HEIGHT, AXIS_HEIGHT, svgElement, svgText, makeLane, laneY, drawLaneScale, drawLine,
  numberText, columnWithRole, lowestAndHighest,
} from "./analyzeChart.js";

const ROLES = ["boost", "timing", "knock", "af"];
const FIRST_COLOR = "var(--accent)";
const SECOND_COLOR = "hsl(200 70% var(--graph-lightness))";

let analysis = null;
let pulls = [];

export function setCompareLog(newAnalysis) {
  analysis = newAnalysis;
  pulls = analysis.events.filter(found => found.kind === "pull");
  const options = () => pulls.map((pull, index) => new Option(pull.title, index));
  $("analyzePullA").replaceChildren(...options());
  $("analyzePullB").replaceChildren(...options());
  // Most often it's the latest pull against the one before.
  $("analyzePullA").selectedIndex = pulls.length - 1;
  $("analyzePullB").selectedIndex = pulls.length - 2;
}

// Compares the pull this event is, or happened in, with another: the one before it, or for the
// first pull, the one after. Gives false if it wasn't in a pull, or there aren't two to compare.
export function comparePullOf(found) {
  const index = pulls.findIndex(pull => found.startMs >= pull.startMs && found.startMs <= pull.endMs);
  if (index < 0 || pulls.length < 2) return false;
  $("analyzePullA").selectedIndex = index;
  $("analyzePullB").selectedIndex = index > 0 ? index - 1 : 1;
  return true;
}

// The numbers of the rows that are in this pull.
function rowsOf(pull) {
  const rows = [];
  analysis.timesMs.forEach((ms, row) => {
    if (ms >= pull.startMs && ms <= pull.endMs) rows.push(row);
  });
  return rows;
}

function valuesAt(column, rows) {
  return rows.map(row => column.values[row]);
}

function linePoints(lane, position, rpm, rows, rpmToX) {
  const points = [];
  for (const row of rows) {
    const speed = rpm.values[row];
    const value = lane.column.values[row];
    if (speed !== null && value !== null) {
      points.push(`${rpmToX(speed).toFixed(1)},${laneY(lane, position, value).toFixed(1)}`);
    }
  }
  return points.join(" ");
}

function drawLegend(svg, width, first, second) {
  const legend = svgText("", { x: width - RIGHT, y: 12, "text-anchor": "end" });
  const firstName = svgElement("tspan", { fill: FIRST_COLOR });
  firstName.textContent = `━ ${first.title}   `;
  const secondName = svgElement("tspan", { fill: SECOND_COLOR });
  secondName.textContent = `━ ${second.title}`;
  legend.append(firstName, secondName);
  svg.append(legend);
}

// A line of text comparing the two, for those values the log has.
function comparisonText(firstRows, secondRows) {
  const parts = [];
  const boost = columnWithRole(analysis, "boost");
  if (boost) {
    const a = lowestAndHighest(valuesAt(boost, firstRows));
    const b = lowestAndHighest(valuesAt(boost, secondRows));
    if (a && b) parts.push(`Peak boost ${numberText(a.highest, 1)} against ${numberText(b.highest, 1)} ${boost.units}.`);
  }
  const knock = columnWithRole(analysis, "knock");
  if (knock) {
    const a = lowestAndHighest(valuesAt(knock, firstRows));
    const b = lowestAndHighest(valuesAt(knock, secondRows));
    if (a && b) parts.push(`Worst knock correction ${numberText(a.lowest, 2)} against ${numberText(b.lowest, 2)}.`);
  }
  return parts.join(" ");
}

export function drawCompare() {
  if (analysis === null) return;
  const hasTwo = pulls.length >= 2;
  $("analyzeCompareChoices").hidden = !hasTwo;
  $("analyzeCompareChart").hidden = !hasTwo;
  if (!hasTwo) {
    $("analyzeCompareText").textContent = "Comparing needs a log with at least two pulls in it.";
    return;
  }
  // Read only now, as a hidden chart has no width.
  const width = $("analyzeCompareChart").clientWidth;
  if (width === 0) return;

  const first = pulls[$("analyzePullA").selectedIndex];
  const second = pulls[$("analyzePullB").selectedIndex];
  const firstRows = rowsOf(first);
  const secondRows = rowsOf(second);
  const rpm = columnWithRole(analysis, "rpm");

  const speeds = lowestAndHighest([...valuesAt(rpm, firstRows), ...valuesAt(rpm, secondRows)]);
  const rpmToX = speed => LEFT + (speed - speeds.lowest) / Math.max(speeds.highest - speeds.lowest, 1) * (width - LEFT - RIGHT);

  const lanes = [];
  for (const role of ROLES) {
    const column = columnWithRole(analysis, role);
    if (column) lanes.push(makeLane(column, lanes.length));
  }

  const chartHeight = lanes.length * LANE_HEIGHT + AXIS_HEIGHT;
  const svg = svgElement("svg", { class: "chart", viewBox: `0 0 ${width} ${chartHeight}`, height: chartHeight, role: "img", "aria-label": "Two pulls lined up by engine speed" });
  lanes.forEach((lane, position) => {
    drawLaneScale(svg, lane, position, width);
    drawLine(svg, linePoints(lane, position, rpm, secondRows, rpmToX), SECOND_COLOR);
    drawLine(svg, linePoints(lane, position, rpm, firstRows, rpmToX), FIRST_COLOR);
  });
  drawLegend(svg, width, first, second);

  const firstTick = Math.ceil(speeds.lowest / 500) * 500;
  for (let speed = firstTick; speed <= speeds.highest; speed += 500) {
    svg.append(svgText(numberText(speed, 0), { x: rpmToX(speed), y: chartHeight - 8, "text-anchor": "middle" }));
  }

  $("analyzeCompareChart").replaceChildren(svg);
  $("analyzeCompareText").textContent = `Across is engine speed. ${comparisonText(firstRows, secondRows)}`;
}

export function setUpCompare() {
  $("analyzePullA").addEventListener("input", drawCompare);
  $("analyzePullB").addEventListener("input", drawCompare);
}
