using KickStudio.Core.Build;
using KickStudio.Core.Assets;
using KickStudio.Core.Projects;
using KickStudio.Core.Sound;

namespace KickStudio.Core.Tests;

public class SoundTests
{
    [Fact]
    public void PatternsEncodeNotesInstrumentsCommandsAndRuns()
    {
        var p = Pattern.Create(8);
        p.Rows[0] = new PatternRow { Note = 48, Instrument = 2 };
        p.Rows[3] = new PatternRow { Command = 0xf, Param = 4 };
        p.Rows[4] = new PatternRow { Note = PatternRow.NoteOff };
        p.Rows[5] = new PatternRow { Note = 50, Instrument = 1, Command = 3, Param = 20 };

        Assert.Equal(
            [0xc2, 48, 0x81, 0xfe, 4, 0x60, 0x61, 0xc1, 0xf3, 20, 50, 0x81, 0xff],
            SoundTables.EncodePattern(p));

        // Empty rows run in blocks of up to 64.
        Assert.Equal([0xbf, 0x83, 0xff], SoundTables.EncodePattern(Pattern.Create(68)));
    }

    [Fact]
    public void OrderListsCarryTransposeAndLoop()
    {
        var orders = new List<OrderEntry> { new() { Pattern = 1 }, new() { Pattern = 2 }, new() { Pattern = 1, Transpose = -3 } };
        Assert.Equal([0xa0, 1, 0xa0, 2, 0x9d, 1, 0xff, 2], SoundTables.EncodeOrders(orders, 1));
        Assert.Equal([0xa0, 1, 2, 0x9d, 1, 0xfe], SoundTables.EncodeOrders(orders, -1));
    }

    [Fact]
    public void IdenticalWaveProgramsShareOneCopy()
    {
        var song = Song.CreateDefault();
        var drum = Instrument.Preset("Drum");
        song.Instruments = [drum, Instrument.Preset("Lead"), drum.Clone()];
        song.Normalize();
        var t = SoundTables.Compile(song, []);

        Assert.Equal(t.WaveStart[0], t.WaveStart[2]);
        Assert.NotEqual(t.WaveStart[0], t.WaveStart[1]);
        Assert.Equal(drum.Wave.Count + song.Instruments[1].Wave.Count, t.WtWave.Length);

        // A different loop point makes a different program.
        song.Instruments[2].WaveLoop = 0;
        Assert.NotEqual(SoundTables.Compile(song, []).WaveStart[0], SoundTables.Compile(song, []).WaveStart[2]);
    }

    [Fact]
    public void SongEditorJamCopiesDoNotUseExtraWaveSteps()
    {
        // 40 instruments of 5 steps each: 200 steps. The song editor adds a jam effect per instrument, which used to need 400.
        var song = Song.CreateDefault();
        song.Instruments = Enumerable.Range(0, 40).Select(i => new Instrument
        {
            Name = $"i{i}",
            Wave = Enumerable.Range(0, 5).Select(s => new WaveStep { Wave = SidWave.Pulse, Note = i + s }).ToList(),
        }).ToList();
        song.Normalize();
        var jam = new SoundBank { Effects = song.Instruments.Select(i => new SoundEffect { Name = i.Name, Instrument = i.Clone() }).ToList() };
        jam.Normalize();

        var t = SoundTables.Compile(song, [jam]);

        Assert.Equal(200, t.WtWave.Length);
        for (var i = 0; i < 40; i++)
        {
            Assert.Equal(t.WaveStart[i], t.WaveStart[40 + i]);
        }
    }

    [Fact]
    public void SongsAndBanksSurviveJson()
    {
        var song = Song.CreateDefault();
        song.Address = "$1000";
        song.Instruments[0].Wave.Add(new WaveStep { Wave = SidWave.Triangle | SidWave.Ring, Note = 12 });
        var copy = Song.FromJson(song.ToJson());
        Assert.Equal(song.ToJson(), copy.ToJson());
        Assert.Equal(SidWave.Triangle | SidWave.Ring, copy.Instruments[0].Wave[1].Wave);

        var bank = SoundBank.CreateDefault();
        Assert.Equal(bank.ToJson(), SoundBank.FromJson(bank.ToJson()).ToJson());
    }

