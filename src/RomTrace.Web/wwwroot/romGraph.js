// Graphs of a table, as in a timing editor: above the grid, a line for each row of
// values, going across the columns; to the left of it, a line for each column, going down the
// rows. Each point sits right above (or beside) its cell, so a bump in a line points at the
// cell that makes it.
//
// The graphs are drawn in two cells of the grid itself, so they scroll with the values. Two
// grids can have graphs at once: the open table's, and the same table in the ROM being compared
// with. Then both are drawn to one scale, so their lines can be compared by eye.
// The values come from the table message's cellValues: numbers, or null for one that isn't.

import { cellAt } from "./gridGeometry.js";

const svgNamespace = "http://www.w3.org/2000/svg";
const graphSize = 90;   // pixels: the height of the graph above, and the width of the one to the left
const margin = 6;       // pixels kept clear at each edge, so a line at the top or bottom shows whole

// The grids with graphs on show, by which they are: "open" or "compare". Each is
// { grid, table, watcher }, where watcher watches the grid's size, to draw the lines again
// when it changes.
const shownGrids = new Map();
// The rows and columns of the picked values, whose lines are marked: { rows: [...], columns: [...] }.
// Kept here so the marks come back when the lines are drawn again.
let picked = { rows: [], columns: [] };

// The cell a graph is drawn in: "rows" for the one above the grid, "columns" for the one to its
// left. span is how many columns (or rows) it covers.
export function makeGraphCell(tag, which, span) {
  const cell = document.createElement(tag);
  cell.className = `graph ${which}`;
  if (which === "rows") {
    cell.colSpan = span;
  } else {
    cell.rowSpan = span;
  }

  // Its length along the grid is left at 0 for now, so the drawing can't stretch the grid.
  // When the lines are drawn, it's made as long as the cell.
  const svg = document.createElementNS(svgNamespace, "svg");
  if (which === "rows") {
    svg.setAttribute("height", graphSize);
    svg.setAttribute("width", 0);
  } else {
    svg.setAttribute("width", graphSize);
    svg.setAttribute("height", 0);
  }
  cell.append(svg);
  return cell;
}

// Draws the lines for a grid just put on the page, and again whenever it changes size. The
// lines are placed by measuring the cells on the page, and while the ROM tab is hidden there's
// nothing to measure: then they're drawn when it's shown, which changes the grid's size.
// which is "open" or "compare".
export function watchGraphs(which, grid, table) {
  shownGrids.get(which)?.watcher.disconnect(); // the grid before this one is gone
  const watcher = new ResizeObserver(() => drawGraphs(grid, table));
  shownGrids.set(which, { grid, table, watcher });
  // It calls drawGraphs once soon after this, and again whenever the grid's size changes,
  // including when its tab is hidden or shown.
  watcher.observe(grid);
  drawOtherGraphs(which); // the scale they share may have changed
}

// For when that grid has no graphs: no table, a switch, or the other ROM's table not shown.
export function stopWatchingGraphs(which) {
  const shown = shownGrids.get(which);
  if (!shown) return;
  shown.watcher.disconnect();
  shownGrids.delete(which);
  drawOtherGraphs(which); // the scale they share may have changed
}

function drawOtherGraphs(which) {
  for (const [other, shown] of shownGrids) {
    if (other !== which) drawGraphs(shown.grid, shown.table);
  }
}

// The lowest and highest value in all the tables with graphs on show, so they share one scale.
function valueRange() {
  const numbers = [];
  for (const shown of shownGrids.values()) {
    for (const value of shown.table.cellValues) {
      if (value !== null) numbers.push(value);
    }
  }
  return { lowest: Math.min(...numbers), highest: Math.max(...numbers) };
}

