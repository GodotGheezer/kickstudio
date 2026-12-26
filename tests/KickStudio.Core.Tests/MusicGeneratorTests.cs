using KickStudio.Core.Sound;

namespace KickStudio.Core.Tests;

public class MusicGeneratorTests
{
    public static TheoryData<TuneMood> Moods => [.. Enum.GetValues<TuneMood>()];

    [Theory]
    [MemberData(nameof(Moods))]
    public void EveryTuneFitsItsChordsAndTheTracker(TuneMood mood)
    {
        for (var seed = 0; seed < 120; seed++)
        {
            var bars = MusicGenerator.Lengths[seed % 4];
            var song = Song.CreateDefault();
            Assert.Equal(0, MusicGenerator.NewTune(song, 0, new TuneSettings(mood, Bars: bars), new Random(seed)));
            AssertTidy(song);
            var tune = song.Subtunes[0];
            var recipe = tune.Recipe!;
            Assert.Equal(bars, recipe.Chords.Count);
            Assert.Equal("main", tune.Name);

            // All three voices last equally long, or they would drift apart when the tune loops.
            for (var v = 0; v < 3; v++)
            {
                Assert.Equal(bars * 16, tune.Orders[v].Sum(o => song.Patterns[o.Pattern].Rows.Count));
                Assert.Equal(0, tune.Loop[v]);
                var rows = Rows(song, 0, v);
                var instrument = -1;
                for (var i = 0; i < rows.Count; i++)
                {
                    instrument = rows[i].Instrument >= 0 ? rows[i].Instrument : instrument;
                    if (rows[i].Note < 0 || song.Instruments[instrument].Wave.All(w => w.Absolute))
                    {
                        continue;
                    }

                    var chord = recipe.Chords[i / 16];
                    var pitch = (rows[i].Note - recipe.Key + 120) % 12;
                    var scale = Enumerable.Range(0, 7).Select(s => MusicGenerator.Semitones(recipe.Scale, s, chord)).ToList();
                    Assert.Contains(pitch, scale);
                    if (i % 8 == 0)
                    {
                        // Strong beats land on the chord.
                        Assert.Contains(pitch, new[] { chord, chord + 2, chord + 4 }.Select(s => MusicGenerator.Semitones(recipe.Scale, s, chord) % 12));
                    }
                }

                Assert.True(rows.Count(r => r.Note >= 0) >= bars, $"seed {seed} voice {v}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Moods))]
    public void TunesPlay(TuneMood mood)
    {
        for (var seed = 0; seed < 3; seed++)
        {
            var song = Song.CreateDefault();
            MusicGenerator.NewTune(song, 0, new TuneSettings(mood, Bars: 8), new Random(seed));
            var preview = new SoundPreview(SoundTables.Compile(song, []));
            preview.StartMusic(0);
            var level = new int[3];
            for (var f = 0; f < 200; f++)
            {
                preview.RenderFrames(1);
                for (var v = 0; v < 3; v++)
                {
                    level[v] = Math.Max(level[v], preview.Envelope(v));
                }
            }

            Assert.All(level, l => Assert.True(l > 60, $"seed {seed}: {string.Join(' ', level)}"));
        }
    }

    [Fact]
    public void SettingsAreKept()
    {
        var song = Song.CreateDefault();
        MusicGenerator.NewTune(song, 0, new TuneSettings(TuneMood.Dark, Key: 9, Speed: 7, Bars: 32), new Random(1));
        var tune = song.Subtunes[0];
        Assert.Equal((TuneMood.Dark, 9, 7, 32), (tune.Recipe!.Mood, tune.Recipe.Key, tune.Speed, tune.Recipe.Chords.Count));
        Assert.Equal(125, MusicGenerator.Bpm(6));
    }

    [Theory]
    [InlineData(TunePart.Melody)]
    [InlineData(TunePart.Bass)]
    [InlineData(TunePart.Drums)]
    public void ANewPartLeavesTheOthersExactlyAsTheyWere(TunePart part)
    {
        for (var seed = 0; seed < 40; seed++)
        {
            var song = Song.CreateDefault();
            MusicGenerator.NewTune(song, 0, new TuneSettings(TuneMood.Action), new Random(seed));

            // Saved and opened again, the tune still knows its chords.
            song = Song.FromJson(song.ToJson());
            var before = Enumerable.Range(0, 3).Select(v => Voice(song, 0, v)).ToList();
            MusicGenerator.NewPart(song, 0, part, new Random(seed + 500));
            AssertTidy(song);
            for (var v = 0; v < 3; v++)
            {
                Assert.Equal(v != (int)part, before[v] == Voice(song, 0, v));
            }
        }
    }

    [Fact]
    public void OtherTunesInTheSongSoundTheSame()
    {
        var song = Song.CreateDefault();
        var before = Registers(song, 0);
        var at = MusicGenerator.NewTune(song, -1, new TuneSettings(TuneMood.Happy, Bars: 32), new Random(3));
        Assert.Equal((1, "happy"), (at, song.Subtunes[1].Name));
        Assert.Equal("happy2", song.Subtunes[MusicGenerator.NewTune(song, -1, new TuneSettings(TuneMood.Happy), new Random(4))].Name);
        for (var seed = 0; seed < 10; seed++)
        {
            MusicGenerator.NewTune(song, 1, new TuneSettings(TuneMood.Calm), new Random(seed));
            MusicGenerator.NewPart(song, 2, TunePart.Bass, new Random(seed));
        }

        Assert.Equal("happy", song.Subtunes[1].Name);
        AssertTidy(song);
        Assert.Equal(before, Registers(song, 0));
    }

    [Fact]
    public void ARecipeThatWasEditedIntoNonsenseIsDropped()
    {
        var song = Song.CreateDefault();
        MusicGenerator.NewTune(song, 0, new TuneSettings(TuneMood.Calm), new Random(1));
        song.Subtunes[0].Recipe!.Chords.Add(9);
        song.Normalize();
        Assert.Null(song.Subtunes[0].Recipe);
        Assert.DoesNotContain("recipe", Song.CreateDefault().ToJson());
    }

    [Fact]
    public void AFullSongSaysSo()
    {
        var song = Song.CreateDefault();
        while (song.Patterns.Count < Song.MaxPatterns)
        {
            song.Patterns.Add(Pattern.Create());
        }

        Assert.Throws<InvalidDataException>(() => MusicGenerator.NewTune(song, -1, new TuneSettings(TuneMood.Heroic), new Random(1)));
    }

    [Fact]
    public void AFilledPatternFitsWhatTheOtherVoicesPlay()
    {
        // The bass plays A minor, F, G and back to A minor.
        for (var seed = 0; seed < 40; seed++)
        {
            var song = Song.CreateDefault();
            song.Patterns = [Pattern.Create(64), Pattern.Create(64), Pattern.Create(64)];
            int[][] chords = [[33, 36, 40], [29, 33, 36], [31, 35, 38], [33, 36, 40]];
            for (var i = 0; i < 64; i += 4)
            {
                song.Patterns[1].Rows[i] = new PatternRow { Note = chords[i / 16][new[] { 0, 1, 2, 0 }[i / 4 % 4]], Instrument = 1 };
            }

            // This voice's step is transposed, so what is written differs from what sounds.
            song.Subtunes[0].Orders[0][0].Transpose = 5;
            var other = song.Patterns[1].Rows.Select(r => r.Note).ToList();
            MusicGenerator.FillPattern(song, new PatternPlace(0, 0, [0, 0, 0]), PatternKind.Melody, TuneMood.Dark, null, 0, new Random(seed));
            AssertTidy(song, checkOrphans: false);
            Assert.Equal(other, song.Patterns[1].Rows.Select(r => r.Note));
            Assert.Equal(64, song.Patterns[0].Rows.Count);
            var notes = Enumerable.Range(0, 64).Where(i => song.Patterns[0].Rows[i].Note >= 0).ToList();
            Assert.True(notes.Count >= 4);
            foreach (var i in notes)
            {
                var sounding = (song.Patterns[0].Rows[i].Note + 5) % 12;
                Assert.Contains(sounding, new[] { 0, 2, 4, 5, 7, 9, 11 });   // A minor has the notes of C major
                if (i % 8 == 0)
                {
                    Assert.Contains(sounding, chords[i / 16].Select(n => n % 12));
                }
            }

            Assert.All(song.Patterns[0].Rows, r => Assert.True(r.Instrument is -1 or 0));
        }
    }

    [Theory]
    [InlineData(PatternKind.Melody)]
    [InlineData(PatternKind.Bass)]
    [InlineData(PatternKind.DrumsAndChords)]
    [InlineData(PatternKind.Drums)]
    [InlineData(PatternKind.Chords)]
    public void PatternsOfAnyLengthCanBeFilledAndVaried(PatternKind kind)
    {
        foreach (var length in new[] { 1, 7, 16, 32, 100, 128 })
        {
            for (var seed = 0; seed < 20; seed++)
            {
                var song = Song.CreateDefault();
                song.Patterns[2] = Pattern.Create(length);
                var place = new PatternPlace(0, 2, [0, 0, 0]);
                MusicGenerator.FillPattern(song, place, kind, TuneMood.Action, null, 0, new Random(seed));
                AssertTidy(song, checkOrphans: false);
                Assert.Equal(length, song.Patterns[2].Rows.Count);
                var notes = song.Patterns[2].Rows.Where(r => r.Note >= 0).ToList();
                if (kind is PatternKind.Drums or PatternKind.Chords)
                {
                    Assert.All(notes, n => Assert.Equal(kind == PatternKind.Drums, song.Instruments[n.Instrument].Wave.All(w => w.Absolute)));
                }

                var before = string.Join(' ', song.Patterns[2].Rows.Select(r => r.Note));
                var varied = MusicGenerator.VaryPattern(song, place, null, new Random(seed));
                AssertTidy(song, checkOrphans: false);
                Assert.Equal(length, song.Patterns[2].Rows.Count);
                if (length >= 16)
                {
                    Assert.True(varied);
                }

                Assert.True(varied || before == string.Join(' ', song.Patterns[2].Rows.Select(r => r.Note)));
            }
        }
    }

    [Fact]
    public void AnEmptyPatternHasNothingToVary()
    {
        var song = Song.CreateDefault();
        song.Patterns[0] = Pattern.Create();
        Assert.False(MusicGenerator.VaryPattern(song, new PatternPlace(0, 0, [0, 0, 0]), null, new Random(1)));
    }

    [Fact]
    public void InstrumentsStayInTuneAndCanBeHeard()
    {
        foreach (var kind in Enum.GetValues<GeneratedInstrument>())
        {
            for (var seed = 0; seed < 100; seed++)
            {
                var instrument = InstrumentGenerator.Generate(kind, new Random(seed));
                AssertInstrument(kind, instrument);
                var original = Json(instrument);
                var copy = InstrumentGenerator.Mutate(instrument, new Random(seed));
                Assert.Equal(original, Json(instrument));
                Assert.NotEqual(original, Json(copy));
                Assert.Equal(instrument.Name, copy.Name);
                AssertInstrument(kind, copy);
                if (kind is GeneratedInstrument.MajorChord or GeneratedInstrument.MinorChord)
                {
                    Assert.Equal(Notes(instrument), Notes(copy));
                }

                if (seed < 5)
                {
                    var preview = new SoundPreview(SoundTables.Compile(null, [new SoundBank { Effects = [new SoundEffect { Instrument = copy, GateFrames = 30, LengthFrames = 31 }] }]));
                    preview.PlayEffect(0);
                    Assert.True(preview.RenderFrames(30).Max(s => Math.Abs((int)s)) > 1500, $"{kind} {seed}");
                }
            }
        }

        static List<int> Notes(Instrument i) => i.Wave.Select(w => w.Note).Order().ToList();
    }

    private static void AssertInstrument(GeneratedInstrument kind, Instrument instrument)
    {
        var copy = instrument.Clone();
        copy.Normalize();
        Assert.Equal(Json(instrument), Json(copy));
        if (kind is GeneratedInstrument.Kick or GeneratedInstrument.Snare or GeneratedInstrument.HiHat or GeneratedInstrument.Tom)
        {
            Assert.All(instrument.Wave, w => Assert.True(w.Absolute));
        }
        else if (kind is not (GeneratedInstrument.MajorChord or GeneratedInstrument.MinorChord))
        {
            // Whatever happens at the start, it settles on the note or its octave.
            Assert.All(instrument.Wave.Skip(instrument.WaveLoop >= 0 ? instrument.WaveLoop : instrument.Wave.Count - 1), w => Assert.Equal((false, 0), (w.Absolute, w.Note % 12)));
        }
    }

    private static string Json(Instrument instrument) => System.Text.Json.JsonSerializer.Serialize(instrument);

    private static List<PatternRow> Rows(Song song, int tune, int voice) =>
        song.Subtunes[tune].Orders[voice].SelectMany(o => song.Patterns[o.Pattern].Rows).ToList();

    /// <summary>A voice's notes with the instruments themselves, so that renumbering doesn't matter.</summary>
    private static string Voice(Song song, int tune, int voice) =>
        string.Join('\n', Rows(song, tune, voice).Select(r => $"{r.Note} {r.Command} {r.Param} {(r.Instrument < 0 ? "" : Json(song.Instruments[r.Instrument]))}"));

    private static List<string> Registers(Song song, int tune)
    {
        var player = new SoundPlayer(SoundTables.Compile(song, []));
        player.StartMusic(tune);
        return Enumerable.Range(0, 600).Select(_ =>
        {
            player.Play();
            return Convert.ToHexString(player.Registers);
        }).ToList();
    }

    /// <summary>The song is valid as it is, survives saving, and has no leftovers of parts that were replaced.</summary>
    private static void AssertTidy(Song song, bool checkOrphans = true)
    {
        var json = song.ToJson();
        Assert.Equal(json, Song.FromJson(json).ToJson());
        SoundTables.Compile(song, []);
        Assert.InRange(song.Patterns.Count, 1, Song.MaxPatterns);
        Assert.InRange(song.Instruments.Count, 1, Song.MaxInstruments);
        if (checkOrphans)
        {
            var used = song.Subtunes.SelectMany(s => s.Orders).SelectMany(o => o).Select(o => o.Pattern).ToHashSet();
            Assert.Equal(Enumerable.Range(0, song.Patterns.Count), used.Order());
            Assert.Equal(Enumerable.Range(0, song.Instruments.Count), song.Patterns.SelectMany(p => p.Rows).Select(r => r.Instrument).Where(i => i >= 0).Distinct().Order());
        }
    }
}
