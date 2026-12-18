# KickStudio

An open-source IDE for making Commodore 64 games, built around [Kick Assembler](http://theweb.dk/KickAssembler/).

KickStudio keeps a game's code and all of its assets in one project folder. One keypress turns sprites, charsets, maps, bitmaps, sounds and music into Kick Assembler data, assembles the game, and runs it in VICE with source-level debugging.

## Status

Phases 1 to 4 (the code loop, the debugger, the graphics editors, and sound and music) are done, and KickStudio is in public beta (0.9.0-beta.1). Working today:

- Project folders with a `kickstudio.json` manifest and Debug/Release build profiles. Open a project by picking its `kickstudio.json`, from File > Recent Projects, or by dropping it on the window
- Code editor with Kick Assembler 5.x highlighting (every directive, preprocessor command, script function, illegal and 65C02 opcode) and completion, including the names your assets generate
- Build (F7), Debug in VICE (F5) and Run without debugging (Ctrl+F5), with errors from Kick's `-asminfo` output shown as squiggles and in a Problems list
- Live error checking while you type (a full assemble of unsaved buffers into a scratch folder)
- Fast builds: Kick Assembler runs in a warm JVM between builds (about 55 ms instead of 190 ms for a small program)
- Memory map panel from `-showmem`, with overlap and ROM/I/O warnings
- Debugger over VICE's binary monitor: click the gutter (or F9) for breakpoints, `.break` and `.watch` from the source work too, then step into (F11), over (F10) and out (Shift+F11), pause (F6), continue (F5) and stop (Shift+F5). The current line is highlighted, and the Registers and Memory Viewer panels update at every stop (the memory viewer takes hex, `#decimal` or a label)
- Sprite editor for `assets/*.sprites.json`: hires and multicolour painting with real C64 colours, shared $d025/$d026 and background colours, flip, shift, undo, a live preview with X/Y expand, and animations with a playing preview, and PNG import that cuts a picture into sprites (hires or multicolour per sprite). Every build exports each sheet to `build/gen` as a `.bin` plus an include with labels such as `hero`, `HERO_POINTER`, `HERO_WALK_POINTER` and `hero_fly_frames`. Add `#import "assets.asm"` to your code to use them (new projects already have it). Objects make big sprites: panels up to 4x4 (such as 2x2 for 48x42 pixels) and up to 4 stacked layers (such as a hires outline over a multicolour body; add, remove and reorder layers in the layer panel), painted as one picture with layer offsets and show/dim/hide for the other layers. Each object exports `HERO_SHIP_SPRITES`, `HERO_SHIP_MULTICOLOR` and the `hero_ship_pointers`, `_x`, `_y` and `_colors` tables, front layer first, so put part n in hardware sprite n
- Charset editor for `assets/*.charset.json`: hires, multicolour (per-char colour RAM 8-15) and ECM, a 16x16 char grid, an 8x8 editor with the same pens and tools as sprites plus invert and rotate, copy/paste of chars, a text preview, and one-click import of the C64 ROM font from your VICE install, of any raw .bin, or of a PNG cut into chars. Builds export `font`, `font_colors`, `FONT_D018` and friends
- Tile map editor for `assets/*.map.json`: metatiles of 1x1 to 8x8 chars built from a project charset (or the ROM font), colours from the charset or per cell, 8 flag bits per tile, and maps up to 1024 tiles wide painted with paint, fill and right-click pick. Builds export `level1_tiles`, `level1_tile_colors`, `level1_tile_flags`, `level1_map` and size labels, with tile tables per cell (for `lda table,x`) or tile by tile, and map bytes by rows or columns, plus a `level1_draw(screen, colors)` macro that draws the map and, when tiles have flags, `level1_char_flags` (the flags of each screen code, for collision tests)
- PETSCII screen editor for `assets/*.screen.json`: 40x25 screens (or any size up to 256x256) in the upper or lower case ROM font or a project charset, with draw, colour-only, fill, line, box, filled box, text typing and rectangle copy/paste, RVS for inverse chars, border and background colours, wrap-around scrolling, and import of PETSCII editor `.c` files and raw 1000/2000-byte dumps. Builds export `title_screen`, `title_colors`, colour and `$d018` labels, and a `title_show()` macro that puts a 40x25 screen on display (text mode and VIC bank 0 included, so it follows a bitmap title)
- Bitmap editor for `assets/*.bitmap.json`: hires (320x200) or multicolour (160x200) with pen, fill and recolour-cell tools that follow the VIC-II's per-cell colour rules (and a lock that keeps each cell's colours while touching up), a cell colour inspector, and an image converter for PNG, JPG and BMP (palette matching, best colours per cell and best shared background, ordered or Floyd-Steinberg dithering, fit, fill or stretch). Imports and exports Koala Painter and Art Studio files. Builds export `picture_bitmap`, `picture_screen`, `picture_colors`, VIC-II register labels and a `picture_show()` macro
- FLI (multicolour) and AFLI (hires) bitmap modes: colours per 4x1 or 8x1 strip, painted and converted with the same tools. Builds export the 8 screens at $4000, the bitmap at $6000 and a stable-raster display interrupt behind `picture_show()`, checked pixel for pixel against VICE on PAL and NTSC. A Timing setting picks Auto (detects the machine at start, the default), PAL only or NTSC only. The leftmost 3 columns (the FLI bug) and the colours of the last 3 lines are limited by the VIC-II
- Build > Project Options: entry file, output name and folder, library folders, and per-profile defines plus extra Kick Assembler and VICE arguments. Output can be a PRG, a D64 disk image (the program first so it autostarts, plus any extra files such as level data) or a CRT cartridge (normal 8K/16K, Ultimax, Ocean, Magic Desk or EasyFlash; programs start at `* = $8000`, and big banked carts come from a `.bin` the program writes with `.file`). The Machine page picks the C64 model (PAL, NTSC, old NTSC, Drean, C64C), the SID chip and an REU from 128K to 16M, and Run and Debug start the image in VICE with those settings
- Sound effects editor for `assets/*.sound.json`: each effect is an instrument (envelope, a per-frame wave program for drums and arpeggios, pulse sweep, filter and sweep, vibrato) played on one voice for a set number of frames, with a slide and a priority. Space plays it through the built-in SID emulator, and every change plays at once. Exports WAV
- Tracker for `assets/*.song.json`: three voices with order lists (transpose and loop per voice), patterns of up to 128 rows typed from the computer keyboard as a piano (Z to M and Q to P, with the rows above for sharps), commands for slides, slide to note, envelope, volume and speed, shared instruments, and several tunes (subtunes) per song. Plays live with follow mode, keeps playing while you edit, and exports WAV and PSID `.sid` files
- The KickStudio sound player: every build writes `build/gen/sound.asm` with the player (about 1.4 KB of code, at most about 2,300 cycles a frame) and all music and effects. Call `jsr sound_init`, then `jsr sound_play` once per frame; `lda #SUBTUNE_MAIN / jsr music_start`, `jsr music_stop` and `lda #SFX_SHOOT / jsr sfx_play`. Effects borrow a voice from the music and give it back. The in-app preview runs a C# twin of the 6502 player that writes the same SID registers every frame. A song's Timing picks the PAL or NTSC note table, or Auto detects the machine, and PAL tempo on NTSC (on by default) keeps tunes at their PAL speed on NTSC machines
- A sample game, `examples/sample-game` (Nebula Guard): a one-screen shooter made only from KickStudio assets and their generated labels, with a bitmap title, a multicolour charset, a tile map playfield, a two-layer sprite object, a PETSCII game over screen, three tunes and four sound effects. Runs on PAL and NTSC
- A scrolling sample, `examples/scroll-sample` (Cave Runner): a sideways scroller over a tile map stored by columns, with double-buffered pixel scrolling, a split score line and a D64 build. Runs on PAL and NTSC
- A sprite multiplexer, `build/gen/multiplexer.asm` in every project with sprites: 24 sprites on the 8 hardware sprites, sorted by y each frame. `examples/sprite-swarm` shows it
- Names for the C64's addresses, `build/gen/hardware.asm` in every project: VIC-II, SID, CIA, 6510 port, Kernal routines and vectors (`VIC_BORDER_COLOR`, `SID_VOLUME`, `KERNAL_CHROUT`...). Import it with `#import "hardware.asm"`
- Built-in help (F1, or the Help menu): a page for every editor and feature, the labels and macros each asset exports, keyboard shortcuts and C64 rules. The pages are Markdown in `src/KickStudio.App/Help`, so they read on GitHub too
- VICE auto-detection, or a one-click download of the official VICE 3.10 Windows build (checksum verified)

