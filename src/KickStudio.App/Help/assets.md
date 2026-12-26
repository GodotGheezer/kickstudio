# How assets become code

Every asset is a JSON file in the project (usually in `assets/`):

| File | Editor |
| --- | --- |
| `*.sprites.json` | [Sprite editor](sprites.md) |
| `*.charset.json` | [Charset editor](charsets.md) |
| `*.map.json` | [Tile map editor](tilemaps.md) |
| `*.screen.json` | [PETSCII screen editor](screens.md) |
| `*.bitmap.json` | [Bitmap editor](bitmaps.md) |
| `*.sound.json` | [Sound effects editor](sound-effects.md) |
| `*.song.json` | [Tracker](tracker.md) (one song, or several to load from disk) |

## What a build writes

Before every build, KickStudio exports each asset to `build/gen`: binary files plus an `.asm` include with labels. It then writes `build/gen/assets.asm`, which imports them all. Pull everything in with one line (new projects already have it, at the end of `main.asm`):

```
#import "assets.asm"
```

All sound (the song and every sound effects bank) goes into one `build/gen/sound.asm` with the player, which `assets.asm` imports too. With several songs, `sound.asm` has the player and the effects, and each song gets its own `.song.asm` and `.prg`, which `assets.asm` leaves out: see [Several songs](sound-player.md#several-songs).

## Names

Labels come from the file name. `assets/hero.sprites.json` gives `hero`, `HERO_COUNT` and so on. Names become lower case, and anything that is not a letter or digit becomes `_`. Sprites, animations, objects, sound effects and tunes are named the same way from the names you give them in the editors; duplicates get `_2`, `_3`.

### Assets with the same name

Assets can share a name if their labels differ: `cave.map.json` and `cave.charset.json` both use `cave`. If two assets would define the same label, each gets a longer name instead:

- **Different types**: the type is added. `medusa.sprites.json` and `medusa.charset.json` would both define `MEDUSA_COUNT`, so they become `medusa_sprites` (`MEDUSA_SPRITES_COUNT`) and `medusa_charset` (`MEDUSA_CHARSET_COUNT`).
- **The same type in different folders**: the folder is added. Next to `assets/bat.sprites.json`, `assets/enemies/bat.sprites.json` becomes `enemies_bat`.

The Problems list shows a note with the new names after a build. Code that used the short name needs the longer one from then on. Renaming one of the files in KickStudio gives the short names back, and **Rename and Update** changes your code to match.

Lower case names are data (`hero_walk_frames`). Upper case names are constants (`HERO_POINTER`). See [Generated labels and macros](labels.md) for the full list.

## Your game's license

KickStudio is under the GNU GPL, but your game doesn't have to be. You may use, change and release the code KickStudio puts into your game under any license, open or closed, free or paid. That covers everything a build writes to `build/gen`, including the sound player and the multiplexer, as well as the starter program and the code examples in this help. The full terms are in `LICENSE-EXCEPTION.txt`, in the KickStudio download.

Pictures, music and code made by other people keep their own licenses when you import them.

## Where data goes

Each editor has an **Address** box.

- **Empty**: the data is placed where `assets.asm` is imported, aligned as the VIC-II needs (64 bytes for sprites, 2 KB for charsets). KickStudio skips the char ROM shadow at $1000-$1FFF and $9000-$9FFF for sprites and charsets (the VIC-II sees the character ROM there, so they would never show), and any memory a bitmap uses for every kind of asset, including the screen RAM its show macro fills. It only skips bitmaps in the same Kick Assembler segment, or in a segment that goes into the same output (such as `.file [name="game.prg", segments="Code,Pictures"]`).
- **An address** such as `$2000` (or `#8192` in decimal): the data goes exactly there.

Bitmaps always sit at a fixed address ($6000 unless you choose $2000, $a000 or $e000). FLI pictures use $4000-$8bff.

Sprites and charsets must be in the same 16 KB VIC bank as the screen that shows them. Check the **Memory Map** after a build to see where everything landed.
