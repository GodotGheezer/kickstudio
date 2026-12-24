# C64 rules and troubleshooting

Many "why does it look wrong?" moments are the C64's own rules. Here are the common ones.

## Colours

- **Multicolour sprites**: pixels are double wide (12 across). Two of the three colours, MC 1 ($d025) and MC 2 ($d026), are shared by all sprites; only the third is the sprite's own.
- **Multicolour chars**: a char is only multicolour when its colour RAM value is 8-15, and its own colour is that value minus 8. So multicolour chars can only use colours 0-7 for their own colour. MC 1 ($d022) and MC 2 ($d023) are shared.
- **ECM**: the top two bits of the screen code pick one of four backgrounds, so only chars 0-63 can be shown. ECM and multicolour can't be on together.
- **Bitmaps**: hires has 2 colours per 8x8 cell, multicolour 3 per 4x8 cell plus one shared background. The editor keeps to these and tells you when a colour had to be replaced.

## Sprites or a charset don't show, or show garbage

- They must be in the same 16 KB VIC bank as the screen.
- In banks 0 and 2, the VIC-II sees the character ROM at $1000-$1fff and $9000-$9fff, never your data. Automatic placement avoids these; a fixed **Address** there won't work.
- Sprite pointers are the last 8 bytes of the screen ($07f8-$07ff for a screen at $0400). Use the `_POINTER` labels.
- Turn the sprite on in $d015, and set multicolour in $d01c.

## Building

- **A build says Kick Assembler is missing**: set the path to `KickAss.jar` in Tools > Settings.
- **An asset can't be exported**: the error is in the Problems list with the file name. A broken JSON file is usually a hand edit.
- **`SUBTUNE_` labels not found after adding a second song**: with several songs, tune numbers have the song's name in them (`SUBTUNE_MUSIC_MAIN`), and code picks a song with `music_select`. See [Several songs](sound-player.md#several-songs).
- **No music in a project with several songs**: import each song's `.song.asm` or load its `.prg`, and call `music_select` before `music_start`.
- **"game.d64 was not updated"** (or `.crt`): the build could not write the disk or cartridge image, so the file on disk is still the old one, even if the `.prg` files beside it are new. The message gives the reason. If the file is in use, KickStudio tries for 2 seconds; then close the program that has it open, such as a VICE you started yourself, and build again.
- **Labels not found**: check that `main.asm` has `#import "assets.asm"`, and look at `build/gen/*.asm` for the exact names.
- **Zero page labels give long instructions**: define zero-page labels before you use them.
- **Wrong letters from `.text`**: add `.encoding "screencode_upper"` (or `screencode_mixed`) before it.
- **An asset's labels not found after adding another with the same name**: labels that would clash get the type in them (`MEDUSA_SPRITES_COUNT`). See [Assets with the same name](assets.md#assets-with-the-same-name).

## Running and debugging

- **VICE not found**: set its path in Tools > Settings, or click Download VICE.
- **Music too fast or out of tune on NTSC**: set the song's Timing to Auto or NTSC, turn on **PAL tempo on NTSC** in the tracker, and set Machine to an NTSC model in Project Options to test.
- **FLI picture shifted or flickering**: check the bitmap's Timing matches the machine (Auto detects it).

## Files

- KickStudio rewrites everything in `build/gen` on every build. Edit the assets, not the generated files.
- Assets are JSON, so they work well with git.

## Reporting a problem

**Help > About KickStudio** shows the version and commit; **Copy Version** puts them on the clipboard. Include them with what you did, what you expected and what happened. If KickStudio crashed, attach `crash.log` from the folder the About window shows.
