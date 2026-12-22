using KickStudio.Core.Assets;

namespace KickStudio.Core.Sound;

/// <summary>
/// A song and sound banks compiled into the byte tables the player reads. The in-app player (<see cref="SoundPlayer"/>)
/// and the exported 6502 player read exactly these bytes, so what you hear in the editor is what the C64 plays.
/// </summary>
public sealed class SoundTables
{
    public const int Notes = 96;
    public const double PalClock = 985248;
    public const double NtscClock = 1022727;

    // Pattern bytes.
    public const byte EmptyRow = 0x60;
    public const byte NoteOffRow = 0x61;
    public const byte RunBase = 0x80;
    public const byte InstrumentBase = 0xc0;
    public const byte CommandBase = 0xf0;
    public const byte PatternEnd = 0xff;

    // Order list bytes.
    public const byte TransposeBase = 0xa0;
    public const byte OrderLoop = 0xff;
    public const byte OrderStop = 0xfe;

    /// <summary>The speed command (F) is stored as $fe, because $ff ends a pattern.</summary>
    public const int SpeedCode = 0xe;

    public static readonly int[] SupportedCommands = [0x1, 0x2, 0x3, 0xa, 0xb, 0xc, 0xf];

    public VideoTiming Timing { get; init; }

    /// <summary>On NTSC, skip every sixth sound_play so the tempo matches PAL (see <see cref="Song.KeepPalTempo"/>).</summary>
    public bool KeepPalTempo { get; init; }

    public int MusicInstruments { get; init; }

    // Instruments, struct of arrays (music instruments first, then one per sound effect).
    public byte[] Ad = [], Sr = [], WaveStart = [], PwLo = [], PwHi = [], PwSpeed = [], PwMinLo = [], PwMinHi = [], PwMaxLo = [], PwMaxHi = [];
    public byte[] Filter = [], Resonance = [], Cutoff = [], CutoffSpeed = [], VibDelay = [], VibSpeed = [], VibDepth = [];

    // Wave programs.
    public byte[] WtWave = [], WtNote = [], WtNext = [];

    /// <summary>All patterns, then all order lists.</summary>
    public byte[] Data = [];

    public int[] PatternOffsets = [];

    public int PatternBytes;

    public byte[] SubtuneSpeed = [];

    /// <summary>[subtune * 3 + voice].</summary>
    public int[] OrderOffsets = [];

    /// <summary>[subtune * 3 + voice]: where each order step starts, relative to its order list (for the editor).</summary>
    public List<int[]> OrderEntryOffsets { get; } = [];

    public byte[] SfxInstrument = [], SfxNote = [], SfxVoice = [], SfxGate = [], SfxLength = [], SfxCommand = [], SfxParam = [], SfxPriority = [];

    public List<string> SubtuneNames { get; } = [];

    public List<string> SfxNames { get; } = [];

    public int InstrumentCount => Ad.Length;

    public static ushort[] FrequencyTable(double clock)
    {
        var table = new ushort[Notes];
        for (var n = 0; n < Notes; n++)
        {
            var hz = 440.0 * Math.Pow(2, (n - 57) / 12.0);
            table[n] = (ushort)Math.Min(65535, Math.Round(hz * 16777216.0 / clock));
        }

        return table;
    }

    public static readonly ushort[] PalFrequencies = FrequencyTable(PalClock);
    public static readonly ushort[] NtscFrequencies = FrequencyTable(NtscClock);

