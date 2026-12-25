# Sound player in your code

When a project has a song or a sound effects bank, every build writes `build/gen/sound.asm`: the KickStudio sound player (about 1.6 KB of code, at most about 3,000 cycles a frame) with all music and effects. `assets.asm` imports it. With several songs, each song's data is in files of its own instead: see [Several songs](#several-songs).

## Routines

| Routine | How to call it |
| --- | --- |
| `sound_init` | `jsr sound_init` once at the start. Silences the SID and resets the player |
| `sound_play` | `jsr sound_play` once per frame, from your raster interrupt |
| `music_start` | `lda #SUBTUNE_MAIN` / `jsr music_start`: starts a tune from the top |
| `music_stop` | `jsr music_stop`: stops the music. Its notes get the shortest release, so a long release doesn't ring on. Sound effects carry on |
| `sfx_play` | `lda #SFX_SHOOT` / `jsr sfx_play`: the next `sound_play` gates its voice off, and the one after starts the effect |
| `sfx_hold` | `lda #SFX_HUM` / `jsr sfx_hold`: starts the effect and keeps it sounding until `sfx_release`. See [Held effects](#held-effects) |
| `sfx_release` | `lda #SFX_HUM` / `jsr sfx_release`: lets the held effect go, so it fades out with its release. Does nothing if that effect isn't held |

All of them change A, X and Y. Save X and Y first if your code keeps loop counters in them. `music_start`, `sfx_play`, `sfx_hold` and `sfx_release` are safe to call while the interrupt plays.

## Constants

| Label | Meaning |
| --- | --- |
| `SFX_name` | Number of each sound effect, from its name (such as `SFX_SHOOT`), across all banks |
| `SUBTUNE_name` | Number of each tune in the song (such as `SUBTUNE_MAIN`) |
| `SOUND_SFX_COUNT` | Number of effects |
| `SOUND_SUBTUNES` | Number of tunes |
| `kp_ptr` | The two zero-page bytes the player uses ($fb/$fc) |

The player uses zero page $fb and $fc. Don't use them in code that can run while `sound_play` does.

## Example

```
        sei
        jsr sound_init
        lda #SUBTUNE_MAIN
        jsr music_start
        lda #<irq
        sta $0314
        lda #>irq
        sta $0315
        lda #$7f
        sta $dc0d           // stop CIA interrupts
        lda #$01
        sta $d01a           // raster interrupt on
        lda #$f8
        sta $d012
        lda $d011
        and #$7f
        sta $d011
        cli
        jmp *

irq:    asl $d019           // acknowledge
        jsr sound_play
        jmp $ea81
```

Play an effect from your game code:

```
        lda #SFX_SHOOT
        jsr sfx_play
```

An effect takes its voice from the music, plays for its length, then gives the voice back. The music stays silent on that voice until its next note, so the note the effect interrupted doesn't start again halfway through. Before it starts, the voice gets one frame of gate off with attack, decay, sustain and release at 0, so the note that was playing stops cleanly and the effect's attack always starts from silence (a hard restart, the same one the music does before its notes). A new effect only cuts off a playing one on the same voice if its priority is the same or higher.

## Held effects

`sfx_play` effects end after their length. For a sound that lasts as long as something happens in the game, such as an engine, a lift or a siren, hold the effect instead:

```
        lda #SFX_HUM
        jsr sfx_hold        // when the lift starts

        lda #SFX_HUM
        jsr sfx_release     // when it stops
```

The attack fades the sound in, it stays at the sustain level while it is held, and the release fades it out. Any effect can be held; see [Sound effects editor](sound-effects.md#held-effects) for the settings that suit one.

- Calling `sfx_hold` again for the effect that is held changes nothing, so you can call it every frame while the lift moves.
- If another effect takes the voice, the held one comes back when that effect ends, unless you released it in the meantime.
- If the voice is busy with an effect of the same or a higher priority when you call `sfx_hold`, the held effect starts when that one ends.
- Holding it again while it is still fading out swells it back up from where it is, without a gap.
- Each voice holds one effect. Holding another on the same voice lets the first one go.
- `music_start` and `music_stop` leave held effects alone. `sound_init` drops them.

## Several songs

Tunes in one song are all in memory. To keep only the music you need there, make a song for each part of the game (**File > New Song**) and load them from disk. As soon as a project has two songs, the build changes:

- `sound.asm` has the player, every sound effect and the constants for all songs, but no music. `assets.asm` still imports it.
- Each song, such as `assets/boss.song.json`, gets an include `build/gen/boss.song.asm` and a program file `build/gen/boss.prg`. `assets.asm` does not import them, so a song takes memory only where you put it.
- Tune numbers have the song's name in them: `SUBTUNE_MAIN` becomes `SUBTUNE_MUSIC_MAIN` for `music.song.json`.
- `music_select` chooses the song that `music_start` plays: call it with the low byte of the song's address in A and the high byte in X.

For a song that stays in memory, import its include where the data should go:

```
        lda #<song_title
        ldx #>song_title
        jsr music_select
        lda #SUBTUNE_TITLE_MAIN
        jsr music_start

#import "title.song.asm"
```

For a song on disk:

1. Set the song's **Address** in the tracker, such as `$8000`. Songs that replace each other can have the same address.
2. In **Build > Project Options**, choose D64 for a profile on the **Output** page and add `build/gen/boss.prg` to **Extra files**, or build and press **Add to Disk** next to the warning in **Problems**. It is called `BOSS` on the disk.
3. Stop the music, load the file, and start it:

```
#import "hardware.asm"

load_boss:
        jsr music_stop
        lda #boss_name_end - boss_name
        ldx #<boss_name
        ldy #>boss_name
        jsr KERNAL_SETNAM
        lda #1
        ldx #8                      // drive
        ldy #1                      // load to the address in the file
        jsr KERNAL_SETLFS
        lda #0
        jsr KERNAL_LOAD
        bcs load_failed
        lda #<SONG_BOSS_ADDRESS
        ldx #>SONG_BOSS_ADDRESS
        jsr music_select
        lda #SUBTUNE_BOSS_MAIN
        jsr music_start
load_failed:
        rts

.encoding "petscii_upper"
boss_name: .text "BOSS"
boss_name_end:
```

- Always call `music_stop` before you load over a song that is playing.
- `music_start` reads the song's data afresh each time. If all your songs load to the same address, call `music_select` once and `music_start` plays whichever was loaded last.
- The data works at any address, so you can also load it somewhere else (secondary address 0 and the address in X and Y), or use a fast loader. The `.prg` of a song without an address loads to `$c000`.
- To reserve memory for any of the songs, use `SOUND_MAX_SONG_SIZE`.
- `music_start` does nothing until you call `music_select`. `sound_init` keeps the selected song.
- `music_start` copies the song's instruments into the player, so it takes longer than with one song: about 7,000 cycles for a small song and 26,000 (more than a frame) for a very big one. Interrupts stay on while it copies.
- The player's code is about 250 bytes bigger, and it has room for the instruments of the largest song. `sound_play` takes the same time.
- Rebuild the disk when you change a song or the effects: the files must come from the same build as the player.
- Renaming a song changes its labels and files. **Rename and Update** changes them in your code, but not the name you load it by from disk.
- To put the player at a fixed address, set `*` and import `sound.asm` there, before `assets.asm`.

## PAL and NTSC

NTSC machines run 60 frames a second and have a different clock, so notes need another table. With the song's **Timing** on **Auto**, `sound_init` checks the machine (PAL has 312 raster lines, NTSC 263) and picks the table. With **PAL tempo on NTSC** (in the tracker, on by default), `sound_play` does nothing on every sixth call on an NTSC machine, so music and effects keep the speed you hear in KickStudio at 60 frames a second. Keep calling it every frame as usual. Turn the option off and everything plays about 20% faster on NTSC. It needs Timing on Auto (to detect the machine) or NTSC; with Timing on PAL the player assumes a PAL machine.

The in-app preview runs a C# twin of this same 6502 player, writing the same SID registers every frame, so what you hear in KickStudio is what the C64 plays.