    [Fact]
    public void NormalizeKeepsValuesInRange()
    {
        var ins = new Instrument { PulseLow = 0, PulseHigh = 99999, PulseSpeed = 500, Wave = [], WaveLoop = 7, VibratoSpeed = 0 };
        ins.Normalize();
        Assert.Equal(0x80, ins.PulseLow);
        Assert.Equal(0xf7f, ins.PulseHigh);
        Assert.Equal(127, ins.PulseSpeed);
        Assert.Single(ins.Wave);
        Assert.Equal(-1, ins.WaveLoop);
        Assert.Equal(1, ins.VibratoSpeed);
    }

    [Fact]
    public void FrequencyTablesMatchTheChipClocks()
    {
        // A-4 (440 Hz) is note 57: $1d45 on PAL (985248 Hz clock), $1c32 on NTSC (1022727 Hz).
        Assert.Equal(0x1d45, SoundTables.PalFrequencies[57]);
        Assert.Equal(0x1c32, SoundTables.NtscFrequencies[57]);
    }

    [Fact]
    public void MusicPlaysAndHardRestartsBeforeNotes()
    {
        var song = Song.CreateDefault();
        song.Timing = VideoTiming.Pal;
        var t = SoundTables.Compile(song, []);
        var player = new SoundPlayer(t);
        player.StartMusic(0);
        player.Play();

        // Row 0: voice 1 plays C-4 with the lead (sawtooth), gate on.
        Assert.Equal(SoundTables.PalFrequencies[48], player.Registers[0] | (player.Registers[1] << 8));
        Assert.Equal(0x21, player.Registers[4]);
        Assert.Equal(song.Instruments[0].AttackDecay, player.Registers[5]);
        Assert.Equal(0x0f, player.Registers[0x18] & 0x0f);

        // Speed 6: frames 2-5 hold the note; frame 6 is the one before row 1, which has no note on voice 1 (no restart),
        // but voice 3 has a note on row 2 so it hard-restarts on frame 12.
        for (var f = 1; f < 12; f++)
        {
            player.Play();
        }

        Assert.Equal(0, player.Registers[14 + 4] & 1);
        Assert.Equal(0, player.Registers[14 + 5]);
        Assert.Equal(0, player.Registers[14 + 6]);
        player.Play();
        Assert.Equal(1, player.Registers[14 + 4] & 1);
        Assert.Equal((2, 2), player.Position(2));
    }

    [Fact]
    public void PositionStaysOnAPatternUntilItsTrailingEmptyRowsHavePlayed()
    {
        // Pattern 0 has a note on row 0 and 7 empty rows, which encode as one run; pattern 1 follows it.
        var song = Song.CreateDefault();
        song.Patterns = [Pattern.Create(8), Pattern.Create(4)];
        song.Patterns[0].Rows[0] = new PatternRow { Note = 48, Instrument = 0 };
        song.Patterns[1].Rows[0] = new PatternRow { Note = 50, Instrument = 0 };
        song.Subtunes = [new Subtune { Speed = 1, Orders = [[new() { Pattern = 0 }, new() { Pattern = 1 }], [], []], Loop = [0, -1, -1] }];
        song.Normalize();
        var player = new SoundPlayer(SoundTables.Compile(song, []));
        player.StartMusic(0);

        for (var row = 0; row < 8; row++)
        {
            player.Play();
            Assert.Equal((0, row), player.Position(0));
            Assert.Equal(0, player.OrderEntry(0));
        }

        player.Play();
        Assert.Equal((1, 0), player.Position(0));
        Assert.Equal(1, player.OrderEntry(0));
    }