    public static SoundTables Compile(Song? song, IEnumerable<SoundBank> banks)
    {
        var effects = banks.SelectMany(b => b.Effects).ToList();
        var instruments = new List<Instrument>(song?.Instruments ?? []);
        instruments.AddRange(effects.Select(e => e.Instrument));
        if (instruments.Count > 255)
        {
            throw new InvalidDataException($"Too many instruments and sound effects ({instruments.Count}); the player handles 255.");
        }

        var t = new SoundTables { Timing = song?.Timing ?? VideoTiming.Auto, KeepPalTempo = song?.KeepPalTempo ?? true, MusicInstruments = song?.Instruments.Count ?? 0 };
        int n = instruments.Count;
        t.Ad = new byte[n]; t.Sr = new byte[n]; t.WaveStart = new byte[n]; t.PwLo = new byte[n]; t.PwHi = new byte[n]; t.PwSpeed = new byte[n];
        t.PwMinLo = new byte[n]; t.PwMinHi = new byte[n]; t.PwMaxLo = new byte[n]; t.PwMaxHi = new byte[n]; t.Filter = new byte[n]; t.Resonance = new byte[n];
        t.Cutoff = new byte[n]; t.CutoffSpeed = new byte[n]; t.VibDelay = new byte[n]; t.VibSpeed = new byte[n]; t.VibDepth = new byte[n];
        var wave = new List<byte>();
        var note = new List<byte>();
        var next = new List<byte>();

        // Instruments with identical wave programs share one copy. The song editor relies on this: it adds a jam effect
        // for every instrument, and those copies would otherwise use up the steps a second time.
        var shared = new Dictionary<string, int>();
        for (var i = 0; i < n; i++)
        {
            var ins = instruments[i];
            t.Ad[i] = ins.AttackDecay;
            t.Sr[i] = ins.SustainRelease;
            var steps = ins.Wave.Count;
            var stepWave = new byte[steps];
            var stepNote = new byte[steps];
            var stepNext = new int[steps];
            for (var s = 0; s < steps; s++)
            {
                var step = ins.Wave[s];
                stepWave[s] = (byte)((byte)step.Wave & 0xfe);
                stepNote[s] = step.Absolute ? (byte)(0x80 | step.Note) : (byte)((step.Note + 0x40) & 0x7f);
                stepNext[s] = s < steps - 1 ? s + 1 : ins.WaveLoop >= 0 ? ins.WaveLoop : s;
            }

            var key = string.Join(',', Enumerable.Range(0, steps).Select(s => $"{stepWave[s]}:{stepNote[s]}:{stepNext[s]}"));
            if (!shared.TryGetValue(key, out var start))
            {
                start = wave.Count;
                if (start + steps > 256)
                {
                    throw new InvalidDataException("The wave programs of all instruments and sound effects add up to more than 256 steps (identical programs count once).");
                }

                shared[key] = start;
                for (var s = 0; s < steps; s++)
                {
                    wave.Add(stepWave[s]);
                    note.Add(stepNote[s]);
                    next.Add((byte)(start + stepNext[s]));
                }
            }

            t.WaveStart[i] = (byte)start;
            t.PwLo[i] = (byte)ins.PulseStart;
            t.PwHi[i] = (byte)(ins.PulseStart >> 8);
            t.PwSpeed[i] = (byte)(sbyte)ins.PulseSpeed;
            t.PwMinLo[i] = (byte)ins.PulseLow;
            t.PwMinHi[i] = (byte)(ins.PulseLow >> 8);
            t.PwMaxLo[i] = (byte)ins.PulseHigh;
            t.PwMaxHi[i] = (byte)(ins.PulseHigh >> 8);
            t.Filter[i] = (byte)ins.Filter;
            t.Resonance[i] = (byte)(ins.Resonance << 4);
            t.Cutoff[i] = (byte)ins.Cutoff;
            t.CutoffSpeed[i] = (byte)(sbyte)ins.CutoffSpeed;
            t.VibDelay[i] = (byte)ins.VibratoDelay;
            t.VibSpeed[i] = (byte)ins.VibratoSpeed;
            t.VibDepth[i] = (byte)ins.VibratoDepth;
        }

        if (wave.Count == 0)
        {
            // Keeps the tables non-empty, so the player assembles even without sounds.
            wave.Add(0);
            note.Add(0x40);
            next.Add(0);
        }

        t.WtWave = [.. wave];
        t.WtNote = [.. note];
        t.WtNext = [.. next];

        var data = new List<byte>();
        var patterns = song?.Patterns ?? [];
        t.PatternOffsets = new int[patterns.Count];
        for (var p = 0; p < patterns.Count; p++)
        {
            t.PatternOffsets[p] = data.Count;
            data.AddRange(EncodePattern(patterns[p]));
        }

        t.PatternBytes = data.Count;
        var subtunes = song?.Subtunes ?? [];
        t.SubtuneSpeed = subtunes.Select(s => (byte)s.Speed).ToArray();
        t.OrderOffsets = new int[subtunes.Count * 3];
        for (var s = 0; s < subtunes.Count; s++)
        {
            t.SubtuneNames.Add(subtunes[s].Name);
            for (var v = 0; v < 3; v++)
            {
                t.OrderOffsets[(s * 3) + v] = data.Count;
                data.AddRange(EncodeOrders(subtunes[s].Orders[v], subtunes[s].Loop[v], out var entries));
                t.OrderEntryOffsets.Add(entries);
            }
        }

        t.Data = [.. data];

        var count = effects.Count;
        t.SfxInstrument = new byte[count]; t.SfxNote = new byte[count]; t.SfxVoice = new byte[count]; t.SfxGate = new byte[count];
        t.SfxLength = new byte[count]; t.SfxCommand = new byte[count]; t.SfxParam = new byte[count]; t.SfxPriority = new byte[count];
        for (var e = 0; e < count; e++)
        {
            var fx = effects[e];
            t.SfxNames.Add(fx.Name);
            t.SfxInstrument[e] = (byte)(t.MusicInstruments + e);
            t.SfxNote[e] = (byte)fx.Note;
            t.SfxVoice[e] = (byte)fx.Voice;
            t.SfxGate[e] = (byte)fx.GateFrames;
            t.SfxLength[e] = (byte)fx.LengthFrames;
            t.SfxCommand[e] = (byte)(fx.Slide > 0 ? 1 : fx.Slide < 0 ? 2 : 0);
            t.SfxParam[e] = (byte)Math.Abs(fx.Slide);
            t.SfxPriority[e] = (byte)fx.Priority;
        }

        return t;
    }

