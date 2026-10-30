// Finding cells in the ROM table's grid, and places inside it.

// The value cell in a column and row of the grid, or null if there's none there.
export function cellAt(grid, col, row) {
  return grid.querySelector(`td[data-col="${col}"][data-row="${row}"]`);
}

// A place in the window, as getBoundingClientRect gives it (like a cell's corner), as a place
// inside the grid's scrolling area, for something drawn in the grid to scroll with the values.
// Measured from inside the grid's border, hence clientLeft and clientTop. (Not event.pageX:
// that's measured from the top of the document, so it would be wrong once the page scrolls.)
export function placeInGrid(grid, windowX, windowY) {
  const gridBox = grid.getBoundingClientRect();
  return {
    x: windowX - gridBox.left - grid.clientLeft + grid.scrollLeft,
    y: windowY - gridBox.top - grid.clientTop + grid.scrollTop,
  };
}
