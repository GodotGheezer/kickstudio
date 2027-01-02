# KickStudio

An open-source IDE for making Commodore 64 games, built around [Kick Assembler](http://theweb.dk/KickAssembler/).

KickStudio keeps a game's code and all of its assets in one project folder. One keypress turns sprites, charsets, maps, bitmaps, sounds and music into Kick Assembler data, assembles the game, and runs it in VICE with source-level debugging.

## Status

Phases 1 to 4 (the code loop, the debugger, the graphics editors, and sound and music) are done. The current version is 1.2.0. Each feature has a page in the built-in help (F1), which also reads on GitHub:

| Feature | What you get | Help |
| --- | --- | --- |
| Projects and building | A project folder with a `kickstudio.json` manifest and Debug/Release profiles. Fast builds in a warm Kick Assembler JVM, to a PRG, a D64 disk image or a CRT cartridge (each profile can have its own), with the C64 model, SID chip and REU chosen per project | [Projects](src/KickStudio.App/Help/projects.md) |
| Code editor | Kick Assembler 5.x highlighting and completion, including the names your assets generate, and error checking while you type | [Code editor](src/KickStudio.App/Help/code-editor.md) |
| BASIC V2 | `.bas` programs, tokenized for the C64's own BASIC, with error checking while you type | [BASIC V2](src/KickStudio.App/Help/basic-v2.md) |
| KickStudio BASIC | `.ksb` programs: BASIC with fast number types, labels, blocks, several source files and assembly code inside, maps that scroll in all directions and change while the game runs, up to 24 sprites, also in front of bitmaps, pictures with text below them, commands of your own, a mouse, subroutines that run at a raster line, parts with code and assets that load from disk or cartridge while the game runs, saved games on a disk or an EasyFlash, converted to Kick Assembler source and debugged by BASIC line | [KickStudio BASIC](src/KickStudio.App/Help/kickstudio-basic.md) |
| Debugger | Run in VICE (F5) with breakpoints, `.break` and `.watch`, stepping, registers, a memory viewer and a memory map | [Debugging](src/KickStudio.App/Help/debugging.md) |
| Sprites | Hires and multicolor sprites, animations, big and layered objects, PNG import, and a multiplexer for 24 sprites | [Sprites](src/KickStudio.App/Help/sprites.md) |
| Charsets | Hires, multicolor and ECM charsets, with ROM font, `.bin` and PNG import | [Charsets](src/KickStudio.App/Help/charsets.md) |
| Tile maps | Metatiles of up to 8x8 chars with flags, maps up to 1024 tiles wide, and a draw macro | [Tile maps](src/KickStudio.App/Help/tilemaps.md) |
| PETSCII screens | Screens in the ROM fonts or a project charset, with drawing and text tools, and a show macro | [Screens](src/KickStudio.App/Help/screens.md) |
| Bitmaps | Hires, multicolor, FLI and AFLI pictures, a picture converter with dithering, and Koala and Art Studio files | [Bitmaps](src/KickStudio.App/Help/bitmaps.md) |
| Sound effects and music | An effects editor and a three-voice tracker, both with generators for new sounds and tunes, played through a built-in SID emulator, with WAV and `.sid` export | [Sound effects](src/KickStudio.App/Help/sound-effects.md), [Tracker](src/KickStudio.App/Help/tracker.md) |
| Sound player | A 6502 player (about 1.6 KB) for your game's music and effects, on PAL and NTSC | [Sound player](src/KickStudio.App/Help/sound-player.md) |
| Generated code | Every asset becomes Kick Assembler data with labels and macros on each build, and `hardware.asm` names the C64's registers | [Assets](src/KickStudio.App/Help/assets.md), [Labels](src/KickStudio.App/Help/labels.md) |

Eight samples in `examples` show it all working together, sorted by language. All of them run on PAL and NTSC.

In `examples/kick-assembler`:

- `sample-game`: Nebula Guard, a one-screen shooter
- `scroll-sample`: Cave Runner, a sideways scroller on a D64
- `sprite-swarm`: Swarm, 24 sprites with the multiplexer

In `examples/kickstudio-basic`:

- `alien-dodge`: Alien Dodge, a small game
- `coin-hills`: Coin Hills, a scrolling game
- `lighthouse`: Lighthouse, a text adventure with pictures and saved games
- `moon-cargo`: Moon Cargo, a flying game with a program in six files
- `helix`: Helix, 14 sprites, raster bars and music

See [docs/design.md](docs/design.md) for the full design and roadmap.

## Getting started

Download the latest build from the repository's **Releases** page: a zip for Windows (x64), zips for macOS (Apple Silicon or Intel) and a tar.gz for Linux (x64). Each package includes Java, the samples and a `README.txt` for the first start. The builds aren't code-signed yet, so Windows SmartScreen and macOS Gatekeeper warn the first time; the read-me says how to get past that.

You also need:

- [Kick Assembler](http://theweb.dk/KickAssembler/) `KickAss.jar` (set its path in Tools > Settings)
- VICE: on Windows, KickStudio can download it from Tools > Settings; on macOS and Linux, install it yourself (for example `brew install vice` or `sudo apt install vice`)

Then File > Open Project, pick `kickstudio.json` in one of the samples' folders, such as `examples/kick-assembler/sample-game`, and press F5.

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

To publish a release, open **Actions > Release > Run workflow** on `main`. It releases the version in `Directory.Build.props`, or the one you type in, and tags the commit as `v<version>`. Pushing a tag such as `v1.0.0` does the same. Either way, `docs/releases/<version>.md` must exist; it becomes the release notes. The workflow runs the tests, builds Windows (x64), macOS (Apple Silicon and Intel, as an app bundle) and Linux (x64) packages with a Java runtime and the samples (the runtime's version and checksums are fixed in `.github/scripts/bundle-jre.sh`), and publishes them as a GitHub release with `SHA256SUMS.txt`. A version with a hyphen (`1.1.0-beta.1`) makes a pre-release. If GitHub has no macOS runners free, untick **Build macOS packages** to release Windows and Linux only. Builds are not code-signed or notarized yet; the macOS app has an ad-hoc signature so it runs on Apple Silicon. **Help > About KickStudio** shows the version and commit.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for how to build, test and send changes.

## License

GPL-3.0-or-later. See [LICENSE](LICENSE).

**Your games are yours.** Code that KickStudio puts into a game, such as the sound player, has an [exception](LICENSE-EXCEPTION.txt): you may release the game under any license, open or closed, free or paid.

The release packages include other open-source software, such as Avalonia, SDL and Java. Its licenses are in [docs/releases/licenses](docs/releases/licenses/README.txt), which each package carries as its `licenses` folder. When you add or update a package reference, update that folder too.
