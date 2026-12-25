namespace KickStudio.Core.Sound;

/// <summary>The character of a generated tune: its scale, chords, tempo, rhythms and instruments follow from it.</summary>
public enum TuneMood
{
    Heroic,
    Happy,
    Action,
    Dark,
    Mysterious,
    Calm,
}

public enum TuneScale
{
    Major,
    Minor,
    Dorian,
    Phrygian,
    Mixolydian,
    Lydian,
}

/// <summary>The parts of a generated tune. Each has the voice of the same number.</summary>
public enum TunePart
{
    Melody,
    Bass,

    /// <summary>Drums, with chords (fast arpeggios) between the hits.</summary>
    Drums,
}

/// <summary>
/// What the parts of a generated tune have in common. It is saved with the tune, so one part can be made again to fit the
/// others, also after the file has been closed.
/// </summary>
public sealed class TuneRecipe
{
    public TuneMood Mood { get; set; }

    /// <summary>The key note, 0 (C) to 11 (B).</summary>
    public int Key { get; set; }

    public TuneScale Scale { get; set; }

    /// <summary>The chord of each bar, as the scale step it is built on (0 to 6).</summary>
    public List<int> Chords { get; set; } = [];

    public TuneRecipe Clone()
    {
        var copy = (TuneRecipe)MemberwiseClone();
        copy.Chords = [.. Chords];
        return copy;
    }

    /// <summary>Whether <see cref="MusicGenerator"/> can use it (a script or a person may have edited the file).</summary>
    internal bool IsValid() => Chords is not null && MusicGenerator.Lengths.Contains(Chords.Count) && Chords.All(c => c is >= 0 and <= 6)
        && Key is >= 0 and <= 11 && Enum.IsDefined(Mood) && Enum.IsDefined(Scale);
}

/// <summary>What to ask <see cref="MusicGenerator"/> for. Null leaves the choice to the generator.</summary>
public sealed record TuneSettings(TuneMood Mood, int? Key = null, int? Speed = null, int Bars = 16);

/// <summary>
/// Composes tunes by rule: a chord sequence in a scale, a melody of repeated and varied motifs that lands on chord notes, a
/// bass line on the chord roots, and drums with chord arpeggios in the gaps. The result is ordinary tracker data.
/// </summary>
public static partial class MusicGenerator
{
    public const int RowsPerBar = 16;
    private const int BarsPerPattern = 2;
    private const int SectionBars = 8;

    /// <summary>The lengths a tune can have, in bars.</summary>
    public static readonly IReadOnlyList<int> Lengths = [8, 16, 32, 64];

    /// <summary>Beats per minute at 50 frames a second, with four rows to a beat.</summary>
    public static int Bpm(int speed) => (int)Math.Round(750.0 / speed);

    // ----- Putting tunes in songs -----

    /// <summary>
    /// Writes a new tune into a song, replacing tune <paramref name="subtune"/> (which keeps its name), or adding one if that
    /// is -1. Other tunes stay as they are. Returns the tune's index.
    /// </summary>
    /// <exception cref="InvalidDataException">The song has no room. It may be partly changed, so pass a copy.</exception>
    public static int NewTune(Song song, int subtune, TuneSettings settings, Random random)
    {
        var recipe = Plan(settings, random);
        if (subtune < 0)
        {
            if (song.Subtunes.Count >= 64)
            {
                throw new InvalidDataException("A song has at most 64 tunes.");
            }

            song.Subtunes.Add(new Subtune { Name = UnusedName(song, settings.Mood.ToString().ToLowerInvariant()) });
            subtune = song.Subtunes.Count - 1;
        }

        song.Subtunes[subtune].Recipe = recipe;
        song.Subtunes[subtune].Speed = settings.Speed ?? DefaultSpeed(settings.Mood, random);
        foreach (var part in Enum.GetValues<TunePart>())
        {
            Replace(song, subtune, part, Compose(part, recipe, random));
        }

        CheckRoom(song);
        return subtune;
    }

