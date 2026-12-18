# Code editor

Source files (`.asm`, `.s`, `.inc` and `.a`) open in the code editor.

## Highlighting and completion

The editor knows Kick Assembler 5: every directive (`.byte`, `.macro`, `.for`...), preprocessor command (`#import`, `#if`...), script function, the illegal opcodes and the 65C02 opcodes.

Completion pops up as you type two letters, or straight after `.` or `#`. Press Enter or Tab to accept, Esc to close.

Completion also knows the names your assets generate: sprite pointers and colours, charset and map sizes, `SFX_*` and `SUBTUNE_*` numbers, data labels such as `font` or `playfield_map`, and macros such as `title_show()` or `playfield_draw(screen, colors)`. The tip beside each name shows its value, what it is for and which asset file it comes from. These names work before your first build, and a name you add in an asset editor shows up as soon as you save the asset.

You don't need the whole name: any word of it finds it, so `ship` finds `SPRITES_SHIP_BODY_POINTER` and `shoot` finds `SFX_SHOOT`. Choosing a macro types its name and the opening bracket. Inside `#import "` the list offers the generated files, such as `assets.asm`, `sound.asm` and `multiplexer.asm`.

See [Generated labels](labels.md) for what every name means.

## Tab stops

Tab jumps to the next tab stop (every 4 columns unless you change it), so comments line up however long the code before them is. It inserts spaces, so the file looks the same in any other editor. Tab characters already in a file are shown up to the next stop as well. With several lines selected, Tab indents them all and Shift+Tab outdents. Change the spacing in Tools > Settings > Tab stops every.

## Live error checking

While you type, KickStudio assembles your unsaved files in a scratch folder (after a short pause) and marks errors with squiggles, so you see mistakes before you build. Your files on disk are not touched until you save (Ctrl+S, or Ctrl+Shift+S for all).

## Tips for Kick Assembler

- Define zero-page labels before you use them, so Kick picks the short zero-page addressing.
- Use `.encoding "screencode_upper"` (or `screencode_mixed`) before `.text` to get screen codes rather than PETSCII.
- To count to 256 with X, compare with `cpx #<COUNT` (the low byte of 256 is 0).
- Generated asset labels use `.label`, so you can use them before `#import "assets.asm"`.
- `#import "hardware.asm"` at the top gives you names for the VIC-II, SID, CIA and Kernal addresses, such as `VIC_BORDER_COLOR` and `KERNAL_CHROUT`. See [Generated labels](labels.md#c64-hardware-hardwareasm).
