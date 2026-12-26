using System.Text.Json;
using System.Text.Json.Serialization;
using KickStudio.Core.Assets;

namespace KickStudio.Core.Sound;

/// <summary>SID waveform and control bits, as written to $d404 (without the gate bit, which the player owns).</summary>
[Flags]
public enum SidWave : byte
{
    None = 0,
    Sync = 0x02,
    Ring = 0x04,
    Test = 0x08,
    Triangle = 0x10,
    Saw = 0x20,
    Pulse = 0x40,
    Noise = 0x80,
}

/// <summary>Filter types, as the high nibble of $d418. None leaves the voice unfiltered.</summary>
[Flags]
public enum SidFilter : byte
{
    None = 0,
    LowPass = 0x10,
    BandPass = 0x20,
    HighPass = 0x40,
}

/// <summary>One frame of an instrument's wave program: the waveform and the note to play.</summary>
public sealed class WaveStep
{
    public SidWave Wave { get; set; } = SidWave.Pulse;

    /// <summary>Semitones above the played note, or the note itself (0 = C-0) when <see cref="Absolute"/>.</summary>
    public int Note { get; set; }

    public bool Absolute { get; set; }

    public WaveStep Clone() => new() { Wave = Wave, Note = Note, Absolute = Absolute };
}

/// <summary>
/// A SID instrument: envelope, a wave program stepped once per frame, pulse sweep, filter and vibrato.
/// Music and sound effects share this format and the same player.
/// </summary>
public sealed class Instrument
{
    public const int MaxWaveSteps = 64;

    public string Name { get; set; } = "instrument";

    /// <summary>Attack (high nibble) and decay (low nibble), $d405.</summary>
    public byte AttackDecay { get; set; } = 0x09;

    /// <summary>Sustain (high nibble) and release (low nibble), $d406.</summary>
    public byte SustainRelease { get; set; } = 0x89;

    public List<WaveStep> Wave { get; set; } = [new WaveStep()];

    /// <summary>The step the wave program jumps back to after its last step, or -1 to stay on the last step.</summary>
    public int WaveLoop { get; set; } = -1;

    /// <summary>Pulse width at note start, 0-4095 ($800 = square).</summary>
    public int PulseStart { get; set; } = 0x800;

    /// <summary>Added to the pulse width every frame (-127 to 127), bouncing between the limits. 0 keeps it still.</summary>
    public int PulseSpeed { get; set; }

    public int PulseLow { get; set; } = 0x200;

    public int PulseHigh { get; set; } = 0xe00;

    public SidFilter Filter { get; set; }

    public int Resonance { get; set; }

    /// <summary>$d416 at note start, 0-255.</summary>
    public int Cutoff { get; set; } = 0x80;

    /// <summary>Added to the cutoff every frame (-127 to 127), stopping at 0 and 255.</summary>
    public int CutoffSpeed { get; set; }

    /// <summary>Frames before vibrato starts.</summary>
    public int VibratoDelay { get; set; }

    /// <summary>Frames per half wave of vibrato.</summary>
    public int VibratoSpeed { get; set; } = 4;

    /// <summary>Frequency change per frame (in SID frequency units). 0 turns vibrato off.</summary>
    public int VibratoDepth { get; set; }

    public Instrument Clone()
    {
        var copy = (Instrument)MemberwiseClone();
        copy.Wave = Wave.Select(w => w.Clone()).ToList();
        return copy;
    }

    /// <summary>Brings every value into the range the player can use.</summary>
    public void Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "instrument" : Name;
        Wave = Wave.Where(w => w is not null).Take(MaxWaveSteps).ToList();
        if (Wave.Count == 0)
        {
            Wave.Add(new WaveStep());
        }

        foreach (var step in Wave)
        {
            step.Wave &= (SidWave)0xfe;
            step.Note = step.Absolute ? Math.Clamp(step.Note, 0, SoundTables.Notes - 1) : Math.Clamp(step.Note, -64, 63);
        }

