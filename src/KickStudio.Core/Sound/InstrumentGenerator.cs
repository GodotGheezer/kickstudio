namespace KickStudio.Core.Sound;

/// <summary>The kinds of instrument <see cref="InstrumentGenerator"/> can make.</summary>
public enum GeneratedInstrument
{
    Lead,
    Bass,
    Pluck,
    Pad,
    Bell,
    MajorChord,
    MinorChord,
    Kick,
    Snare,
    HiHat,
    Tom,

    /// <summary>Any settings that still play in tune.</summary>
    Random,
}

/// <summary>
/// Makes random tracker instruments of a chosen kind, and variations of existing ones. Pitched ones always settle on the
/// note that is played (or its octave), so they stay in tune in any song.
/// </summary>
public static class InstrumentGenerator
{
    public static string Name(GeneratedInstrument kind) => kind switch
    {
        GeneratedInstrument.MajorChord => "Major chord",
        GeneratedInstrument.MinorChord => "Minor chord",
        GeneratedInstrument.HiHat => "Hi-hat",
        _ => kind.ToString(),
    };

    public static Instrument Generate(GeneratedInstrument kind, Random random)
    {
        var mood = Pick(random, Enum.GetValues<TuneMood>());
        var instrument = kind switch
        {
            GeneratedInstrument.Lead => Lead(mood, random),
            GeneratedInstrument.Bass => Bass(random),
            GeneratedInstrument.Pluck => Pluck(random),
            GeneratedInstrument.Pad => Pad(random),
            GeneratedInstrument.Bell => Bell(random),
            GeneratedInstrument.MajorChord => Chords(mood, random)[0],
            GeneratedInstrument.MinorChord => Chords(mood, random)[1],
            GeneratedInstrument.Kick => KickDrum(random),
            GeneratedInstrument.Snare => SnareDrum(random),
            GeneratedInstrument.HiHat => HiHat(random),
            GeneratedInstrument.Tom => Tom(random),
            _ => Anything(random),
        };
        instrument.Normalize();
        return instrument;
    }

    /// <summary>
    /// A variation with two or three changes to its tone or envelope. It keeps its name and which notes it plays: a chord
    /// stays that chord, and a drum stays a drum.
    /// </summary>
    public static Instrument Mutate(Instrument instrument, Random random)
    {
        var copy = instrument.Clone();
        copy.Normalize();
        var before = Describe(copy);
        var changes = random.Next(2, 4);
        for (var attempt = 0; attempt < 60 && changes > 0; attempt++)
        {
            var was = Describe(copy);
            Change(copy, random);
            copy.Normalize();
            var now = Describe(copy);
            changes -= now != was && now != before ? 1 : 0;
        }

        return copy;
    }

    internal static bool IsDrum(Instrument instrument) => instrument.Wave.All(w => w.Absolute);

    internal static bool IsSoft(TuneMood mood) => mood is TuneMood.Calm or TuneMood.Mysterious;

    private static string Describe(Instrument i) => new SoundBank { Effects = [new SoundEffect { Instrument = i }] }.ToJson();

