# Coin Hills: a scrolling game in KickStudio BASIC

Run, jump and collect 48 coins on the way to the flag. Open its `kickstudio.json` with **File > Open Project** and press F5.

The joystick in port 2 moves the player, and the button jumps: hold it longer to jump higher. Land on slimes and bees to flatten them, for 5 points each. Spikes, holes and any other touch cost one of your three lives. Halfway through there is a place to start again from.

The program is `src/main.ksb`, which includes `src/enemies.ksb`. What it shows:

- **A map that scrolls:** `DRAW LEVEL, 3` puts the map below three rows that stay where they are, and `SCROLL CAMERA` moves it by up to 2 pixels in each frame. The map has one text color, plus three that all its characters share, so the program never has to move colors.
- **Flags:** the tiles say what they are, such as solid, deadly or a coin, and `FLAGS(column, row)` asks for it. To change the level, draw another map. The program stays the same. If the number of coins changes, change `ALL_COINS` too.
- **Taking coins:** `TILE(column, row) = EMPTY` takes a coin out of the map. The program remembers where each one was, to put it back for the next game.
- **Jumping:** the height and the speed are in 16ths of a pixel, so gravity can be weaker than a pixel per frame.
- **Enemies:** `DATA` lines hold their places. At most four are near the camera, so there are always enough sprites.
- **A status row:** printing takes a while, so the program shows one changed number in each frame. `ON RASTER` gives the rows at the top a black background.

It runs at the full frame rate on PAL and NTSC. Now and then it misses a single frame, mostly when the camera turns around.

| Asset | Editor | Used by |
| --- | --- | --- |
| `assets/level.map.json` with `assets/hills.charset.json` | Tile map, charset | `DRAW LEVEL, 3`, `SCROLL CAMERA`, `FLAGS` and `TILE` |
| `assets/things.sprites.json` | Sprites | `SPRITE 0, THINGS.RUN_RIGHT(STEPS / 8), ...` and the enemies |
| `assets/music.song.json` | Tracker | `MUSIC HILLS` |
| `assets/effects.sound.json` | Sound effects | `SOUND COIN`, `JUMP`, `STOMP`, `OUCH` and `WIN` |

The sounds come from **Generate** in the sound effects editor. So do the bass and the drums of the tune, in the tracker. Its melody was written by hand.
