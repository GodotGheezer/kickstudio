# KickStudio design: a C64 game IDE built on Kick Assembler

Design document, 12 Dec 2026, updated 18 Dec 2026 to match 0.9.0-beta.1. The live, editable version is a Claude Doc; this is a snapshot. Where the design and the code differ, the user help in `src/KickStudio.App/Help` describes what KickStudio does today.

## Summary and goals

Build a cross-platform desktop IDE (named **KickStudio**) where a C64 game's code and every asset live in one project, and one keypress assembles with Kick Assembler and runs the result in VICE with source-level debugging. The editors save open, documented formats and export to the raw byte layouts the C64 actually uses, so the generated `.asm` includes are plain Kick Assembler that builds without the IDE.

Goals:

- **Code first.** Full Kick Assembler 5.x language support: every directive, preprocessor command, script function, illegal opcode and pseudo-command highlighted and completed (documentation on hover is planned).
- **Assets as source.** Sprites, charsets, tile maps, bitmaps, SID instruments and songs are edited inside the IDE and become assembler data automatically on build.
- **Real hardware rules.** Every editor enforces real VIC-II and SID limits (colour clash per cell, sprite width, multicolour pairs, 3 voices) and shows the memory cost live.
- **Tight loop.** Edit, build, run in VICE, hit a breakpoint and see your source line, in under two seconds for a typical game.

Non-goals for v1: a C compiler front end (KickC or cc65), disk mastering beyond a basic D64 writer, and C128 or VIC-20 targets. (Cartridge output was first a non-goal, but 0.9.0-beta.1 already builds CRT images: normal 8K/16K, Ultimax, Ocean, Magic Desk and EasyFlash.)

## Platform and tech stack

Recommendation: a **desktop app in C# on .NET 10 with Avalonia UI**, all open source (MIT), running on Windows, macOS and Linux. Modern .NET is the open-source successor to Mono, so it fits the open-source preference while staying fast enough for real-time pixel editors and SID emulation. Kick Assembler (a Java jar) and VICE (a native program) run as child processes, which a desktop app controls directly.

| Layer | Choice | Why |
| --- | --- | --- |
| Runtime | .NET 10 (LTS), C# | Open source, cross-platform, compiled speed for editors and emulation; one self-contained installer per OS |
| UI | Avalonia 12 (Fluent theme), with fixed panels rather than a docking library | Open-source WPF-style UI that runs on all three desktops; hardware-accelerated canvases for pixel editors |
| Code editor | AvaloniaEdit + TextMateSharp | Open-source editor control with TextMate grammars, folding, code completion popups and margin markers |
| Language service | KickAss language service in C# (in-process, background thread) | Highlighting data and completion without a build (hover and navigation are planned); could later be wrapped as an LSP server for VS Code users |
| Assembler | Kick Assembler 5.x jar + bundled JRE (Eclipse Temurin 21) | Users do not need to install Java; jar path can be overridden |
| Emulator | VICE 3.x (x64sc) over the binary monitor protocol | Accurate, free, scriptable; user-supplied or downloaded on first run |
| In-app audio | A managed SID emulator (cycle-stepped oscillators and envelopes, state-variable filter) in KickStudio.Core, output through SDL2's audio queue (native SDL2 from `Ultz.Native.SDL`) | SID preview in the sound and music editors without starting VICE or building a native wrapper; reSID can replace it later if a more exact filter is wanted |
| In-app video | Own VIC-II preview renderer in C#, drawn with Avalonia's own drawing API | Instant preview of charset, sprite and bitmap modes; VICE stays the source of truth at run time |
| Project files | JSON (assets) + plain `.asm` (code) in a git-friendly folder | Diffable, scriptable, no lock-in |
| Scripting (later) | Python plug-ins via pythonnet | Lets users write custom converters and exporters in Python without the core being Python |

Alternative considered: **Python with PySide6 (Qt)**. It is quicker to prototype and Qt is excellent, but real-time sprite painting, a 50 Hz VIC-II preview and SID playback would push the hot paths into C extensions, and shipping a Python desktop app to three OSes is harder than a self-contained .NET build. Python still gets a role as the plug-in language. Classic **Mono + WinForms** (the stack the existing C64 Studio uses) is Windows-first and dated on macOS and Linux, so Avalonia on .NET is the better open-source choice.

