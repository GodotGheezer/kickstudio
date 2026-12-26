# Alien Dodge: a game in KickStudio BASIC

A small game in about 60 lines of BASIC. Open its `kickstudio.json` with **File > Open Project** and press F5.

Aliens fall down over the city. Move the ship with the joystick in port 2 and don't touch them. Every alien that gets past is a point, and every 16 points they fall faster.

The program is `src/main.ksb`. KickStudio turns it into machine code, so it runs at the full frame rate. The line above each piece of code in `build/basic/main.asm` shows which BASIC line it came from.

| Asset | Editor | Used by |
| --- | --- | --- |
| `assets/title.bitmap.json` | Bitmap | `SHOW TITLE` |
| `assets/playfield.map.json` with `assets/font.charset.json` | Tile map, charset | `DRAW PLAYFIELD, 1` |
| `assets/sprites.sprites.json` | Sprites | `SPRITE 0, SPRITES.SHIP_BODY, X, SHIP_Y` and `SPRITE I, SPRITES.ALIEN_FLY(T / 8), AX(I), AY(I)` |
| `assets/gameover.screen.json` | PETSCII screen | `SHOW GAMEOVER` |
| `assets/music.song.json` | Tracker | `MUSIC TITLE`, `MUSIC GAME`, `MUSIC GAMEOVER` |
| `assets/effects.sound.json` | Sound effects | `SOUND LEVELUP`, `SOUND DEATH` |

The assets come from Nebula Guard, the sample in `examples/kick-assembler/sample-game`. Runs on PAL and NTSC.
