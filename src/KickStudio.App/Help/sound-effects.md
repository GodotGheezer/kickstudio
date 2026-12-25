# Sound effects editor

Create a bank of effects with **File > New Sound Effects**. A bank (`*.sound.json`) holds any number of effects; a project can have several banks.

Each effect is an instrument played on one SID voice for a set number of frames. It borrows the voice from the music and gives it back when it ends. The voice is gated off for one frame first, so the effect starts a frame (1/50 second on PAL) after `sfx_play`.

## Effect settings

| Setting | Meaning |
| --- | --- |
| Name | The effect's label in code: `SFX_NAME` |
| Note | The note the instrument plays: 0 is C-0, 48 is C-4, 95 is B-7 |
| Voice | The SID voice it takes over from the music. Voice 3 is usual |
| Gate frames | Frames the note is held (attack, decay, sustain) before release |
| Length frames | Frames the effect owns the voice, including release. 50 frames is 1 second on PAL |
| Slide | Pitch change per frame: positive slides up, negative down. Lasers and falling bombs |
| Priority | An effect only cuts off a playing effect on its voice with the same or a lower priority |

## Generating effects

Click **Generate** to make effects at random, as a starting point or ready to use:

1. Click a kind of sound: **Laser**, **Shoot** (guns, cannons and blasters), **Explosion**, **Jump**, **Pickup**, **Power-up**, **Hit**, **Blip** (for menus) or **Random** (anything at all, so often strange). Each click makes a new one and plays it.
2. Every sound you make stays in the list, up to the last 50. Click one to hear it again.
3. When you like one, click **Mutate** for variations of it. Each one changes the tone of the sound you chose (its waveform, pulse width or pattern of notes), and nudges its pitch and timing.
4. Click **Add to Bank** to save it. It becomes a normal effect that you can rename and edit.

**Mutate SFX_NAME** makes variations of the effect chosen in the bank, whether you generated it or made it yourself. The effect doesn't change until you add a variation, which goes in as a new effect.

- **Remove** (or the **Delete** key) takes the chosen sound off the list, and **Clear** empties it. Neither touches the bank: to remove an effect you added, choose it there and click **Delete** in the top row.
- Only the sounds you add are saved. The list is gone when you close the editor.
- Generated effects use voice 3, and never use the filter, sync or ring modulation, because those depend on what the music is playing. You can add them by hand afterwards.
- Generated wave programs have 1 to 16 steps. All of a game's instruments and effects share 256 steps.

## The instrument

The same instrument panel is used in the [tracker](tracker.md):

- **Envelope (ADSR)**: attack (0 = 2 ms to 15 = 8 s), decay and release (0 = 6 ms to 15 = 24 s) and sustain level (0 silent to 15 full).
- **Wave program**: one step per frame. Each step has a waveform (triangle, saw, pulse, noise, combinations, or silent), and either semitones above the played note or a **Fixed** note (for drums). Turn on **Sync** (hard sync to the previous voice) or **Ring** (ring modulation, triangle only: bells and metallic sounds). **Loop to step** jumps back after the last step; 0 stays on the last step. Drums, arpeggios and chords are wave programs.
- **Pulse width**: start width, a sweep speed added every frame, and low and high limits it bounces between.
- **Filter**: one filter for all three voices. Off, low pass, band pass, high pass, low+band, or notch. Cutoff, resonance and a sweep added every frame.
- **Vibrato**: delay (frames before it starts), speed (frames per half wave) and depth (0 is off).
- **Preset** loads a ready-made instrument.

## Playing

- **Space** plays the effect (or the generated sound, if you just used the generator), **Esc** silences it. With **Play on change** on, every change plays at once.
- **Hold** keeps the effect sounding, as `sfx_hold` does in a game. Click it again to hear the release.
- Sound comes from KickStudio's built-in SID emulator, running a C# twin of the same player your game uses.
- **Export WAV** saves the effect as a .wav file.
- **New**, **Duplicate**, **Up**, **Down** and **Delete** manage the list. Ctrl+Z and Ctrl+Y undo and redo.

## Held effects

A game can hold any effect for as long as it needs, such as an engine or a lift, with `sfx_hold` and `sfx_release`. While it is held:

- **Attack** fades it in, and it stays at the **sustain** level. Sustain 0 falls silent.
- **Gate frames** doesn't matter. After `sfx_release` the effect keeps the voice for **Length frames** minus **Gate frames**, so make that long enough for the **release** to fade out: release 9 takes 750 ms, about 38 frames on PAL.
- The wave program should **Loop to step** or stay on its last step, and **Slide** should be 0, because a slide never stops. Use vibrato or a pulse sweep for movement.

In your code: `lda #SFX_SHOOT` / `jsr sfx_play`. See [Sound player in your code](sound-player.md).