    [Fact]
    public void StopMusicCutsALongRelease()
    {
        // A release of $f takes 24 seconds; Stop has to silence the voice anyway.
        var song = Song.CreateDefault();
        song.Timing = VideoTiming.Pal;
        foreach (var instrument in song.Instruments)
        {
            instrument.SustainRelease = 0xff;
        }

        var preview = new SoundPreview(SoundTables.Compile(song, []));
        preview.StartMusic(0);
        preview.RenderFrames(3);
        Assert.True(preview.Envelope(0) > 0);

        preview.StopMusic();
        preview.RenderFrames(5);
        for (var v = 0; v < 3; v++)
        {
            Assert.Equal(0, preview.Envelope(v));
        }
    }

    [Fact]
    public void NtscKeepsThePalTempo()
    {
        var song = Song.CreateDefault();
        song.Timing = VideoTiming.Ntsc;
        Assert.True(song.KeepPalTempo);
        var palSong = song.Clone();
        palSong.Timing = VideoTiming.Pal;
        var pal = new SoundPlayer(SoundTables.Compile(palSong, []));
        var ntsc = new SoundPlayer(SoundTables.Compile(song, []));
        pal.StartMusic(0);
        ntsc.StartMusic(0);

        // 60 NTSC frames play exactly what 50 PAL frames do (apart from the note table): one frame in six does nothing.
        var ntscRegisters = new List<byte[]>();
        for (var f = 0; f < 60; f++)
        {
            ntsc.Play();
            ntscRegisters.Add((byte[])ntsc.Registers.Clone());
        }

        for (var f = 0; f < 50; f++)
        {
            pal.Play();
        }

        Assert.Equal(pal.Position(2), ntsc.Position(2));
        Assert.All(ntscRegisters[0], b => Assert.Equal(0, b));   // calls 1, 7, 13 ... do nothing
        Assert.Equal(ntscRegisters[5], ntscRegisters[6]);
        Assert.NotEqual(ntscRegisters[1], ntscRegisters[0]);
        song.KeepPalTempo = false;
        var fast = new SoundPlayer(SoundTables.Compile(song, []));
        fast.StartMusic(0);
        for (var f = 0; f < 60; f++)
        {
            fast.Play();
        }

        Assert.NotEqual(pal.Position(2), fast.Position(2));

        // The exported player has the skip only where it can run on NTSC.
        var asm = SoundExporter.ToAssembly(SoundTables.Compile(new Song(), []), "x");
        Assert.Contains("kp_tempo_ok:", asm);
        Assert.Contains("sta kp_ntsc", asm);
        asm = SoundExporter.ToAssembly(SoundTables.Compile(new Song { Timing = VideoTiming.Pal }, []), "x");
        Assert.DoesNotContain("kp_tempo_ok:", asm);
        asm = SoundExporter.ToAssembly(SoundTables.Compile(new Song { KeepPalTempo = false }, []), "x");
        Assert.DoesNotContain("kp_tempo_ok:", asm);
    }

    [Fact]
    public void EffectsTakeTheirVoiceAndGiveItBack()
    {
        var song = Song.CreateDefault();
        var bank = SoundBank.CreateDefault();
        var t = SoundTables.Compile(song, [bank]);
        Assert.Equal(song.Instruments.Count, t.SfxInstrument[0]);
        var player = new SoundPlayer(t);
        player.StartMusic(0);
        player.Play();
        var musicVoice3 = player.Registers[14 + 4];

        player.PlayEffect(0); // shoot: saw on voice 3, 14 frames, gate 2 frames
        player.Play();
        Assert.False(player.EffectPlaying); // first a frame of gate off on the music's voice, with a zero envelope
        Assert.Equal(musicVoice3 & 0xfe, player.Registers[14 + 4]);
        Assert.Equal(0, player.Registers[14 + 5]);
        Assert.Equal(0, player.Registers[14 + 6]);
        player.Play();
        Assert.True(player.EffectPlaying);
        Assert.Equal(0x21, player.Registers[14 + 4]);
        Assert.Equal(SoundTables.PalFrequencies[72], player.Registers[14] | (player.Registers[15] << 8));
        player.Play();
        Assert.Equal(0x21, player.Registers[14 + 4]); // gate still on (frame 2)
        player.Play();
        Assert.Equal(0x20, player.Registers[14 + 4]); // released
        var f = player.Registers[14] | (player.Registers[15] << 8);
        Assert.Equal(SoundTables.PalFrequencies[72] - (2 * 120), f); // slides down 120 a frame

        for (var i = 0; i < 11; i++)
        {
            player.Play();
        }

        Assert.False(player.EffectPlaying);
        Assert.NotEqual(0, musicVoice3);
    }