        WaveLoop = WaveLoop < 0 || WaveLoop >= Wave.Count ? -1 : WaveLoop;
        PulseStart = Math.Clamp(PulseStart, 0, 0xfff);
        PulseSpeed = Math.Clamp(PulseSpeed, -127, 127);
        PulseLow = Math.Clamp(PulseLow, 0x80, 0xf7f);
        PulseHigh = Math.Clamp(PulseHigh, PulseLow, 0xf7f);
        Filter &= SidFilter.LowPass | SidFilter.BandPass | SidFilter.HighPass;
        Resonance = Math.Clamp(Resonance, 0, 15);
        Cutoff = Math.Clamp(Cutoff, 0, 255);
        CutoffSpeed = Math.Clamp(CutoffSpeed, -127, 127);
        VibratoDelay = Math.Clamp(VibratoDelay, 0, 255);
        VibratoSpeed = Math.Clamp(VibratoSpeed, 1, 255);
        VibratoDepth = Math.Clamp(VibratoDepth, 0, 255);
    }

    public static Instrument Preset(string name) => name switch
    {
        "Bass" => new Instrument
        {
            Name = "bass", AttackDecay = 0x08, SustainRelease = 0x88,
            Wave = [new WaveStep { Wave = SidWave.Pulse }], PulseStart = 0x400, PulseSpeed = 24, PulseLow = 0x300, PulseHigh = 0xb00,
        },
        "Lead" => new Instrument
        {
            Name = "lead", AttackDecay = 0x0a, SustainRelease = 0xa9,
            Wave = [new WaveStep { Wave = SidWave.Saw }], VibratoDelay = 12, VibratoSpeed = 3, VibratoDepth = 24,
        },
        "Drum" => new Instrument
        {
            Name = "drum", AttackDecay = 0x08, SustainRelease = 0x08,
            Wave =
            [
                new WaveStep { Wave = SidWave.Noise, Note = 80, Absolute = true },
                new WaveStep { Wave = SidWave.Pulse, Note = 40, Absolute = true },
                new WaveStep { Wave = SidWave.Pulse, Note = 34, Absolute = true },
                new WaveStep { Wave = SidWave.Pulse, Note = 28, Absolute = true },
                new WaveStep { Wave = SidWave.Noise, Note = 60, Absolute = true },
            ],
            PulseStart = 0x800,
        },
        "Hihat" => new Instrument
        {
            Name = "hihat", AttackDecay = 0x00, SustainRelease = 0x04,
            Wave = [new WaveStep { Wave = SidWave.Noise, Note = 90, Absolute = true }],
        },
        "Arpeggio" => new Instrument
        {
            Name = "arpeggio", AttackDecay = 0x09, SustainRelease = 0x89,
            Wave = [new WaveStep { Wave = SidWave.Pulse }, new WaveStep { Wave = SidWave.Pulse, Note = 4 }, new WaveStep { Wave = SidWave.Pulse, Note = 7 }],
            WaveLoop = 0, PulseSpeed = 32, PulseLow = 0x400, PulseHigh = 0xc00,
        },
        _ => new Instrument { Name = name.ToLowerInvariant() },
    };

    public static readonly string[] PresetNames = ["Lead", "Bass", "Drum", "Hihat", "Arpeggio"];
}

/// <summary>A sound effect: an instrument played on one voice for a set time, taking the voice from the music.</summary>
public sealed class SoundEffect
{
    public string Name { get; set; } = "sfx";

    public Instrument Instrument { get; set; } = new();

    /// <summary>The note (0 = C-0, 95 = B-7).</summary>
    public int Note { get; set; } = 48;

    /// <summary>SID voice, 0-2. Voice 3 (index 2) is the usual choice.</summary>
    public int Voice { get; set; } = 2;

    /// <summary>Frames the gate stays on (attack, decay, sustain), 1-255.</summary>
    public int GateFrames { get; set; } = 8;

    /// <summary>Frames the effect owns the voice, including release, 1-255.</summary>
    public int LengthFrames { get; set; } = 25;

    /// <summary>Frequency change per frame: positive slides up, negative down (-255 to 255).</summary>
    public int Slide { get; set; }

    /// <summary>An effect only interrupts one with the same or a lower priority on its voice.</summary>
    public int Priority { get; set; }

    public SoundEffect Clone()
    {
        var copy = (SoundEffect)MemberwiseClone();
        copy.Instrument = Instrument.Clone();
        return copy;
    }

