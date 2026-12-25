namespace KickStudio.Core.Sound;

/// <summary>The kinds of sound effect <see cref="SoundGenerator"/> can make.</summary>
public enum GeneratedSound
{
    Laser,
    Explosion,
    Jump,
    Pickup,
    PowerUp,
    Hit,
    Blip,
}

/// <summary>
/// Makes random sound effects of a chosen kind, and variations of existing ones. The results are ordinary
/// <see cref="SoundEffect"/>s. Generated effects never use the filter, ring modulation or sync: those depend on what the
/// music is doing on the other voices (the SID has one filter for all three), so the effect would sound different in a game.
/// </summary>
public static class SoundGenerator
{
    /// <summary>The longest wave program <see cref="Generate"/> makes. All of a game's sounds share 256 steps.</summary>
    public const int MaxWaveSteps = 16;

    private const double PalFrameMs = 20;

    /// <summary>The lowest SID frequency a slide may reach. Going below 0 would wrap round to the highest pitch.</summary>
    private const int LowestFrequency = 256;

    // Decay and release times from the SID data sheet, from full level to silence.
    private static readonly int[] DecayMs = [6, 24, 48, 72, 114, 168, 204, 240, 300, 750, 1500, 2400, 3000, 9000, 15000, 24000];

    // Intervals that sound good in arpeggios; variations move a note to a neighbour in this list.
    private static readonly int[] ChordNotes = [0, 3, 4, 5, 7, 9, 12, 15, 16, 19, 24];

    private static readonly int[][] Chords = [[0, 4, 7], [0, 3, 7], [0, 4, 7, 12], [0, 5, 9], [0, 7, 12], [0, 4, 9]];

    public static string Name(GeneratedSound kind) => kind == GeneratedSound.PowerUp ? "Power-up" : kind.ToString();

    public static SoundEffect Generate(GeneratedSound kind, Random random)
    {
        var effect = kind switch
        {
            GeneratedSound.Laser => Laser(random),
            GeneratedSound.Explosion => Explosion(random),
            GeneratedSound.Jump => Jump(random),
            GeneratedSound.Pickup => Pickup(random),
            GeneratedSound.PowerUp => PowerUp(random),
            GeneratedSound.Hit => Hit(random),
            _ => Blip(random),
        };
        effect.Name = effect.Instrument.Name = kind.ToString().ToLowerInvariant();
        effect.Priority = kind is GeneratedSound.Explosion or GeneratedSound.PowerUp or GeneratedSound.Hit ? 1 : 0;
        effect.Normalize();
        LimitPitch(effect);
        return effect;
    }

    /// <summary>
    /// A variation of an effect, with a few settings moved a little. It keeps the name, voice, priority, filter and
    /// waveform modifiers, and always differs from the original, which is left alone.
    /// </summary>
    public static SoundEffect Mutate(SoundEffect effect, Random random)
    {
        var source = effect.Clone();
        source.Normalize();
        var copy = source.Clone();
        var ins = copy.Instrument;
        var pulse = ins.Wave.Any(w => w.Wave.HasFlag(SidWave.Pulse));

        // The pitch always moves, so a variation can always be told from the original.
        var move = random.Next(1, 4) * (random.Next(2) == 0 ? -1 : 1);
        copy.Note = source.Note + move is < 0 or >= SoundTables.Notes ? source.Note - move : source.Note + move;
        foreach (var step in ins.Wave.Where(w => w.Absolute))
        {
            step.Note += copy.Note - source.Note;   // fixed notes ignore the effect's note, so they move with it
        }

        if (Chance(random, 60))
        {
            copy.Slide = Scale(copy.Slide, random);
        }

        if (Chance(random, 50))
        {
            var tail = Math.Max(0, copy.LengthFrames - copy.GateFrames);
            copy.GateFrames = Math.Max(1, Scale(copy.GateFrames, random));
            copy.LengthFrames = copy.GateFrames + tail;
        }

        if (Chance(random, 40))
        {
            ins.AttackDecay = (byte)((ins.AttackDecay & 0xf0) | Nudge(ins.AttackDecay & 15, random));
        }

        if (Chance(random, 40))
        {
            var before = ins.SustainRelease & 15;
            var release = Nudge(before, random);
            ins.SustainRelease = (byte)((ins.SustainRelease & 0xf0) | release);
            if (release > before)
            {
                copy.LengthFrames = Math.Max(copy.LengthFrames, copy.GateFrames + Frames(DecayMs[release]));
            }
        }

        if (pulse && Chance(random, 60))
        {
            ins.PulseStart = Math.Clamp(ins.PulseStart + random.Next(-0x200, 0x201), 0x100, 0xf00);
            ins.PulseSpeed = ins.PulseSpeed == 0 && Chance(random, 50) ? random.Next(8, 64) : Scale(ins.PulseSpeed, random);
        }

        if (ins.VibratoDepth > 0 && Chance(random, 50))
        {
            ins.VibratoDepth = Math.Max(1, Scale(ins.VibratoDepth, random));
        }

        if (ins.Wave.Count > 1 && Chance(random, 50))
        {
            MutateNotes(ins, random);
        }

        if (Chance(random, 20))
        {
            SwapWaveform(ins, random);
        }

        copy.Normalize();
        if (SlideRange(source) is var (low, high) && source.Slide >= low && source.Slide <= high)
        {
            LimitPitch(copy);   // an original that wraps round does it on purpose
        }

        return copy;
    }