    [Fact]
    public void AfterAnEffectTheMusicWaitsForItsNextNote()
    {
        var song = new Song { Timing = VideoTiming.Pal };
        song.Normalize();
        song.Instruments[0].SustainRelease = 0xf0;
        song.Instruments[0].Wave = [new WaveStep { Wave = SidWave.Pulse }];
        song.Subtunes[0].Speed = 6;
        song.Subtunes[0].Orders[2] = [new OrderEntry { Pattern = 0 }];
        song.Patterns[0].Rows[0].Note = 40;
        song.Patterns[0].Rows[0].Instrument = 1;
        song.Patterns[0].Rows[8].Note = 45; // frame 49
        var bank = new SoundBank { Effects = [new SoundEffect { Name = "tick", Voice = 2, GateFrames = 2, LengthFrames = 6 }] };
        bank.Normalize();
        var player = new SoundPlayer(SoundTables.Compile(song, [bank]));
        player.StartMusic(0);
        Assert.Equal(1, Voice3Control(player, 10)[^1] & 1);
        player.PlayEffect(0);
        Voice3Control(player, 7);
        var after = Voice3Control(player, 40);
        Assert.False(player.EffectPlaying);
        var note = after.FindIndex(c => (c & 1) != 0);
        Assert.InRange(note, 28, 34); // silent until row 8, about frame 49
        Assert.All(after.Skip(note), c => Assert.Equal(1, c & 1));
    }

    [Fact]
    public void LowerPriorityEffectsWait()
    {
        var bank = SoundBank.CreateDefault(); // shoot (priority 0), explosion (priority 1), pickup (priority 0)
        var t = SoundTables.Compile(null, [bank]);
        var player = new SoundPlayer(t);
        player.PlayEffect(1);
        player.Play();
        player.Play();
        var explosion = player.Registers[14 + 4];
        player.PlayEffect(2);
        player.Play();
        Assert.Equal(explosion & 0xf0, player.Registers[14 + 4] & 0xf0); // still noise, and no gate off
        Assert.Equal(1, player.Registers[14 + 4] & 1);
        player.PlayEffect(1);
        player.Play();
        Assert.Equal(0x80, player.Registers[14 + 4]); // same priority restarts it, after a frame of gate off
        player.Play();
        Assert.Equal(0x81, player.Registers[14 + 4]);
    }

    /// <summary>Effect 0 is a hum (gate 5, length 30), 1 a rock with the same priority, 2 a click with a lower one. All on voice 3.</summary>
    private static SoundTables HeldEffectTables()
    {
        static SoundEffect Effect(string name, SidWave wave, int gate, int length, int priority) => new()
        {
            Name = name,
            Instrument = new Instrument { AttackDecay = 0x80, SustainRelease = 0xf6, Wave = [new WaveStep { Wave = wave }] },
            GateFrames = gate,
            LengthFrames = length,
            Priority = priority,
        };
        var bank = new SoundBank { Effects = [Effect("hum", SidWave.Triangle, 5, 30, 1), Effect("rock", SidWave.Noise, 4, 10, 1), Effect("click", SidWave.Pulse, 2, 4, 0)] };
        bank.Normalize();
        return SoundTables.Compile(null, [bank]);
    }

    private static List<byte> Voice3Control(SoundPlayer player, int frames)
    {
        var control = new List<byte>();
        for (var f = 0; f < frames; f++)
        {
            player.Play();
            control.Add(player.Registers[14 + 4]);
        }

        return control;
    }