    private static void Change(Instrument ins, Random r)
    {
        switch (r.Next(IsDrum(ins) ? 4 : 7))
        {
            case 0:
                // Another plain waveform, wherever one of them is used.
                SidWave[] plain = [SidWave.Triangle, SidWave.Saw, SidWave.Pulse];
                var used = ins.Wave.Select(w => w.Wave).Where(w => plain.Contains(w)).ToArray();
                if (used.Length > 0)
                {
                    var (from, to) = (Pick(r, used), Pick(r, plain));
                    ins.Wave.Where(w => w.Wave == from).ToList().ForEach(w => w.Wave = to);
                }

                break;
            case 1:
                if (ins.Wave.Any(w => w.Wave.HasFlag(SidWave.Pulse)))
                {
                    SetPulse(ins, r);
                }

                break;
            case 2:
                var decay = Math.Clamp((ins.AttackDecay & 15) + Pick(r, -2, -1, 1, 2), 2, 12);
                ins.AttackDecay = (byte)((ins.AttackDecay & 0xf0) | decay);
                break;
            case 3:
                if (IsDrum(ins))
                {
                    // Tune the drum up or down.
                    var move = Pick(r, -6, -4, -2, 2, 4, 6);
                    ins.Wave.ForEach(w => w.Note += move);
                    break;
                }

                var sustain = Math.Clamp((ins.SustainRelease >> 4) + Pick(r, -3, -2, 2, 3), 2, 13);
                var release = Math.Clamp((ins.SustainRelease & 15) + Pick(r, -2, -1, 1, 2), 3, 11);
                ins.SustainRelease = (byte)((sustain << 4) | release);
                break;
            case 4:
                ins.VibratoDepth = ins.VibratoDepth > 0 && Chance(r, 30) ? 0 : r.Next(10, 60);
                ins.VibratoSpeed = r.Next(2, 6);
                ins.VibratoDelay = r.Next(0, 25);
                break;
            case 5:
                ins.AttackDecay = (byte)((r.Next(0, 6) << 4) | (ins.AttackDecay & 15));
                break;
            default:
                if (ins.WaveLoop < 0)
                {
                    // A bite at the start: add one, or take the first frame off.
                    if (ins.Wave.Count > 1 && Chance(r, 50))
                    {
                        ins.Wave.RemoveAt(0);
                    }
                    else if (ins.Wave.Count < 8)
                    {
                        ins.Wave.Insert(0, new WaveStep { Wave = Pick(r, SidWave.Noise, ins.Wave[0].Wave), Note = Pick(r, 12, 24) });
                    }
                }
                else if (ins.WaveLoop == 0)
                {
                    ins.Wave.Reverse();   // the arpeggio runs the other way
                }

                break;
        }
    }

    internal static Instrument Bass(Random r)
    {
        var ins = new Instrument
        {
            Name = "bass",
            AttackDecay = (byte)r.Next(8, 11),
            SustainRelease = (byte)((r.Next(6, 11) << 4) | r.Next(5, 9)),
            Wave = [new WaveStep { Wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Saw, SidWave.Triangle) }],
        };
        SetPulse(ins, r);
        if (Chance(r, 25))
        {
            ins.Wave.Insert(0, new WaveStep { Wave = Pick(r, SidWave.Noise, SidWave.Pulse), Note = Pick(r, 12, 24) });
        }

        if (ins.Wave[^1].Wave != SidWave.Triangle && Chance(r, 40))
        {
            LowPass(ins, r);
        }

