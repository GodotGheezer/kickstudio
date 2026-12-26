# Lighthouse: a small text adventure in KickStudio BASIC

The light on the island went out, and a ship is due before dawn. Open `kickstudio.json` with **File > Open Project** and press F5.

Type what to do in one or two words, such as `north`, `take rope` or `examine boat`, and press RETURN. `help` lists the commands. You have 150 moves, and `save` and `load` keep a game.

The project builds an EasyFlash cartridge, where a new picture takes less than a second. Choose the profile **Disk** for a D64. The same program then loads its pictures from the disk, which takes a 1541 about 20 seconds for each.

The program is `src/main.ksb`, which includes the others. What it shows:

- **Pictures that load:** eight bitmaps don't fit in memory together. Each has a `PART` of its own, all at $e000, and `SHOW` loads the one it needs.
- **A picture with text below it:** two `ON RASTER` subroutines in `src/screen.ksb` switch between the bitmap and the text screen in every frame. `PRINT` works below the picture as usual.
- **Text that wraps:** the subroutine `say` prints a text word by word, begins a new row when a word doesn't fit, and gives sentences their capitals.
- **Reading a line:** `read_line` takes the keys one by one with `GET`, so the cursor stays in its row and the music goes on.
- **Understanding it:** `understand` cuts the line into words with `MID$` and looks them up in `DATA` lines. It passes over words it doesn't know, so "tie the rope to the well" works like "tie rope". To add a word, add it to the `DATA`.
- **Saved games:** `SAVE GAME PLACE, MOVES, WHERE(), DONE()` keeps everything that can change, in the cartridge or on the disk.

| File | What it has |
| --- | --- |
| `src/main.ksb` | The main loop, the parts, and the words |
| `src/things.ksb` | The numbers of the places and things, and the state of the game |
| `src/screen.ksb` | The picture, the text and the keyboard |
| `src/places.ksb` | What each place looks like and where it leads |
| `src/actions.ksb` | What each command does |
| `assets/*.bitmap.json` | The pictures. The top 14 rows show |
| `assets/music.song.json` | `MUSIC STORMY`, made with the tracker's generator |
| `assets/effects.sound.json` | The sounds, made with **Generate** in the sound effects editor |

Stuck? The letter in the cottage tells where to look, and the cottage has a fire.