    [Fact]
    public void AHeldEffectSoundsUntilItIsReleased()
    {
        var player = new SoundPlayer(HeldEffectTables());
        player.HoldEffect(0);
        player.Play();
        for (var f = 0; f < 600; f++)
        {
            player.HoldEffect(0); // calling it every frame is fine
            player.Play();
            Assert.Equal(0x11, player.Registers[14 + 4]);
        }

        player.ReleaseHeldEffect(1); // not the held one
        Assert.All(Voice3Control(player, 5), c => Assert.Equal(0x11, c));

        // The release lasts for the length minus the gate time: 25 frames.
        player.ReleaseHeldEffect(0);
        Assert.All(Voice3Control(player, 24), c => Assert.Equal(0x10, c));
        Assert.True(player.EffectPlaying);
        player.Play();
        Assert.False(player.EffectPlaying);
        Voice3Control(player, 50);
        Assert.False(player.EffectPlaying);
    }

    [Fact]
    public void AHeldEffectComesBackAfterAnotherOne()
    {
        var player = new SoundPlayer(HeldEffectTables());
        player.HoldEffect(0);
        Voice3Control(player, 20);

        player.PlayEffect(2); // lower priority: the hum carries on
        Assert.All(Voice3Control(player, 10), c => Assert.Equal(0x11, c));

        player.PlayEffect(1);
        Assert.Equal(0x10, Voice3Control(player, 1)[0]);
        Assert.All(Voice3Control(player, 9), c => Assert.Equal(0x80, c & 0xf0));
        Voice3Control(player, 2); // the voice is free, then a frame of gate off
        Assert.All(Voice3Control(player, 100), c => Assert.Equal(0x11, c));

        // Released while the rock plays, it stays away.
        player.PlayEffect(1);
        Voice3Control(player, 4);
        player.ReleaseHeldEffect(0);
        Assert.DoesNotContain((byte)0x11, Voice3Control(player, 60));
        Assert.False(player.EffectPlaying);
    }

    [Fact]
    public void HoldingWaitsForABusyVoiceAndSwitchesEffects()
    {
        var player = new SoundPlayer(HeldEffectTables());
        player.PlayEffect(1);
        Voice3Control(player, 3);
        player.HoldEffect(0); // the rock has the same priority, so it plays to its end
        Assert.DoesNotContain((byte)0x11, Voice3Control(player, 8));
        Assert.Equal(0x11, Voice3Control(player, 5)[^1]);

        player.HoldEffect(1);
        Assert.All(Voice3Control(player, 100).Skip(1), c => Assert.Equal(0x81, c));

        // Let go before it started: it never sounds.
        player.Init();
        player.HoldEffect(0);
        player.Play();
        player.ReleaseHeldEffect(0);
        Assert.All(Voice3Control(player, 20), c => Assert.Equal(0, c & 1));
        Assert.False(player.EffectPlaying);
    }

    [Fact]
    public void AHeldEffectHasNoDipsAndSwellsBackFromItsRelease()
    {
        var preview = new SoundPreview(HeldEffectTables());
        preview.HoldEffect(0);
        preview.RenderFrames(15);
        for (var f = 0; f < 300; f++)
        {
            preview.RenderFrames(1);
            Assert.Equal(255, preview.Envelope(2));
        }

        preview.ReleaseHeldEffects();
        preview.RenderFrames(4);
        var level = preview.Envelope(2);
        Assert.InRange(level, 20, 240);

        // The same through the player: held again while fading, the gate opens at once and the envelope registers stay.
        var player = new SoundPlayer(HeldEffectTables());
        player.HoldEffect(0);
        Voice3Control(player, 20);
        player.ReleaseHeldEffect(0);
        Voice3Control(player, 4);
        player.HoldEffect(0);
        for (var f = 0; f < 100; f++)
        {
            player.Play();
            Assert.Equal(0x11, player.Registers[14 + 4]);
            Assert.Equal(0x80, player.Registers[14 + 5]);
            Assert.Equal(0xf6, player.Registers[14 + 6]);
        }
    }

