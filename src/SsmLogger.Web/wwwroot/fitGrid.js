// Lays out a grid of tiles or gauges so they fill the room they have, without scrolling.

const narrowest = 110; // pixels; a cell narrower than this can't show its name and number

// Gives the grid the number of columns and rows that makes its cells biggest in this box.
// idealShape is the width the cells look best at, as a multiple of their height. The gap between
// cells and the smallest height a row can be come from the grid's style.
export function fitGrid(grid, box, idealShape) {
  const style = getComputedStyle(grid);
  const gap = parseFloat(style.columnGap);
  const smallest = parseFloat(style.getPropertyValue("--smallest"));
  const count = grid.children.length;
  const columns = bestColumns(count, box.clientWidth, box.clientHeight, gap, smallest, idealShape);
  grid.style.setProperty("--columns", columns);
  grid.style.setProperty("--rows", Math.ceil(count / columns));
}

// Tries every number of columns, and keeps the one with the biggest cells. A layout that fits
// always beats one that would have to scroll.
function bestColumns(count, width, height, gap, smallest, idealShape) {
  let best = 1;
  let bestSize = 0;
  let bestFits = false;
  for (let columns = 1; columns <= count; columns++) {
    const rows = Math.ceil(count / columns);
    const cellWidth = (width - gap * (columns - 1)) / columns;
    const cellHeight = (height - gap * (rows - 1)) / rows;
    const size = Math.min(cellWidth / idealShape, cellHeight);
    const fits = cellHeight >= smallest && cellWidth >= narrowest;

    const fitsWhenBestDoesNot = fits && !bestFits;
    const biggerAndFitsAsWell = fits === bestFits && size > bestSize;
    if (fitsWhenBestDoesNot || biggerAndFitsAsWell) {
      best = columns;
      bestSize = size;
      bestFits = fits;
    }
  }
  return best;
}
