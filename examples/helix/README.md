# Helix: sprites, raster bars and music in KickStudio BASIC

24 balls in a helix that winds and unwinds, three color bars behind it, a light that runs along the title, and a tune. Open its `kickstudio.json` with **File > Open Project** and press F5.

The program is `src/main.ksb`. What it shows:

- **More than 8 sprites:** `DIM SPRITE(23)` gives a program 24 sprites. Each row has two of them, so there are never too many next to each other. The blue balls and the gold balls move in turns, one frame each, because moving all 24 takes longer than a frame.
- **Depth:** each color has eight pictures, from big and bright to small and dark, in an animation. `BALLS.BLUE(DEPTH(A))` picks one. The ball at the back is one line lower, because of two sprites the higher one covers the other.
- **Raster bars:** `ON RASTER line GOSUB red_bar` runs a subroutine at a line of the picture. The colors have to change in every line, so that part is assembly code in an `ASM` block.
- **Tables:** the sine curve is worked out once at the start, which is much faster than `SIN` in every frame.

| Asset | Editor | Used by |
| --- | --- | --- |
| `assets/balls.sprites.json` | Sprites | `SPRITE I, BALLS.BLUE(DEPTH(A)), X(A), Y + LOWER(A)` and `BALLS.GOLD` |
| `assets/music.song.json` | Tracker | `MUSIC HELIX` |

Things to try: change `ROW_HEIGHT`, the `3` in `TURN = TURN + 3`, or the colors after `bar_colors`. The tune comes from **Generate** in the tracker, so you can make another one there.

Runs on PAL and NTSC.
