# KickStudio

An open-source IDE for making Commodore 64 games, built around [Kick Assembler](http://theweb.dk/KickAssembler/).

KickStudio keeps a game's code and all of its assets in one project folder. One keypress turns sprites, charsets, maps, bitmaps, sounds and music into Kick Assembler data, assembles the game, and runs it in VICE with source-level debugging.

## Planned features

- Full Kick Assembler 5.x highlighting, completion and hover help (directives, preprocessor, script functions, illegal opcodes)
- Build errors mapped to the exact line and column, plus a live memory map
- Debugging in VICE through its binary monitor: breakpoints, stepping, registers, memory, VIC-II and SID inspectors
- Editors for sprites, charsets, tile maps, PETSCII screens, bitmaps (hires and multicolour), SID instruments and SFX, and a music tracker
- Exports to the formats the C64 actually uses, as plain `.bin` and `.asm` includes that build without the IDE

## Tech stack

C# on .NET 10, Avalonia UI, AvaloniaEdit, reSID for in-app sound preview, Kick Assembler (bundled JRE) and VICE as external processes.

## Status

Design phase. See [docs/design.md](docs/design.md) for the architecture, editor specs and roadmap.

## Licence

GPL-3.0-or-later. See [LICENSE](LICENSE).
