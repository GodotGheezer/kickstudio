# Contributing to KickStudio

Thanks for helping. Bug reports, fixes, help-page improvements and new features are all welcome.

## Reporting a problem

Open an issue with:

- The version from **Help > About KickStudio > Copy Version**
- What you did, what you expected and what happened
- `crash.log` if KickStudio crashed (the About window shows its folder)
- For a "looks wrong on the C64" bug, the asset file or a small project that shows it, and whether it's PAL or NTSC

## Building and testing

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) (`global.json` pins the version), and Java 8 or newer to run Kick Assembler.

```
dotnet build
dotnet test
dotnet run --project src/KickStudio.App
```

Warnings are errors (`TreatWarningsAsErrors` in `Directory.Build.props`), so a build with a warning fails.

The tests in `tests/KickStudio.Core.Tests` cover the core, and `tests/KickStudio.App.Tests` runs the UI headless. Some tests need real tools and are skipped without them:

- `KICKASS_JAR`: the path to `KickAss.jar`, for the end-to-end build tests
- `VICE_PATH`: the path to `x64sc`, for the debugger test (needs `KICKASS_JAR` too)

CI runs `dotnet build -c Release` and `dotnet test -c Release` on Windows and Linux for every pull request and every push to `main`. macOS is tested only by the Release workflow.

## Where things go

- `src/KickStudio.Core`: everything that doesn't need a window (the project model, asset models and exporters, the sound player and SID emulator, Kick Assembler and VICE integration). Put new logic here so it can be tested.
- `src/KickStudio.App`: the Avalonia app: windows, editors and canvases.
- `src/KickStudio.App/Help`: the user help, one Markdown page per feature. It's shown in the app with F1 and reads on GitHub too.
- `docs/design.md`: the design and roadmap. `docs/formats.md`: the JSON file formats.
- `examples`: the sample projects, in one folder for each language. The tests build them, so keep them working.

## Pull requests

- Keep each pull request to one change, with tests for new behavior.
- When a change affects what users see, update its help page in the same pull request. If it changes what an asset exports, update [Generated labels](src/KickStudio.App/Help/labels.md) too.
- When a change affects a file format, update [docs/formats.md](docs/formats.md) and keep older files loading.
- After editing `src/KickStudio.Core/Resources/KickStudioBuildServer.java`, rebuild its class file as [its README](src/KickStudio.Core/Resources/README.md) explains.

## Releases

See [Releases](README.md#releases) in the README.

## License

KickStudio is GPL-3.0-or-later. Code that it puts into games is also covered by the [Generated Code Exception](LICENSE-EXCEPTION.txt). By contributing you agree that your contribution is licensed the same way, including the exception.