    private static SoundEffect Laser(Random r)
    {
        var wave = Pick(r, SidWave.Saw, SidWave.Pulse, SidWave.Pulse, SidWave.Triangle);
        var effect = Tone(r, wave);
        if (Chance(r, 60))
        {
            // A fast fall from high up, a few semitones a frame: much steeper than a slide can be.
            effect.Note = r.Next(66, 90);
            var drop = r.Next(2, 6);
            var steps = r.Next(6, 13);
            var echo = Chance(r, 25) ? 12 : 0;   // every other frame an octave lower
            effect.Instrument.Wave = Enumerable.Range(0, steps).Select(s => new WaveStep { Wave = wave, Note = (-s * drop) - (s % 2 * echo) }).ToList();
            Held(effect, steps, r.Next(7, 14), r.Next(4, 8));
            return effect;
        }

        // A smooth fall. Slides move at most 255 a frame, so it starts low enough to fall a long way.
        effect.Note = r.Next(46, 58);
        if (Chance(r, 50))
        {
            // Two notes in turn while falling: a buzzing zap.
            effect.Instrument.Wave = [new WaveStep { Wave = wave }, new WaveStep { Wave = Chance(r, 25) ? SidWave.Noise : wave, Note = Pick(r, 5, 7, 12, 19) }];
            effect.Instrument.WaveLoop = 0;
        }

        Held(effect, r.Next(7, 15), r.Next(9, 14), r.Next(5, 8));
        effect.Slide = -SlideTo(effect, Between(r, 0.7, 0.95));
        return effect;
    }

    private static SoundEffect Explosion(Random r)
    {
        var effect = new SoundEffect { Note = r.Next(28, 50) };
        var wave = new List<WaveStep>();
        for (var i = r.Next(4); i > 0; i--)
        {
            wave.Add(new WaveStep { Wave = SidWave.Noise, Note = r.Next(8, 28) });
        }

        if (Chance(r, 40))
        {
            wave.Add(new WaveStep { Wave = SidWave.Pulse, Note = r.Next(-12, 1) });
        }

        var body = wave.Count;
        wave.Add(new WaveStep { Wave = SidWave.Noise });
        if (Chance(r, 40))
        {
            // Rumble: the noise flickers between a few pitches.
            for (var i = r.Next(1, 4); i > 0; i--)
            {
                wave.Add(new WaveStep { Wave = SidWave.Noise, Note = r.Next(-9, 10) });
            }

            effect.Instrument.WaveLoop = body;
        }

        effect.Instrument.Wave = wave;
        if (Chance(r, 50))
        {
            Decaying(effect, r.Next(9, 11));
        }
        else
        {
            Held(effect, r.Next(4, 16), r.Next(10, 16), r.Next(9, 11));
        }

        effect.Slide = -SlideTo(effect, Between(r, 0.3, 0.9));
        return effect;
    }

    private static SoundEffect Jump(Random r)
    {
        var effect = Tone(r, Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Triangle, SidWave.Saw));
        effect.Note = r.Next(34, 50);
        if (Chance(r, 60))
        {
            Held(effect, r.Next(6, 13), r.Next(8, 14), r.Next(5, 9));
        }
        else
        {
            Decaying(effect, r.Next(7, 9));
        }