    [Fact]
    public void FilterAndPulseSweepsRun()
    {
        var ins = new Instrument { Filter = SidFilter.LowPass, Resonance = 10, Cutoff = 100, CutoffSpeed = 5, Wave = [new WaveStep()], PulseStart = 0x800, PulseSpeed = 64, PulseHigh = 0x880 };
        var bank = new SoundBank { Effects = [new SoundEffect { Instrument = ins, Voice = 1, LengthFrames = 50, GateFrames = 50 }] };
        bank.Normalize();
        var player = new SoundPlayer(SoundTables.Compile(null, [bank]));
        player.PlayEffect(0);
        player.Play();
        player.Play();
        Assert.Equal(100, player.Registers[0x16]);
        Assert.Equal(0xa2, player.Registers[0x17]); // resonance 10, voice 2 filtered
        Assert.Equal(0x1f, player.Registers[0x18]);
        player.Play();
        Assert.Equal(105, player.Registers[0x16]);
        Assert.Equal(0x40, player.Registers[7 + 2]);
        Assert.Equal(0x08, player.Registers[7 + 3]);
        player.Play();
        Assert.Equal(0x80, player.Registers[7 + 2]); // reached the high limit
        player.Play();
        Assert.Equal(0x40, player.Registers[7 + 2]); // and bounces back
    }

    [Fact]
    public void ExportHasThePlayerLabelsAndConstants()
    {
        var asm = SoundExporter.ToAssembly(SoundTables.Compile(Song.CreateDefault(), [SoundBank.CreateDefault()]), "x");
        foreach (var label in new[] { "sound_init:", "sound_play:", "music_start:", "music_stop:", "sfx_play:", "sfx_hold:", "sfx_release:", ".label SFX_SHOOT = 0", ".label SFX_PICKUP = 2", ".label SUBTUNE_MAIN = 0", "kp_detect1:" })
        {
            Assert.Contains(label, asm);
        }

        Assert.Contains(".label kp_ptr = $fb", asm);
        Assert.DoesNotContain("DETECT", asm);
        var pal = SoundExporter.ToAssembly(SoundTables.Compile(new Song { Timing = VideoTiming.Pal }, []), "x", "$1000");
        Assert.DoesNotContain("kp_detect1", pal);
        Assert.Contains("* = $1000 \"sound player\"", pal);
    }

    [Fact]
    public void SidFilesHaveAPsidHeader()
    {
        byte[] prg = [0x00, 0x10, 0x4c, 0x00, 0x10];
        var sid = SidFile.FromPrg(prg, 3, VideoTiming.Pal, "tune", "me", "2026");
        Assert.Equal("PSID"u8.ToArray(), sid[..4]);
        Assert.Equal(0x7c, sid[7]);
        Assert.Equal([0x10, 0x00, 0x10, 0x03, 0x00, 0x03], sid[0x0a..0x10]);
        Assert.Equal((byte)'t', sid[0x16]);
        Assert.Equal(0x34, sid[0x77]); // PAL, 6581 or 8580
        Assert.Equal(prg, sid[0x7c..]);
    }

    [Fact]
    public void TheEmulatorPlaysTheRightPitch()
    {
        var ins = new Instrument { AttackDecay = 0, SustainRelease = 0xf0, Wave = [new WaveStep { Wave = SidWave.Pulse }] };
        var bank = new SoundBank { Effects = [new SoundEffect { Instrument = ins, Note = 57, GateFrames = 200, LengthFrames = 200 }] };
        bank.Normalize();
        var preview = new SoundPreview(SoundTables.Compile(null, [bank]));
        preview.PlayEffect(0);
        var samples = preview.RenderFrames(100);
        var crossings = 0;
        for (var i = 44100 / 2; i < 44100 * 3 / 2; i++)
        {
            if (samples[i - 1] < 0 && samples[i] >= 0)
            {
                crossings++;
            }
        }

        Assert.InRange(crossings, 438, 442); // A-4
        Assert.True(samples.Max() > 10000);
    }

