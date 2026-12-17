# Code editor

Source files (`.asm`, `.s`, `.inc` and `.a`) open in the code editor.

## Highlighting and completion

The editor knows Kick Assembler 5: every directive (`.byte`, `.macro`, `.for`...), preprocessor command (`#import`, `#if`...), script function, the illegal opcodes and the 65C02 opcodes.

Completion pops up as you type two letters, or straight after `.` or `#`. Press Enter or Tab to accept, Esc to close.

## Live error checking

While you type, KickStudio assembles your unsaved files in a scratch folder (after a short pause) and marks errors with squiggles, so you see mistakes before you build. Your files on disk are not touched until you save (Ctrl+S, or Ctrl+Shift+S for all).

## Tips for Kick Assembler

- Define zero-page labels before you use them, so Kick picks the short zero-page addressing.
- Use `.encoding "screencode_upper"` (or `screencode_mixed`) before `.text` to get screen codes rather than PETSCII.
- To count to 256 with X, compare with `cpx #<COUNT` (the low byte of 256 is 0).
- Generated asset labels use `.label`, so you can use them before `#import "assets.asm"`.
- `#import "hardware.asm"` at the top gives you names for the VIC-II, SID, CIA and Kernal addresses, such as `VIC_BORDER_COLOR` and `KERNAL_CHROUT`. See [Generated labels](labels.md#c64-hardware-hardwareasm).
