# Generated labels and macros

Every build exports each asset with labels named after its file. In this list, `name` stands for the asset's name (`assets/hero.sprites.json` is `hero`, `assets/enemies/bat.sprites.json` is `enemies_bat`), and `NAME` for the same in upper case. `ITEM` stands for a sprite, animation or object name.

All of them use `.label`, so code can use them before `#import "assets.asm"`. Find the exact output in `build/gen/*.asm` after a build.

## Sprite sheets (`*.sprites.json`)

| Label | Meaning |
| --- | --- |
| `name` | First sprite |
| `name_item` | Each sprite |
| `NAME_COUNT` | Number of sprites |
| `NAME_BG`, `NAME_MC1`, `NAME_MC2` | Background, $d025 and $d026 |
| `NAME_POINTER` | Sprite pointer of the first sprite |
| `NAME_ITEM_POINTER`, `NAME_ITEM_COLOR`, `NAME_ITEM_MULTICOLOR` | Each sprite's pointer, colour, and multicolour flag (0 or 1) |
| `name_anim_frames`, `NAME_ANIM_LENGTH` | Each animation's pointer list and its length |
| `NAME_OBJ_SPRITES`, `NAME_OBJ_WIDTH`, `NAME_OBJ_HEIGHT` | Each object's sprite count and size in pixels |
| `NAME_OBJ_MULTICOLOR` | Each object's $d01c bits, parts in sprites 0 up |
| `name_obj_pointers`, `name_obj_x`, `name_obj_y`, `name_obj_colors` | Each object's tables, one entry per part, front layer first |

The multiplexer (`multiplexer.asm`, written when the project has a sprite sheet; [Sprites](sprites.md) explains it):

| Label | Meaning |
| --- | --- |
| `mpx_start` | A/X = routine to call once a frame (or 0/0); takes over the raster interrupt |
| `mpx_x`, `mpx_xhi`, `mpx_y`, `mpx_ptr`, `mpx_color` | Tables of `MPX_COUNT` (24) sprites: x low byte, x bit 8, y, pointer, colour |
| `mpx_frame` | Counts frames: wait for it to change before moving sprites |
| `mpx_screen` | High byte of the shown screen ($04) |
| `MPX_HIDE`, `MPX_MULTICOLOR`, `MPX_BOTTOM`, `MPX_GAP` | y that hides a sprite, colour bit for multicolour, the frame interrupt's line, lines needed between a sprite and the one 8 before it |

## Charsets (`*.charset.json`)

| Label | Meaning |
| --- | --- |
| `name` | Char data |
| `name_colors` | Colour RAM value per char |
| `NAME_COUNT` | Number of chars |
| `NAME_MULTICOLOR`, `NAME_ECM` | 1 for multicolour (bit 4 of $d016) or ECM (bit 6 of $d011) |
| `NAME_BG`, `NAME_MC1`, `NAME_MC2`, `NAME_BG3` | $d021, $d022, $d023, $d024 |
| `NAME_D018` | Charset bits for $d018 |

## Tile maps (`*.map.json`)

| Label | Meaning |
| --- | --- |
| `name_tiles`, `name_tile_colors` | Screen codes and colours of each tile |
| `name_tile_flags` | Flag byte per tile |
| `name_char_flags` | Flags per screen code (256 bytes), when some tile has flags |
| `name_map` | Tile numbers |
| `NAME_TILE_W`, `NAME_TILE_H`, `NAME_TILE_SIZE`, `NAME_TILE_COUNT` | Tile size, cells per tile, number of tiles |
| `NAME_MAP_W`, `NAME_MAP_H` | Map size in tiles |
| `NAME_MAP_COLUMN_MAJOR`, `NAME_TILES_CELL_MAJOR` | Layout flags (0 or 1) |
| `name_draw(screen, colors)` | Macro: draws the part of the map that fits a 40x25 screen at `screen` and `colors` |

## PETSCII screens (`*.screen.json`)

| Label | Meaning |
| --- | --- |
| `name_screen`, `name_colors` | Screen codes and colour RAM values |
| `NAME_W`, `NAME_H` | Size in chars |
| `NAME_BORDER`, `NAME_BG` | $d020 and $d021 |
| `NAME_D018` | $d018 for a screen at $0400 with its font |
| `NAME_D011`, `NAME_D016` | $d011 and $d016 for text mode with its font |
| `name_show()` | Macro: shows a 40x25 screen at $0400 (also sets text mode and VIC bank 0) |

## Bitmaps (`*.bitmap.json`)

| Label | Meaning |
| --- | --- |
| `name_bitmap` | Bitmap data |
| `name_screen` | Screen RAM colours (hires and multicolour) |
| `name_screens` | 8 screens of 1 KB at $4000 (FLI and AFLI) |
| `name_colors` | Colour RAM (multicolour and FLI) |
| `NAME_MULTICOLOR`, `NAME_FLI` | Mode flags |
| `NAME_BORDER`, `NAME_BG` | $d020 and $d021 |
| `NAME_SCREEN_RAM` | Where the show macro puts the screen colours |
| `NAME_D011`, `NAME_D016`, `NAME_D018`, `NAME_DD00` | Register values |
| `name_show()` | Macro: shows the picture (FLI and AFLI install a raster interrupt) |

## Sound (`*.sound.json` and `*.song.json`, all in `sound.asm`)

| Label | Meaning |
| --- | --- |
| `sound_init` | Call once |
| `sound_play` | Call once per frame |
| `music_start` | A = tune number |
| `music_stop` | Stops the music |
| `sfx_play` | A = effect number |
| `SFX_ITEM` | Each effect's number |
| `SUBTUNE_ITEM` | Each tune's number |
| `SOUND_SFX_COUNT`, `SOUND_SUBTUNES` | Counts |
| `kp_ptr` | The player's zero-page pointer ($fb) |

Labels starting with `kp_` are the player's own. Don't use the other `kp_` labels; they can change.
