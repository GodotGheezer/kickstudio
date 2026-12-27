# Generated labels and macros

Every build exports each asset with labels named after its file. In this list, `name` stands for the asset's name (`assets/hero.sprites.json` is `hero`; [assets with the same name](assets.md#assets-with-the-same-name) can get a longer one), and `NAME` for the same in upper case. `ITEM` stands for a sprite, animation or object name.

All of them use `.label`, so code can use them before `#import "assets.asm"`. Find the exact output in `build/gen/*.asm` after a build. Each generated file starts with `#importonce`, so importing `assets.asm` and also one asset by name is fine.

## C64 hardware (`hardware.asm`)

Every build also writes `hardware.asm` with names for the C64's addresses. It is not part of `assets.asm`: import it at the top of your program, before the code that uses the names, so zero-page names get zero-page addressing. New projects already do. In [KickStudio BASIC](kickstudio-basic.md#names-for-the-c64s-hardware) the names work without an import, such as `POKE VIC_BORDER_COLOR, 0`.

```
#import "hardware.asm"
        lda #BLACK
        sta VIC_BORDER_COLOR
        jsr KERNAL_CHROUT
```

Each name has a prefix, so it won't clash with your own labels. Completion shows the address of each one. `n` is a sprite (0 to 7), `v` a SID voice (1 to 3), `c` a CIA (1 or 2).