Licensing note: reSID and VICE are GPL. The IDE is licensed GPL, so reSID could link in directly if it ever replaces the managed SID emulator, with no separate helper process. VICE always runs as a separate program, so it does not affect the IDE's licence.

## Architecture

```mermaid
flowchart TB
  subgraph App["KickStudio desktop app (.NET 10 + Avalonia)"]
    CE["Code editor<br/>AvaloniaEdit, TextMate grammar"]
    AE["Asset editors<br/>sprites, chars, maps, screens,<br/>bitmaps, sounds, music"]
    DV["Debugger views<br/>registers, memory, VIC-II/SID inspectors"]
    LS["Language service"]
    AP["Asset pipeline<br/>JSON to .bin + .asm"]
    BR["Build runner<br/>warm JVM, asminfo"]
    VC["VICE client<br/>binary monitor over TCP"]
    CE --> LS
    AE --> AP
    AP --> BR
    DV <--> VC
  end
  PF[("Project folder")]
  KA["Kick Assembler 5.x<br/>(Java jar, bundled JRE)"]
  VI["VICE x64sc<br/>(-binarymonitor)"]
  AP <--> PF
  BR <--> KA
  VC <--> VI
```

Everything the user touches runs inside one .NET process; Kick Assembler and VICE stay separate programs, so either can be upgraded or swapped without rebuilding the IDE. The build runner feeds errors and the debug map back to the code editor and the VICE client.

## Code editor and Kick Assembler integration

The editor understands Kick Assembler in two layers: a fast built-in language service for every keystroke, and Kick Assembler itself for the truth on every save.

### Highlighting: token classes

The TextMate grammar (loaded by TextMateSharp) is generated at run time by `KickAssGrammar.cs` from the keyword lists in `KickAssLanguage.cs`, so every keyword lives in one place and a new Kick release means updating that list.

| Token class | Examples | Colour role |
| --- | --- | --- |
| 6502 mnemonics | `lda`, `sta`, `jsr`, `bne` | keyword |
| Illegal opcodes | `lax`, `sax`, `dcp`, `isc`, `slo`, `anc`, `sbx` | keyword, distinct tint (toggle warnings per project) |
| DTV / 65C02 opcodes | `bra`, `sac`, `sir` (when `.cpu` selects them) | keyword, distinct tint |
| Directives | `.byte` `.word` `.text` `.fill` `.fillword` `.align` `.pc` `*=` `.import` `.var` `.const` `.eval` `.enum` `.label` `.namespace` `.filenamespace` `.segment` `.segmentdef` `.segmentout` `.file` `.disk` `.plugin` `.encoding` `.cpu` `.zp` `.watch` `.break` `.print` `.printnow` `.error` `.errorif` `.assert` `.asserterror` `.return` `.struct` `.define` `.function` `.macro` `.pseudocommand` `.for` `.while` `.if` `.else` `.lohifill` `.modify` `.pseudopc` `.memblock` | directive |
| Preprocessor | `#import` `#importif` `#importonce` `#define` `#undef` `#if` `#elif` `#else` `#endif` | preprocessor |
| Script functions | `LoadBinary` `LoadSid` `LoadPicture` `createFile` `Hashtable` `List` `Vector` `Matrix` `sin` `cos` `round` `toIntString` `getPath` `cmdLineVars` | builtin function |
| Constants | `BLACK`…`LIGHT_GRAY`, `PI`, `E`, `AT_ABSOLUTE`… | builtin constant |
| Labels | `loop:`, `!:`, `!+`, `!-`, `.label name = $d020`, scoped `ns.label` | label (definition vs reference styled differently) |
| Numbers | `$ff`, `%1010`, `#<addr`, `#>addr`, `'a'` | number, hi/lo operators marked |
| Comments | `//`, `/* */` | comment |

The full keyword list in `KickAssLanguage.cs` was taken from the reference appendix of the 5.25 manual in Phase 1; the table above is a summary.

### Language service (no build needed)

Completion, including the names assets generate, is built. Hover, navigation and inline hints are planned and not built yet.

