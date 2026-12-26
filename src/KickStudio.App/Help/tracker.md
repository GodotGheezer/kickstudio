# Tracker

Create a song with **File > New Song**. A song (`*.song.json`) holds instruments, patterns and one or more tunes (subtunes), such as title music, in-game music and jingles. Tunes that are in memory together belong in one song. Music that you load from disk as the game needs it goes in songs of its own: see [Several songs](sound-player.md#several-songs).

## How a song is built

- **Patterns** are runs of up to 128 rows for one voice. Any voice can play any pattern.
- **Order lists**: each of the three voices has a list of steps. A step plays a pattern with a **Transpose** (semitones added to every note). **Loop here** marks the step a voice jumps back to at its end; **No loop** stops the voice.
- **Tunes**: each tune has its own three order lists and a starting **Speed** (frames per row: 6 at 50 Hz is 125 BPM with 4 rows per beat). **New tune**, **Delete tune**.
- **Instruments**: shared by all tunes and by nothing else. Click one to type notes with it. The instrument panel is the same as in the [sound effects editor](sound-effects.md).

## Typing notes

A row reads `C-4 01 A20`: note, instrument, command.

The computer keyboard is a piano. The lower row is the current octave, the upper row one octave up:

```
 S D   G H J   L         2 3   5 6 7   9 0
Z X C V B N M , .       Q W E R T Y U I O P
```

- **Octave** sets the base octave; the keypad `/` and `*` keys move it down and up.
- **1** or **A** in the note column writes a note off (gate off).
- In the instrument and command columns, type hex digits 0-9 and A-F.
- **Delete** or **.** clears the field under the cursor. **Insert** inserts a row, **Backspace** deletes the row above.
- Arrow keys move, **Tab** and **Shift+Tab** jump between voices, **Page Up**/**Page Down** move 16 rows, **Home**/**End** go to the top and bottom.
- **Step** is how many rows the cursor moves down after typing.
- Ctrl+Z and Ctrl+Y undo and redo.

## Generating music

Click **Generate** for a tune, a pattern or an instrument to start from. The results are ordinary notes and instruments, so you can finish them by hand, and **Undo** takes back every step.

### A whole tune

1. Choose a **Mood** (Heroic, Happy, Action, Dark, Mysterious or Calm), and a **Key**, **Tempo** and **Length** if you want particular ones.
2. Click **New Tune**. It plays straight away: voice 1 is the melody, voice 2 the bass, and voice 3 the drums with chords between them. Click again for another.
3. Keep what you like and change the rest: **New Melody**, **New Bass** and **New Drums** each replace one voice, and fit it to the same chords. This also works after you save and reopen the song.

**New Tune** replaces the tune you're on if that one was generated, or if it's the example in a new song. A tune you wrote is never replaced: the new one is added to the song. **Add Tune** always adds.

A new part replaces everything in its voice, including changes you made there by hand. The other voices aren't touched.

### One pattern

Put the cursor in a pattern. Next to **Pattern**, choose **Melody**, **Bass**, **Drums and chords**, **Drums** or **Chords**, and click **Fill**. This works in any song: the key and chords come from what the other two voices play at that point. If they're empty, they follow the **Mood** and **Key** settings. Set **Key** if the guess is wrong.

- Melodies and bass lines use the selected instrument. Drums and chords use the song's instruments called `kick`, `snare`, `hihat`, `major` and `minor`, and add the ones that are missing.
- **Vary** changes a few notes and leaves the rest.
- Every order step that plays the pattern changes. To change only one, use **Copy pattern** first.

### One instrument

Next to **Instrument**, choose a kind, then:

- **Add** adds a new one to the song.
- **Replace** puts a new one in place of the selected instrument. The notes stay, so you can try sounds while the tune plays.
- **Mutate** makes a variation of the selected instrument, in its place.

If no music is playing, you hear a note on the new instrument. The SID has one filter for all voices, so use it in one instrument at a time. Generated tunes only use it for the bass.

## Commands

| Command | Meaning |
| --- | --- |
| `1xx` | Slide up by xx per frame |
| `2xx` | Slide down by xx per frame |
| `3xx` | Slide to the row's note at xx per frame (no retrigger) |
| `Axx` | Set attack/decay to xx |
| `Bxx` | Set sustain/release to xx |
| `Cxx` | Set the master volume to x (0-F) |
| `Fxx` | Set the speed to xx frames per row |
| `000` | Stop a slide |

## Playing

| Key | What it does |
| --- | --- |
| F5 (in the grid) | Play the tune from the start |
| F6 | Play from the selected order step |
| Space | Play from the selected order step, or stop |
| Esc or F8 | Stop |

**Follow** keeps the cursor on the playing row. Music keeps playing while you edit.

**Timing** picks the PAL or NTSC note table, or **Auto**, which checks the machine in `sound_init`. **PAL tempo on NTSC** (on by default) makes the player skip every sixth frame on NTSC machines, so tunes keep the speed you hear here; off, they play 20% faster there. **Address** sets where the player and its data go, such as `$1000` (empty means wherever `assets.asm` is imported). In a project with several songs, it sets where this song's data goes.

The songs of a project share one player. If their **Timing** differs, it uses Auto; if **PAL tempo on NTSC** differs, it uses the first song's setting (by file name). The build warns about both.

## Exporting

- **Export WAV** renders the tune (up to 5 minutes) to a .wav file.
- **Export .sid** saves every tune as a PSID file for SID players, with title, author and release. It needs Kick Assembler (set its path in Tools > Settings). The .sid has init at $1000 and play at $1003.

In your code: `lda #SUBTUNE_MAIN` / `jsr music_start`. With several songs, `jsr music_select` picks one first, and the names have the song's name in them (`SUBTUNE_BOSS_MAIN`). See [Sound player in your code](sound-player.md).
