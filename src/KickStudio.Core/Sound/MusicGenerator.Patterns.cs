namespace KickStudio.Core.Sound;

/// <summary>What <see cref="MusicGenerator.FillPattern"/> writes into a pattern.</summary>
public enum PatternKind
{
    Melody,
    Bass,
    DrumsAndChords,
    Drums,
    Chords,
}

/// <summary>
/// The pattern in front of the user: which tune and voice, and the order step each voice is showing. The other voices'
/// steps are what the new notes must fit.
/// </summary>
public sealed record PatternPlace(int Subtune, int Voice, IReadOnlyList<int> OrderSteps);

public static partial class MusicGenerator
{
    /// <summary>
    /// Replaces the notes of one pattern. In a generated tune they follow its chords; in any other, the key and chords are
    /// worked out from what the other voices play there. Melodies and bass lines use <paramref name="instrument"/>; drums and
    /// chords use the song's instruments of that name, which are added if there are none.
    /// </summary>
    /// <exception cref="InvalidDataException">The song has no room. It may be partly changed, so pass a copy.</exception>
    public static void FillPattern(Song song, PatternPlace place, PatternKind kind, TuneMood mood, int? key, int instrument, Random random)
    {
        var entry = Entry(song, place, place.Voice) ?? throw new InvalidDataException("The voice has no pattern here.");
        var pattern = song.Patterns[entry.Pattern];
        var count = (pattern.Rows.Count + RowsPerBar - 1) / RowsPerBar;
        var harmony = Harmony(song, place, mood, key, count, random);

        // The composers work in sections of 8 bars. Take the start of one, or the bars up to one of its closes.
        int[] starts = count <= 4 ? [0, 4 - count, SectionBars - count] : [0, SectionBars - count];
        var start = Pick(random, starts);
        var recipe = harmony.Clone();
        recipe.Chords = Enumerable.Range(0, SectionBars).Select(b => harmony.Chords[(((b - start) % count) + count) % count]).ToList();
        var made = new List<Instrument>();
        var bars = kind switch
        {
            PatternKind.Melody => Melody(recipe, made, random),
            PatternKind.Bass => Bass(recipe, made, random),
            _ => Drums(recipe, made, random, drums: kind != PatternKind.Chords, chords: kind != PatternKind.Drums),
        };
        var rows = bars.Skip(start).Take(count).SelectMany(b => b).Take(pattern.Rows.Count).ToList();

        var numbers = new Dictionary<int, int>();
        foreach (var row in rows)
        {
            var absolute = false;
            if (row.Instrument >= 0)
            {
                absolute = InstrumentGenerator.IsDrum(made[row.Instrument]);
                if (!numbers.TryGetValue(row.Instrument, out var number))
                {
                    numbers[row.Instrument] = number = InstrumentFor(song, made[row.Instrument], kind is PatternKind.Melody or PatternKind.Bass ? instrument : -1);
                }

                row.Instrument = number;
            }

            if (row.Note >= 0 && !absolute)
            {
                row.Note = Math.Clamp(row.Note - entry.Transpose, 0, SoundTables.Notes - 1);
            }
        }

        pattern.Rows = rows;
        CheckRoom(song);
    }