    public void Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "sfx" : Name;
        Instrument ??= new Instrument();
        Instrument.Normalize();
        Note = Math.Clamp(Note, 0, SoundTables.Notes - 1);
        Voice = Math.Clamp(Voice, 0, 2);
        GateFrames = Math.Clamp(GateFrames, 1, 255);
        LengthFrames = Math.Clamp(LengthFrames, 1, 255);
        Slide = Math.Clamp(Slide, -255, 255);
        Priority = Math.Clamp(Priority, 0, 255);
    }
}

/// <summary>A <c>.sound.json</c> asset: a bank of sound effects.</summary>
public sealed class SoundBank
{
    public const string Extension = ".sound.json";

    public int FormatVersion { get; set; } = 1;

    public List<SoundEffect> Effects { get; set; } = [];

    public static SoundBank CreateDefault()
    {
        var bank = new SoundBank
        {
            Effects =
            [
                new SoundEffect
                {
                    Name = "shoot", Note = 72, GateFrames = 2, LengthFrames = 14, Slide = -120,
                    Instrument = new Instrument { Name = "shoot", AttackDecay = 0x08, SustainRelease = 0x08, Wave = [new WaveStep { Wave = SidWave.Saw }] },
                },
                new SoundEffect
                {
                    Name = "explosion", Note = 30, GateFrames = 6, LengthFrames = 50, Slide = -4, Priority = 1,
                    Instrument = new Instrument { Name = "explosion", AttackDecay = 0x0a, SustainRelease = 0x0a, Wave = [new WaveStep { Wave = SidWave.Noise }] },
                },
                new SoundEffect
                {
                    Name = "pickup", Note = 60, GateFrames = 6, LengthFrames = 16,
                    Instrument = new Instrument
                    {
                        Name = "pickup", AttackDecay = 0x00, SustainRelease = 0x08,
                        Wave = [new WaveStep { Wave = SidWave.Triangle }, new WaveStep { Wave = SidWave.Triangle, Note = 4 }, new WaveStep { Wave = SidWave.Triangle, Note = 7 }, new WaveStep { Wave = SidWave.Triangle, Note = 12 }],
                        WaveLoop = 0,
                    },
                },
            ],
        };
        bank.Normalize();
        return bank;
    }

    public void Normalize()
    {
        Effects = Effects.Where(e => e is not null).ToList();
        foreach (var e in Effects)
        {
            e.Normalize();
        }
    }

    public static SoundBank Load(string path) => FromJson(File.ReadAllText(path));

    public static SoundBank FromJson(string json)
    {
        var bank = JsonSerializer.Deserialize<SoundBank>(json, SoundJson.Options) ?? throw new InvalidDataException("Empty sound file.");
        bank.Normalize();
        return bank;
    }

    public string ToJson() => JsonSerializer.Serialize(this, SoundJson.Options);

    public void Save(string path) => File.WriteAllText(path, ToJson());

    public SoundBank Clone() => FromJson(ToJson());
}

/// <summary>One tracker row on one voice.</summary>
public sealed class PatternRow
{
    public const int NoteOff = -2;
    public const int NoNote = -1;

    /// <summary>-1 none, -2 note off (gate off), otherwise 0 (C-0) to 95 (B-7).</summary>
    public int Note { get; set; } = NoNote;

    /// <summary>Instrument number, or -1 to keep the voice's instrument.</summary>
    public int Instrument { get; set; } = -1;

    /// <summary>Command 0-F (see <see cref="Commands"/>); 0 with param 0 is no command.</summary>
    public int Command { get; set; }

    public int Param { get; set; }

    [JsonIgnore]
    public bool IsEmpty => Note == NoNote && Instrument < 0 && Command == 0 && Param == 0;

    [JsonIgnore]
    public bool HasCommand => Command != 0 || Param != 0;

    public PatternRow Clone() => (PatternRow)MemberwiseClone();