function drawGraphs(grid, table) {
  // Hidden with its tab, there's nothing to measure: every cell would be 0 wide, and the lines
  // squashed flat. It's drawn again when shown, which changes its size.
  if (grid.offsetWidth === 0) return;
  const rowsSvg = grid.querySelector(".graph.rows svg");
  const columnsSvg = grid.querySelector(".graph.columns svg");
  if (!rowsSvg && !columnsSvg) return;

  const values = table.cellValues;
  if (values.every(value => value === null)) return;
  const { lowest, highest } = valueRange();

  // 0 for the lowest value, 1 for the highest. When every value is the same, the lines are
  // drawn in the middle.
  function share(value) {
    return highest === lowest ? 0.5 : (value - lowest) / (highest - lowest);
  }

  // Where the middle of each column and each row is on the page. Measured once for each, all
  // before anything is drawn: measuring after drawing makes the browser lay the page out again.
  const columnMiddles = [];
  for (let col = 0; col < table.sizeX; col++) {
    const box = cellAt(grid, col, 0).getBoundingClientRect();
    columnMiddles.push(box.left + box.width / 2);
  }
  const rowMiddles = [];
  for (let row = 0; row < table.sizeY; row++) {
    const box = cellAt(grid, 0, row).getBoundingClientRect();
    rowMiddles.push(box.top + box.height / 2);
  }

  if (rowsSvg) {
    const box = fitToCell(rowsSvg, "width");
    for (let row = 0; row < table.sizeY; row++) {
      const points = [];
      for (let col = 0; col < table.sizeX; col++) {
        const value = values[row * table.sizeX + col];
        if (value === null) continue;
        const x = columnMiddles[col] - box.left;
        const y = margin + (1 - share(value)) * (box.height - 2 * margin); // higher values nearer the top
        points.push(`${x},${y}`);
      }
      addLine(rowsSvg, points, row, table.sizeY);
    }
  }

  if (columnsSvg) {
    const box = fitToCell(columnsSvg, "height");
    for (let col = 0; col < table.sizeX; col++) {
      const points = [];
      for (let row = 0; row < table.sizeY; row++) {
        const value = values[row * table.sizeX + col];
        if (value === null) continue;
        const x = margin + share(value) * (box.width - 2 * margin); // higher values further right, towards the cells
        const y = rowMiddles[row] - box.top;
        points.push(`${x},${y}`);
      }
      addLine(columnsSvg, points, col, table.sizeX);
    }
  }
  markPickedLines(grid);
}

// Clears the drawing, makes it as long as the cell it's in, and says where it is on the page.
// length is "width" for the graph above the grid, "height" for the one to its left; the other
// side stays at graphSize.
function fitToCell(svg, length) {
  svg.replaceChildren();
  const cell = svg.parentElement.getBoundingClientRect();
  svg.setAttribute(length, cell[length]);
  return svg.getBoundingClientRect();
}

// One line, in a colour of its own, from red for the first row (or column) to blue for the
// last, so neighbouring ones can be told apart.
function addLine(svg, points, lineIndex, lineCount) {
  if (points.length < 2) return;
  const hue = lineCount > 1 ? (240 * lineIndex) / (lineCount - 1) : 0; // 0 is red, 240 is blue
  const line = document.createElementNS(svgNamespace, "polyline");
  line.setAttribute("points", points.join(" "));
  // In the style, not an attribute, because how light the colour is depends on the theme.
  line.style.stroke = `hsl(${hue} 70% var(--graph-lightness))`;
  line.dataset.line = lineIndex;
  svg.append(line);
}

// Marks the lines going through the picked values: the graph above has a line for each row,
// and the one to the left a line for each column. For a value on an axis, that's the line of
// its column or row. As the selection moves round the grid, the lines it's on stand out.
export function pickGraphLines(rows, columns) {
  picked = { rows, columns };
  for (const shown of shownGrids.values()) markPickedLines(shown.grid);
}

function markPickedLines(grid) {
  markLines(grid.querySelector(".graph.rows svg"), picked.rows);
  markLines(grid.querySelector(".graph.columns svg"), picked.columns);
}

// The picked lines are drawn thicker and the others faded. When every line is picked (or none),
// none stands out, so they're all drawn as usual.
function markLines(svg, indexes) {
  if (!svg) return;
  // In order, first line first, so putting them back below keeps that order.
  const lines = [...svg.querySelectorAll("polyline")];
  lines.sort((a, b) => Number(a.dataset.line) - Number(b.dataset.line));
  const pickedLines = lines.filter(line => indexes.includes(Number(line.dataset.line)));
  const otherLines = lines.filter(line => !pickedLines.includes(line));
  const marking = pickedLines.length > 0 && otherLines.length > 0;

  svg.classList.toggle("has-picked", marking);
  for (const line of lines) {
    line.classList.toggle("picked", marking && pickedLines.includes(line));
  }

  // The picked lines go last, so they're drawn over the others. Every line is put back, so the
  // order never depends on what was picked before.
  for (const line of otherLines) svg.append(line);
  for (const line of pickedLines) svg.append(line);
}