    /// <summary>Changes a few notes of a pattern: moves some to a neighbour in the scale, and adds, drops or shifts others.</summary>
    /// <returns>False if the pattern has no notes to vary.</returns>
    public static bool VaryPattern(Song song, PatternPlace place, int? key, Random random)
    {
        if (Entry(song, place, place.Voice) is not { } entry)
        {
            return false;
        }

        var rows = song.Patterns[entry.Pattern].Rows;
        var notes = Enumerable.Range(0, rows.Count).Where(i => rows[i].Note >= 0).ToList();
        if (notes.Count == 0)
        {
            return false;
        }

        var before = rows.Select(r => r.Clone()).ToList();
        var recipe = song.Subtunes[place.Subtune].Recipe;
        var (tonic, scale) = recipe is not null ? (recipe.Key, recipe.Scale) : FindKey(Sounding(song, place, null), key, null);
        bool Same() => rows.Zip(before).All(p => p.First.Note == p.Second.Note && p.First.Instrument == p.Second.Instrument);
        var changes = Math.Max(1, notes.Count / 5);
        for (var attempt = 0; attempt < 200 && (changes > 0 || Same()); attempt++, changes--)
        {
            var at = Pick(random, [.. Enumerable.Range(0, rows.Count).Where(i => rows[i].Note >= 0)]);
            var row = rows[at];
            var number = InstrumentAt(rows, at);
            var pitched = number < 0 || number >= song.Instruments.Count || !InstrumentGenerator.IsDrum(song.Instruments[number]);
            switch (random.Next(pitched ? 6 : 3))
            {
                case 0 when at % 4 != 0 && notes.Count > 2:
                    // Drop a note off the beat.
                    if (rows.Count(r => r.Note >= 0) > 2)
                    {
                        rows[at] = new PatternRow();
                    }

                    break;
                case 1:
                    // Repeat it a little later, if there is room.
                    var later = at + Pick(random, 1, 2, 3);
                    if (later < rows.Count && rows[later].IsEmpty)
                    {
                        rows[later] = new PatternRow { Note = row.Note, Instrument = number };
                    }

                    break;
                case 2 when at % 8 != 0:
                    // Play it a row or two early or late.
                    var to = at + Pick(random, -2, -1, 1, 2);
                    if (to >= 0 && to < rows.Count && rows[to].IsEmpty)
                    {
                        (rows[at], rows[to]) = (rows[to], rows[at]);
                    }

                    break;
                case >= 3:
                    row.Note = Neighbour(row.Note + entry.Transpose, tonic, scale, random) - entry.Transpose;
                    row.Note = Math.Clamp(row.Note, 0, SoundTables.Notes - 1);
                    break;
            }
        }

        return !Same();
    }

    private static OrderEntry? Entry(Song song, PatternPlace place, int voice)
    {
        var orders = song.Subtunes[place.Subtune].Orders[voice];
        var step = place.OrderSteps[voice];
        return step >= 0 && step < orders.Count ? orders[step] : null;
    }

    private static int InstrumentAt(List<PatternRow> rows, int at)
    {
        while (at >= 0 && rows[at].Instrument < 0)
        {
            at--;
        }

        return at < 0 ? -1 : rows[at].Instrument;
    }

    /// <summary>The instrument to play a part with: the one asked for if it can hold a tune, else the song's by that name, else the new one.</summary>
    private static int InstrumentFor(Song song, Instrument made, int asked)
    {
        if (asked >= 0 && asked < song.Instruments.Count && !InstrumentGenerator.IsDrum(song.Instruments[asked]))
        {
            return asked;
        }

        var known = song.Instruments.FindIndex(i => string.Equals(i.Name, made.Name, StringComparison.OrdinalIgnoreCase));
        if (known >= 0)
        {
            return known;
        }

        song.Instruments.Add(made);
        return song.Instruments.Count - 1;
    }

    /// <summary>The nearest note above or below in the scale.</summary>
    private static int Neighbour(int note, int key, TuneScale scale, Random r)
    {
        var direction = Chance(r, 50) ? 1 : -1;
        var next = note + direction;
        while (!Steps(scale).Contains((((next - key) % 12) + 12) % 12))
        {
            next += direction;
        }

        return next;
    }

    // ----- Working out the harmony -----

