# Debugging

KickStudio debugs through VICE's binary monitor, so it works with the real emulator and your source lines.

## Starting and stopping

| Command | Key |
| --- | --- |
| Start Debugging, or Continue when paused | F5 |
| Pause | F6 |
| Stop Debugging | Shift+F5 |
| Step Into | F11 |
| Step Over (runs a `jsr` as one step) | F10 |
| Step Out (runs to the end of the current subroutine) | Shift+F11 |
| Toggle Breakpoint on the current line | F9 |

Click in the gutter left of the line numbers to set or clear a breakpoint. Kick Assembler's own `.break` and `.watch` directives in your source work too.

A breakpoint on a line that calls a macro, such as `title_show()`, stops where that call's code starts. When it stops, the editor shows the macro's own lines, because that is where the code comes from.

In a [KickStudio BASIC](kickstudio-basic.md) program, breakpoints go on BASIC lines, and Step Into and Step Over run to the next BASIC line. Step Over runs a `GOSUB` as one step.

When the program stops, the current line is highlighted, and the **Registers** and **Memory Viewer** tabs update.

## Registers

Shows PC, A, X, Y, SP and the flags at each stop.

## Memory Viewer

Type an address and press Enter (or Go): hex such as `$0400` or `0400`, decimal such as `#1024`, or a label from your program such as `hero` or `title_screen`.

## Memory Map

After each build the **Memory Map** tab shows every block of your program (from Kick's `-showmem`) as a bar and a list. It warns when blocks overlap in the same segment, or in segments that go into the same output (such as `.file [name="game.prg", segments="Code,Pictures"]`), and when a block sits in a special area: zero page and stack ($0000-$01ff), the default screen ($0400-$07ff), BASIC ROM ($a000-$bfff), I/O and character ROM ($d000-$dfff) or KERNAL ROM ($e000-$ffff). RAM is there under all of them, so these are warnings, not errors: they only matter while that ROM, I/O or screen is in use. Overlaps between segments with separate outputs are normal for overlays, which load over each other, so they are only counted in one line at the end of the list.
