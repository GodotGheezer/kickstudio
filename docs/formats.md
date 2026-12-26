# KickStudio file formats

KickStudio saves projects and assets as JSON, so scripts can read and write them and git can diff them. This page describes every field. The C# models in `src/KickStudio.Core` are the reference: `Projects/ProjectManifest.cs`, `Projects/TargetSettings.cs`, `Assets/*.cs` and `Sound/SoundModel.cs`.

## Common rules

- Property names are camelCase, such as `backgroundColor`.
- Enum values are camelCase strings, such as `"multicolor"` or `"columnMajor"`. Flag enums (SID waveforms and filters) join their values with a comma, such as `"triangle, pulse"`.
- Comments (`//` and `/* */`) and trailing commas are allowed when reading. KickStudio doesn't write them, so they are lost when it saves the file.
- Fields left out take their default value. Empty optional values are left out when KickStudio writes the file.
- Every file has `formatVersion`, which is `1` for now.
- Colours are C64 colour numbers, 0 to 15.
- An `address` is a string such as `"$2000"` (hex) or `"#8192"` (decimal). Left out or empty means the data goes where `assets.asm` is imported, aligned as the VIC-II needs.
- Byte data is stored in one of two ways. Large binary blocks, marked **base64** below, are written as base64 strings. Smaller arrays, marked **numbers** below, are written as lists of numbers. Both kinds read either form.

## Project manifest: `kickstudio.json`

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `formatVersion` | number | `1` | |
| `name` | string | `"game"` | Project name |
| `entry` | string | `"src/main.asm"` | Entry source file, relative to the project folder. Its extension picks the language: `.bas` is BASIC V2, `.ksb` is KickStudio BASIC, anything else is Kick Assembler |
| `outputDirectory` | string | `"build"` | Build output folder |
| `outputName` | string | `"game"` | Output file name without extension |
| `libraryDirectories` | string[] | `[]` | Extra folders searched by `#import` |
| `target` | object | | Output and machine settings, see below |
| `activeProfile` | string | `"Debug"` | Name of the profile used to build |
| `profiles` | object | Debug and Release | Profile name to profile, see below |