| Label | Address |
| --- | --- |
| `VIC_SPRITEn_X`, `VIC_SPRITEn_Y`, `VIC_SPRITES_X_MSB` | $d000 to $d010 |
| `VIC_CONTROL1`, `VIC_RASTER`, `VIC_LIGHTPEN_X`, `VIC_LIGHTPEN_Y` | $d011 to $d014 |
| `VIC_SPRITE_ENABLE`, `VIC_CONTROL2`, `VIC_SPRITE_EXPAND_Y`, `VIC_MEMORY` | $d015 to $d018 |
| `VIC_IRQ_STATUS`, `VIC_IRQ_ENABLE` | $d019, $d01a |
| `VIC_SPRITE_PRIORITY`, `VIC_SPRITE_MULTICOLOR`, `VIC_SPRITE_EXPAND_X` | $d01b to $d01d |
| `VIC_SPRITE_COLLISION`, `VIC_SPRITE_BG_COLLISION` | $d01e, $d01f |
| `VIC_BORDER_COLOR`, `VIC_BG_COLOR0` to `VIC_BG_COLOR3` | $d020 to $d024 |
| `VIC_SPRITE_MC1`, `VIC_SPRITE_MC2`, `VIC_SPRITEn_COLOR` | $d025 to $d02e |
| `VIC_COLOR_RAM` | $d800 |
| `SID_Vv_FREQ_LO`, `SID_Vv_FREQ_HI`, `SID_Vv_PW_LO`, `SID_Vv_PW_HI` | Voice v: $d400, $d407 or $d40e, and the next 3 |
| `SID_Vv_CONTROL`, `SID_Vv_AD`, `SID_Vv_SR` | The 3 after those |
| `SID_CUTOFF_LO`, `SID_CUTOFF_HI`, `SID_RESONANCE`, `SID_VOLUME` | $d415 to $d418 |
| `SID_POT_X`, `SID_POT_Y`, `SID_V3_OSC`, `SID_V3_ENV` | $d419 to $d41c |
| `CIAc_PORT_A`, `CIAc_PORT_B`, `CIAc_DDR_A`, `CIAc_DDR_B` | $dc00 (CIA 1) or $dd00 (CIA 2), and the next 3 |
| `CIAc_TIMER_A_LO`, `CIAc_TIMER_A_HI`, `CIAc_TIMER_B_LO`, `CIAc_TIMER_B_HI` | +4 to +7 |
| `CIAc_TOD_TENTHS`, `CIAc_TOD_SECONDS`, `CIAc_TOD_MINUTES`, `CIAc_TOD_HOURS` | +8 to +11 |
| `CIAc_SERIAL`, `CIAc_INTERRUPT`, `CIAc_CONTROL_A`, `CIAc_CONTROL_B` | +12 to +15 |
| `CPU_PORT_DDR`, `CPU_PORT` | $00, $01 |
| `CPU_NMI_VECTOR`, `CPU_RESET_VECTOR`, `CPU_IRQ_VECTOR` | $fffa, $fffc, $fffe |
| `KERNAL_IRQ_VECTOR`, `KERNAL_BRK_VECTOR`, `KERNAL_NMI_VECTOR` | $0314, $0316, $0318 |
| `KERNAL_IRQ`, `KERNAL_IRQ_EXIT` | $ea31 (the Kernal's own interrupt handler), $ea81 (restore registers and `rti`) |
| `KERNAL_` and the usual Kernal name: `CINT`, `IOINIT`, `RAMTAS`, `RESTOR`, `VECTOR`, `SETMSG`, `SECOND`, `TKSA`, `MEMTOP`, `MEMBOT`, `SCNKEY`, `SETTMO`, `ACPTR`, `CIOUT`, `UNTLK`, `UNLSN`, `LISTEN`, `TALK`, `READST`, `SETLFS`, `SETNAM`, `OPEN`, `CLOSE`, `CHKIN`, `CHKOUT`, `CLRCHN`, `CHRIN`, `CHROUT`, `LOAD`, `SAVE`, `SETTIM`, `RDTIM`, `STOP`, `GETIN`, `CLALL`, `UDTIM`, `SCREEN`, `PLOT`, `IOBASE` | The jump table, $ff81 to $fff3 |

## Sprite sheets (`*.sprites.json`)

| Label | Meaning |
| --- | --- |
| `name` | First sprite |
| `name_item` | Each sprite |
| `NAME_COUNT` | Number of sprites |
| `NAME_BG`, `NAME_MC1`, `NAME_MC2` | Background, $d025 and $d026 |
| `NAME_POINTER` | Sprite pointer of the first sprite |
| `NAME_ITEM_POINTER`, `NAME_ITEM_COLOR`, `NAME_ITEM_MULTICOLOR` | Each sprite's pointer, color, and multicolor flag (0 or 1) |
| `name_anim_frames`, `NAME_ANIM_LENGTH` | Each animation's pointer list and its length |
| `NAME_OBJ_SPRITES`, `NAME_OBJ_WIDTH`, `NAME_OBJ_HEIGHT` | Each object's sprite count and size in pixels |
| `NAME_OBJ_MULTICOLOR` | Each object's $d01c bits, parts in sprites 0 up |
| `name_obj_pointers`, `name_obj_x`, `name_obj_y`, `name_obj_colors` | Each object's tables, one entry per part, front layer first |

The multiplexer (`multiplexer.asm`, written when the project has a sprite sheet; [Sprites](sprites.md) explains it):

| Label | Meaning |
| --- | --- |
| `mpx_start` | A/X = routine to call once a frame (or 0/0); takes over the raster interrupt |
| `mpx_set_raster` | A/X = routine to run at `MPX_BOTTOM` before the sort, with interrupts off (or 0/0): for `$d011`, `$d016` and `$d018` writes that must happen in the border |
| `mpx_x`, `mpx_xhi`, `mpx_y`, `mpx_ptr`, `mpx_color` | Tables of `MPX_COUNT` (24) sprites: x low byte, x bit 8, y, pointer, color |
| `mpx_frame` | Counts frames: wait for it to change before moving sprites |
| `mpx_screen` | High byte of the shown screen ($04) |
| `MPX_HIDE`, `MPX_MULTICOLOR`, `MPX_BOTTOM`, `MPX_GAP` | y that hides a sprite, color bit for multicolor, the frame interrupt's line, lines needed between a sprite and the one 8 before it |

## Charsets (`*.charset.json`)

| Label | Meaning |
| --- | --- |
| `name` | Char data |
| `name_colors` | Color RAM value per char |
| `NAME_COUNT` | Number of chars |
| `NAME_MULTICOLOR`, `NAME_ECM` | 1 for multicolor (bit 4 of $d016) or ECM (bit 6 of $d011) |
| `NAME_BG`, `NAME_MC1`, `NAME_MC2`, `NAME_BG3` | $d021, $d022, $d023, $d024 |
| `NAME_D018` | Charset bits for $d018 |

## Tile maps (`*.map.json`)

| Label | Meaning |
| --- | --- |
| `name_tiles`, `name_tile_colors` | Screen codes and colors of each tile |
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
| `name_screen`, `name_colors` | Screen codes and color RAM values |
| `NAME_W`, `NAME_H` | Size in chars |
| `NAME_BORDER`, `NAME_BG` | $d020 and $d021 |
| `NAME_D018` | $d018 for a screen at $0400 with its font |
| `NAME_D011`, `NAME_D016` | $d011 and $d016 for text mode with its font |
| `name_show()` | Macro: shows a 40x25 screen at $0400 (also sets text mode and VIC bank 0) |

## Bitmaps (`*.bitmap.json`)

| Label | Meaning |
| --- | --- |
| `name_bitmap` | Bitmap data |
| `name_screen` | Screen RAM colors (hires and multicolor) |
| `name_screens` | 8 screens of 1 KB at $4000 (FLI and AFLI) |
| `name_colors` | Color RAM (multicolor and FLI) |
| `NAME_MULTICOLOR`, `NAME_FLI` | Mode flags |
| `NAME_BORDER`, `NAME_BG` | $d020 and $d021 |
| `NAME_SCREEN_RAM` | Where the show macro puts the screen colors |
| `NAME_D011`, `NAME_D016`, `NAME_D018`, `NAME_DD00` | Register values |
| `name_show()` | Macro: shows the picture (FLI and AFLI install a raster interrupt) |

## Sound (`*.sound.json` and `*.song.json`, in `sound.asm`)

| Label | Meaning |
| --- | --- |
| `sound_init` | Call once |
| `sound_play` | Call once per frame |
| `music_start` | A = tune number |
| `music_stop` | Stops the music |
| `sfx_play` | A = effect number |
| `sfx_hold` | A = effect number. Keeps it sounding until `sfx_release` |
| `sfx_release` | A = effect number. Lets the held effect fade out |
| `SFX_ITEM` | Each effect's number |
| `SUBTUNE_ITEM` | Each tune's number |
| `SOUND_SFX_COUNT`, `SOUND_SUBTUNES` | Counts |
| `kp_ptr` | The player's zero-page pointer ($fb) |

With [several songs](sound-player.md#several-songs), these replace `SUBTUNE_ITEM` and `SOUND_SUBTUNES` (`NAME` is the song's name, without its folder):

| Label | Meaning |
| --- | --- |
| `music_select` | A and X = low and high byte of a song's address, for the next `music_start` |
| `SUBTUNE_NAME_ITEM` | Each tune's number in its song |
| `SONG_NAME_TUNES`, `SONG_NAME_SIZE` | The song's number of tunes and bytes |
| `SONG_NAME_ADDRESS` | The song's address, if it has one set |
| `SOUND_MAX_SONG_SIZE` | Bytes of the largest song |
| `song_name` | The song's data, in its own `name.song.asm` (not in `sound.asm`) |

Labels starting with `kp_` are the player's own. Don't use the other `kp_` labels; they can change.