    /// <summary>Makes one part of a generated tune again, to the same chords. The other parts stay exactly as they are.</summary>
    /// <exception cref="InvalidDataException">The song has no room. It may be partly changed, so pass a copy.</exception>
    public static void NewPart(Song song, int subtune, TunePart part, Random random)
    {
        var recipe = song.Subtunes[subtune].Recipe ?? throw new InvalidOperationException("Only generated tunes have parts to make again.");
        Replace(song, subtune, part, Compose(part, recipe, random));
        CheckRoom(song);
    }

    private static void CheckRoom(Song song)
    {
        if (song.Patterns.Count > Song.MaxPatterns)
        {
            throw new InvalidDataException($"A song has at most {Song.MaxPatterns} patterns.");
        }

        if (song.Instruments.Count > Song.MaxInstruments)
        {
            throw new InvalidDataException($"A song has at most {Song.MaxInstruments} instruments.");
        }

        SoundTables.Compile(song, []);   // throws if the wave programs don't fit
    }

    private static string UnusedName(Song song, string name)
    {
        var used = song.Subtunes.Select(s => s.Name.ToLowerInvariant()).ToHashSet();
        var candidate = name;
        for (var n = 2; used.Contains(candidate); n++)
        {
            candidate = name + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    /// <summary>Points a voice at new patterns, and removes the patterns and instruments that only its old ones used.</summary>
    private static void Replace(Song song, int subtune, TunePart part, Composed composed)
    {
        var voice = (int)part;
        var tune = song.Subtunes[subtune];
        var old = tune.Orders[voice].Select(o => o.Pattern).Distinct().ToList();
        var firstPattern = song.Patterns.Count;
        var firstInstrument = song.Instruments.Count;
        song.Instruments.AddRange(composed.Instruments);
        foreach (var pattern in composed.Patterns)
        {
            foreach (var row in pattern.Rows.Where(r => r.Instrument >= 0))
            {
                row.Instrument += firstInstrument;
            }

            song.Patterns.Add(pattern);
        }

        tune.Orders[voice] = composed.Order.Select(p => new OrderEntry { Pattern = firstPattern + p }).ToList();
        tune.Loop[voice] = 0;

        var unused = old.Where(p => !song.Subtunes.SelectMany(s => s.Orders).SelectMany(o => o).Any(o => o.Pattern == p)).OrderDescending().ToList();
        var instruments = unused.SelectMany(p => song.Patterns[p].Rows).Select(r => r.Instrument).Where(i => i >= 0).Distinct().OrderDescending().ToList();
        foreach (var p in unused)
        {
            song.Patterns.RemoveAt(p);
            foreach (var entry in song.Subtunes.SelectMany(s => s.Orders).SelectMany(o => o).Where(o => o.Pattern > p))
            {
                entry.Pattern--;
            }
        }

        foreach (var i in instruments.Where(i => !song.Patterns.SelectMany(p => p.Rows).Any(r => r.Instrument == i)))
        {
            song.Instruments.RemoveAt(i);
            foreach (var row in song.Patterns.SelectMany(p => p.Rows).Where(r => r.Instrument > i))
            {
                row.Instrument--;
            }
        }
    }

    // ----- The plan: scale, chords and form -----

    private static int DefaultSpeed(TuneMood mood, Random r) => mood switch
    {
        TuneMood.Action => r.Next(4, 6),
        TuneMood.Heroic or TuneMood.Happy => r.Next(5, 7),
        TuneMood.Dark => r.Next(6, 9),
        TuneMood.Mysterious => r.Next(7, 9),
        _ => r.Next(8, 11),
    };

    private static TuneRecipe Plan(TuneSettings settings, Random r)
    {
        var recipe = new TuneRecipe
        {
            Mood = settings.Mood,
            Key = settings.Key ?? r.Next(12),
            Scale = settings.Mood switch
            {
                TuneMood.Heroic => Pick(r, TuneScale.Major, TuneScale.Mixolydian, TuneScale.Minor),
                TuneMood.Happy => Pick(r, TuneScale.Major, TuneScale.Major, TuneScale.Mixolydian),
                TuneMood.Action => Pick(r, TuneScale.Minor, TuneScale.Minor, TuneScale.Dorian),
                TuneMood.Dark => Pick(r, TuneScale.Minor, TuneScale.Minor, TuneScale.Phrygian),
                TuneMood.Mysterious => Pick(r, TuneScale.Dorian, TuneScale.Phrygian, TuneScale.Lydian),
                _ => Pick(r, TuneScale.Major, TuneScale.Lydian, TuneScale.Dorian),
            },
        };
        var sections = new Dictionary<char, int[]>();
        foreach (var letter in Form(settings.Bars).ToUpperInvariant())
        {
            if (!sections.TryGetValue(letter, out var chords))
            {
                sections[letter] = chords = SectionChords(recipe.Scale, letter == 'A', r);
            }

            recipe.Chords.AddRange(chords);
        }

        return recipe;
    }

    /// <summary>The order of the 8-bar sections. A small letter is a variation of the capital one, over the same chords.</summary>
    private static string Form(int bars) => bars switch
    {
        8 => "A",
        16 => "AB",
        32 => "AaBA",
        64 => "AaBACcBA",
        _ => throw new ArgumentOutOfRangeException(nameof(bars), bars, "A tune is 8, 16, 32 or 64 bars long."),
    };

    private static int[] SectionChords(TuneScale scale, bool home, Random r)
    {
        int[][] known = scale switch
        {
            TuneScale.Major => [[0, 4, 5, 3], [0, 5, 3, 4], [0, 3, 4, 4], [0, 3, 0, 4], [0, 2, 3, 4], [0, 5, 1, 4], [3, 4, 0, 5], [5, 3, 0, 4]],
            TuneScale.Minor => [[0, 5, 2, 6], [0, 6, 5, 4], [0, 5, 6, 0], [0, 3, 4, 0], [0, 2, 6, 3], [0, 3, 5, 4], [5, 6, 0, 0], [3, 0, 5, 4]],
            TuneScale.Dorian => [[0, 3, 0, 3], [0, 6, 3, 0], [0, 2, 3, 6], [0, 1, 2, 3], [3, 0, 6, 0]],
            TuneScale.Phrygian => [[0, 1, 0, 1], [0, 1, 6, 0], [0, 5, 1, 0], [0, 3, 1, 0], [5, 6, 1, 0]],
            TuneScale.Mixolydian => [[0, 6, 3, 0], [0, 4, 6, 3], [0, 6, 0, 3], [0, 3, 6, 6], [3, 6, 0, 0]],
            _ => [[0, 1, 0, 1], [0, 1, 4, 0], [0, 5, 1, 4], [0, 2, 1, 0], [4, 1, 0, 0]],
        };

        int[] first;
        if (Chance(r, 65))
        {
            var fitting = known.Where(k => (k[0] == 0) == home).ToArray();
            first = Pick(r, fitting.Length > 0 ? fitting : known);
        }
        else
        {
            first = new int[4];
            first[0] = home ? 0 : Pick(r, 2, 3, 5);
            for (var i = 1; i < 4; i++)
            {
                // Down a third, or up or down a fourth or a second: moves that always follow well.
                first[i] = (first[i - 1] + Pick(r, 5, 3, 4, 1, 6)) % 7;
            }
        }

        // The second half starts the same and ends another way, on a chord that leads back to the first.
        var second = first.ToArray();
        second[3] = Pick(r, 4, 6, 3, 0);
        if (Chance(r, 40))
        {
            second[2] = Pick(r, 3, 5, 1);
        }

        return [.. first.Concat(second).Select(c => WithoutDiminished(scale, c))];
    }

    /// <summary>The scale's one diminished chord sounds like a mistake here, so the chord a third below replaces it.</summary>
    private static int WithoutDiminished(TuneScale scale, int chord) => Third(scale, chord) == 3 && Fifth(scale, chord) == 6 ? (chord + 5) % 7 : chord;

    // ----- Scales -----

    private static int[] Steps(TuneScale scale) => scale switch
    {
        TuneScale.Major => [0, 2, 4, 5, 7, 9, 11],
        TuneScale.Minor => [0, 2, 3, 5, 7, 8, 10],
        TuneScale.Dorian => [0, 2, 3, 5, 7, 9, 10],
        TuneScale.Phrygian => [0, 1, 3, 5, 7, 8, 10],
        TuneScale.Mixolydian => [0, 2, 4, 5, 7, 9, 10],
        _ => [0, 2, 4, 6, 7, 9, 11],
    };

    /// <summary>
    /// Semitones above the key note of a scale step, which may be below 0 or above 6 for other octaves. Over a minor key's
    /// fifth chord the seventh step is raised, which makes that chord major and pulls back to the first.
    /// </summary>
    public static int Semitones(TuneScale scale, int step, int chord)
    {
        var octave = (int)Math.Floor(step / 7.0);
        var within = step - (octave * 7);
        return (octave * 12) + Steps(scale)[within] + (scale == TuneScale.Minor && chord == 4 && within == 6 ? 1 : 0);
    }

    private static int Third(TuneScale scale, int chord) => Semitones(scale, chord + 2, chord) - Semitones(scale, chord, chord);

    private static int Fifth(TuneScale scale, int chord) => Semitones(scale, chord + 4, chord) - Semitones(scale, chord, chord);

    // ----- Parts -----

    /// <summary>A voice's instruments, its patterns (numbered from 0, as are the instruments in them) and their order.</summary>
    private sealed record Composed(List<Instrument> Instruments, List<Pattern> Patterns, List<int> Order);

    private static Composed Compose(TunePart part, TuneRecipe recipe, Random r)
    {
        var instruments = new List<Instrument>();
        var bars = part switch
        {
            TunePart.Melody => Melody(recipe, instruments, r),
            TunePart.Bass => Bass(recipe, instruments, r),
            _ => Drums(recipe, instruments, r),
        };

        // Bars go into patterns in pairs. Pairs that are the same share one pattern.
        var patterns = new List<Pattern>();
        var order = new List<int>();
        var known = new Dictionary<string, int>();
        for (var b = 0; b < bars.Count; b += BarsPerPattern)
        {
            var rows = bars.Skip(b).Take(BarsPerPattern).SelectMany(x => x).Select(x => x.Clone()).ToList();
            var key = string.Join(' ', rows.Select(x => $"{x.Note},{x.Instrument},{x.Command},{x.Param}"));
            if (!known.TryGetValue(key, out var number))
            {
                known[key] = number = patterns.Count;
                patterns.Add(new Pattern { Name = part.ToString().ToLowerInvariant(), Rows = rows });
            }

            order.Add(number);
        }

        // Leave out instruments that no note ended up using.
        for (var i = instruments.Count - 1; i >= 0; i--)
        {
            var rows = patterns.SelectMany(p => p.Rows).ToList();
            if (rows.All(x => x.Instrument != i))
            {
                instruments.RemoveAt(i);
                rows.Where(x => x.Instrument > i).ToList().ForEach(x => x.Instrument--);
            }
        }

        return new Composed(instruments, patterns, order);
    }

    private static PatternRow[] EmptyBar() => Enumerable.Range(0, RowsPerBar).Select(_ => new PatternRow()).ToArray();

    // ----- Melody -----

    /// <summary>A bar of melody before it meets its chord: note lengths in rows (below 0 for rests), and a scale step for each.</summary>
    private sealed record Phrase(int[] Lengths, int[] Steps, bool Ending);

    private static List<PatternRow[]> Melody(TuneRecipe recipe, List<Instrument> instruments, Random r)
    {
        var busy = recipe.Mood switch
        {
            TuneMood.Action => 2,
            TuneMood.Heroic or TuneMood.Happy => r.Next(1, 3),
            TuneMood.Dark => r.Next(0, 2),
            _ => 0,
        };
        instruments.Add(InstrumentGenerator.Lead(recipe.Mood, r));
        instruments.Add(InstrumentGenerator.Lead(recipe.Mood, r));

        // The key note sits between F#3 and F#4, or an octave up for a brighter tune.
        var tonic = 48 + recipe.Key - (recipe.Key > 6 ? 12 : 0);
        tonic += tonic <= 48 && Chance(r, 50) ? 12 : 0;

        var result = new List<PatternRow[]>();
        var sections = new Dictionary<char, (Phrase[] Bars, int Lead, bool Short, bool Glide)>();
        var form = Form(recipe.Chords.Count);
        for (var s = 0; s < form.Length; s++)
        {
            var letter = form[s];
            if (!sections.TryGetValue(letter, out var section))
            {
                if (char.IsLower(letter))
                {
                    section = sections[char.ToUpperInvariant(letter)];
                    section.Bars = Varied(section.Bars, busy, r);
                }
                else
                {
                    // Later sections move to another register and rhythm, for contrast.
                    var level = letter == 'A' ? r.Next(0, 4) : r.Next(3, 7);
                    var density = letter == 'A' ? busy : Math.Clamp(busy + r.Next(-1, 2), 0, 2);
                    section = (Section(density, level, r), letter == 'A' || Chance(r, 40) ? 0 : 1, Chance(r, density == 0 ? 10 : 40), Chance(r, 35));
                }

                sections[letter] = section;
            }

            for (var b = 0; b < SectionBars; b++)
            {
                result.Add(Sing(section.Bars[b], recipe.Scale, recipe.Chords[(s * SectionBars) + b], tonic, section.Lead, section.Short, section.Glide));
            }
        }

        return result;
    }

    /// <summary>Eight bars from a few ideas: statement, answer, statement, half close; then again with a new turn and a full close.</summary>
    private static Phrase[] Section(int busy, int level, Random r)
    {
        var a = Idea(busy, level, r);
        var b = Chance(r, 40) ? a with { Steps = [.. a.Steps.Select(s => s + Pick(r, -1, 1, 2))] } : Idea(busy, level + r.Next(-1, 3), r);
        var c = Idea(busy, level + r.Next(0, 4), r);
        return Chance(r, 70)
            ? [a, b, a, Close(level, r), a, b, c, Close(0, r)]
            : [a, a, b, Close(level, r), c, a, b, Close(0, r)];
    }

    private static Phrase[] Varied(Phrase[] bars, int busy, Random r)
    {
        var copy = bars.ToArray();
        copy[2] = Embellish(copy[2], r);
        copy[Pick(r, 1, 5)] = Idea(busy, r.Next(2, 6), r);
        copy[6] = Idea(Math.Min(2, busy + 1), r.Next(2, 6), r);
        return copy;
    }

    /// <summary>Splits some of a bar's longer notes in two, stepping to a neighbour.</summary>
    private static Phrase Embellish(Phrase bar, Random r)
    {
        var lengths = new List<int>();
        var steps = new List<int>();
        for (var i = 0; i < bar.Lengths.Length; i++)
        {
            var (length, step) = (bar.Lengths[i], bar.Steps[i]);
            if (length >= 2 && Chance(r, 50))
            {
                lengths.AddRange([length - (length / 2), length / 2]);
                steps.AddRange([step, step + Pick(r, -1, 1, 2)]);
            }
            else
            {
                lengths.Add(length);
                steps.Add(step);
            }
        }

        return bar with { Lengths = [.. lengths], Steps = [.. steps] };
    }

    private static Phrase Idea(int busy, int level, Random r)
    {
        // Half bars of 8 rows.
        int[][] cells = busy switch
        {
            0 => [[8], [6, 2], [4, 4], [3, 5], [4, -4], [2, 6], [-4, 4], [4, 2, 2]],
            1 => [[4, 4], [2, 2, 4], [3, 3, 2], [6, 2], [4, 2, 2], [3, 1, 4], [-2, 2, 4], [2, 4, 2], [-2, 2, 2, 2]],
            _ => [[2, 2, 2, 2], [3, 3, 2], [2, 1, 1, 4], [1, 1, 2, 2, 2], [2, 2, 1, 1, 2], [4, 1, 1, 2], [3, 1, 2, 2], [1, 1, 1, 1, 4], [-2, 2, 2, 2], [-1, 1, 2, 4]],
        };
        int[] lengths = Chance(r, 5 + (busy == 0 ? 15 : 0)) ? [12, 4] : [.. Pick(r, cells), .. Pick(r, cells)];
        var steps = new int[lengths.Length];
        var step = level + Pick(r, 0, 0, 2, 4);
        var leaps = Chance(r, 30) ? 2 : 1;   // some ideas run along the chord rather than the scale
        var direction = Chance(r, 50) ? 1 : -1;
        for (var i = 0; i < steps.Length; i++)
        {
            steps[i] = step;
            if (Chance(r, 30))
            {
                direction = -direction;
            }

            step += r.Next(100) switch
            {
                < 15 => 0,
                < 85 => direction * leaps,
                _ => -direction * r.Next(3, 6),
            };
        }

        return new Phrase(lengths, steps, false);
    }

    /// <summary>The end of a phrase: a long note, sometimes with a run into the next bar.</summary>
    private static Phrase Close(int level, Random r)
    {
        int[] lengths = Pick<int[]>(r, [16], [4, 12], [2, 2, 12], [12, 2, 2], [8, -4, 2, 2], [12, -4], [3, 3, 10], [10, -2, 1, 1, 2]);
        var direction = Chance(r, 50) ? 1 : -1;
        return new Phrase(lengths, [.. lengths.Select((_, i) => level + (i * direction))], true);
    }

    /// <summary>Fits a bar to its chord: long notes and notes on strong beats move to the nearest note of the chord.</summary>
    private static PatternRow[] Sing(Phrase phrase, TuneScale scale, int chord, int tonic, int lead, bool shortNotes, bool glide)
    {
        var rows = EmptyBar();
        var at = 0;
        var longest = phrase.Lengths.Max();
        var before = -1;
        for (var i = 0; i < phrase.Lengths.Length; i++)
        {
            var length = phrase.Lengths[i];
            if (length < 0)
            {
                rows[at].Note = PatternRow.NoteOff;
                at -= length;
                before = -1;
                continue;
            }

            var step = phrase.Steps[i];
            while (step > 11) { step -= 7; }
            while (step < -3) { step += 7; }
            if (at % 8 == 0 || length >= 4 || (phrase.Ending && length == longest))
            {
                step = Enumerable.Range(0, 3).SelectMany(d => new[] { step - d, step + d }).First(x => (((x - chord) % 7) + 7) % 7 is 0 or 2 or 4);
            }

            var note = tonic + Semitones(scale, step, chord);
            rows[at].Note = note;
            if (glide && at % 4 != 0 && before >= 0 && before != note && Math.Abs(before - note) <= 3)
            {
                rows[at].Command = 3;   // slide there from the note before
                rows[at].Param = 0xe0;
            }
            else
            {
                rows[at].Instrument = lead;
            }

            before = note;
            if (shortNotes && length is >= 2 and <= 4)
            {
                rows[at + ((length + 1) / 2)].Note = PatternRow.NoteOff;
                before = -1;
            }

            at += length;
        }

        return rows;
    }

    // ----- Bass -----

    private static List<PatternRow[]> Bass(TuneRecipe recipe, List<Instrument> instruments, Random r)
    {
        var soft = InstrumentGenerator.IsSoft(recipe.Mood);
        instruments.Add(InstrumentGenerator.Bass(r));
        var result = new List<PatternRow[]>();
        var lines = new Dictionary<char, (int Row, int Tone)[]>();
        var chords = recipe.Chords;
        for (var bar = 0; bar < chords.Count; bar++)
        {
            var letter = char.ToUpperInvariant(Form(chords.Count)[bar / SectionBars]);
            if (!lines.TryGetValue(letter, out var line))
            {
                lines[letter] = line = BassLine(recipe.Mood, r);
            }

            var chord = chords[bar];
            var next = chords[(bar + 1) % chords.Count];
            var root = BassRoot(recipe, chord);
            var rows = EmptyBar();
            foreach (var (row, tone) in line)
            {
                rows[row].Instrument = 0;
                rows[row].Note = tone switch
                {
                    1 => root + Third(recipe.Scale, chord),
                    2 => root + Fifth(recipe.Scale, chord),
                    3 => root + 12,
                    _ => root,
                };
            }

            // Lead into a different chord with the scale note beside its root.
            if (!soft && next != chord && bar % 2 == 1)
            {
                var target = BassRoot(recipe, next);
                var beside = Enumerable.Range(0, 7).Select(s => 24 + recipe.Key + Semitones(recipe.Scale, s, chord)).SelectMany(n => new[] { n - 12, n, n + 12 })
                    .Where(n => n != target && n >= 23).MinBy(n => (Math.Abs(n - target), root < target ? n : -n));
                rows[14] = new PatternRow { Note = beside, Instrument = 0 };
                rows[15] = new PatternRow();
            }

            result.Add(rows);
        }

        return result;
    }

    /// <summary>The chord's root from C-2 to B-2.</summary>
    private static int BassRoot(TuneRecipe recipe, int chord) => 24 + ((recipe.Key + Semitones(recipe.Scale, chord, chord)) % 12);

    /// <summary>A bar of bass: rows, and which note of the chord each plays (0 root, 1 third, 2 fifth, 3 octave).</summary>
    private static (int Row, int Tone)[] BassLine(TuneMood mood, Random r)
    {
        (int, int)[] Every(int rows, params int[] tones) => [.. Enumerable.Range(0, RowsPerBar / rows).Select(i => (i * rows, tones[i % tones.Length]))];
        (int, int)[] Rhythm(string rhythm) =>
            [.. rhythm.Select((c, i) => (c, i)).Where(x => x.c == 'x').Select(x => (x.i, x.i == 0 ? 0 : Pick(r, 0, 0, 0, 3, 2)))];
        if (mood is TuneMood.Calm or TuneMood.Mysterious)
        {
            return r.Next(5) switch
            {
                0 => [(0, 0)],
                1 => [(0, 0), (8, 2)],
                2 => [(0, 0), (6, 2), (8, 3)],
                3 => Every(4, 0, 2, 3, 2),
                _ => [(0, 0), (12, Pick(r, 0, 2, 3))],
            };
        }

        return r.Next(8) switch
        {
            0 => Every(2, 0),
            1 => Every(2, 0, 3),
            2 => Every(2, 0, 0, 3, 0),
            3 => Rhythm("x.xxx.xxx.xxx.xx"),
            4 => Every(4, 0, 1, 2, Pick(r, 1, 3)),
            5 => Rhythm("x..x..x.x..x..x."),
            6 => mood == TuneMood.Dark ? [(0, 0), (6, 0), (8, 2)] : Every(1, 0, 0, 3, 0),
            _ => Rhythm(string.Concat(Enumerable.Range(0, RowsPerBar).Select(i => i == 0 || Chance(r, i % 4 == 0 ? 55 : i % 2 == 0 ? 50 : 20) ? 'x' : '.'))),
        };
    }

    // ----- Drums and chords -----

    private static List<PatternRow[]> Drums(TuneRecipe recipe, List<Instrument> instruments, Random r, bool drums = true, bool chords = true)
    {
        const int Kick = 0, Snare = 1, Hat = 2, Major = 3, Minor = 4;
        instruments.Add(InstrumentGenerator.KickDrum(r));
        instruments.Add(InstrumentGenerator.SnareDrum(r));
        instruments.Add(InstrumentGenerator.HiHat(r));
        instruments.AddRange(InstrumentGenerator.Chords(recipe.Mood, r));

        var grooves = new Dictionary<char, string>();
        var fills = new[] { "k.s.s.ss", "s.s.ssss", "k.ks.ks.", "kkssskss", "s..s..s.", "k.s.k.ss" };
        var form = Form(recipe.Chords.Count);
        var result = new List<PatternRow[]>();
        for (var bar = 0; bar < recipe.Chords.Count; bar++)
        {
            var letter = char.ToUpperInvariant(form[bar / SectionBars]);
            if (!grooves.TryGetValue(letter, out var groove))
            {
                grooves[letter] = groove = drums ? Groove(recipe.Mood, r) : ChordRhythm(r);
                grooves[char.ToLowerInvariant(letter)] = Pick(r, fills);   // the section's fill
            }

            if (bar % SectionBars == SectionBars - 1 && groove.Contains('s'))
            {
                groove = groove[..8] + grooves[char.ToLowerInvariant(letter)];
            }

            if (!chords)
            {
                groove = groove.Replace('c', '.');
            }

            var chord = recipe.Chords[bar];
            var root = BassRoot(recipe, chord) + 24;
            var rows = EmptyBar();
            for (var i = 0; i < RowsPerBar; i++)
            {
                (rows[i].Note, rows[i].Instrument) = groove[i] switch
                {
                    'k' => (36, Kick),
                    's' => (48, Snare),
                    'h' => (90, Hat),
                    'c' => (root, Third(recipe.Scale, chord) == 4 ? Major : Minor),
                    _ => (PatternRow.NoNote, -1),
                };
            }

            result.Add(rows);
        }

        return result;
    }

    private static string ChordRhythm(Random r) =>
        Pick(r, "c...c...c...c...", "c.......c.......", "c..c..c.c..c..c.", "c.....c...c.....", "c.c.c.c.c.c.c.c.", "..c...c...c...c.", "c..c..c...c.c...");

    /// <summary>A bar for the third voice: k kick, s snare, h hi-hat, c chord.</summary>
    private static string Groove(TuneMood mood, Random r)
    {
        if (mood is TuneMood.Calm or TuneMood.Mysterious && Chance(r, 65))
        {
            // No drums, or only a tap: the chords carry the rhythm.
            return Chance(r, 65) ? ChordRhythm(r) : Pick(r, "k...c...h...c...", "c...h...c...h.c.", "k.....c.h.....c.");
        }

        var bar = Enumerable.Repeat('.', RowsPerBar).ToArray();
        var half = mood is TuneMood.Dark or TuneMood.Mysterious or TuneMood.Calm ? Chance(r, 60) : Chance(r, 10);
        bar[0] = 'k';
        foreach (var row in half ? [8] : new[] { 4, 12 })
        {
            bar[row] = 's';
        }

        var kicks = Chance(r, 20) && !half ? [8] : new[] { 3, 6, 7, 8, 10, 11, 14 }.Where(row => bar[row] == '.' && Chance(r, mood == TuneMood.Action ? 40 : 28));
        foreach (var row in kicks.ToArray())
        {
            bar[row] = 'k';
        }

        // Chords and hats in the gaps. A chord sounds until the next hit.
        var chords = r.Next(50, 95);
        var hats = Chance(r, 60) ? r.Next(20, 60) : 0;
        for (var i = 1; i < RowsPerBar; i++)
        {
            if (bar[i] == '.' && i % 2 == 0)
            {
                bar[i] = Chance(r, chords) ? 'c' : Chance(r, hats) ? 'h' : '.';
            }
            else if (bar[i] == '.' && bar[i - 1] != 'c' && Chance(r, hats / 3))
            {
                bar[i] = 'h';
            }
        }

        foreach (var row in new[] { 2, 10 })
        {
            if (!bar.Skip(row - 2).Take(8).Contains('c'))
            {
                bar[row] = 'c';   // so the harmony is always there
            }
        }

        return new string(bar);
    }

    private static bool Chance(Random r, int percent) => r.Next(100) < percent;

    private static T Pick<T>(Random r, params T[] items) => items[r.Next(items.Length)];
}