A **profile** has `defines` (symbols passed with `-define`), `kickArguments` (extra Kick Assembler arguments) and `viceArguments` (extra VICE arguments, added after the machine's own). Each is a list of strings. Two optional fields override the `target` for that profile: `format` and `cartridge`, with the same values as below. Left out, the profile uses the `target`'s. Project Options writes a `format` for every profile, and copies the active profile's into `target`.

**`target`**:

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `format` | `"prg"`, `"d64"`, `"crt"` | `"prg"` | What the build makes |
| `diskName` | string | empty (the project name) | D64 directory header name, up to 16 characters |
| `diskId` | string | `"ks"` | Two-character disk ID |
| `diskFiles` | string[] | `[]` | Extra files to write to the disk after the program |
| `cartridge` | `"normal8K"`, `"normal16K"`, `"ultimax"`, `"ocean"`, `"magicDesk"`, `"easyFlash"` | `"normal8K"` | Cartridge type for CRT output |
| `cartridgeName` | string | empty (the project name) | Name in the cartridge header |
| `machine` | `"pal"`, `"pal-c64c"`, `"pal-old"`, `"ntsc"`, `"ntsc-c64c"`, `"ntsc-old"`, `"drean"`, or empty | empty | C64 model for VICE. Empty keeps VICE's own setting |
| `sid` | `"6581"`, `"8580"`, or empty | empty | SID chip. Empty uses the machine's own |
| `reuSizeKb` | 0, 128, 256, 512, 1024, 2048, 4096, 8192, 16384 | `0` | REU size in KB, 0 for none |

## Sprite sheet: `*.sprites.json`

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `backgroundColor` | colour | `6` | Background in the editor's preview only |
| `multiColor1`, `multiColor2` | colour | `11`, `15` | Shared multicolours, $d025 and $d026 |
| `address` | address | automatic | Where the sprite data goes (64-byte aligned) |
| `sprites` | sprite[] | `[]` | |
| `animations` | animation[] | `[]` | |
| `objects` | object[] | `[]` | |

A **sprite** has `name`, `multicolor` (boolean), `color` (its own colour, $d027 and up) and `data`: 63 bytes in base64, 3 bytes per row and 21 rows, as the VIC-II reads them.

An **animation** has `name`, `frames` (a list of sprite indexes) and `fps` (the preview's speed, default 8).

An **object** has `name`, `columns` and `rows` (1 to 4 each), and `layers` (1 to 4, front layer first). A **layer** has `sprites` (sprite indexes, columns x rows, row by row) and `offsetX` and `offsetY` in hires pixels.

## Charset: `*.charset.json`

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `mode` | `"hires"`, `"multicolor"`, `"ecm"` | `"hires"` | |
| `backgroundColor` | colour | `6` | $d021 |
| `multiColor1`, `multiColor2` | colour | `11`, `12` | $d022 and $d023 (multicolour, or ECM backgrounds 1 and 2) |
| `background3` | colour | `15` | $d024 (ECM background 3) |
| `address` | address | automatic | 2 KB aligned |
| `data` | base64 | 2048 zero bytes | 8 bytes per char |
| `colors` | numbers | 256 x `14` | Colour RAM value per char. In multicolour mode, 8 to 15 makes the char multicolour |

## Tile map: `*.map.json`

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `charset` | string | empty (ROM font) | Charset file, relative to this file, such as `"font.charset.json"` |
| `tileWidth`, `tileHeight` | number | `2`, `2` | Tile size in chars, 1 to 8 |
| `colorMode` | `"charset"`, `"cell"` | `"charset"` | Colours from each char's charset colour, or from `colors` in each tile |
| `layout` | `"cellMajor"`, `"tileMajor"` | `"cellMajor"` | Exported tile table: one table per cell, or each tile's cells together |
| `order` | `"rowMajor"`, `"columnMajor"` | `"rowMajor"` | Exported map bytes: by rows or by columns |
| `address` | address | automatic | |
| `tiles` | tile[] | `[]` | Up to 256 |
| `mapWidth`, `mapHeight` | number | `20`, `12` | Map size in tiles, up to 1024 each and 65,536 tiles in all |
| `map` | numbers | | Tile numbers, always row by row in the file, whatever `order` says |

A **tile** has `chars` (screen codes, numbers, row by row; in ECM the top 2 bits pick the background), `colors` (colour RAM values, numbers, used when `colorMode` is `"cell"`) and `flags` (one byte for the game).

## PETSCII screen: `*.screen.json`

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `charset` | string | empty | Charset file, relative to this file. Empty uses the ROM font |
| `romFont` | `"upper"`, `"lower"` | `"upper"` | ROM font when `charset` is empty |
| `borderColor`, `backgroundColor` | colour | `14`, `6` | $d020 and $d021 |
| `address` | address | automatic | |
| `width`, `height` | number | `40`, `25` | Size in chars, up to 256 each |
| `chars` | numbers | | Screen codes, row by row |
| `colors` | numbers | | Colour RAM values, row by row |

## Bitmap: `*.bitmap.json`

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `mode` | `"hires"`, `"multicolor"`, `"fli"`, `"afli"` | `"multicolor"` | |
| `borderColor` | colour | `0` | $d020 |
| `backgroundColor` | colour | `0` | $d021, the shared background of multicolour modes |
| `address` | `"$2000"`, `"$6000"`, `"$a000"`, `"$e000"` | `"$6000"` | Where the bitmap goes. FLI and AFLI always use VIC bank 1 |
| `timing` | `"auto"`, `"pal"`, `"ntsc"` | `"auto"` | FLI and AFLI: the machine the display code is timed for |
| `bitmap` | base64 | 8000 bytes | 8 bytes per cell, cells row by row |
| `screen` | base64 | 1000 bytes | Screen RAM. Hires: colour of bit 1 in the high nibble, bit 0 in the low. Multicolour: bit pair 01 in the high nibble, 10 in the low |
| `colorRam` | base64 | 1000 bytes | Colour RAM: multicolour bit pair 11 (low nibble) |
| `fliScreens` | base64 | left out | FLI and AFLI: 8 screens of 1000 bytes; screen n holds the colours of line n of every cell |

## Sound effects: `*.sound.json`

A bank has `effects`, a list of effects. An **effect** has:

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `name` | string | `"sfx"` | Gives the `SFX_NAME` label |
| `instrument` | instrument | | See below |
| `note` | number | `48` | 0 is C-0, 95 is B-7 |
| `voice` | 0 to 2 | `2` | SID voice it borrows (2 is voice 3) |
| `gateFrames` | 1 to 255 | `8` | Frames the gate stays on |
| `lengthFrames` | 1 to 255 | `25` | Frames the effect owns the voice, including release |
| `slide` | -255 to 255 | `0` | Frequency change per frame |
| `priority` | number | `0` | Interrupts only effects with the same or a lower priority |

## Song: `*.song.json`

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `timing` | `"auto"`, `"pal"`, `"ntsc"` | `"auto"` | Note table |
| `keepPalTempo` | boolean | `true` | Skip every sixth frame on NTSC |
| `address` | address | automatic | Where the player and its data go. In a project with several songs, where this song's data goes |
| `title`, `author`, `released` | string | left out | For `.sid` export |
| `instruments` | instrument[] | `[]` | Shared by every tune |
| `patterns` | pattern[] | `[]` | |
| `subtunes` | subtune[] | `[]` | |

A **pattern** has `name` and `rows`. A **row** has `note` (-1 for none, -2 for note off, otherwise 0 to 95), `instrument` (an index, or -1 to keep the voice's instrument), `command` (0 to 15) and `param` (0 to 255). The commands are listed on the [tracker help page](../src/KickStudio.App/Help/tracker.md#commands).

A **subtune** has `name`, `speed` (frames per row at the start, default 6), `orders` (three lists, one per voice, of `{ "pattern": index, "transpose": semitones }`) and `loop` (three order-step indexes to jump back to at the end, or -1 to stop that voice). A tune from the music generator also has a `recipe`, which lets the tracker make one part again to fit the others: `mood`, `key` (0 is C, 11 is B), `scale` and `chords` (one per bar, as scale steps 0 to 6). It doesn't affect how the tune plays, and it's dropped if it isn't valid.

### Song data on the C64

In a project with several songs, the build writes each one as `build/gen/name.prg`: a 2-byte load address, then a block that works at any address. Words are low byte first, and offsets count from the start of the block (after the load address).

| Offset | Size | Meaning |
| --- | --- | --- |
| 0 | 1 | Number of instruments |
| 1 | 1 | Number of wave steps (0 is 256) |
| 2 | 2 | Offset of the pattern offsets' low bytes |
| 4 | 2 | Offset of the pattern offsets' high bytes |
| 6 | 2 | Offset of the tunes: 7 bytes each, the speed and then the offset of each voice's order list |
| 8 | | 17 instrument tables (one byte per instrument each), then 3 wave tables (one byte per step each) |

The player and the song files must come from the same build, because the player has room for the instruments of the largest song.

## Instrument

Used by sound effects and songs.

| Field | Type | Default | Meaning |
| --- | --- | --- | --- |
| `name` | string | `"instrument"` | |
| `attackDecay` | 0 to 255 | `9` | $d405: attack in the high nibble, decay in the low |
| `sustainRelease` | 0 to 255 | `137` | $d406: sustain in the high nibble, release in the low |
| `wave` | step[] | one pulse step | Wave program, one step per frame |
| `waveLoop` | number | `-1` | Step to jump back to after the last one, or -1 to stay on the last step |
| `pulseStart` | 0 to 4095 | `2048` | Pulse width at note start |
| `pulseSpeed` | -127 to 127 | `0` | Added every frame, bouncing between the limits |
| `pulseLow`, `pulseHigh` | 0 to 4095 | `512`, `3584` | Pulse width limits |
| `filter` | `"none"`, or `"lowPass"`, `"bandPass"`, `"highPass"` joined by commas | `"none"` | Filter type. `"lowPass, highPass"` is notch |
| `resonance` | 0 to 15 | `0` | |
| `cutoff` | 0 to 255 | `128` | $d416 at note start |
| `cutoffSpeed` | -127 to 127 | `0` | Added every frame, stopping at 0 and 255 |
| `vibratoDelay` | number | `0` | Frames before vibrato starts |
| `vibratoSpeed` | number | `4` | Frames per half wave |
| `vibratoDepth` | number | `0` | Frequency change per frame; 0 turns vibrato off |

A wave **step** has `wave` (`"none"`, or `"triangle"`, `"saw"`, `"pulse"`, `"noise"`, `"sync"`, `"ring"`, `"test"` joined by commas), `note` (semitones above the played note, or the note itself when `absolute` is true) and `absolute` (boolean, for drums).