    public static readonly (int Code, string Text)[] Commands =
    [
        (0x1, "1xx slide up by xx per frame"),
        (0x2, "2xx slide down by xx per frame"),
        (0x3, "3xx slide to the row's note at xx per frame (no retrigger)"),
        (0xa, "Axx set attack/decay to xx"),
        (0xb, "Bxx set sustain/release to xx"),
        (0xc, "Cxx set the master volume to x (0-F)"),
        (0xf, "Fxx set the speed to xx frames per row"),
        (0x0, "000 stop a slide"),
    ];
}

/// <summary>A run of rows for one voice, used in any voice's order list.</summary>
public sealed class Pattern
{
    public const int MaxRows = 128;

    public string Name { get; set; } = "";

    public List<PatternRow> Rows { get; set; } = [];

    public static Pattern Create(int length = 32) => new() { Rows = Enumerable.Range(0, length).Select(_ => new PatternRow()).ToList() };

    public Pattern Clone() => new() { Name = Name, Rows = Rows.Select(r => r.Clone()).ToList() };
}

/// <summary>One step of a voice's order list: a pattern, played transposed.</summary>
public sealed class OrderEntry
{
    public int Pattern { get; set; }

    public int Transpose { get; set; }

    public OrderEntry Clone() => (OrderEntry)MemberwiseClone();
}

/// <summary>A tune in a song: three order lists (one per voice) and a starting speed.</summary>
public sealed class Subtune
{
    public string Name { get; set; } = "main";

    /// <summary>Frames per row at the start.</summary>
    public int Speed { get; set; } = 6;

    public List<List<OrderEntry>> Orders { get; set; } = [[], [], []];

    /// <summary>Per voice, the order step to jump back to at the end, or -1 to stop the voice.</summary>
    public List<int> Loop { get; set; } = [0, 0, 0];

    /// <summary>For a generated tune: what <see cref="MusicGenerator"/> needs to make one of its parts again.</summary>
    public TuneRecipe? Recipe { get; set; }

    public Subtune Clone() => new()
    {
        Name = Name,
        Speed = Speed,
        Orders = Orders.Select(o => o.Select(e => e.Clone()).ToList()).ToList(),
        Loop = [.. Loop],
        Recipe = Recipe?.Clone(),
    };
}

/// <summary>
/// A <c>.song.json</c> asset: instruments, patterns and one or more subtunes (for title music, in-game music, jingles).
/// The build exports a project's only song with the player and every sound bank, and each of several songs as its own <see cref="SongData"/>.
/// </summary>
public sealed class Song
{
    public const string Extension = ".song.json";
    public const int MaxInstruments = 48;
    public const int MaxPatterns = 128;

    public int FormatVersion { get; set; } = 1;

    /// <summary>Which machine's note table to use. Auto checks the machine in sound_init and picks PAL or NTSC.</summary>
    public VideoTiming Timing { get; set; } = VideoTiming.Auto;

    /// <summary>
    /// On NTSC machines (60 frames a second), the player skips every sixth frame so tunes and effects play at their PAL
    /// speed. Off, everything plays 20% faster on NTSC.
    /// </summary>
    public bool KeepPalTempo { get; set; } = true;

    /// <summary>
    /// Where the player and its data go, such as "$1000". Empty means wherever assets.asm is imported. In a project with
    /// several songs, where this song's data goes.
    /// </summary>
    public string? Address { get; set; }

    /// <summary>For .sid export: the tune's title, author and release line.</summary>
    public string? Title { get; set; }

    public string? Author { get; set; }

    public string? Released { get; set; }

    public List<Instrument> Instruments { get; set; } = [];

    public List<Pattern> Patterns { get; set; } = [];

    public List<Subtune> Subtunes { get; set; } = [];