    [Fact]
    public void PreviewKeepsItsPlaceAcrossEdits()
    {
        var song = Song.CreateDefault();
        var preview = new SoundPreview(SoundTables.Compile(song, []));
        preview.StartMusic(0);
        preview.RenderFrames(20);
        var before = preview.Position(0);
        song.Patterns[0].Rows[10] = new PatternRow { Note = 60, Instrument = 1 };
        preview.Update(SoundTables.Compile(song, []));
        Assert.True(preview.MusicPlaying);
        Assert.Equal(before, preview.Position(0));

        preview.StartMusicAt(0, 0);
        preview.RenderFrames(1);
        Assert.Equal(0, preview.OrderEntry(0));
    }

    [Fact]
    public void PipelineWritesSoundAsm()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-sound-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            Song.CreateDefault().Save(Path.Combine(dir, "assets", "music.song.json"));
            SoundBank.CreateDefault().Save(Path.Combine(dir, "assets", "sfx.sound.json"));
            Assert.Empty(AssetPipeline.Run(project));
            Assert.Contains("#import \"sound.asm\"", File.ReadAllText(Path.Combine(project.GeneratedDirectory, "assets.asm")));
            Assert.Contains("music_start:", File.ReadAllText(Path.Combine(project.GeneratedDirectory, "sound.asm")));
            Assert.False(File.Exists(Path.Combine(project.GeneratedDirectory, "music.song.asm")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SeveralSongsGetTheirOwnFiles()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-songs-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            Song.CreateDefault().Save(Path.Combine(dir, "assets", "music.song.json"));
            Assert.Null(AssetPipeline.SongId(project, Path.Combine(dir, "assets", "music.song.json")));
            var boss = Song.CreateDefault();
            boss.Address = "$8000";
            boss.Timing = VideoTiming.Pal;
            boss.KeepPalTempo = false;
            boss.Save(Path.Combine(dir, "assets", "boss.song.json"));
            SoundBank.CreateDefault().Save(Path.Combine(dir, "assets", "sfx.sound.json"));
            Assert.Equal("boss", AssetPipeline.SongId(project, Path.Combine(dir, "assets", "boss.song.json")));

            // The songs share a player, so settings that differ give warnings, not errors.
            var problems = AssetPipeline.Run(project);
            Assert.Equal(2, problems.Count);
            Assert.All(problems, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));

            string Read(string name) => File.ReadAllText(Path.Combine(project.GeneratedDirectory, name));
            var sound = Read("sound.asm");
            foreach (var label in new[] { "music_select:", "music_start:", "sfx_play:", "kp_detect1:", ".label SFX_SHOOT = 0", ".label SUBTUNE_BOSS_MAIN = 0", ".label SUBTUNE_MUSIC_MAIN = 0", ".label SONG_BOSS_ADDRESS = $8000" })
            {
                Assert.Contains(label, sound);
            }

            Assert.DoesNotContain("kp_data", sound);
            Assert.DoesNotContain("SONG_MUSIC_ADDRESS", sound);
            Assert.Contains("#import \"sound.asm\"", Read("assets.asm"));
            Assert.DoesNotContain(".song.asm", Read("assets.asm"));

            Assert.Contains("* = $8000 \"boss song\"", Read("boss.song.asm"));
            Assert.Contains("song_boss: .import binary \"boss.prg\", 2", Read("boss.song.asm"));
            Assert.Contains("song_music: .import binary \"music.prg\", 2", Read("music.song.asm"));
            var prg = File.ReadAllBytes(Path.Combine(project.GeneratedDirectory, "boss.prg"));
            Assert.Equal([0x00, 0x80], prg[..2]);
            Assert.Contains($".label SONG_BOSS_SIZE = {prg.Length - 2}", sound);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SongDataHasOffsetsFromItsStart()
    {
        var song = Song.CreateDefault();
        var data = new SongData(song, "boss");
        var t = data.Tables;
        var b = data.Bytes;
        int Word(int at) => b[at] | (b[at + 1] << 8);
        Assert.Equal(song.Instruments.Count, b[0]);
        Assert.Equal(t.WtWave.Length, b[1]);
        Assert.Equal(t.Ad, b[8..(8 + b[0])]);

        var tune = Word(6);
        Assert.Equal(8 + (17 * b[0]) + (3 * b[1]), tune);
        Assert.Equal(song.Subtunes[0].Speed, b[tune]);
        var orders = SoundTables.EncodeOrders(song.Subtunes[0].Orders[1], song.Subtunes[0].Loop[1]);
        Assert.Equal(orders, b.Skip(Word(tune + 3)).Take(orders.Length));

        var pattern = b[Word(2) + 1] | (b[Word(4) + 1] << 8);
        var rows = SoundTables.EncodePattern(song.Patterns[1]);
        Assert.Equal(rows, b.Skip(pattern).Take(rows.Length));
    }

    [Fact]
    public void TheSharedPlayerHasRoomForTheLargestSong()
    {
        var small = Song.CreateDefault();
        var big = Song.CreateDefault();
        big.Instruments.Add(new Instrument { Name = "long", Wave = Enumerable.Range(0, 60).Select(n => new WaveStep { Note = n - 30 }).ToList() });
        var bank = SoundBank.CreateDefault();
        var fx = SoundTables.Compile(null, [bank]);
        var songs = new[] { small, big }.Select(s => SoundTables.Compile(s, [])).ToList();
        var shared = SoundTables.CompileShared(songs, [bank]);

        var room = big.Instruments.Count;
        var steps = songs[1].WtWave.Length;
        Assert.Equal(room + 3, shared.InstrumentCount);
        Assert.Equal(room, shared.SfxInstrument[0]);
        Assert.Equal(steps + fx.WaveStart[1], shared.WaveStart[room + 1]);
        Assert.Equal(fx.WtNext.Select(n => (byte)(n + steps)), shared.WtNext[steps..]);

        // Too many wave steps for the largest song and the effects together.
        for (var i = 0; i < 3; i++)
        {
            var wave = Enumerable.Range(0, 64).Select(n => new WaveStep { Note = n - i - 1 }).ToList();
            big.Instruments.Add(new Instrument { Name = "more", Wave = wave });
        }

        Assert.Throws<InvalidDataException>(() => SoundTables.CompileShared([SoundTables.Compile(big, []), songs[0]], [bank]));
    }

    [Fact]
    public void TunesOfDifferentSongsNeverShareALabel()
    {
        Song With(string tune) => new() { Subtunes = [new Subtune { Name = tune }] };
        SongData[] songs = [new(With("b c"), "a"), new(With("c"), "a_b")];
        SongData.NameTunes(songs);
        Assert.Equal(["SUBTUNE_A_B_C", "SUBTUNE_A_B_C_2"], songs.SelectMany(s => s.TuneLabels));
    }

    [Theory]
    [InlineData(0, SidFilter.LowPass, 127)]
    [InlineData(0, SidFilter.HighPass, 127)]
    [InlineData(15, SidFilter.BandPass, -127)]
    public void TheFilterStaysStableAtEveryCutoff(int resonance, SidFilter filter, int sweep)
    {
        // A filter sweeping to full cutoff with no resonance once made the emulator output NaN, silencing it for good.
        var song = Song.CreateDefault();
        foreach (var i in song.Instruments)
        {
            i.Filter = filter;
            i.Resonance = resonance;
            i.CutoffSpeed = sweep;
            i.PulseSpeed = 127;
        }

        var preview = new SoundPreview(SoundTables.Compile(song, []));
        preview.StartMusic(0);
        var samples = new float[44100 * 3];
        preview.Render(samples);
        Assert.All(samples, s => Assert.True(float.IsFinite(s)));
        Assert.True(samples.Skip(44100 * 2).Max(Math.Abs) > 0.05f);
    }
}
