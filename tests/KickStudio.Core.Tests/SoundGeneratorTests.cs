using System.Text.Json;
using KickStudio.Core.Sound;

namespace KickStudio.Core.Tests;

public class SoundGeneratorTests
{
    public static TheoryData<GeneratedSound> Kinds => [.. Enum.GetValues<GeneratedSound>()];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryGeneratedSoundStaysInRange(GeneratedSound kind)
    {
        var seen = new HashSet<string>();
        for (var seed = 0; seed < 500; seed++)
        {
            var effect = SoundGenerator.Generate(kind, new Random(seed));
            var json = JsonSerializer.Serialize(effect);
            Assert.Equal(json, JsonSerializer.Serialize(SoundGenerator.Generate(kind, new Random(seed))));
            seen.Add(json);

            AssertPlayable(effect);
            Assert.InRange(effect.Instrument.Wave.Count, 1, SoundGenerator.MaxWaveSteps);
            Assert.Equal(SidFilter.None, effect.Instrument.Filter);
            Assert.All(effect.Instrument.Wave, w => Assert.Contains(w.Wave, new[] { SidWave.Triangle, SidWave.Saw, SidWave.Pulse, SidWave.Noise }));

            // Variations of variations hold up too.
            for (var i = 0; i < 5; i++)
            {
                effect = SoundGenerator.Mutate(effect, new Random(seed + i));
                AssertPlayable(effect);
            }
        }

        Assert.True(seen.Count > 450, $"only {seen.Count} different sounds");
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void GeneratedSoundsAreAudibleAndFadeOut(GeneratedSound kind)
    {
        for (var seed = 0; seed < 25; seed++)
        {
            var effect = SoundGenerator.Generate(kind, new Random(seed));
            var tables = SoundTables.Compile(null, [new SoundBank { Effects = [effect] }]);
            var preview = new SoundPreview(tables);
            preview.PlayEffect(0);
            var peak = preview.RenderFrames(6).Max(s => Math.Abs((int)s));
            Assert.True(peak > 1500, $"seed {seed}: peak {peak}");

            // It must have faded by the time it gives the voice back, or it would end in a click.
            preview = new SoundPreview(tables);
            preview.PlayEffect(0);
            preview.RenderFrames(effect.LengthFrames);
            Assert.True(preview.Envelope(effect.Voice) < 40, $"seed {seed}: level {preview.Envelope(effect.Voice)} at the end");
        }
    }

    [Fact]
    public void AVariationKeepsWhatIdentifiesTheEffectAndLeavesTheOriginalAlone()
    {
        foreach (var source in SoundBank.CreateDefault().Effects)
        {
            source.Voice = 1;
            source.Priority = 7;
            source.Instrument.Filter = SidFilter.LowPass;
            var before = JsonSerializer.Serialize(source);
            for (var seed = 0; seed < 100; seed++)
            {
                var copy = SoundGenerator.Mutate(source, new Random(seed));
                Assert.NotEqual(source.Note, copy.Note);
                Assert.Equal((source.Name, 1, 7, SidFilter.LowPass), (copy.Name, copy.Voice, copy.Priority, copy.Instrument.Filter));
                Assert.Equal(before, JsonSerializer.Serialize(source));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(SoundTables.Notes - 1)]
    public void AVariationOfTheLowestOrHighestNoteStillDiffers(int note)
    {
        for (var seed = 0; seed < 50; seed++)
        {
            Assert.NotEqual(note, SoundGenerator.Mutate(new SoundEffect { Note = note }, new Random(seed)).Note);
        }
    }

    [Fact]
    public void AVariationMovesFixedNotesToo()
    {
        var source = new SoundEffect { Instrument = new Instrument { Wave = [new WaveStep { Note = 84, Absolute = true }, new WaveStep { Note = 80, Absolute = true }] } };
        for (var seed = 0; seed < 50; seed++)
        {
            var copy = SoundGenerator.Mutate(source, new Random(seed));
            var move = copy.Note - source.Note;
            Assert.Equal([84 + move, 80 + move], copy.Instrument.Wave.Select(w => w.Note));
        }
    }

    private static void AssertPlayable(SoundEffect effect)
    {
        var normalized = effect.Clone();
        normalized.Normalize();
        Assert.Equal(JsonSerializer.Serialize(effect), JsonSerializer.Serialize(normalized));
        Assert.True(effect.LengthFrames > effect.GateFrames || effect.LengthFrames == 255);

        // The slide must not wrap the 16-bit frequency round: check the note, slide and vibrato against what the player writes.
        var player = new SoundPlayer(SoundTables.Compile(null, [new SoundBank { Effects = [effect] }]));
        var ins = effect.Instrument;
        var vibrato = ins.VibratoDepth * ins.VibratoSpeed;
        player.PlayEffect(0);
        player.Play();
        for (int frame = 0, step = 0; frame < effect.LengthFrames - 1; frame++)   // on its last frame it gives the voice back
        {
            player.Play();
            var note = Math.Clamp(effect.Note + ins.Wave[step].Note, 0, SoundTables.Notes - 1);
            var slide = effect.Slide * frame;
            var expected = SoundTables.PalFrequencies[note] + slide;
            Assert.InRange(expected, 0, 65535);
            Assert.InRange(SoundTables.NtscFrequencies[note] + slide, 0, 65535);
            Assert.InRange(player.Registers[14] | (player.Registers[15] << 8), expected - vibrato, expected + vibrato);
            step = step < ins.Wave.Count - 1 ? step + 1 : ins.WaveLoop >= 0 ? ins.WaveLoop : step;
        }
    }
}
