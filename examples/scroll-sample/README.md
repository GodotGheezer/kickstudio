# Cave Runner: a KickStudio scrolling sample

A sideways scroller made only with KickStudio's own editors, the labels and macros the build exports, and its sound player. Open its `kickstudio.json` with **File > Open Project** and press F5. The project's output is a D64 disk image, so the build writes `build/caverunner.d64` and VICE starts the game from disk.

Fly through a cave that scrolls one pixel a frame. Steer up and down with the joystick in port 2. Touching the rock ends the run. The score is the distance flown, and the title screen shows the best one. The cave gets narrower as it goes, and after 128 tiles it starts again with a lap bonus.

It runs on PAL and NTSC machines. On NTSC the cave scrolls at 60 pixels a second instead of 50, and the song's **PAL tempo on NTSC** option keeps the music at its PAL speed.

## What each asset does

| Asset | Editor | Used for | Labels in `src/main.asm` |
| --- | --- | --- | --- |
| `assets/cave.map.json` | Tile map | A 128x12 map of 2x2 tiles, **Map bytes by: Columns**, so the 12 tiles of one map column are together in memory. Rock tiles have flag bit 0 set. | `cave_draw()`, `cave_map`, `cave_tiles`, `cave_char_flags`, `CAVE_MAP_H`, `CAVE_TILE_COUNT` |
| `assets/rock.charset.json` | Charset | Multicolour rock chars, all with colour RAM 8 + red, plus the C64 font in chars 0-63 for the score line | `ROCK_D018`, `ROCK_BG`, `ROCK_MC1`, `ROCK_MC2` |
| `assets/ship.sprites.json` | Sprites | The ship and its crash animation | `SHIP_SHIP_POINTER`, `SHIP_SHIP_COLOR`, `SHIP_MC1`, `ship_crash_frames`, `SHIP_CRASH_LENGTH` |
| `assets/title.screen.json` | PETSCII screen | Title screen in the ROM font | `title_show()`, `TITLE_D018` |
| `assets/music.song.json` | Tracker | The in-game tune | `SUBTUNE_RUN` |
| `assets/effects.sound.json` | Sound effects | Crash and lap | `SFX_CRASH`, `SFX_LAP` |

## How the scrolling works

- There are two screens, at $0400 and $0800. `$d016` moves the shown one left a pixel a frame (fine scroll 7 down to 0) in 38-column mode, which hides the column being changed.
- While the shown screen moves, the code fills the other one with the same picture one char further left (at fine scroll 4) and then puts the new map column into its right edge (at fine scroll 3). When the fine scroll wraps, `$d018` swaps the screens. Each job fits in one frame.
- Every rock char uses the same colour RAM value, so colour RAM never has to scroll.
- Because the map is stored by columns, the new screen column is 12 tile numbers in a row at `cave_map + column * CAVE_MAP_H`, and each tile gives the left or right half of its 2x2 chars.
- A raster interrupt at the bottom of the screen plays the sound and starts the frame. A second one at the last line of row 0 sets the fine scroll and the shown screen for the cave, so the score line stays still.
- Collision reads the chars under three points of the ship on the shown screen, allowing for the fine scroll, and looks each one up in `cave_char_flags`: the map exports the flags of the tiles that use each char, and the rock tiles have flag bit 0 (solid) set in the tile map editor.
