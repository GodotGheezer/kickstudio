# Nebula Guard: a KickStudio sample game

A small one-screen shooter made only with KickStudio's own editors, the labels and macros the build exports, and its sound player. Open its `kickstudio.json` with **File > Open Project** and press F5.

Aliens swoop down over the city. Move with the joystick in port 2 and fire at them. Touching an alien or one of their bombs costs a ship; after three, the game is over. Every 10 aliens the next wave falls faster and bombs more often.

It runs on PAL and NTSC machines. On NTSC the game itself runs at 60 frames a second, and the song's **PAL tempo on NTSC** option (on by default) keeps the music at its PAL speed.

## What each asset does

| Asset | Editor | Used for | Labels in `src/main.asm` |
| --- | --- | --- | --- |
| `assets/title.bitmap.json` | Bitmap | Title picture (multicolour, at $6000 in VIC bank 1) | `title_show()` |
| `assets/font.charset.json` | Charset | Multicolour charset: the C64 font in chars 0-63, then stars, a planet, the city and the ship icon | `FONT_D018`, `FONT_BG`, `FONT_MC1`, `FONT_MC2` |
| `assets/playfield.map.json` | Tile map | 2x2 tiles on a 20x12 map: rows 1-24 of the screen | `playfield_draw()` |
| `assets/sprites.sprites.json` | Sprites | The ship (an object of two stacked layers: a hires outline in front of a multicolour body), aliens, explosions, the shot and the bomb | `sprites_ship_pointers`, `sprites_ship_colors`, `sprites_ship_x`, `SPRITES_SHIP_MULTICOLOR`, `sprites_alien_fly_frames`, `sprites_boom_frames`, `SPRITES_SHOT_POINTER` ... |
| `assets/gameover.screen.json` | PETSCII screen | Game over screen in the ROM font | `gameover_show()` |
| `assets/music.song.json` | Tracker | Three tunes: title, game (voices 1 and 2) and the game over jingle | `SUBTUNE_TITLE`, `SUBTUNE_GAME`, `SUBTUNE_GAMEOVER` |
| `assets/effects.sound.json` | Sound effects | Shoot, explode, death and level up, all on voice 3 | `SFX_SHOOT`, `SFX_EXPLODE`, `SFX_DEATH`, `SFX_LEVELUP` |

## How the code is laid out

- A raster interrupt below the text area plays the sound and starts each frame. The main loop waits for it, writes the sprite registers while the beam is in the border, then moves everything.
- Positions are kept in 2-pixel steps (0-159 across the screen), so one byte covers the whole width; `set_x` doubles them and sets the sprite's bit in $d010.
- The VIC-II switches between bank 1 (the title bitmap) and bank 0 (the game, with the screen at $0400, the sprites at $2000 and the charset at $2800). `gameover_show()` sets text mode and bank 0 by itself.
- Hardware sprites: 0 and 1 are the ship's two layers, 2 the shot, 3 the bomb, 4-7 the aliens. Sprite 1 also shows the ship's explosion.