    public static Song CreateDefault()
    {
        var song = new Song
        {
            Instruments = [Instrument.Preset("Lead"), Instrument.Preset("Bass"), Instrument.Preset("Drum"), Instrument.Preset("Hihat")],
            Patterns = [Pattern.Create(), Pattern.Create(), Pattern.Create()],
            Subtunes = [new Subtune { Orders = [[new OrderEntry { Pattern = 0 }], [new OrderEntry { Pattern = 1 }], [new OrderEntry { Pattern = 2 }]] }],
        };

        // A small starting groove so Play makes a sound straight away.
        int[] melody = [48, -1, 55, -1, 52, -1, 55, 57, -1, 55, -1, 52, 50, -1, 48, -1];
        for (var i = 0; i < 32; i++)
        {
            var m = melody[i % 16];
            if (m >= 0)
            {
                song.Patterns[0].Rows[i] = new PatternRow { Note = m + (i >= 16 ? 2 : 0), Instrument = 0 };
            }

            if (i % 4 == 0)
            {
                song.Patterns[1].Rows[i] = new PatternRow { Note = (i >= 16 ? 26 : 24), Instrument = 1 };
            }

            song.Patterns[2].Rows[i] = new PatternRow { Note = 48, Instrument = i % 8 == 4 ? 2 : 3 };
            if (i % 2 == 1)
            {
                song.Patterns[2].Rows[i] = new PatternRow();
            }
        }

        song.Normalize();
        return song;
    }

    public void Normalize()
    {
        Instruments = Instruments.Where(i => i is not null).Take(MaxInstruments).ToList();
        if (Instruments.Count == 0)
        {
            Instruments.Add(Instrument.Preset("Lead"));
        }

        foreach (var ins in Instruments)
        {
            ins.Normalize();
        }

        Patterns = Patterns.Where(p => p is not null).Take(MaxPatterns).ToList();
        if (Patterns.Count == 0)
        {
            Patterns.Add(Pattern.Create());
        }

        foreach (var p in Patterns)
        {
            p.Rows = p.Rows.Where(r => r is not null).Take(Pattern.MaxRows).ToList();
            if (p.Rows.Count == 0)
            {
                p.Rows.Add(new PatternRow());
            }

            foreach (var r in p.Rows)
            {
                r.Note = r.Note is PatternRow.NoteOff ? PatternRow.NoteOff : r.Note < 0 ? PatternRow.NoNote : Math.Min(r.Note, SoundTables.Notes - 1);
                r.Instrument = r.Instrument < 0 || r.Instrument >= Instruments.Count ? -1 : r.Instrument;
                r.Command = Math.Clamp(r.Command, 0, 15);
                r.Param = Math.Clamp(r.Param, 0, 255);
            }
        }

        Subtunes = Subtunes.Where(s => s is not null).Take(64).ToList();
        if (Subtunes.Count == 0)
        {
            Subtunes.Add(new Subtune());
        }

        foreach (var s in Subtunes)
        {
            s.Name = string.IsNullOrWhiteSpace(s.Name) ? "tune" : s.Name;
            s.Speed = Math.Clamp(s.Speed, 1, 255);
            s.Recipe = s.Recipe?.IsValid() == true ? s.Recipe : null;
            s.Orders ??= [];
            while (s.Orders.Count < 3)
            {
                s.Orders.Add([]);
            }

            s.Orders = s.Orders.Take(3).Select(o => (o ?? []).Where(e => e is not null).Take(100).ToList()).ToList();
            foreach (var e in s.Orders.SelectMany(o => o))
            {
                e.Pattern = Math.Clamp(e.Pattern, 0, Patterns.Count - 1);
                e.Transpose = Math.Clamp(e.Transpose, -32, 31);
            }

            s.Loop ??= [];
            while (s.Loop.Count < 3)
            {
                s.Loop.Add(0);
            }

            s.Loop = s.Loop.Take(3).Select((l, v) => l < 0 || l >= s.Orders[v].Count ? (l < 0 ? -1 : 0) : l).ToList();
        }
    }

    public static Song Load(string path) => FromJson(File.ReadAllText(path));

    public static Song FromJson(string json)
    {
        var song = JsonSerializer.Deserialize<Song>(json, SoundJson.Options) ?? throw new InvalidDataException("Empty song file.");
        song.Normalize();
        return song;
    }

    public string ToJson() => JsonSerializer.Serialize(this, SoundJson.Options);

    public void Save(string path) => File.WriteAllText(path, ToJson());

    public Song Clone() => FromJson(ToJson());

    public static string NoteName(int note) => note switch
    {
        PatternRow.NoNote => "---",
        PatternRow.NoteOff => "===",
        _ => NoteNames[note % 12] + (note / 12).ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public static readonly string[] NoteNames = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"];
}

internal static class SoundJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}
