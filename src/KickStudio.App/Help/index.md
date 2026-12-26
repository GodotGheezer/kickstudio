# Welcome to KickStudio

KickStudio is an IDE for making Commodore 64 games with Kick Assembler. Your code and all of your graphics and sound live in one project folder. One keypress exports every asset as Kick Assembler data, assembles the game and runs it in VICE, with source-level debugging.

Press **F1** anywhere to open this help. In an editor, F1 opens the page for that editor.

## First steps

1. Open **Tools > Settings** and point KickStudio at your `KickAss.jar`. Java is found automatically (or set its path). VICE is found automatically too; if it isn't installed, click **Download VICE**.
2. Choose **File > New Project**. KickStudio makes a project folder with `kickstudio.json`, `src/main.asm` and an `assets` folder.
3. Press **F5**. The starter program builds and runs in VICE with a flashing border.
4. Add assets from the **File** menu (sprite sheet, charset, tile map, PETSCII screen, bitmap, sound effects, song) and use the labels they export in your code.

## A whole game

`examples/kick-assembler/sample-game` in the KickStudio source is a small shooter, Nebula Guard, made only with these editors and the labels they export: a bitmap title, a multicolor charset, a tile map playfield, sprites with a two-layer object, a PETSCII game over screen, three tunes and four sound effects. Open its `kickstudio.json` with **File > Open Project** and press F5.

`examples/kick-assembler/scroll-sample` is Cave Runner, a sideways scroller: a tile map stored by columns, scrolled a pixel a frame with two screens, a multicolor charset, a crash animation, music and effects, built to a D64 disk image.

`examples/kick-assembler/sprite-swarm` shows 24 sprites at once with the sprite multiplexer.

`examples/kickstudio-basic/alien-dodge` is a small game in [KickStudio BASIC](kickstudio-basic.md), with sprites, a map, music and effects in about 60 lines.

`examples/kickstudio-basic/coin-hills` is a bigger one in KickStudio BASIC: a map that scrolls, a player who runs and jumps, enemies, coins and a status row.

`examples/kickstudio-basic/lighthouse` is a text adventure in KickStudio BASIC: eight pictures that load from an EasyFlash cartridge or a disk, text below them, and saved games.

`examples/kickstudio-basic/moon-cargo` is a flying game in KickStudio BASIC: its program is split into six files, and its engine, crane and alarm sound for as long as they run.

`examples/kickstudio-basic/helix` is a small demo in KickStudio BASIC: 14 sprites in a turning helix, three color bars drawn with `ON RASTER`, and a tune.

## Pages

- [Projects and building](projects.md): the project folder, building, profiles and Project Options (PRG, D64, CRT, machine, REU)
- [Code editor](code-editor.md): highlighting, completion, live error checking
- [BASIC V2](basic-v2.md): `.bas` programs that run in the C64's own BASIC
- [KickStudio BASIC](kickstudio-basic.md): `.ksb` programs that become machine code
- [KickStudio BASIC keywords](basic-keywords.md): every word of it in detail
- [Debugging](debugging.md): breakpoints, stepping, registers, memory viewer, memory map
- [How assets become code](assets.md): `assets.asm`, generated files, naming and placement
- [Sprite editor](sprites.md)
- [Charset editor](charsets.md)
- [Tile map editor](tilemaps.md)
- [PETSCII screen editor](screens.md)
- [Bitmap editor and converter](bitmaps.md)
- [Sound effects editor](sound-effects.md)
- [Tracker](tracker.md)
- [Sound player in your code](sound-player.md)
- [Generated labels and macros](labels.md): every label each editor exports, in one place
- [Keyboard shortcuts](shortcuts.md)
- [C64 rules and troubleshooting](troubleshooting.md)
