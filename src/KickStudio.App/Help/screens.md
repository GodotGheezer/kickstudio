# PETSCII screen editor

Create a screen with **File > New PETSCII Screen**. A screen (`*.screen.json`) is 40x25 chars by default (title screens, menus, status panels), or any size up to 256x256.

## Charset

Use the **upper case** or **lower case** ROM font, or any project charset. Pick chars from the char palette on the right.

## Tools

| Tool | Key | What it does |
| --- | --- | --- |
| Draw | D | Paints the char in the colour |
| Colour | C | Paints only the colour, keeping the chars |
| Fill | F | Flood fills an area of the same char and colour |
| Line | L | Drag a straight line |
| Box | B | Drag a rectangle outline |
| Filled box | | Drag a filled rectangle |
| Text | T | Click, then type. Enter goes to the next line, Esc stops typing |
| Select | S | Drag a rectangle; Ctrl+C copies it, Ctrl+V pastes at the selection or text cursor |

- Right click picks the char and colour under the mouse.
- Keys **0-9** pick colours 0-9, and **Shift+0-7** pick 8-15.
- **RVS** (or the R key) places char + 128, which in the ROM fonts is the same char in inverse video.
- **Border** and **Background** set $d020 and $d021.
- The four scroll buttons move the whole screen one cell, wrapping around.
- **Clear** fills the screen with spaces in the current colour. **Grid** and **Zoom** change the view.
- Ctrl+Z and Ctrl+Y undo and redo.

## Importing

**Import** loads a PETSCII editor `.c` file, or a raw 1000-byte (chars) or 2000-byte (chars and colours) dump as `.bin` or `.prg`.

## In your code

For `assets/title.screen.json`:

| Label | Meaning |
| --- | --- |
| `title_screen` | Screen codes, row by row |
| `title_colors` | Colour RAM values, in the same order |
| `TITLE_W`, `TITLE_H` | Size in chars |
| `TITLE_BORDER`, `TITLE_BG` | Colours for $d020 and $d021 |
| `TITLE_D018` | $d018 value for a screen at $0400 with the screen's font |
| `TITLE_D011`, `TITLE_D016` | $d011 and $d016 for text mode with the screen's font (multicolour or ECM if its charset is) |
| `title_show()` | Macro (40x25 screens only): copies the screen to $0400 and $d800, and sets $d020, $d021, $d011, $d016, $d018 and VIC bank 0. It works straight after a bitmap title |

```
        title_show()
```

The macro uses VIC bank 0 (the power-on bank). With a project charset, that charset must be in bank 0 too.