        effect.Slide = SlideTo(effect, Between(r, 0.8, 2.5));
        return effect;
    }

    private static SoundEffect Pickup(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Triangle, SidWave.Triangle, SidWave.Saw);
        var effect = Tone(r, wave);
        effect.Note = r.Next(60, 78);
        int[] notes = Chance(r, 50) ? [0, Pick(r, 4, 5, 7, 12)] : Pick(r, Chords);
        effect.Instrument.Wave = Run(wave, notes, notes.Length == 2 ? r.Next(2, 6) : r.Next(1, 4));
        var lead = effect.Instrument.Wave.Count;
        Held(effect, lead + r.Next(1, 5), r.Next(9, 14), r.Next(8, 10));
        return effect;
    }

    private static SoundEffect PowerUp(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Saw, SidWave.Triangle);
        var effect = Tone(r, wave);
        var chord = Pick(r, Chords);
        if (Chance(r, 50))
        {
            // A chord that keeps rising.
            effect.Note = r.Next(40, 54);
            effect.Instrument.Wave = Run(wave, chord, r.Next(1, 3));
            effect.Instrument.WaveLoop = 0;
            Held(effect, r.Next(24, 46), r.Next(9, 14), r.Next(8, 10));
            effect.Slide = SlideTo(effect, Between(r, 0.6, 2));
        }
        else
        {
            // A climb to a last note that wavers.
            effect.Note = r.Next(52, 68);
            int[] climb = [.. chord.Where(n => n < 12), 12, .. Chance(r, 50) ? [12 + chord[1]] : Array.Empty<int>()];
            effect.Instrument.Wave = Run(wave, climb, r.Next(2, 4));
            var lead = effect.Instrument.Wave.Count;
            Held(effect, lead + r.Next(6, 18), r.Next(9, 14), 9);
            effect.Instrument.VibratoDelay = lead;
            effect.Instrument.VibratoSpeed = r.Next(2, 5);
            effect.Instrument.VibratoDepth = r.Next(60, 200);
        }

        return effect;
    }

    private static SoundEffect Hit(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Triangle, SidWave.Saw, SidWave.Noise);
        var effect = Tone(r, wave);
        effect.Note = wave == SidWave.Noise ? r.Next(40, 66) : r.Next(28, 46);
        var steps = Enumerable.Range(0, r.Next(1, 4)).Select(_ => new WaveStep { Wave = SidWave.Noise, Note = r.Next(12, 36) });
        effect.Instrument.Wave = [.. steps, new WaveStep { Wave = wave }];
        Decaying(effect, r.Next(5, 9));
        effect.Slide = -SlideTo(effect, Between(r, 0.4, 0.9));
        return effect;
    }

    private static SoundEffect Blip(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Triangle, SidWave.Saw);
        var effect = Tone(r, wave);
        effect.Note = r.Next(56, 82);
        if (Chance(r, 40))
        {
            effect.Instrument.Wave = Run(wave, [0, Pick(r, -5, 5, 7, 12)], r.Next(1, 4));
        }

        Held(effect, effect.Instrument.Wave.Count + r.Next(1, 4), r.Next(8, 14), r.Next(2, 7));
        return effect;
    }

    /// <summary>An effect with one waveform, and a random pulse width if that is a pulse.</summary>
    private static SoundEffect Tone(Random r, SidWave wave)
    {
        var effect = new SoundEffect { Instrument = new Instrument { Wave = [new WaveStep { Wave = wave }] } };
        if (wave == SidWave.Pulse)
        {
            effect.Instrument.PulseStart = r.Next(0x200, 0x801);
            effect.Instrument.PulseSpeed = Chance(r, 50) ? r.Next(16, 100) : 0;
        }

        return effect;
    }

    /// <summary>Starts at full level and fades straight away, for as long as the decay lasts.</summary>
    private static void Decaying(SoundEffect effect, int decay)
    {
        effect.Instrument.AttackDecay = (byte)decay;
        effect.Instrument.SustainRelease = (byte)decay;
        effect.GateFrames = Frames(DecayMs[decay]);
        effect.LengthFrames = effect.GateFrames + 1;
    }

    /// <summary>Holds a level for a number of frames, then fades out.</summary>
    private static void Held(SoundEffect effect, int frames, int sustain, int release)
    {
        effect.Instrument.AttackDecay = 0x06;
        effect.Instrument.SustainRelease = (byte)((sustain << 4) | release);
        effect.GateFrames = frames;
        effect.LengthFrames = frames + Frames(DecayMs[release]) + 1;   // the last frame is silent
    }

    private static int Frames(int ms) => (int)Math.Ceiling(ms / PalFrameMs);

    /// <summary>The slide that changes the effect's pitch by a share of its start frequency over its length.</summary>
    private static int SlideTo(SoundEffect effect, double change) =>
        Math.Clamp((int)Math.Round(SoundTables.PalFrequencies[effect.Note] * change / effect.LengthFrames), 1, 255);

    /// <summary>Each note repeated for a number of frames, kept within <see cref="MaxWaveSteps"/>.</summary>
    private static List<WaveStep> Run(SidWave wave, int[] notes, int frames)
    {
        frames = Math.Max(1, Math.Min(frames, MaxWaveSteps / notes.Length));
        return notes.SelectMany(n => Enumerable.Range(0, frames).Select(_ => new WaveStep { Wave = wave, Note = n })).ToList();
    }

    /// <summary>Reduces the vibrato and the slide where they would wrap the pitch round.</summary>
    private static void LimitPitch(SoundEffect effect)
    {
        var ins = effect.Instrument;
        var notes = ins.Wave.Select(s => Math.Clamp(s.Absolute ? s.Note : effect.Note + s.Note, 0, SoundTables.Notes - 1)).ToList();
        var room = Math.Min(65535 - SoundTables.PalFrequencies[notes.Max()], (int)SoundTables.NtscFrequencies[notes.Min()]);
        ins.VibratoDepth = Math.Min(ins.VibratoDepth, room / ins.VibratoSpeed);
        var (low, high) = SlideRange(effect);
        effect.Slide = Math.Clamp(effect.Slide, low, high);
    }

    /// <summary>The slides that keep the effect's 16-bit frequency from wrapping round before it ends, on PAL and NTSC.</summary>
    private static (int Low, int High) SlideRange(SoundEffect effect)
    {
        var ins = effect.Instrument;
        var vibrato = ins.VibratoDepth * ins.VibratoSpeed;
        int low = -255, high = 255;
        for (int frame = 0, step = 0; frame < effect.LengthFrames; frame++)
        {
            var s = ins.Wave[step];
            var note = Math.Clamp(s.Absolute ? s.Note : effect.Note + s.Note, 0, SoundTables.Notes - 1);
            if (frame > 0)
            {
                low = Math.Max(low, -Math.Max(0, SoundTables.NtscFrequencies[note] - vibrato - LowestFrequency) / frame);
                high = Math.Min(high, Math.Max(0, 65535 - SoundTables.PalFrequencies[note] - vibrato) / frame);
            }

            step = step < ins.Wave.Count - 1 ? step + 1 : ins.WaveLoop >= 0 ? ins.WaveLoop : step;
        }

        return (low, high);
    }

    /// <summary>Changes one interval of the wave program everywhere it is used, or stretches a sweep.</summary>
    private static void MutateNotes(Instrument ins, Random random)
    {
        var relative = ins.Wave.Where(w => !w.Absolute && w.Note != 0).ToList();
        var notes = relative.Select(w => w.Note).Distinct().ToList();
        if (notes.Count == 0)
        {
            return;
        }

        if (notes.All(n => ChordNotes.Contains(n)))
        {
            var old = Pick(random, [.. notes]);
            var at = Array.IndexOf(ChordNotes, old);
            var to = ChordNotes[at == ChordNotes.Length - 1 || (at > 1 && Chance(random, 50)) ? at - 1 : at + 1];
            foreach (var step in relative.Where(w => w.Note == old))
            {
                step.Note = to;
            }

            return;
        }

        var stretch = Between(random, 0.75, 1.3);
        foreach (var step in relative)
        {
            step.Note = (int)Math.Round(step.Note * stretch);
        }
    }

    /// <summary>Swaps one plain waveform for another. Noise and combined waveforms stay, because they make the effect what it is.</summary>
    private static void SwapWaveform(Instrument ins, Random random)
    {
        SidWave[] plain = [SidWave.Triangle, SidWave.Saw, SidWave.Pulse];
        var used = ins.Wave.Select(w => w.Wave).Where(w => plain.Contains(w)).Distinct().ToArray();
        if (used.Length == 0)
        {
            return;
        }

        var from = Pick(random, used);
        var to = Pick(random, plain.Where(w => w != from).ToArray());
        foreach (var step in ins.Wave.Where(w => w.Wave == from))
        {
            step.Wave = to;
        }
    }

    /// <summary>A value made up to 30% smaller or larger.</summary>
    private static int Scale(int value, Random random) => (int)Math.Round(value * Between(random, 0.7, 1.3));

    private static int Nudge(int nibble, Random random) => Math.Clamp(nibble + (random.Next(2) == 0 ? -1 : 1), 0, 15);

    private static bool Chance(Random random, int percent) => random.Next(100) < percent;

    private static double Between(Random random, double low, double high) => low + (random.NextDouble() * (high - low));

    private static T Pick<T>(Random random, params T[] items) => items[random.Next(items.Length)];
}
