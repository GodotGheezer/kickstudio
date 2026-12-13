# Charset editor

Create a charset with **File > New Charset**. A charset (`*.charset.json`) holds up to 256 chars of 8x8 pixels.

## Modes

- **Hires**: each char has one colour (its colour RAM value) on the background ($d021).
- **Multicolour**: chars with colour RAM 8-15 are shown in multicolour: 4x8 double-wide pixels in the background, **MC 1** ($d022), **MC 2** ($d023) and the char's colour (its colour RAM value minus 8, so only colours 0-7). Chars with colour RAM 0-7 stay hires. Tick **Multicolour char** to set it for the selected char.
- **Extended colour (ECM)**: each char can use one of four backgrounds ($d021-$d024), picked by the top two bits of the screen code. So only chars 0-63 can be shown; the rest stay in the file but the VIC-II won't use them.

## Editing

- The 16x16 grid shows every char. Click one to edit it in the large 8x8 editor.
- Pens and tools work as in the sprite editor: left click paints, right click erases.
- **Flip ↔**, **Flip ↕**, **Rotate ↻** (hires chars, 90° clockwise), **Invert** (swap set and clear pixels), the four **Shift** buttons and **Clear**.
- **Copy char** (Ctrl+C) and **Paste char** (Ctrl+V) copy between chars.
- **Char colour** sets the colour RAM value of the selected char. It is exported, so a tile map or screen can use each char's own colour.
- The text preview shows any text you type in the charset.
- Ctrl+Z and Ctrl+Y undo and redo.

## Importing

- **ROM font (upper)** and **ROM font (lower)** load the C64's own upper case/graphics or lower case font from your VICE install.
- **Import .bin** loads raw charset bytes (8 per char) starting at the selected char.
- **Import PNG** cuts a picture into 8x8 chars, left to right and top to bottom, and puts them in the set from the selected char on (growing it if needed). Transparent pixels, or the top-left pixel's colour if there are none, become the background. In a multicolour set each char becomes hires or multicolour, whichever matches better; a set with no multicolour chars yet takes $d022 and $d023 from the picture. Hires chars in a multicolour set can only use colours 0-7.

## In your code

For `assets/font.charset.json`:

| Label | Meaning |
| --- | --- |
| `font` | The charset data (2 KB aligned) |
| `font_colors` | Colour RAM value per char, one byte each |
| `FONT_COUNT` | Number of chars |
| `FONT_D018` | Charset bits for $d018. OR them with the screen bits |
| `FONT_MULTICOLOR` | 1 in multicolour mode: set bit 4 of $d016 |
| `FONT_ECM` | 1 in ECM mode: set bit 6 of $d011 |
| `FONT_BG`, `FONT_MC1`, `FONT_MC2`, `FONT_BG3` | Colours for $d021, $d022, $d023, $d024 |

```
        lda #FONT_D018 | %00010000   // screen at $0400 (VIC bank 0)
        sta $d018
        lda #FONT_BG
        sta $d021
        lda #FONT_MC1
        sta $d022
        lda #FONT_MC2
        sta $d023
        lda $d016
        ora #FONT_MULTICOLOR << 4
        sta $d016
```

A charset must be in the same VIC bank as the screen. In bank 0 it can't be at $1000-$1fff, where the VIC-II sees the ROM font instead; automatic placement skips it.
