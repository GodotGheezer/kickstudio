namespace KickStudio.Core.Sound;

/// <summary>The kinds of sound effect <see cref="SoundGenerator"/> can make.</summary>
public enum GeneratedSound
{
    Laser,
    Shoot,
    Explosion,
    Jump,
    Pickup,
    PowerUp,
    Hit,
    Blip,

    /// <summary>Anything at all: every setting is random, so it's often strange.</summary>
    Random,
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
            GeneratedSound.Shoot => Shoot(random),
            GeneratedSound.Explosion => Explosion(random),
            GeneratedSound.Jump => Jump(random),
            GeneratedSound.Pickup => Pickup(random),
            GeneratedSound.PowerUp => PowerUp(random),
            GeneratedSound.Hit => Hit(random),
            GeneratedSound.Blip => Blip(random),
            _ => Anything(random),
        };
        if (kind != GeneratedSound.Random && Chance(random, 40))
        {
            MutateTone(effect, random);   // a twist now and then, so a kind doesn't settle into its few shapes
        }

        effect.Name = effect.Instrument.Name = kind.ToString().ToLowerInvariant();
        effect.Priority = kind is GeneratedSound.Explosion or GeneratedSound.PowerUp or GeneratedSound.Hit ? 1 : 0;
        effect.Normalize();
        LimitNotes(effect);
        LimitPitch(effect);
        return effect;
    }

    /// <summary>
    /// A variation of an effect: one or two changes to its tone (waveform, pulse or pattern of notes), and small ones to its
    /// pitch and timing. It keeps the name, voice, priority and filter. The original is left alone.
    /// </summary>
    public static SoundEffect Mutate(SoundEffect effect, Random random)
    {
        var source = effect.Clone();
        source.Normalize();
        var copy = source.Clone();
        var ins = copy.Instrument;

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

        if (ins.VibratoDepth > 0 && Chance(random, 50))
        {
            ins.VibratoDepth = Math.Max(1, Scale(ins.VibratoDepth, random));
        }

        var tone = Tone(ins);
        MutateTone(copy, random);
        for (var more = 0; more < 10 && (Tone(ins) == tone || (more == 0 && Chance(random, 50))); more++)
        {
            MutateTone(copy, random);   // a second change half the time, and when two cancelled each other out
        }

        copy.Normalize();
        LimitNotes(copy);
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
        if (Chance(r, 35))
        {
            // Zing-zing: a short fall that repeats, or a dip that comes back up.
            effect.Note = r.Next(64, 86);
            var fall = r.Next(3, 8);
            var length = r.Next(3, 6);
            var down = Enumerable.Range(0, length).Select(s => -s * fall);
            effect.Instrument.Wave = Run(wave, Chance(r, 60) ? [.. down] : [.. down, .. down.Reverse().Skip(1)], 1);
            effect.Instrument.WaveLoop = Chance(r, 75) ? 0 : -1;
            Held(effect, r.Next(8, 20), r.Next(8, 14), r.Next(4, 8));
            return effect;
        }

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

    private static SoundEffect Shoot(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Triangle, SidWave.Saw);
        var effect = Tone(r, wave);
        var ins = effect.Instrument;
        WaveStep Noise(int note) => new() { Wave = SidWave.Noise, Note = note };
        switch (r.Next(5))
        {
            case 0:
                // Gunshot: a bright crack, then a short tail of noise.
                effect.Note = r.Next(44, 62);
                ins.Wave = [.. Enumerable.Range(0, r.Next(1, 4)).Select(_ => Noise(r.Next(14, 32))), Noise(0)];
                Decaying(effect, r.Next(6, 9));
                effect.Slide = -SlideTo(effect, Between(r, 0.3, 0.9));
                break;
            case 1:
                // Cannon: a click, a low thump that drops, and a rumble behind it.
                effect.Note = r.Next(30, 42);
                var fall = r.Next(2, 5);
                ins.Wave = [Noise(r.Next(16, 32)), .. Enumerable.Range(0, r.Next(3, 7)).Select(i => new WaveStep { Wave = wave, Note = -i * fall }), Noise(r.Next(-4, 9))];
                Held(effect, r.Next(6, 11), r.Next(9, 14), r.Next(8, 10));
                break;
            case 2:
                // Blaster: noise and a falling tone in turn.
                effect.Note = r.Next(60, 78);
                var drop = r.Next(3, 7);
                ins.Wave = [.. Enumerable.Range(0, r.Next(6, 13)).Select(i => i % 2 == 0 ? Noise(12 - (i * drop / 2)) : new WaveStep { Wave = wave, Note = -i * drop })];
                Held(effect, ins.Wave.Count, r.Next(8, 14), r.Next(5, 8));
                break;
            case 3:
                // Pop: a very short tone that drops hard, such as a pea shooter or a silencer.
                effect.Note = r.Next(54, 74);
                var steep = r.Next(5, 11);
                ins.Wave = [.. Enumerable.Range(0, r.Next(3, 6)).Select(i => new WaveStep { Wave = wave, Note = -i * steep })];
                if (Chance(r, 50))
                {
                    ins.Wave.Insert(0, Noise(r.Next(0, 16)));
                }

                Held(effect, ins.Wave.Count, r.Next(8, 13), r.Next(3, 7));
                break;
            default:
                // Burst: the crack repeats a few times, like a machine gun.
                effect.Note = r.Next(42, 56);
                ins.Wave = [Noise(r.Next(18, 32)), Noise(r.Next(4, 14)), new WaveStep { Wave = wave, Note = r.Next(-16, -7) }];
                ins.Wave.AddRange(Enumerable.Range(0, r.Next(0, 3)).Select(_ => ins.Wave[2].Clone()).ToList());
                ins.WaveLoop = 0;
                Held(effect, ins.Wave.Count * r.Next(3, 6), r.Next(10, 14), r.Next(4, 7));
                break;
        }

        return effect;
    }

    private static SoundEffect Explosion(Random r)
    {
        var effect = new SoundEffect { Note = r.Next(28, 54) };
        var ins = effect.Instrument;
        WaveStep Noise(int note) => new() { Wave = SidWave.Noise, Note = note };
        WaveStep Low(int note) => new() { Wave = Pick(r, SidWave.Pulse, SidWave.Saw, SidWave.Triangle), Note = note };
        ins.PulseStart = r.Next(0x200, 0x801);
        switch (r.Next(6))
        {
            case 0:
                // Boom: a few bright frames, then noise that sinks.
                ins.Wave = [.. Enumerable.Range(0, r.Next(1, 5)).Select(_ => Noise(r.Next(8, 28))), Noise(0)];
                break;
            case 1:
                // Rumble: the noise flickers between a few pitches.
                ins.Wave = [Noise(r.Next(8, 28)), .. Enumerable.Range(0, r.Next(2, 6)).Select(_ => Noise(r.Next(-12, 13)))];
                ins.WaveLoop = 1;
                break;
            case 2:
                // Grit: noise and a low tone in turn, rough and electric.
                ins.Wave = [Noise(r.Next(8, 28)), Low(r.Next(-12, 1)), Noise(r.Next(0, 13))];
                ins.WaveLoop = r.Next(2);
                if (Chance(r, 50))
                {
                    ins.Wave.Add(Noise(r.Next(-7, 8)));
                }

                break;
            case 3:
                // Shatter: noise that starts high and tumbles down step by step.
                var from = r.Next(24, 42);
                var steps = r.Next(6, 15);
                ins.Wave = [.. Enumerable.Range(0, steps).Select(i => Noise((from * (steps - 1 - i) / (steps - 1)) + (i < steps - 1 ? r.Next(-4, 5) : 0)))];
                break;
            case 4:
                // Two blasts: the second bright hit comes a few frames after the first.
                ins.Wave = [Noise(24), .. Run(SidWave.Noise, [r.Next(-6, 1)], r.Next(5, 11)), Noise(r.Next(16, 30)), Noise(r.Next(6, 16)), Noise(0)];
                break;
            default:
                // Thud: a click of noise, a low tone falling away, then rumble.
                var tone = Low(0).Wave;
                ins.Wave = [Noise(r.Next(8, 28)), .. Enumerable.Range(0, r.Next(3, 8)).Select(i => new WaveStep { Wave = tone, Note = -2 * i }), Noise(r.Next(-6, 7))];
                break;
        }

        // From a short bang to a long roar.
        var size = r.Next(3);
        if (Chance(r, 40))
        {
            Decaying(effect, 8 + size);
        }
        else
        {
            Held(effect, r.Next(4, 10) + (size * r.Next(3, 9)), r.Next(9, 16), 8 + r.Next(Math.Max(1, size), 3));
        }

        // Most sink, a few swell upwards.
        var slide = SlideTo(effect, Between(r, 0.2, 0.9));
        effect.Slide = Chance(r, 15) ? slide : -slide;
        return effect;
    }

    private static SoundEffect Jump(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Triangle, SidWave.Saw);
        var effect = Tone(r, wave);
        effect.Note = r.Next(34, 50);
        var ins = effect.Instrument;
        var shape = r.Next(5);
        switch (shape)
        {
            case 0:
                break;   // a plain slide up
            case 1:
                // Spring: rises faster and faster, or slower and slower.
                var steps = r.Next(5, 11);
                var top = r.Next(12, 27);
                var bend = Pick(r, 0.5, 1.7, 2.2);
                ins.Wave = Run(wave, [.. Enumerable.Range(0, steps).Select(i => (int)Math.Round(top * Math.Pow(i / (steps - 1.0), bend)))], 1);
                break;
            case 2:
                // Boing: wobbles between two notes on the way up.
                ins.Wave = Run(wave, [0, Pick(r, 3, 5, 7, 12)], r.Next(1, 3));
                ins.WaveLoop = 0;
                break;
            case 3:
                // Hop: crouches first, then leaps.
                var dip = r.Next(2, 6);
                var leap = r.Next(3, 7);
                ins.Wave = Run(wave, [0, -dip, -dip - 1, 0, leap, leap * 2, leap * 3], 1);
                break;
            default:
                // Two springs, the second higher.
                var gap = Pick(r, 5, 7, 12);
                ins.Wave = Run(wave, [0, 3, 7, gap, gap + 4, gap + 9], r.Next(1, 3));
                break;
        }

        Held(effect, Math.Max(ins.WaveLoop < 0 ? ins.Wave.Count : 0, r.Next(6, 13)), r.Next(8, 14), r.Next(5, 9));
        if (shape is 0 or 2 || Chance(r, 40))
        {
            effect.Slide = SlideTo(effect, Between(r, 0.6, 2.5));
        }

        return effect;
    }

    private static SoundEffect Pickup(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Triangle, SidWave.Triangle, SidWave.Saw);
        var effect = Tone(r, wave);
        effect.Note = r.Next(60, 78);
        var ins = effect.Instrument;
        switch (r.Next(6))
        {
            case 0:
                // Coin: a short note, then a higher one that rings.
                ins.Wave = Run(wave, [0, Pick(r, 4, 5, 7, 12)], r.Next(2, 6));
                break;
            case 1:
                // A chord going up.
                ins.Wave = Run(wave, Pick(r, Chords), r.Next(1, 4));
                break;
            case 2:
                // A hop: down and up, or up and back.
                ins.Wave = Run(wave, Pick<int[]>(r, [12, 0, 12], [7, 0, 12], [0, 12, 7], [12, 7, 0], [0, 7, 0, 12], [4, 0, 7]), r.Next(1, 5));
                break;
            case 3:
                // A trill between two notes that fades.
                ins.Wave = Run(wave, [0, Pick(r, 3, 4, 5, 7, 12)], r.Next(1, 4));
                ins.WaveLoop = 0;
                break;
            case 4:
                // A chirp: one quick sweep up.
                var rise = r.Next(1, 4);
                ins.Wave = Run(wave, [.. Enumerable.Range(0, r.Next(5, 11)).Select(n => (n * rise) - 6)], 1);
                break;
            default:
                // A sparkle: a few random notes from a chord, high up.
                var chord = Pick(r, Chords);
                ins.Wave = Run(wave, [.. Enumerable.Range(0, r.Next(4, 8)).Select(_ => Pick(r, chord) + (Chance(r, 40) ? 12 : 0))], r.Next(1, 3));
                break;
        }

        if (Chance(r, 25))
        {
            // The last note in another waveform.
            var last = ins.Wave[^1].Note;
            var ring = Pick(r, SidWave.Pulse, SidWave.Triangle, SidWave.Saw);
            for (var i = ins.Wave.Count - 1; i >= 0 && ins.Wave[i].Note == last; i--)
            {
                ins.Wave[i].Wave = ring;
            }
        }

        var lead = ins.WaveLoop < 0 ? ins.Wave.Count : r.Next(6, 14);
        Held(effect, lead + r.Next(1, 5), r.Next(9, 14), r.Next(7, 10));
        return effect;
    }

    private static SoundEffect PowerUp(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Saw, SidWave.Triangle);
        var effect = Tone(r, wave);
        var ins = effect.Instrument;
        var chord = Pick(r, Chords);
        effect.Note = r.Next(50, 66);
        switch (r.Next(5))
        {
            case 0:
                // A chord that keeps rising.
                effect.Note = r.Next(40, 54);
                ins.Wave = Run(wave, chord, r.Next(1, 3));
                ins.WaveLoop = 0;
                Held(effect, r.Next(24, 46), r.Next(9, 14), r.Next(8, 10));
                effect.Slide = SlideTo(effect, Between(r, 0.6, 2));
                return effect;
            case 1:
                // A climb through a chord.
                ins.Wave = Run(wave, [.. chord.Where(n => n < 12), 12, .. Chance(r, 50) ? [12 + chord[1]] : Array.Empty<int>()], r.Next(2, 4));
                break;
            case 2:
                // Octaves that leap up and back while they climb.
                var step = r.Next(2, 6);
                ins.Wave = Run(wave, [.. Enumerable.Range(0, r.Next(3, 5)).SelectMany(i => new[] { i * step, (i * step) + 12 })], r.Next(1, 3));
                break;
            case 3:
                // A fanfare: chord notes in any order, ending on the octave.
                ins.Wave = Run(wave, [.. Enumerable.Range(0, r.Next(3, 7)).Select(_ => Pick(r, chord)), Pick(r, 12, 19, 24)], r.Next(2, 5));
                break;
            default:
                // Charging up: a short sweep that repeats, higher each time.
                effect.Note = r.Next(38, 52);
                var rise = r.Next(2, 5);
                ins.Wave = Run(wave, [.. Enumerable.Range(0, r.Next(3, 8)).Select(i => i * rise)], 1);
                ins.WaveLoop = 0;
                Held(effect, r.Next(24, 50), r.Next(9, 14), r.Next(7, 10));
                effect.Slide = SlideTo(effect, Between(r, 0.6, 2.5));
                return effect;
        }

        // The last note rings, usually with a waver.
        var lead = ins.Wave.Count;
        Held(effect, lead + r.Next(6, 18), r.Next(9, 14), 9);
        if (Chance(r, 65))
        {
            ins.VibratoDelay = lead;
            ins.VibratoSpeed = r.Next(2, 5);
            ins.VibratoDepth = r.Next(60, 200);
        }

        return effect;
    }

    private static SoundEffect Hit(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Triangle, SidWave.Saw);
        var effect = Tone(r, wave);
        var ins = effect.Instrument;
        WaveStep Noise(int note) => new() { Wave = SidWave.Noise, Note = note };
        effect.Note = r.Next(28, 46);
        IEnumerable<WaveStep> crack = Enumerable.Range(0, r.Next(1, 4)).Select(_ => Noise(r.Next(12, 36)));
        switch (r.Next(5))
        {
            case 0:
                // Thump: a crack of noise and a low note.
                ins.Wave = [.. crack, new WaveStep { Wave = wave }];
                break;
            case 1:
                // Slap: only noise.
                effect.Note = r.Next(40, 66);
                ins.Wave = [.. crack, Noise(0)];
                break;
            case 2:
                // Clang: two clashing notes in turn, like metal.
                effect.Note = r.Next(50, 74);
                ins.Wave = [Noise(r.Next(5, 20)), new WaveStep { Wave = wave }, new WaveStep { Wave = wave, Note = Pick(r, 1, 6, 11, 13, 18) }];
                ins.WaveLoop = 1;
                break;
            case 3:
                // Punch: a tone that drops like a stone.
                effect.Note = r.Next(48, 66);
                var drop = r.Next(4, 9);
                ins.Wave = Run(wave, [.. Enumerable.Range(0, r.Next(4, 8)).Select(i => -i * drop)], 1);
                break;
            default:
                // Crunch: noise and tone in turn.
                ins.Wave = [Noise(r.Next(16, 36)), new WaveStep { Wave = wave, Note = r.Next(0, 13) }, Noise(r.Next(0, 16)), new WaveStep { Wave = wave }];
                ins.WaveLoop = Pick(r, -1, 0, 2);
                break;
        }

        Decaying(effect, r.Next(5, 9));
        if (Chance(r, 70))
        {
            effect.Slide = -SlideTo(effect, Between(r, 0.3, 0.9));
        }

        return effect;
    }

    private static SoundEffect Blip(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Triangle, SidWave.Saw);
        var effect = Tone(r, wave);
        effect.Note = r.Next(52, 84);
        var ins = effect.Instrument;
        switch (r.Next(5))
        {
            case 0:
                break;   // one short note
            case 1:
                // Two notes.
                ins.Wave = Run(wave, [0, Pick(r, -12, -7, -5, 4, 5, 7, 12)], r.Next(1, 4));
                break;
            case 2:
                // Blip-blip, with a gap between.
                var on = r.Next(1, 4);
                ins.Wave = [.. Run(wave, [0], on), .. Run(SidWave.None, [0], r.Next(1, 4)), .. Run(wave, [Pick(r, 0, 0, 5, 7, 12)], on)];
                break;
            case 3:
                // A tick in front.
                ins.Wave = [new WaveStep { Wave = SidWave.Noise, Note = r.Next(0, 13) }, new WaveStep { Wave = wave }];
                break;
            default:
                // A quick ripple.
                int[] ripple = Pick(r, Chords);
                ins.Wave = Run(wave, Chance(r, 50) ? ripple : [.. ripple.Reverse()], r.Next(1, 3));
                break;
        }

        Held(effect, ins.Wave.Count + r.Next(1, 4), r.Next(8, 14), r.Next(2, 7));
        return effect;
    }

    private static SoundEffect Anything(Random r)
    {
        SidWave[] waves = [SidWave.Pulse, SidWave.Triangle, SidWave.Saw, SidWave.Noise];
        var main = Pick(r, waves);
        var effect = Tone(r, main);
        effect.Note = r.Next(28, 80);
        var ins = effect.Instrument;
        ins.PulseStart = r.Next(0x100, 0xe01);
        ins.PulseSpeed = Chance(r, 50) ? r.Next(-120, 121) : 0;

        // Up to 8 notes, wandering a little, leaping, or marching in one direction.
        var notes = r.Next(1, 9);
        var frames = r.Next(1, 5);
        var style = r.Next(3);
        var march = r.Next(-7, 8);
        var mixed = Chance(r, 40);
        ins.Wave = [];
        for (int i = 0, note = 0; i < notes; i++)
        {
            ins.Wave.AddRange(Run(mixed ? Pick(r, waves) : main, [note], Math.Min(frames, MaxWaveSteps / notes)));
            note = style switch { 0 => note + r.Next(-5, 6), 1 => r.Next(-24, 25), _ => note + march };
        }

        ins.WaveLoop = Chance(r, 50) ? r.Next(ins.Wave.Count) : -1;
        Held(effect, r.Next(3, 45), r.Next(6, 16), r.Next(3, 10));
        ins.AttackDecay = (byte)((r.Next(0, 5) << 4) | r.Next(4, 11));
        if (Chance(r, 60))
        {
            effect.Slide = SlideTo(effect, Between(r, 0.2, 3)) * (Chance(r, 50) ? 1 : -1);
        }

        if (Chance(r, 30))
        {
            ins.VibratoSpeed = r.Next(1, 7);
            ins.VibratoDepth = r.Next(20, 256);
        }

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

    /// <summary>Keeps notes from going below C-0, where the player would wrap round to the highest note.</summary>
    private static void LimitNotes(SoundEffect effect)
    {
        foreach (var step in effect.Instrument.Wave.Where(w => !w.Absolute))
        {
            step.Note = Math.Max(step.Note, -effect.Note);
        }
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

    /// <summary>Makes one change that can be heard in the tone: the waveform, the pulse, or the pattern of notes.</summary>
    private static void MutateTone(SoundEffect effect, Random random)
    {
        // Not every change is possible for every effect (there may be no pulse, or only one note), so this tries until one is.
        var before = Tone(effect.Instrument);
        for (var attempt = 0; attempt < 50 && Tone(effect.Instrument) == before; attempt++)
        {
            switch (random.Next(5))
            {
                case 0:
                    SwapWaveform(effect.Instrument, random);
                    break;
                case 1:
                    MutatePulse(effect.Instrument, random);
                    break;
                default:
                    MutatePattern(effect, random);
                    break;
            }

            effect.Instrument.Normalize();
        }
    }

    private static string Tone(Instrument ins) =>
        string.Join(',', ins.Wave.Select(w => $"{w.Wave}:{w.Note}:{w.Absolute}")) + $"/{ins.WaveLoop}/{ins.PulseStart}/{ins.PulseSpeed}";

    /// <summary>Moves the pulse width far enough to hear (thin and nasal, or full), and sometimes starts or stops its sweep.</summary>
    private static void MutatePulse(Instrument ins, Random random)
    {
        if (!ins.Wave.Any(w => w.Wave.HasFlag(SidWave.Pulse)))
        {
            return;
        }

        var move = random.Next(0x200, 0x500);
        ins.PulseStart = ins.PulseStart + move > 0xe00 || (ins.PulseStart - move >= 0x100 && Chance(random, 50)) ? ins.PulseStart - move : ins.PulseStart + move;
        if (Chance(random, 50))
        {
            ins.PulseSpeed = ins.PulseSpeed != 0 && Chance(random, 40) ? 0 : random.Next(16, 120);
        }
    }

    /// <summary>A note of a wave program and the number of frames it is held for.</summary>
    private sealed record PatternNote(WaveStep Step, int Frames);

    /// <summary>Changes the wave program as a pattern of notes: their pitches, order, number and speed, or whether they repeat.</summary>
    private static void MutatePattern(SoundEffect effect, Random random)
    {
        var ins = effect.Instrument;
        var steps = ins.Wave.Count;
        var notes = new List<PatternNote>();
        var loop = -1;
        for (var i = 0; i < steps; i++)
        {
            var same = i > 0 && i != ins.WaveLoop && ins.Wave[i].Wave == ins.Wave[i - 1].Wave
                && ins.Wave[i].Note == ins.Wave[i - 1].Note && ins.Wave[i].Absolute == ins.Wave[i - 1].Absolute;
            if (same)
            {
                notes[^1] = notes[^1] with { Frames = notes[^1].Frames + 1 };
                continue;
            }

            notes.Add(new PatternNote(ins.Wave[i].Clone(), 1));
            loop = i == ins.WaveLoop ? notes.Count - 1 : loop;
        }

        var at = random.Next(notes.Count);
        switch (random.Next(notes.Count == 1 ? 2 : 7))
        {
            case 0:
                // One more note, a chord interval away, somewhere in the pattern.
                var step = notes[at].Step.Clone();
                step.Note += (step.Wave == SidWave.Noise ? random.Next(8, 25) : Pick(random, 3, 4, 5, 7, 12)) * (Chance(random, 60) ? 1 : -1);
                if (at == notes.Count - 1 && notes[at].Frames == 1 && loop < 0)
                {
                    notes[at] = notes[at] with { Frames = random.Next(2, 5) };   // the last note was held to the end; now another follows
                }

                notes.Insert(at + 1, new PatternNote(step, notes[at].Frames));
                loop = loop > at ? loop + 1 : loop;
                break;
            case 1:
                // A short click or thump in front.
                var noise = notes[0].Step.Wave == SidWave.Noise;
                notes.Insert(0, new PatternNote(new WaveStep { Wave = noise ? SidWave.Pulse : SidWave.Noise, Note = noise ? random.Next(-12, 1) : random.Next(5, 25) }, 1));
                loop = loop >= 0 ? loop + 1 : loop;
                break;
            case 2 when notes.Count > 2:
                notes.RemoveAt(at);
                loop = Math.Min(loop > at ? loop - 1 : loop, notes.Count - 1);
                break;
            case 3:
                // Other intervals: a chord note moves to a neighbour, and a sweep gets steeper or shallower.
                if (notes.Count <= 5)
                {
                    var moved = notes[at].Step;
                    var index = Array.IndexOf(ChordNotes, moved.Note);
                    moved.Note = moved.Wave == SidWave.Noise ? moved.Note + (random.Next(8, 21) * (Chance(random, 50) ? 1 : -1))   // small steps are hard to hear in noise
                        : index < 0 || moved.Absolute ? moved.Note + Pick(random, -5, -3, 3, 5)
                        : ChordNotes[index == ChordNotes.Length - 1 || (index > 0 && Chance(random, 50)) ? index - 1 : index + 1];
                }
                else
                {
                    var stretch = Chance(random, 50) ? Between(random, 0.5, 0.8) : Between(random, 1.25, 1.7);
                    foreach (var n in notes.Where(n => !n.Step.Absolute))
                    {
                        n.Step.Note = (int)Math.Round(n.Step.Note * stretch);
                    }
                }

                break;
            case 4:
                var other = (at + random.Next(1, notes.Count)) % notes.Count;
                (notes[at], notes[other]) = (notes[other], notes[at]);
                break;
            case 5:
                // Twice as fast or as slow.
                var slower = Chance(random, 50);
                notes = notes.Select(n => n with { Frames = slower ? n.Frames * 2 : (n.Frames + 1) / 2 }).ToList();
                break;
            default:
                // Repeat to the end, or play once and hold the last note.
                loop = loop < 0 ? 0 : -1;
                break;
        }

        var room = Math.Max(steps, MaxWaveSteps);
        while (notes.Sum(n => n.Frames) > room)
        {
            var longest = notes.FindIndex(n => n.Frames == notes.Max(m => m.Frames));
            if (notes[longest].Frames == 1)
            {
                return;   // no space, so nothing changes
            }

            notes[longest] = notes[longest] with { Frames = notes[longest].Frames - 1 };
        }

        ins.Wave = notes.SelectMany(n => Enumerable.Range(0, n.Frames).Select(_ => n.Step.Clone())).ToList();
        ins.WaveLoop = loop < 0 ? -1 : notes.Take(loop).Sum(n => n.Frames);
        var added = ins.Wave.Count - steps;
        if (added > 0 && ins.WaveLoop < 0)
        {
            // Leave time to hear the longer pattern.
            effect.GateFrames += added;
            effect.LengthFrames += added;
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
