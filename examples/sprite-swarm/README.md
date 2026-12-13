# Swarm: the KickStudio sprite multiplexer

24 balls on the C64's 8 hardware sprites, with music. Open its `kickstudio.json` with **File > Open Project** and press F5.

Every project with a sprite sheet gets `build/gen/multiplexer.asm`. `src/main.asm` imports it, starts it with `jsr mpx_start`, and then only moves the balls: each frame it waits for `mpx_frame` to change and writes `mpx_x`, `mpx_xhi` and `mpx_y`. The multiplexer sorts the balls by y, shows the top 8, and moves each hardware sprite further down the screen once its previous ball has been drawn. The music plays from the routine passed to `mpx_start`, which the multiplexer calls once a frame.

| Asset | Editor | Used for | Labels in `src/main.asm` |
| --- | --- | --- | --- |
| `assets/ball.sprites.json` | Sprites | One multicolour ball; each copy gets its own colour | `BALL_BALL_POINTER`, `BALL_MC1`, `BALL_MC2` |
| `assets/swarm.screen.json` | PETSCII screen | The text | `swarm_show()` |
| `assets/music.song.json` | Tracker | Nebula Guard's title tune | `SUBTUNE_TITLE` |

The balls are spread so that no band of 23 lines holds more than 8 of them, which is the multiplexer's limit. Runs on PAL and NTSC.