See [docs/design.md](docs/design.md) for the full design and roadmap.

## Getting started

Download the latest build from the repository's **Releases** page: a zip for Windows (x64), zips for macOS (Apple Silicon or Intel) and a tar.gz for Linux (x64). Each package includes Java, the three samples and a `README.txt` for the first start. The builds aren't code-signed yet, so Windows SmartScreen and macOS Gatekeeper warn the first time; the read-me says how to get past that.

You also need:

- [Kick Assembler](http://theweb.dk/KickAssembler/) `KickAss.jar` (set its path in Tools > Settings)
- VICE: on Windows, KickStudio can download it from Tools > Settings; on macOS and Linux, install it yourself (for example `brew install vice` or `sudo apt install vice`)

Then File > Open Project, pick `kickstudio.json` in one of the `examples` folders, and press F5.

To build and run from source, you need the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```
dotnet run --project src/KickStudio.App
```

Each CI run on GitHub Actions also uploads a self-contained Windows build as the `KickStudio-win-x64` artifact. When running from source, Kick Assembler needs Java 8 or newer on the PATH or in `JAVA_HOME`.

## Repository layout

| Path | What it is |
| --- | --- |
| `src/KickStudio.Core` | Project model, Kick Assembler runner, asminfo parser, language data and TextMate grammar, VICE tools |
| `src/KickStudio.App` | Avalonia desktop app (audio through SDL2, from the `Ultz.Native.SDL` package) |
| `tests/` | xUnit tests for the core and headless UI tests for the app. Set `KICKASS_JAR` to run end-to-end tests against a real Kick Assembler, and `VICE_PATH` (x64sc) as well for the debugger test |
| `src/KickStudio.App/Help` | The user help, as Markdown pages shown in the app's Help window |
| `docs/design.md` | Design document |
| `docs/formats.md` | The JSON formats of `kickstudio.json` and every asset file |

## Releases

To publish a release, open **Actions > Release > Run workflow** on `main`. It releases the version in `Directory.Build.props`, or the one you type in, and tags the commit as `v<version>`. Pushing a tag such as `v0.9.0-beta.1` does the same. Either way, `docs/releases/<version>.md` must exist; it becomes the release notes. The workflow runs the tests, builds Windows (x64), macOS (Apple Silicon and Intel, as an app bundle) and Linux (x64) packages with a Java runtime and the samples, and publishes them as a GitHub release with `SHA256SUMS.txt`. A version with a hyphen makes a pre-release. If GitHub has no macOS runners free, untick **Build macOS packages** to release Windows and Linux only. Builds are not code-signed or notarized yet; the macOS app has an ad-hoc signature so it runs on Apple Silicon. **Help > About KickStudio** shows the version and commit.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for how to build, test and send changes.

## Licence

GPL-3.0-or-later. See [LICENSE](LICENSE).
