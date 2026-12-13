# Sound player in your code

When a project has a song or a sound effects bank, every build writes `build/gen/sound.asm`: the KickStudio sound player (about 1.4 KB of code, at most about 2,200 cycles a frame) with all music and effects. `assets.asm` imports it.

## Routines

| Routine | How to call it |
| --- | --- |
| `sound_init` | `jsr sound_init` once at the start. Silences the SID and resets the player |
| `sound_play` | `jsr sound_play` once per frame, from your raster interrupt |
| `music_start` | `lda #SUBTUNE_MAIN` / `jsr music_start`: starts a tune from the top |
| `music_stop` | `jsr music_stop`: releases the music's notes. Sound effects carry on |
| `sfx_play` | `lda #SFX_SHOOT` / `jsr sfx_play`: starts an effect on the next `sound_play` |

All of them change A, X and Y. Save X and Y first if your code keeps loop counters in them. `music_start` and `sfx_play` are safe to call while the interrupt plays.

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

An effect takes its voice from the music, plays for its length, then gives the voice back. A new effect only cuts off a playing one on the same voice if its priority is the same or higher.

## PAL and NTSC

NTSC machines run 60 frames a second and have a different clock, so notes need another table. With the song's **Timing** on **Auto**, `sound_init` checks the machine (PAL has 312 raster lines, NTSC 263) and picks the table. Music tempo follows the frame rate, so it plays about 20% faster on NTSC. To keep the PAL tempo, skip every sixth `sound_play` on NTSC (the sample game in `examples/sample-game` does this):

```
irq:    asl $d019
        lda ntsc            // 1 on NTSC: your own check, like sound_init's
        beq play
        inc count
        lda count
        cmp #6
        bcc play
        lda #0
        sta count
        jmp $ea81           // skip this frame
play:   jsr sound_play
        jmp $ea81
```

The in-app preview runs a C# twin of this same 6502 player, writing the same SID registers every frame, so what you hear in KickStudio is what the C64 plays.