    /// <summary>The key, scale and one chord for each bar of the pattern.</summary>
    private static TuneRecipe Harmony(Song song, PatternPlace place, TuneMood mood, int? key, int bars, Random r)
    {
        var tune = song.Subtunes[place.Subtune];
        if (tune.Recipe is { } known)
        {
            var first = tune.Orders[place.Voice].Take(place.OrderSteps[place.Voice]).Sum(o => song.Patterns[o.Pattern].Rows.Count) / RowsPerBar;
            var copy = known.Clone();
            copy.Mood = mood;
            copy.Chords = Enumerable.Range(first, bars).Select(b => known.Chords[b % known.Chords.Count]).ToList();
            return copy;
        }

        var plan = Plan(new TuneSettings(mood, key, Bars: 8), r);
        var notes = Sounding(song, place, place.Voice);
        if (notes.Count == 0)
        {
            plan.Chords = plan.Chords.Take(bars).ToList();
            return plan;
        }

        (plan.Key, plan.Scale) = FindKey(notes, key, plan.Scale);
        plan.Chords = Enumerable.Range(0, bars).Select(bar =>
        {
            var here = notes.Where(n => n.Row / RowsPerBar == bar).ToList();
            if (here.Count == 0)
            {
                return WithoutDiminished(plan.Scale, plan.Chords[bar % plan.Chords.Count]);
            }

            var lowest = here.MinBy(n => n.Note).Note;
            return Enumerable.Range(0, 7).Where(c => WithoutDiminished(plan.Scale, c) == c).MaxBy(c =>
            {
                int[] tones = [0, 2, 4];
                var chord = tones.Select(t => (plan.Key + Semitones(plan.Scale, c + t, c)) % 12).ToArray();
                return here.Where(n => chord.Contains(n.Note % 12)).Sum(n => n.Length) + (lowest % 12 == chord[0] ? here.Sum(n => n.Length) * 0.4 : 0);
            });
        }).ToList();
        return plan;
    }

    /// <summary>The key and scale that hold most of the notes, leaning to the lowest note as the key note.</summary>
    private static (int Key, TuneScale Scale) FindKey(List<(int Row, int Note, int Length)> notes, int? key, TuneScale? preferred)
    {
        var total = Math.Max(1, notes.Sum(n => n.Length));
        var first = notes.Count == 0 ? -1 : notes.Where(n => n.Row < RowsPerBar).DefaultIfEmpty(notes[0]).MinBy(n => n.Note).Note % 12;
        var best = (Key: key ?? 0, Scale: preferred ?? TuneScale.Major, Score: double.MinValue);
        foreach (var scale in Enum.GetValues<TuneScale>())
        {
            for (var k = key ?? 0; k <= (key ?? 11); k++)
            {
                var inside = notes.Where(n => Steps(scale).Contains((((n.Note - k) % 12) + 12) % 12)).Sum(n => n.Length) / (double)total;
                var score = inside + (k == first ? 0.2 : 0) + (scale == preferred ? 0.05 : scale is TuneScale.Major or TuneScale.Minor ? 0.03 : 0);
                if (score > best.Score)
                {
                    best = (k, scale, score);
                }
            }
        }

        return (best.Key, best.Scale);
    }

    /// <summary>The pitched notes that the shown steps play alongside the pattern, with their lengths. Drums don't count.</summary>
    /// <param name="without">A voice to leave out, or null for all three.</param>
    private static List<(int Row, int Note, int Length)> Sounding(Song song, PatternPlace place, int? without)
    {
        var length = song.Patterns[Entry(song, place, place.Voice)!.Pattern].Rows.Count;
        var result = new List<(int, int, int)>();
        for (var v = 0; v < 3; v++)
        {
            if (v == without || Entry(song, place, v) is not { } entry)
            {
                continue;
            }

            var rows = song.Patterns[entry.Pattern].Rows;
            for (var i = 0; i < Math.Min(rows.Count, length); i++)
            {
                var number = InstrumentAt(rows, i);
                if (rows[i].Note < 0 || (number >= 0 && number < song.Instruments.Count && InstrumentGenerator.IsDrum(song.Instruments[number])))
                {
                    continue;
                }

                var end = i + 1;
                while (end < rows.Count && end < i + RowsPerBar && rows[end].Note == PatternRow.NoNote)
                {
                    end++;
                }

                result.Add((i, Math.Clamp(rows[i].Note + entry.Transpose, 0, SoundTables.Notes - 1), end - i));
            }
        }

        return result;
    }
}
