# Moon Cargo: a flying game in KickStudio BASIC

Fly a small ship through four caves and bring all crates home. Open its `kickstudio.json` with **File > Open Project** and press F5.

The joystick is in port 2:

- **Up** fires the engine, and **left** and **right** push the ship to the side. There is no air, so it keeps its speed.
- **Hold the button** to hover and let the hook down. When it touches a crate, let go, and the crane pulls the crate up.
- **Deliver a crate** by hovering over the blue landing and holding the button until the crate touches it. If the crate touches anything else, it goes back to where it was.
- **Land** on the yellow pad to fill the tank, and to finish the cave when all crates are home. Come down slowly.

Rock and red gates destroy the ship, and you have three. A gate shows a dark beam before it goes on. An alarm sounds when the fuel runs low.

## What it shows

**A program in several files.** Each part of the game has a file, and `main.ksb` puts them together with `INCLUDE`:

| File | What is in it |
| --- | --- |
| `src/main.ksb` | The title and the game loop |
| `src/status.ksb` | The row at the top, with a fuel bar made of characters |
| `src/caves.ksb` | Looks for pads, crates and gates in the map, and runs the gates |
| `src/ship.ksb` | Gravity, engines, fuel and landing |
| `src/crane.ksb` | The hook, the rope and the crates |
| `src/sounds.ksb` | The sounds that last |

The files share their variables. Each one has the `DIM` and `CONST` lines for what it takes care of, and `main.ksb` has those that everything uses. The `INCLUDE` lines come after a `GOTO`, so the program never runs into them.

**Sounds that last.** The engine, the crane, the fuel pump and the alarm sound for as long as something happens. The rest of the program only sets variables such as `BURNS_UP`, and `run_sounds` turns them into `SOUND ENGINE ON` or `SOUND ENGINE OFF` in every frame. `quiet` turns all of them off at the end of a scene, because held sounds go on by themselves. The engine has voice 3, the crane and the pump voice 2, and the alarm voice 1, so three can sound at once.

**Caves without code.** To change a cave, open its map and move the tiles. The program looks for the pads, the crates and the gates by their tile numbers. A cave can have up to 3 crates and 16 gate tiles, and the blue landing needs 3 tiles next to each other.

**Weak gravity.** The place and the speed of the ship are in 64ths of a pixel, so gravity can add a tiny bit in each frame.

**Collisions.** `HITBG` tells when the ship touches rock. The C64 leaves out the first of the three extra colors, the dark gray here, so stars and gates that are off do no harm.

It runs at the full frame rate on PAL and NTSC.

| Asset | Editor | Used by |
| --- | --- | --- |
| `assets/cave1.map.json` to `cave4.map.json`, `title.map.json` | Tile map | `DRAW CAVE1, 1` and `TILE(column, row)` |
| `assets/moon.charset.json` | Charset | All maps, the text and the fuel bar |
| `assets/things.sprites.json` | Sprites | `SPRITE 0, THINGS.SHIP, ...` and the rest |
| `assets/effects.sound.json` | Sound effects | `SOUND ENGINE ON`, `SOUND CRASH` and the others |
| `assets/music.song.json` | Tracker | `MUSIC ORBIT` on the title |

The short sounds and the tune come from the generators in the editors.
