# Bitmap editor and converter

Create a bitmap with **File > New Bitmap**. A bitmap (`*.bitmap.json`) is a full-screen picture for title screens and loading pictures.

## Modes

| Mode | Resolution | Colours |
| --- | --- | --- |
| Hires | 320x200 | 2 colours per 8x8 cell |
| Multicolour | 160x200 | 3 colours per 4x8 cell, plus one shared background |
| FLI (multicolour) | 160x200 | 2 colours per 4x1 strip, 1 per 4x8 cell (colour RAM), plus the shared background |
| AFLI (hires FLI) | 320x200 | 2 colours per 8x1 strip |

These limits come from the VIC-II. When you paint a colour a cell can't take, the least-used colour in the cell is replaced and the status line says how many clashes there were.

## Painting

- **Pen**: left click paints, right click picks a colour. Keys **0-9** pick colours, **Shift** for 8-15.
- **Fill**: fills an area.
- **Recolour cell**: changes one of a cell's colours everywhere in the cell.
- **Lock cell colours**: Pen and Fill only paint where the cell already shows the pen colour, so nothing else changes colour. Use it to touch up a converted picture: right click picks one of the cell's colours.
- **Cell colours** shows the colours of the cell under the mouse. **Cell grid** shows the cells.
- **Background** (multicolour modes) and **Border**. **Auto background** picks the best shared background when converting.
- **Clear** fills the bitmap with the pen colour. Ctrl+Z and Ctrl+Y undo and redo.

## Converting a picture

**Import picture** loads a PNG, JPG or BMP and converts it with the options in the **Converter** panel:

- **Fit**, **Fill (crop)** or **Stretch** to 320x200
- Dithering: **No dithering**, **Ordered** or **Floyd-Steinberg**
- Colours are matched to the C64 palette, and the best colours are chosen per cell (and the best shared background)

## Koala Painter and Art Studio

**Import Koala / Art Studio** loads `.kla`/`.koa` (multicolour) and `.art`/`.aas` (hires) files. **Export Koala / Art Studio** saves them for other C64 tools.

## Placement

**Bitmap at**: $6000 (the default, VIC bank 1, which keeps bank 0 free for your code), $2000, $a000 or $e000. The VIC-II needs the bitmap 8 KB aligned and away from the char ROM shadow. The show macro puts the colours in screen RAM at bank + $0400.

FLI always uses VIC bank 1: 8 screens at $4000-$5fff, the bitmap at $6000-$7f3f, then the colour data, line tables and display code, up to $8bff.

## FLI timing

**Timing** picks **Auto** (the default: detects PAL or NTSC when the picture is shown), **PAL** only or **NTSC** only. The display code was checked pixel for pixel in VICE on both.

FLI has two VIC-II limits you will see: the leftmost 3 columns show light grey (the "FLI bug"), and the last 3 lines repeat line 196's colours. The FLI interrupt uses most of the CPU while the picture is drawn, so keep other code short.

## In your code

For `assets/picture.bitmap.json`:

| Label | Meaning |
| --- | --- |
| `picture_bitmap` | The 8000-byte bitmap, where the VIC-II reads it |
| `picture_screen` | 1000 bytes for screen RAM (FLI: `picture_screens`, 8 screens of 1 KB at $4000) |
| `picture_colors` | 1000 bytes for colour RAM at $d800 (not in AFLI) |
| `PICTURE_MULTICOLOR` | 1 for multicolour and FLI |
| `PICTURE_FLI` | 1 for FLI and AFLI pictures |
| `PICTURE_BORDER`, `PICTURE_BG` | $d020 and $d021 |
| `PICTURE_SCREEN_RAM` | Where the show macro puts the screen colours |
| `PICTURE_D011`, `PICTURE_D016`, `PICTURE_D018`, `PICTURE_DD00` | VIC-II and bank register values |
| `picture_show()` | Macro that shows the picture |

```
        picture_show()
loop:   jmp loop
```

For normal bitmaps `picture_show()` copies the colours, selects the VIC bank and sets $d011, $d016 and $d018. For FLI and AFLI it turns off the BASIC and KERNAL ROMs (`$01 = $35`), stops the CIA interrupts and installs a raster interrupt at $fffe that switches screens on every line.
