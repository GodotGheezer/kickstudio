# Helix: sprites, raster bars and music in KickStudio BASIC

14 balls in a helix that winds and unwinds, three color bars behind it, a light that runs along the title, and a tune. Open its `kickstudio.json` with **File > Open Project** and press F5.

The program is `src/main.ksb`, which includes `src/bars.ksb`. What it shows:

- **More than 8 sprites:** `DIM SPRITE(LAST_BALL)` gives the program 14 sprites, and KickStudio uses the C64's 8 again further down the screen. Each row has two, so there are never too many next to each other.
- **Smooth movement:** everything fits in one frame, on PAL and on NTSC, so every ball moves in every frame. The bars are slow, so they take turns: one of them gets a new place in each frame.
- **Depth:** each color has eight pictures, from big and bright to small and dark, in an animation. `BALLS.BLUE(DEPTH(A))` picks one. The ball at the back is one line lower, because of two sprites the higher one covers the other.
- **Raster bars:** `ON RASTER line GOSUB red_bar` runs a subroutine at a line of the picture. `src/bars.ksb` then gives each line its own background color, in an `ASM` block. The rest of the program waits while a bar is drawn, so the bars are short.
- **Clean color changes:** a color that changes in the middle of a line leaves a line with two colors. The VIC-II often stops the processor, for sprites and for rows of text, so the program can't count cycles. A CIA timer that goes off once a line does it instead, always in the border.
- **Tables:** the sine curve is worked out once at the start, which is much faster than `SIN` in every frame.

| Asset | Editor | Used by |
| --- | --- | --- |
| `assets/balls.sprites.json` | Sprites | `SPRITE I, BALLS.BLUE(DEPTH(A)), X(A), Y + LOWER(A)` and `BALLS.GOLD` |
| `assets/music.song.json` | Tracker | `MUSIC HELIX` |

Things to try: change the `2` in `TURN = TURN + 2`, or the colors after `bar_colors`. With more balls or taller bars, the program takes longer than a frame and the movement stutters. The tune comes from **Generate** in the tracker, so you can make another one there.

Runs on PAL and NTSC.
