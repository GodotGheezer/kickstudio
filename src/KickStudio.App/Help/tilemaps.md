# Tile map editor

Create a map with **File > New Tile Map**. A map (`*.map.json`) is made of metatiles: blocks of 1x1 to 8x8 chars. The map stores one tile number per position, so a big level takes little memory.

## Setting up

- **Charset**: a project charset, or the upper or lower case ROM font.
- **Tile** size: width and height in chars, 1 to 8 each.
- **Map** size: up to 1024 tiles wide.
- **Colors**: **Charset colors** gives each cell its char's color from the charset. **Color per cell** lets you color each cell of a tile yourself.

## Making tiles

The tile list shows every tile. Select one, then pick chars from the charset and paint them into the tile's cells. **Clear tile** fills the tile with spaces. **Copy tile** (Ctrl+C) and **Paste tile** (Ctrl+V) copy a tile to another of the same size.

**Flags** are 8 bits per tile for your game logic, such as solid, deadly, ladder or water. They are exported as one byte per tile, and also per char in `NAME_char_flags`, so code can test what is on screen without knowing which tile it came from.

In ECM charsets, choose a background before you place chars: chars placed then use it (screen code + 64 per background step).

## Painting the map

- **Paint**: left click puts the selected tile.
- **Fill**: fills an area of the same tile.
- Right click picks the tile under the mouse.
- **Clear map** fills the map with tile 0. **Grid** shows tile edges. **Zoom** sizes the view.
- Ctrl+Z and Ctrl+Y undo and redo.

## Export layout

- **Tile table**: **Table per cell** stores one table per cell position, each with one byte per tile, so `ldx tile` / `lda level1_tiles + k * LEVEL1_TILE_COUNT, x` reads cell k of a tile. **Tile by tile** stores each tile's cells together.
- **Map bytes by**: **Rows** (row by row) or **Columns** (column by column). Columns suits sideways scrollers, because each map column is together in memory. `examples/kick-assembler/scroll-sample` (Cave Runner) scrolls a map stored this way.

## In your code

For `assets/level1.map.json`:

| Label | Meaning |
| --- | --- |
| `level1_tiles` | Screen codes of every tile (layout above) |
| `level1_tile_colors` | Color RAM values, in the same layout |
| `level1_tile_flags` | One flag byte per tile |
| `level1_char_flags` | 256 bytes: the flags of each screen code, ORed over the tiles that use it (only when some tile has flags). Use it as `lda (screen), y` / `tax` / `lda level1_char_flags, x` |
| `level1_map` | Tile numbers, by rows or by columns |
| `LEVEL1_TILE_W`, `LEVEL1_TILE_H`, `LEVEL1_TILE_SIZE` | Tile size in chars, and cells per tile |
| `LEVEL1_TILE_COUNT` | Number of tiles |
| `LEVEL1_MAP_W`, `LEVEL1_MAP_H` | Map size in tiles |
| `LEVEL1_MAP_COLUMN_MAJOR` | 1 when the map is stored by columns |
| `LEVEL1_TILES_CELL_MAJOR` | 1 when the tiles are stored as a table per cell |

The tile at (x, y) is at `level1_map + y * LEVEL1_MAP_W + x` (rows) or `level1_map + x * LEVEL1_MAP_H + y` (columns). The generated include has these formulas as comments too.

## Drawing the map

`level1_draw(screen, colors)` is a macro that draws the map: as many tiles as fit on a 40x25 screen, from the top-left of the map. Give it where the top-left char goes in screen RAM and in color RAM:

```
        level1_draw($0400, $d800)           // the whole screen
        level1_draw($0400 + 40, $d800 + 40) // from row 1, under a score line
```

It writes at most 25 rows of chars, counted from where you start, so if you start lower, keep the map short enough to end at row 24. It uses A, X and Y and takes about a frame (the include says how many cycles), so draw with the screen blanked or before it shows. A map stored by columns gets the macro when the part on screen has at most 256 tiles; tiles stored tile by tile need at most 256 cells in all.