- Completion for mnemonics with the addressing modes each one allows, directives with snippets, labels in scope (including namespaces and `!` local labels), macro and pseudo-command parameters, and C64 registers (`$d020 // border colour` style names).
- Hover: opcode cycles and flags affected, directive syntax, register meaning, and a label's resolved address from the last build.
- Go to definition and find references across `#import` files; outline of labels, macros, functions and segments.
- Inline hints: cycle count per line and per selected block, and a page-crossing warning for branches and indexed reads (uses last build's addresses).

### Build and error mapping

The IDE runs Kick Assembler as a child process with a fixed flag set and parses its machine-readable outputs instead of scraping console text:

```
java -jar KickAss.jar main.asm -odir build -o build/game.prg
     -asminfo all -asminfofile build/asminfo.txt
     -debugdump -vicesymbols -bytedumpfile build/bytedump.txt
     -libdir build/gen -define DEBUG -showmem
```

- `-asminfo` writes errors, syntax ranges and file lists with exact line and column spans, which become editor squiggles and Problems-panel entries. With `-noeval` the same call gives a fast parse-only pass used for live diagnostics while typing (debounced, about 300 ms).
- `-debugdump` gives address-to-source mapping (`.dbg`), used by the debugger to show the current line and set breakpoints by line.
- `-vicesymbols` writes a `.vs` label file VICE loads so its own monitor shows names too.
- `-showmem` output drives a **memory map panel**: each segment and memblock drawn on a 64 KB bar, with overlaps inside one output and collisions with I/O and ROM flagged. Overlaps between segments with separate outputs are only counted, because overlays share addresses by design.
- `.print` output streams to a Build Output panel; `.error`/`.assert` failures appear as errors at their line.

Speed: the JVM start costs about 0.5–1 s per build. To get under the two-second loop target, the IDE keeps one warm JVM running a tiny wrapper that calls Kick Assembler's main class repeatedly (falling back to a fresh process if that misbehaves).

The flags and the asminfo format were confirmed in Phase 1 and are covered by the Kick Assembler integration tests.

## Run and debug with VICE

The IDE starts x64sc with `-binarymonitor` and talks to it over TCP (port 6502 by default in this design) using VICE's [binary monitor protocol](https://vice-emu.sourceforge.io/vice_13.html). Each request is framed with STX, API version 2, a length, a request id and a command byte; VICE also pushes unsolicited events (stopped, resumed, checkpoint hit, CPU JAM).

| IDE feature | VICE command used |
| --- | --- |
| Run / restart | autostart (0xdd) with the built `.prg` or `.d64`; reset (0xcc) |
| Breakpoints from editor gutter | checkpoint set / delete / toggle (0x12, 0x13, 0x15), address looked up from the `.dbg` file |
| Conditional breakpoints, watchpoints | checkpoint with load/store operation + condition set (0x22) |
| Kick `.break` and `.watch` directives | read from the debug dump and installed as checkpoints on launch |
| Step into / over / out | advance instructions (0x71, with step-over flag); execute until return (0x73) |
| Current line highlight | stopped event (0x62) PC mapped back to file and line |
| Registers panel | registers get / set (0x31, 0x32) |
| Memory viewer and live VIC/SID/CIA register views | memory get / set (0x01, 0x02) |
| Screen capture into the bitmap or charset editor | display get (0x84) + palette get (0x91) |
| Save and restore state | dump / undump (0x41, 0x42) |
| Execution trace | CPU history (0x86) |

Debugger views beyond registers and memory: a **VIC-II inspector** (current mode, screen/charset/bitmap addresses decoded from `$d011`, `$d016`, `$d018` and `$dd00`, sprite positions drawn over a screenshot), a **SID inspector** (per-voice frequency, waveform and ADSR decoded live), and a **raster-time bar** showing how many raster lines each tagged routine used (via checkpoints at routine entry and exit).

Hot reload of assets: when an asset changes while the game is paused, the IDE writes only its bytes into VICE memory, so a new sprite frame or charset tweak shows without restarting.

## Asset editors

All graphics editors share one canvas engine: zoom, grid overlays for pixel and 8x8 cell boundaries, the 16-colour palette (Pepto and Colodore presets), undo history, layers where the mode allows them, and a live **clash indicator** that marks any cell using more colours than the hardware can show. Each editor shows its byte size and target address beside the canvas.

| Editor | Modes and hardware rules | Native output | Imports | Exports |
| --- | --- | --- | --- | --- |
| Sprites | Hires 24x21 (1 colour + transparent); multicolour 12x21 double-wide (own colour + 2 shared colours from `$d025`/`$d026`); X/Y expand preview; overlay pairs (hires over multicolour) | 64 bytes per sprite (63 data + 1 pad), 64-byte aligned | PNG/GIF sheets, SpritePad `.spd`, raw `.bin` | `.bin`, generated `.asm` with labels per frame, PNG sheet |
| Charsets | Hires 8x8; multicolour 4x8 (bit 3 of colour RAM enables per cell; `$d021`–`$d023` shared); ECM (64 chars, 4 backgrounds) | 2048 bytes per 256-char set, 2 KB aligned | PNG, CharPad `.ctm`, raw `.bin`, Kick `LoadBinary` sets | `.bin`, `.asm`, per-char attribute table |
| Tiles and maps | Metatiles of NxM chars (2x2, 4x4 common), per-tile colour and collision flags, maps any size, scroll preview | Tile table + map bytes (row-major or column-major), optional RLE | CharPad `.ctm`, Tiled `.tmx` (char layers) | `.bin` per table, `.asm` with sizes and labels |
| Screens (PETSCII) | 40x25 text screens using ROM or custom charset, colour RAM per cell, border and background | 1000 bytes screen + 1000 bytes colour | PETSCII `.c` / `.json`, PNG trace | `.bin`, `.asm`, `.prg` viewer |
| Bitmaps | Hires 320x200 (2 colours per 8x8 cell); multicolour 160x200 (3 per cell + shared background); later FLI | Bitmap 8000 + screen 1000 (+ colour 1000 for multicolour) | PNG/JPG through a converter with palette matching, dithering and clash resolution; Koala `.kla`; Art Studio `.art`; VICE screen grab | Koala, Art Studio, raw parts, `.asm` |
| SID sounds | Instruments and sound effects: waveform (triangle, saw, pulse, noise, combined), ADSR, pulse width, ring mod, sync, filter (11-bit cutoff, resonance, low/band/high pass) driven by per-frame wave, pulse and filter tables | Instrument table bytes for the IDE's player; SFX streams | `.ins` files from the IDE, SID register logs | `.asm` tables, `.prg` test harness |
| Music | Tracker with an order list per voice, patterns, instruments, tempo and speed tables; live playback through the in-app SID; raster-time meter per frame | Player code + song data at a chosen address | Own song format; GoatTracker 2 `.sng` import later | PSID `.sid` (init/play addresses for Kick `LoadSid`), raw player + data `.bin`, `.asm` include |

### Converter rules for bitmaps

Importing a modern image is where most C64 tools fall down, so the converter is a first-class feature. It quantises to the chosen palette, then picks the best colours per 8x8 cell (and the best shared background for multicolour), with ordered or error-diffusion dithering and a manual "lock this cell's colours" brush to fix results by hand. The same engine powers PNG import in the sprite and charset editors.

### Sound and music engine

The IDE ships its own small open-source player written in Kick Assembler, so music and SFX share one instrument format and one runtime. Design targets: a small player (the shipped one is about 1.6 KB of code, at most about 3,000 cycles a frame), one call per frame from the game's raster IRQ, and an SFX channel that temporarily borrows a voice from the music. Because the player is ordinary Kick source in the project, users can read it, change it or replace it with another player and still use the editor's exported data.

File formats owned by the IDE (`.sprites.json`, `.charset.json`, `.map.json`, `.screen.json`, `.bitmap.json`, `.sound.json`, `.song.json`) are JSON with pixel data stored as base64 bytes in the exact C64 layout, so external scripts can read them and git can diff the metadata.

## Project model and asset pipeline

A project is a plain folder; the IDE adds one manifest and a build folder, and nothing else is hidden.

```
mygame/
  kickstudio.json        project manifest: entry file, memory layout, build profiles
  src/main.asm           code (#import "assets.asm"; build/gen is on the library path)
  src/...
  assets/hero.sprites.json
  assets/level1.map.json
  assets/title.bitmap.json
  assets/theme.song.json
  build/gen/             generated .asm + .bin, rewritten every build
  build/game.prg, game.d64, game.dbg, game.vs, asminfo.txt
```

Build steps, run in order on every build:

1. **Export changed assets.** Each asset whose JSON changed since the last build writes its `.bin` and a small `.asm` include into `build/gen/`, for example `hero_sprites: .import binary "hero.sprites.bin"` plus constants such as `.const HERO_FRAMES = 12`.
2. **Place in memory.** The manifest's memory layout assigns each asset to a Kick segment (`.segmentdef Sprites [start=$2000, align=$40]` style). The IDE writes `gen/segments.asm` from it, so moving the charset to a new bank is a drag on the memory map, not a code edit.
3. **Assemble.** Kick Assembler runs with `build/gen` on the library path and the flags from the code editor section.
4. **Check.** The memory map is redrawn from `-showmem`; VIC-II bank rules are checked (sprites, charset and screen must share one 16 KB bank; charsets cannot sit at the ROM charset shadow in banks 0 and 2).
5. **Package.** Write `.prg`, and optionally a `.d64` via Kick's `.disk` directive or the IDE's own writer, and optional Exomizer crunching if the user points to it.

Build profiles in the manifest (Debug, Release) set `-define` symbols, crunching and which VICE options to launch with.

## Roadmap

| Phase | Scope | Gate |
| --- | --- | --- |
| 1. Code loop | Project manifest, code editor with full Kick highlighting and completion; warm-JVM builds, asminfo errors in the editor, Run in VICE, memory map | A sample game builds, runs, and errors land on the right line |
| 2. Debugger | Binary monitor client, gutter breakpoints, `.break` and `.watch`, stepping; registers, memory viewer, source line tracking from the debug dump | Step through the sample game by source line |
| 3. Graphics editors | Sprite, charset, tile map, PETSCII screen and bitmap editors on one canvas; image converter with clash handling; asset pipeline into Kick segments | Every sample-game graphic is made and exported in the IDE |
| 4. Sound and music | Managed SID emulator preview, instrument and SFX editor, the IDE's own Kick player; tracker with order lists and patterns; PSID `.sid` and raw exports | The sample game's music and SFX are made in the IDE |
| 5. Polish and reach | Asset hot reload, VIC-II and SID inspectors, raster-time bar, D64 writer; Python plug-ins, GoatTracker import, signed installers for three OSes | |

Phase 1 alone is already a useful Kick Assembler IDE, so it ships first as a preview and every later phase adds an editor on top. Version 1.0 is Phases 1 to 4, because the built-in tracker is a must. A small open-source sample game grows alongside the IDE and is the test at each gate. Phases 1 to 4 are done and shipped as the public beta 0.9.0-beta.1 (D64 output from Phase 5 shipped early too); 1.0 follows the beta. Phase 5 has no dates yet.

## Open questions

- [x] **Licence:** decided: GPL (3.0 or later) for the whole IDE, so reSID can link in directly if it is ever used.
- [x] **First OS:** decided: Windows first; Linux builds in CI, and macOS builds in the Release workflow.
- [x] **VICE delivery:** decided: do not bundle. On first run, find an existing x64sc, else offer a one-click download of the official Windows build into the app's data folder, with a manual path override.
- [x] **Music priority:** decided: the built-in tracker is required for v1, so v1 ships only after Phase 4.
- [x] **Name:** decided: KickStudio.
- [x] **Repository:** decided: a GitHub repository named kickstudio, now public.

## Sources

- [KickAssembler on C64-Wiki](https://www.c64-wiki.com/wiki/KickAssembler): latest release 5.25 (18 Nov 2022), Java 8+ required, SID and picture import, Java plug-ins
- [VICE manual, binary monitor protocol](https://vice-emu.sourceforge.io/vice_13.html): framing, command codes and events used in the debugger table
- [kickass\_ls](https://github.com/cybersorcerer/kickass_ls): existing open-source Kick Assembler language server, a reference for directive data and diagnostics
- [vscode-kickassembler](https://github.com/tomconte/vscode-kickassembler): existing VS Code extension that runs Kick from the editor