        return ins;
    }

    private static Instrument Pluck(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Saw, SidWave.Triangle);
        var ins = new Instrument
        {
            Name = "pluck",
            AttackDecay = (byte)r.Next(6, 10),
            SustainRelease = (byte)((r.Next(0, 4) << 4) | r.Next(5, 10)),
            Wave = [new WaveStep { Wave = wave }],
        };
        SetPulse(ins, r);
        ins.PulseSpeed = r.Next(30, 120);
        if (Chance(r, 60))
        {
            ins.Wave.Insert(0, new WaveStep { Wave = Pick(r, SidWave.Noise, SidWave.Pulse, SidWave.Saw), Note = Pick(r, 12, 12, 24) });
        }

        return ins;
    }

    private static Instrument Pad(Random r)
    {
        var ins = new Instrument
        {
            Name = "pad",
            AttackDecay = (byte)((r.Next(8, 11) << 4) | r.Next(9, 12)),
            SustainRelease = (byte)((r.Next(7, 12) << 4) | r.Next(9, 12)),
            Wave = [new WaveStep { Wave = Pick(r, SidWave.Pulse, SidWave.Triangle, SidWave.Saw) }],
            VibratoDelay = r.Next(10, 40), VibratoSpeed = r.Next(4, 9), VibratoDepth = r.Next(4, 20),
        };
        SetPulse(ins, r);
        ins.PulseSpeed = r.Next(4, 20);
        if (ins.Wave[0].Wave != SidWave.Triangle && Chance(r, 40))
        {
            LowPass(ins, r);
            ins.CutoffSpeed = Pick(r, -1, 1);
        }

        return ins;
    }

    private static Instrument Bell(Random r)
    {
        // A bright overtone for a frame or two, then a long, soft ring.
        var strike = Pick(r, SidWave.Pulse, SidWave.Triangle, SidWave.Saw);
        var ins = new Instrument
        {
            Name = "bell",
            AttackDecay = (byte)r.Next(9, 12),
            SustainRelease = (byte)r.Next(9, 12),
            Wave = [.. Enumerable.Repeat(Pick(r, 12, 19, 24, 28), r.Next(1, 4)).Select(n => new WaveStep { Wave = strike, Note = n }), new WaveStep { Wave = SidWave.Triangle, Note = Pick(r, 0, 0, 12) }],
            VibratoDelay = r.Next(6, 20), VibratoSpeed = r.Next(2, 5), VibratoDepth = Chance(r, 50) ? r.Next(8, 40) : 0,
        };
        SetPulse(ins, r);
        return ins;
    }

    internal static Instrument HiHat(Random r) => new()
    {
        Name = "hihat", AttackDecay = (byte)r.Next(0, 4), SustainRelease = (byte)r.Next(2, 5),
        Wave = [new WaveStep { Wave = SidWave.Noise, Note = r.Next(84, 95), Absolute = true }],
    };

    private static Instrument Tom(Random r)
    {
        var wave = Pick(r, SidWave.Triangle, SidWave.Pulse);
        var top = r.Next(46, 66);
        var fall = r.Next(1, 4);
        return new Instrument
        {
            Name = "tom", AttackDecay = (byte)r.Next(8, 10), SustainRelease = (byte)r.Next(7, 10), PulseStart = 0x800,
            Wave = [new WaveStep { Wave = SidWave.Noise, Note = r.Next(60, 80), Absolute = true }, .. Enumerable.Range(0, r.Next(6, 10)).Select(i => new WaveStep { Wave = wave, Note = top - (i * fall), Absolute = true })],
        };
    }

    private static Instrument Anything(Random r)
    {
        SidWave[] waves = [SidWave.Pulse, SidWave.Saw, SidWave.Triangle];
        var ins = new Instrument
        {
            Name = "random",
            AttackDecay = (byte)((r.Next(0, 10) << 4) | r.Next(4, 12)),
            SustainRelease = (byte)((r.Next(3, 15) << 4) | r.Next(3, 12)),
            Wave = [.. Enumerable.Range(0, r.Next(0, 5)).Select(_ => new WaveStep { Wave = Chance(r, 25) ? SidWave.Noise : Pick(r, waves), Note = Pick(r, 0, 7, 12, 19, 24, -12) }), new WaveStep { Wave = Pick(r, waves) }],
            VibratoDelay = r.Next(0, 30), VibratoSpeed = r.Next(1, 8), VibratoDepth = Chance(r, 60) ? r.Next(8, 90) : 0,
        };
        SetPulse(ins, r);
        ins.PulseSpeed = r.Next(-120, 121);
        if (Chance(r, 35))
        {
            // Two octaves in turn.
            ins.Wave.Add(new WaveStep { Wave = Pick(r, waves), Note = Pick(r, 12, -12) });
            ins.WaveLoop = ins.Wave.Count - 2;
        }

        if (Chance(r, 25))
        {
            LowPass(ins, r);
        }

        return ins;
    }

    private static void LowPass(Instrument ins, Random r)
    {
        ins.Filter = SidFilter.LowPass;
        ins.Resonance = r.Next(4, 13);
        ins.Cutoff = r.Next(0x38, 0x90);
        ins.CutoffSpeed = -r.Next(1, 5);
    }

    internal static Instrument Lead(TuneMood mood, Random r)
    {
        var soft = IsSoft(mood);
        var wave = soft ? Pick(r, SidWave.Triangle, SidWave.Triangle, SidWave.Pulse, SidWave.Saw) : Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Saw, SidWave.Triangle);
        var ins = new Instrument
        {
            Name = "lead",
            AttackDecay = (byte)(((soft ? r.Next(2, 7) : r.Next(0, 3)) << 4) | r.Next(8, 11)),
            SustainRelease = (byte)((r.Next(8, 12) << 4) | (soft ? r.Next(8, 11) : r.Next(5, 10))),
            Wave = [new WaveStep { Wave = wave }],
            VibratoDelay = r.Next(8, 20),
            VibratoSpeed = r.Next(2, 5),
            VibratoDepth = Chance(r, 80) ? r.Next(12, 50) : 0,
        };
        SetPulse(ins, r);
        if (!soft && Chance(r, 35))
        {
            // A bite at the start: a frame of noise, or of the octave above.
            ins.Wave.Insert(0, Chance(r, 40) ? new WaveStep { Wave = SidWave.Noise, Note = 24 } : new WaveStep { Wave = wave, Note = 12 });
        }

        return ins;
    }

    internal static Instrument KickDrum(Random r)
    {
        var wave = Pick(r, SidWave.Pulse, SidWave.Triangle);
        var top = r.Next(42, 54);
        var fall = r.Next(4, 8);
        return new Instrument
        {
            Name = "kick", AttackDecay = (byte)r.Next(7, 9), SustainRelease = 0x07, PulseStart = 0x800,
            Wave =
            [
                new WaveStep { Wave = SidWave.Noise, Note = r.Next(64, 84), Absolute = true },
                .. Enumerable.Range(0, 5).Select(i => new WaveStep { Wave = wave, Note = Math.Max(16, top - (i * fall)), Absolute = true }),
            ],
        };
    }

    internal static Instrument SnareDrum(Random r)
    {
        var high = r.Next(70, 88);
        var tone = r.Next(42, 54);
        return new Instrument
        {
            Name = "snare", AttackDecay = (byte)r.Next(7, 10), SustainRelease = (byte)r.Next(6, 9), PulseStart = 0x800,
            Wave =
            [
                new WaveStep { Wave = SidWave.Noise, Note = high, Absolute = true },
                new WaveStep { Wave = SidWave.Pulse, Note = tone, Absolute = true },
                new WaveStep { Wave = SidWave.Pulse, Note = tone - 5, Absolute = true },
                new WaveStep { Wave = SidWave.Noise, Note = high - r.Next(2, 8), Absolute = true },
            ],
        };
    }

    /// <summary>A major and a minor chord, each an arpeggio fast enough to hear as one sound.</summary>
    internal static List<Instrument> Chords(TuneMood mood, Random r)
    {
        var soft = IsSoft(mood);
        var wave = Pick(r, SidWave.Pulse, SidWave.Pulse, SidWave.Triangle, SidWave.Saw);
        var hold = r.Next(1, 3);
        var octave = Chance(r, 40);
        var down = Chance(r, 30);
        var model = new Instrument
        {
            AttackDecay = (byte)(((soft ? r.Next(0, 5) : 0) << 4) | r.Next(8, 11)),
            SustainRelease = (byte)((r.Next(soft ? 4 : 2, 7) << 4) | r.Next(6, 10)),
            WaveLoop = 0,
        };
        SetPulse(model, r);
        return new[] { ("major", 4), ("minor", 3) }.Select(x =>
        {
            var ins = model.Clone();
            ins.Name = x.Item1;
            int[] notes = octave ? [0, x.Item2, 7, 12] : [0, x.Item2, 7];
            ins.Wave = (down ? notes.Reverse() : notes).SelectMany(n => Enumerable.Range(0, hold).Select(_ => new WaveStep { Wave = wave, Note = n })).ToList();
            return ins;
        }).ToList();
    }

    private static void SetPulse(Instrument ins, Random r)
    {
        ins.PulseStart = r.Next(0x200, 0x900);
        ins.PulseSpeed = r.Next(8, 48);
        ins.PulseLow = 0x180;
        ins.PulseHigh = r.Next(0x800, 0xe00);
    }

    private static bool Chance(Random r, int percent) => r.Next(100) < percent;

    private static T Pick<T>(Random r, params T[] items) => items[r.Next(items.Length)];
}