    /// <summary>
    /// The tables of a player that several songs share: the sound effects, with room in front of their instruments and wave
    /// steps for the largest song's, which music_start copies in. There are no patterns or tunes in it.
    /// </summary>
    /// <param name="songs">Each song compiled without sound banks.</param>
    public static SoundTables CompileShared(IReadOnlyList<SoundTables> songs, IEnumerable<SoundBank> banks)
    {
        var fx = Compile(null, banks);
        var instruments = songs.Max(s => s.InstrumentCount);
        var steps = songs.Max(s => s.WtWave.Length);
        var effects = fx.SfxNames.Count;
        if (instruments + effects > 255)
        {
            throw new InvalidDataException($"Too many instruments and sound effects ({instruments} in the largest song and {effects} effects); the player handles 255.");
        }

        var fxSteps = effects == 0 ? 0 : fx.WtWave.Length;
        if (steps + fxSteps > 256)
        {
            throw new InvalidDataException($"The wave programs of the largest song ({steps} steps) and the sound effects ({fxSteps} steps) add up to more than 256 steps.");
        }

        byte[] After(int room, byte[] values, int add = 0) => [.. new byte[room], .. values.Select(v => (byte)(v + add))];
        byte[] Ins(byte[] values, int add = 0) => After(instruments, values, add);
        byte[] Wave(byte[] values, int add = 0) => After(steps, effects == 0 ? [] : values, add);
        var t = new SoundTables
        {
            Timing = SharedTiming(songs), KeepPalTempo = songs[0].KeepPalTempo, MusicInstruments = instruments,
            Ad = Ins(fx.Ad), Sr = Ins(fx.Sr), WaveStart = Ins(fx.WaveStart, steps), PwLo = Ins(fx.PwLo), PwHi = Ins(fx.PwHi), PwSpeed = Ins(fx.PwSpeed),
            PwMinLo = Ins(fx.PwMinLo), PwMinHi = Ins(fx.PwMinHi), PwMaxLo = Ins(fx.PwMaxLo), PwMaxHi = Ins(fx.PwMaxHi), Filter = Ins(fx.Filter),
            Resonance = Ins(fx.Resonance), Cutoff = Ins(fx.Cutoff), CutoffSpeed = Ins(fx.CutoffSpeed), VibDelay = Ins(fx.VibDelay), VibSpeed = Ins(fx.VibSpeed), VibDepth = Ins(fx.VibDepth),
            WtWave = Wave(fx.WtWave), WtNote = Wave(fx.WtNote), WtNext = Wave(fx.WtNext, steps),
            SfxInstrument = After(0, fx.SfxInstrument, instruments), SfxNote = fx.SfxNote, SfxVoice = fx.SfxVoice, SfxGate = fx.SfxGate,
            SfxLength = fx.SfxLength, SfxCommand = fx.SfxCommand, SfxParam = fx.SfxParam, SfxPriority = fx.SfxPriority,
        };
        t.SfxNames.AddRange(fx.SfxNames);
        return t;
    }

    /// <summary>The songs' timing if they agree, else Auto, which has both note tables and picks the machine's.</summary>
    private static VideoTiming SharedTiming(IReadOnlyList<SoundTables> songs) =>
        songs.All(s => s.Timing == songs[0].Timing) ? songs[0].Timing : VideoTiming.Auto;

    public static byte[] EncodePattern(Pattern pattern)
    {
        var bytes = new List<byte>();
        var empty = 0;
        void Flush()
        {
            while (empty > 0)
            {
                var chunk = Math.Min(empty, 64);
                bytes.Add((byte)(RunBase + chunk - 1));
                empty -= chunk;
            }
        }

        foreach (var row in pattern.Rows)
        {
            var command = SupportedCommands.Contains(row.Command) ? row.Command : 0;
            if (row.Note == PatternRow.NoNote && command == 0)
            {
                empty++;
                continue;
            }

            Flush();
            if (row.Note >= 0 && row.Instrument >= 0)
            {
                bytes.Add((byte)(InstrumentBase + row.Instrument));
            }

            if (command != 0)
            {
                bytes.Add((byte)(CommandBase + (command == 0xf ? SpeedCode : command)));
                bytes.Add((byte)row.Param);
            }

            bytes.Add(row.Note >= 0 ? (byte)row.Note : row.Note == PatternRow.NoteOff ? NoteOffRow : EmptyRow);
        }

        Flush();
        bytes.Add(PatternEnd);
        return [.. bytes];
    }

    public static byte[] EncodeOrders(List<OrderEntry> orders, int loop) => EncodeOrders(orders, loop, out _);

    public static byte[] EncodeOrders(List<OrderEntry> orders, int loop, out int[] offsets)
    {
        var bytes = new List<byte>();
        offsets = new int[orders.Count];
        int? transpose = null;
        for (var j = 0; j < orders.Count; j++)
        {
            offsets[j] = bytes.Count;
            if (transpose != orders[j].Transpose || j == loop)
            {
                transpose = orders[j].Transpose;
                bytes.Add((byte)(TransposeBase + transpose.Value));
            }

            bytes.Add((byte)orders[j].Pattern);
        }

        if (loop >= 0 && loop < orders.Count)
        {
            bytes.Add(OrderLoop);
            bytes.Add((byte)offsets[loop]);
        }
        else
        {
            bytes.Add(OrderStop);
        }

        return [.. bytes];
    }
}
