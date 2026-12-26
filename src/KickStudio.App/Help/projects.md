# Projects and building

## The project folder

A project is a folder with a `kickstudio.json` manifest. New projects look like this:

| Path | What it is |
| --- | --- |
| `kickstudio.json` | Project settings: entry file, output, profiles, target |
| `src/main.asm` | The entry file Kick Assembler starts from |
| `assets/` | Sprite sheets, charsets, maps, screens, bitmaps and sound (any folder works) |
| `build/` | Output: the program, disk or cartridge image, and `build/gen` |
| `build/gen/` | Generated assembly and binaries for every asset. Never edit these: every build rewrites them |

The file list on the left shows the project's files from A to Z under a heading for each folder. Files directly in the project folder come first. Click a `.asm` file to edit it as code, or an asset file to open its editor. **File > New File** (Ctrl+N) adds a source file.

### Renaming and deleting files

Right-click a file in the list for **Rename** (F2) and **Delete** (Delete).

**Rename** keeps the file in its folder and keeps it open. For an asset you type just the name: `player` turns `hero.sprites.json` into `player.sprites.json`. If something uses the file, KickStudio lists it and offers **Rename and Update**:

- Tile maps and PETSCII screens that use a renamed charset point at the new name.
- `#import`, `#importif`, `#include` and `.import` lines that name the file get the new name.
- The labels the file's name gives change in your code: `hero`, `hero_walk_frames` and `HERO_POINTER` become `player`, `player_walk_frames` and `PLAYER_POINTER`. Any of your own labels that start with `hero_` change too. If the rename makes or ends a clash with [an asset of the same name](assets.md#assets-with-the-same-name), the other asset's labels are updated too.
- Sound effects, and the tunes of a project's only song, get their labels from names inside the file, so they keep them. With [several songs](sound-player.md#several-songs), labels have the song's name in them, so they change in your code: `SUBTUNE_BOSS_MAIN`, `SONG_BOSS_ADDRESS` and `song_boss` become `SUBTUNE_DRAGON_MAIN`, `SONG_DRAGON_ADDRESS` and `song_dragon`. Lines that import the song's `boss.song.asm`, and `build/gen/boss.prg` in the disk's **Extra files**, get the new name too. The file name your code gives to `LOAD` is up to you: change `"BOSS"` to `"DRAGON"` yourself.
- Renaming the entry file always updates `kickstudio.json`.

**Just Rename** only renames the file.

**Delete** asks first and warns about anything that still uses the file. On Windows the file goes to the Recycle Bin; on macOS and Linux it is deleted for good. The entry file can't be deleted: rename it, or pick another entry in Project Options.

**File > Open Project** (Ctrl+Shift+O) opens a project: pick its `kickstudio.json`. You can also drop a `kickstudio.json`, or a project folder, onto the window, and **File > Recent Projects** lists the last ten. **File > New Project** asks for an empty folder and creates the project there. KickStudio reopens the last project when it starts.

## Building and running

| Command | Key | What it does |
| --- | --- | --- |
| Build > Build | F7 | Exports assets, assembles, shows errors in Problems and fills the Memory Map |
| Debug > Start Debugging | F5 | Builds, then runs in VICE with the debugger attached |
| Debug > Run Without Debugging | Ctrl+F5 | Builds, then runs in VICE |

Every build first exports all assets to `build/gen` (only files whose content changed are rewritten), then runs Kick Assembler. Kick Assembler stays loaded in a warm Java process between builds, so a small build takes tens of milliseconds.

Errors appear as red squiggles in the code and in the **Problems** tab. Double-click a problem to jump to it. Select problems and press Ctrl+C (or right-click > Copy) to copy them. The **Output** tab shows Kick Assembler's full output, and ends with the file the build made and its profile.

## Profiles

A project has build profiles, Debug and Release to start with. Pick the one builds use in the box above the file list, which also shows what it makes, or in **Build > Profile**. Each profile has:

- **Its own output type**: PRG, D64 or CRT, and for a CRT its cartridge type. Set them on the [Output](#output) page
- **Defines**: symbols for `#if`, separated by spaces, such as `DEBUG CHEATS`
- **Extra Kick Assembler arguments**, such as `-bytedumpfile dump.txt`
- **Extra VICE arguments**, such as `-warp`. These come after the Machine settings, so they win

So one switch can change everything. For example, Debug makes a PRG with `DEBUG` defined, Disk makes a D64, and Cartridge makes a CRT with `CARTRIDGE` defined, so your code can start at `$8000` in that profile only:

```
#if CARTRIDGE
        * = $8000 "Cartridge"   // followed by the CBM80 header
#else
        BasicUpstart2(start)
        * = $0810 "Main"
#endif
```

A switch doesn't build anything: press F7 or F5 afterwards. The status bar then says which file was built with which profile.

Add, remove and edit profiles on the **Profiles** page of Project Options. The profile you edit there is not the one builds use unless **Use this profile for builds** is ticked.

## Project Options

**Build > Project Options** has four pages.

### General

- **Project name**
- **Entry source file**: the file Kick Assembler starts from, relative to the project folder (`src/main.asm` by default). A `.bas` file makes it a [BASIC V2](basic-v2.md) project, and a `.ksb` file a [KickStudio BASIC](kickstudio-basic.md) one
- **Output folder** and **Output name** (without extension)
- **Library folders**: one per line, searched by `#import`. A warning under the list names any entry that is a file or doesn't exist. You can still save it

### Output

**Each profile makes** has a row for each [profile](#profiles). The disk and cartridge settings below it are shared by all profiles, and show when any profile uses them. A profile makes one of:

- **PRG program**: a plain program file
- **D64 disk image**: the program is the first file, so `LOAD"*",8,1` and VICE's autostart load it. Set the disk name and two-character disk ID, and list extra files (one per line, such as `build/level1.prg`) to put on the disk too. When a build writes a `.prg` that isn't in the list, **Problems** shows a warning with an **Add to Disk** button. Build again after you add it. A song gets no warning when your code imports its `.song.asm` or names its `.prg`, such as in `.import`, `LoadBinary`, `prgFiles` or `.disk`
- **CRT cartridge**:
  - **Normal 8K** ($8000) and **Normal 16K** ($8000-$bfff): start your code with `* = $8000` and the CBM80 header
  - **Ultimax** ($e000)
  - **Ocean** (8K banks, up to 512K), **Magic Desk** (8K banks, up to 1M) and **EasyFlash** (16K banks, up to 1M): big banked cartridges come from a raw binary. Write it from your program with `.file [name="...", type="bin", segments="..."]` into `build/`, as the page explains
  - A KickStudio BASIC program can be a Normal 8K, Magic Desk or EasyFlash cartridge, and KickStudio does the rest. See [Cartridges](kickstudio-basic.md#cartridges)

Run and Debug start the image (PRG, D64 or CRT) in VICE.

Build, Run and Debug first close the VICE that KickStudio started, and end debugging, so it can't hold on to the old image. A VICE you started yourself stays open.

### Machine

- **C64 model**: PAL, NTSC, old NTSC, Drean or C64C, passed to VICE as `-model`
- **SID chip**: the machine's own, 6581 (old) or 8580 (new)
- **RAM Expansion Unit (REU)**: none, or 128K up to 16M. Its registers are at $df00

The page shows the exact VICE command line it makes.

### Profiles

See [Profiles](#profiles) above.

## Settings

**Tools > Settings** (Ctrl+,) holds machine-wide settings:

- **Path to KickAss.jar** (required)
- **Java runtime**: leave empty to detect it. Every release package (Windows, macOS and Linux) includes a Java runtime
- **VICE x64sc**: leave empty to detect it, or click **Download VICE** to fetch the official Windows build (its checksum is verified)
